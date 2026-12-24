using EcoNext.Processes;

namespace EcoNext;

/// <summary>
/// 惰性分层瓦片求解器：L0 粗层瓦片（解析宏观地形 + 气候/岩性 + 填洼、D-∞ 汇流、湖泊与河槽刻蚀）。
/// 每个瓦片是 (seed, level, tileX, tileY) 的纯函数：不读取同层邻居、不依赖缓存状态；
/// 边界带内非局部细节按解析基线平滑归零，使相邻瓦片在共享边界上取到相同值（构造性无缝）。
/// 缓存仅存于内存并按字节预算 LRU 淘汰，淘汰后重算结果逐位一致。
/// </summary>
internal sealed class WorldTileSolver : IDisposable
{
    // 与区域水文一致的无量纲参数（粗格上按格距重新标定）。
    private const double FillEpsilon = 0.0005;
    private const double MinimumRiverDepthMeters = 0.5;
    private const double RiverDischargeThreshold = 700000.0;
    private const int MinimumLakeCells = 4;
    private const double QuarterTurn = Math.PI / 4;
    // L0 粗层侵蚀与均衡参数（与区域物理侵蚀同一组系数，按粗格距与固定迭代数标定）。
    private const double BaseErodibility = 3.6e-6;
    private const double TransportCoefficient = 0.25;
    private const double SuspendedFraction = 0.12;
    private const double CourantLimit = 0.45;
    private const double DiagonalLength = 1.4142135623730951;
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly int[] NeighborX = [1, 0, -1, 0];
    private static readonly int[] NeighborY = [0, 1, 0, -1];

    private readonly WorldScaleContext _context;
    private readonly TileCache<TileKey, CoarseTile> _cache;
    private readonly int _cellsPerTile;
    private readonly double _cellSize;
    private readonly double _taperBandMeters;

    public WorldTileSolver(WorldScaleContext context)
    {
        _context = context;
        var settings = context.Definition.Settings;
        _cellSize = settings.CoarseCellSizeMeters;
        _cellsPerTile = (int)Math.Round(settings.CoarseTileSizeMeters / settings.CoarseCellSizeMeters);
        // 边界带宽度取 1024 m 与瓦片 1/4 边长的较小值，确保细节在共享边界严格归零。
        _taperBandMeters = Math.Min(1024.0, settings.CoarseTileSizeMeters * 0.25);
        _cache = new TileCache<TileKey, CoarseTile>(settings.TileCacheBudgetBytes);
    }

    /// <summary>当前缓存项数量（诊断用）。</summary>
    public int CachedTileCount => _cache.Count;

    /// <summary>当前缓存占用估算字节数（诊断用）。</summary>
    public long CachedBytes => _cache.Bytes;

    /// <summary>采样指定世界坐标的 L0 解析基线（宏观高程与梯度按粗格双线性插值）。</summary>
    public MacroGradient SampleBaseline(double worldX, double worldY)
    {
        var (tile, localX, localY, u, v) = Locate(worldX, worldY);
        var stride = _cellsPerTile + 1;
        var index = localX + localY * stride;
        var n00 = tile.Baseline[index];
        var n10 = tile.Baseline[index + 1];
        var n01 = tile.Baseline[index + stride];
        var n11 = tile.Baseline[index + stride + 1];
        return new MacroGradient(
            Noise.Lerp(Noise.Lerp(n00.Elevation, n10.Elevation, u), Noise.Lerp(n01.Elevation, n11.Elevation, u), v),
            Noise.Lerp(Noise.Lerp(n00.GradX, n10.GradX, u), Noise.Lerp(n01.GradX, n11.GradX, u), v),
            Noise.Lerp(Noise.Lerp(n00.GradY, n10.GradY, u), Noise.Lerp(n01.GradY, n11.GradY, u), v));
    }

    /// <summary>
    /// 采样指定世界坐标的 L0 粗层水文与高程（填洼、D-∞ 汇流、湖泊与河槽刻蚀后的结果，粗格双线性插值）。
    /// </summary>
    public CoarseHydrologySample SampleHydrology(double worldX, double worldY)
    {
        var (tile, localX, localY, u, v) = Locate(worldX, worldY);
        var stride = _cellsPerTile + 1;
        var index = localX + localY * stride;
        var i10 = index + 1;
        var i01 = index + stride;
        var i11 = i01 + 1;
        var elevation = Bilerp(tile.Elevation, index, i10, i01, i11, u, v);
        var surface = Bilerp(tile.WaterSurface, index, i10, i01, i11, u, v);
        var depth = Math.Max(0, Bilerp(tile.WaterDepth, index, i10, i01, i11, u, v));
        var flow = Math.Max(0, Bilerp(tile.Flow, index, i10, i01, i11, u, v));
        var n00 = tile.Baseline[index];
        var n10 = tile.Baseline[i10];
        var n01 = tile.Baseline[i01];
        var n11 = tile.Baseline[i11];
        var gradX = Noise.Lerp(Noise.Lerp(n00.GradX, n10.GradX, u), Noise.Lerp(n01.GradX, n11.GradX, u), v);
        var gradY = Noise.Lerp(Noise.Lerp(n00.GradY, n10.GradY, u), Noise.Lerp(n01.GradY, n11.GradY, u), v);
        return new CoarseHydrologySample(elevation, Math.Max(surface, elevation), depth, flow, gradX, gradY)
        {
            IsLake = tile.IsLake[index] != 0
        };
    }

    /// <summary>读取指定瓦片的 L0 水量收支（用于守恒测试与诊断）。</summary>
    public CoarseTileBalance GetBalance(int tileX, int tileY)
    {
        var tile = _cache.GetOrAdd(new TileKey(0, tileX, tileY), key => SolveTile(key, CancellationToken.None),
            static t => t.SizeBytes);
        return tile.Balance;
    }

    /// <summary>清空内存中的瓦片缓存；之后重算得到逐位一致的结果。</summary>
    public void Clear() => _cache.Clear();

    public void Dispose() => _cache.Clear();

    private (CoarseTile Tile, int LocalX, int LocalY, double U, double V) Locate(double worldX, double worldY)
    {
        if (!double.IsFinite(worldX) || !double.IsFinite(worldY))
            throw new ArgumentOutOfRangeException(nameof(worldX), "World coordinates must be finite.");
        var cellX = (long)Math.Floor(worldX / _cellSize);
        var cellY = (long)Math.Floor(worldY / _cellSize);
        var tileX = checked((int)GridMath.FloorDiv(cellX, _cellsPerTile));
        var tileY = checked((int)GridMath.FloorDiv(cellY, _cellsPerTile));
        var localX = (int)(cellX - (long)tileX * _cellsPerTile);
        var localY = (int)(cellY - (long)tileY * _cellsPerTile);
        var u = worldX / _cellSize - cellX;
        var v = worldY / _cellSize - cellY;
        var tile = _cache.GetOrAdd(new TileKey(0, tileX, tileY), key => SolveTile(key, CancellationToken.None),
            static t => t.SizeBytes);
        return (tile, localX, localY, u, v);
    }

    private CoarseTile SolveTile(TileKey key, CancellationToken cancellationToken)
    {
        var definition = _context.Definition;
        var settings = definition.Settings;
        var seaLevel = settings.SeaLevelMeters;
        var spacing = _cellSize;
        var cellArea = spacing * spacing;
        var stride = _cellsPerTile + 1;
        var length = stride * stride;
        var originX = (double)key.TileX * _cellsPerTile * _cellSize;
        var originY = (double)key.TileY * _cellsPerTile * _cellSize;

        var baseline = new BaselineNode[length];
        var elevation = new double[length];
        var hardness = new double[length];
        var precipitation = new double[length];
        var evaporation = new double[length];
        var runoff = new double[length];

        // 节点解析场采样彼此独立，可按行并行；每个节点只写自己的下标，结果与并行度无关。
        Parallel.For(0, stride, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = originY + y * _cellSize;
            for (var x = 0; x < stride; x++)
            {
                var index = x + y * stride;
                var worldX = originX + x * _cellSize;
                var macro = _context.SampleMacro(worldX, worldY);
                var gradient = _context.SampleMacroGradient(worldX, worldY);
                baseline[index] = new BaselineNode(gradient.Elevation, gradient.GradX, gradient.GradY);
                var climate = _context.SampleClimate(worldX, worldY, macro.InitialElevationMeters, macro);
                var geology = _context.Geology.Sample(new GeologySampleContext(definition,
                    new WorldPosition(worldX, worldY, macro.InitialElevationMeters), macro)
                {
                    Tectonics = _context.SampleTectonics(worldX, worldY),
                    Climate = climate
                });
                elevation[index] = gradient.Elevation;
                hardness[index] = geology.Hardness;
                precipitation[index] = climate.PrecipitationMillimetersPerYear;
                evaporation[index] = climate.EvaporationMillimetersPerYear;
            }
        });

        // 1. 产流：降水扣除实际蒸发后形成径流（粗层不区分快速/基流，全部进入汇流）。
        var precipVolume = 0.0;
        var evapLandVolume = 0.0;
        for (var i = 0; i < length; i++)
        {
            var precipMeters = Math.Max(0.0, precipitation[i]) * 0.001;
            var evapMeters = Math.Max(0.0, evaporation[i]) * 0.001;
            var actualEvap = Math.Min(evapMeters, precipMeters);
            // 海洋格不产流：海面为基准水位，降水直接并入海洋，不进入陆面汇流与收支。
            if (elevation[i] > seaLevel)
            {
                runoff[i] = precipMeters - actualEvap;
                precipVolume += precipMeters * cellArea;
                evapLandVolume += actualEvap * cellArea;
            }
        }

        var baselineElevation = (double[])elevation.Clone();

        // 1b. L0 粗层河流侵蚀：流功率侵蚀 + 输沙能力约束的淤积（Exner 守恒），在瓦片内部迭代固定次数。
        var erosionIterations = 3;
        var erosionStepYears = (double)(settings.GeologicalTimeYears / erosionIterations);
        var erosionBalance = ApplyCoarseErosion(elevation, runoff, hardness, stride, spacing, seaLevel,
            erosionIterations, erosionStepYears, cancellationToken);

        // 2. 填洼（瓦片边界节点为开放出口，边界值取解析高程）。
        var filled = new double[length];
        var parent = new int[length];
        var openToBoundary = new bool[length];
        FillDepressions(elevation, filled, parent, openToBoundary, stride, seaLevel, cancellationToken);

        // 3. 湖泊：仅保留溢流口在瓦片内部、连通面积足够的封闭洼地；域边界截断的洼地直接流出。
        var lakeCandidate = new bool[length];
        // 粗格上封闭洼地的填平深度随格距放大：过小的阈值会把广域浅盆地填成连片浅湖（淹没河网），
        // 按 8% 格距（默认 128 m 格距下约 10 m）作为最小成湖深度，只保留真正的深洼地湖泊。
        var lakeThreshold = Math.Max(2.0, spacing * 0.08);
        for (var i = 0; i < length; i++)
        {
            if (elevation[i] >= seaLevel && !openToBoundary[i] &&
                filled[i] - elevation[i] > lakeThreshold && runoff[i] > 0.05)
                lakeCandidate[i] = true;
        }
        var lakeLabels = LabelLakeComponents(lakeCandidate, stride, out var lakeCount);

        // 4. D-∞ 汇流累积（按填充高程降序；平局按索引升序，保证确定性）。
        var discharge = new double[length];
        for (var i = 0; i < length; i++) discharge[i] = runoff[i] * cellArea;
        var order = new int[length];
        for (var i = 0; i < length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var comparison = filled[b].CompareTo(filled[a]);
            return comparison != 0 ? comparison : a.CompareTo(b);
        });

        var steepestSlope = new double[length];
        for (var i = 0; i < length; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var cell = order[i];
            var x = cell % stride;
            var y = cell / stride;
            var standing = elevation[cell] < seaLevel || lakeLabels[cell] > 0;
            if (standing && parent[cell] >= 0)
            {
                discharge[parent[cell]] += discharge[cell];
                continue;
            }

            var z0 = filled[cell];
            var bestSlope = 0.0;
            var bestA = -1;
            var bestB = -1;
            var bestWeightB = 0.0;
            for (var k = 0; k < 8; k++)
            {
                var aDir = k;
                var bDir = (k + 1) & 7;
                var ax = x + DirectionX[aDir];
                var ay = y + DirectionY[aDir];
                var bx = x + DirectionX[bDir];
                var by = y + DirectionY[bDir];
                if ((uint)ax >= (uint)stride || (uint)ay >= (uint)stride ||
                    (uint)bx >= (uint)stride || (uint)by >= (uint)stride)
                    continue;
                var za = filled[ax + ay * stride];
                var zb = filled[bx + by * stride];
                double slope;
                double weightB;
                if ((k & 1) == 0)
                {
                    var s1 = (z0 - za) / spacing;
                    var s2 = (za - zb) / spacing;
                    var angle = Math.Atan2(s2, s1);
                    if (angle < 0) { slope = s1; weightB = 0; }
                    else if (angle > QuarterTurn) { slope = (z0 - zb) / (spacing * DiagonalLength); weightB = 1; }
                    else { slope = Math.Sqrt(s1 * s1 + s2 * s2); weightB = angle / QuarterTurn; }
                }
                else
                {
                    var s1 = (z0 - zb) / spacing;
                    var s2 = (zb - za) / spacing;
                    var angle = Math.Atan2(s2, s1);
                    if (angle < 0) { slope = s1; weightB = 1; }
                    else if (angle > QuarterTurn) { slope = (z0 - za) / (spacing * DiagonalLength); weightB = 0; }
                    else { slope = Math.Sqrt(s1 * s1 + s2 * s2); weightB = 1 - angle / QuarterTurn; }
                }

                if (slope > bestSlope)
                {
                    bestSlope = slope;
                    bestA = ax + ay * stride;
                    bestB = bx + by * stride;
                    bestWeightB = weightB;
                }
            }

            if (bestA >= 0 && bestSlope > 0)
            {
                steepestSlope[cell] = bestSlope;
                var water = discharge[cell];
                discharge[bestA] += water * (1 - bestWeightB);
                discharge[bestB] += water * bestWeightB;
            }
            else if (parent[cell] >= 0)
            {
                discharge[parent[cell]] += discharge[cell];
            }
        }

        // 5. 河槽刻蚀：临界起动剪应力—Manning 宽深关系，在粗格上以代表河宽/深度刻蚀。
        var carve = new double[length];
        var roughness = HydrologyPhysics.DefaultManningRoughness;
        for (var cell = 0; cell < length; cell++)
        {
            if ((cell & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (elevation[cell] < seaLevel || lakeLabels[cell] > 0) continue;
            var q = discharge[cell];
            if (q <= 0) continue;
            var x = cell % stride;
            var y = cell / stride;
            var slope = steepestSlope[cell];
            if (slope <= 1e-5) continue;

            var criticalShear = HydrologyPhysics.CriticalShearStressPascals(hardness[cell]);
            var physicalDepth = Math.Min(HydrologyPhysics.BankfullDepthMeters(criticalShear, slope), 8.0);
            var physicalWidth = HydrologyPhysics.BankfullWidthMeters(q, physicalDepth, roughness, slope);
            double depth;
            double width;
            if (q >= RiverDischargeThreshold)
            {
                // 粗格河道：以 1 m 代表河槽深度刻蚀在通道格本身（不向邻格大幅扩散），避免密网把整片区域刻成连片浅水。
                depth = Math.Max(physicalDepth, 1.0);
                width = spacing;
            }
            else if (physicalWidth >= 0.3 * spacing)
            {
                depth = physicalDepth;
                width = Math.Clamp(physicalWidth, 0.5, spacing * 2);
            }
            else
            {
                continue;
            }

            var radiusCells = Math.Max(0.6, width * 0.5 / spacing + 0.1);
            var reach = (int)Math.Ceiling(radiusCells) + 1;
            for (var dy = -reach; dy <= reach; dy++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var nx = x + dx;
                var ny = y + dy;
                if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride) continue;
                var distanceCells = Math.Sqrt(dx * dx + dy * dy);
                var weight = Noise.SmoothStep(radiusCells + 0.35, radiusCells - 0.35, distanceCells);
                if (weight <= 0.001) continue;
                var index = nx + ny * stride;
                var amount = depth * weight;
                if (amount > carve[index]) carve[index] = amount;
            }
        }

        // 6. 湖泊水位按整个湖统一演化：每个连通湖用出口总入流、平均水深与总面积求统一水位变化，
        // 避免逐格独立降低水位把浅水边缘切碎成小水坑。
        var lakeLevelChange = new double[lakeCount + 1];
        var lakeEtRate = new double[lakeCount + 1];
        if (lakeCount > 0)
        {
            var counts = new int[lakeCount + 1];
            var depthSums = new double[lakeCount + 1];
            var evapSums = new double[lakeCount + 1];
            var outletInflow = new double[lakeCount + 1];
            for (var i = 0; i < length; i++)
            {
                var label = lakeLabels[i];
                if (label == 0) continue;
                counts[label]++;
                depthSums[label] += Math.Max(0.0, filled[i] - elevation[i]);
                evapSums[label] += Math.Max(0.0, evaporation[i]);
                if (discharge[i] > outletInflow[label]) outletInflow[label] = discharge[i];
            }
            for (var label = 1; label <= lakeCount; label++)
            {
                var count = counts[label];
                if (count == 0) continue;
                var meanEvap = evapSums[label] / count;
                var meanDepth = depthSums[label] / count;
                lakeLevelChange[label] = HydrologyPhysics.LakeLevelChangeMeters(outletInflow[label], meanEvap,
                    cellArea * count, meanDepth);
                var evapVolumeCell = meanEvap * 0.001 * cellArea;
                var inflow = outletInflow[label];
                lakeEtRate[label] = Math.Min(evapVolumeCell * count,
                    Math.Max(0.0, inflow + Math.Max(0.0, -lakeLevelChange[label]) * cellArea * count));
            }
        }

        // 7. 汇总各格水位、水深、流量与湖泊收支，并在瓦片边界带内把非局部细节收敛到解析基线。
        var waterSurface = new double[length];
        var waterDepth = new double[length];
        var flow = new double[length];
        var routedOutflow = 0.0;
        var lakeEvapVolume = 0.0;
        var storageChangeVolume = 0.0;
        var bandCells = Math.Max(1, Math.Min(_cellsPerTile / 4, (int)Math.Round(_taperBandMeters / spacing)));

        // 岩石圈挠曲均衡：在整块 L0 瓦片上组装载荷与回复刚度，调用 FFT 挠曲求解（挠曲特征长度小于瓦片尺度时
        // 产生真实挠曲扩散，否则退化为局部 Airy 均衡），再在边界带内随细节一起收敛到 0。
        var deflectionArray = new double[length];
        if (settings.IsostasyEnabled)
        {
            var load = new double[length];
            var restoring = new double[length];
            var crustDensity = settings.CrustDensityKgPerCubicMeter;
            var mantleDensity = settings.MantleDensityKgPerCubicMeter;
            for (var y = 0; y < stride; y++)
            for (var x = 0; x < stride; x++)
            {
                var local = x + y * stride;
                var distance = Math.Min(Math.Min(x, stride - 1 - x), Math.Min(y, stride - 1 - y));
                var t = Math.Clamp(distance / (double)bandCells, 0, 1);
                var taper = t * t * (3 - 2 * t);
                var baseElevation = baselineElevation[local] + (elevation[local] - baselineElevation[local]) * taper;
                var carved = baseElevation - carve[local] * taper;
                var surfaceChange = carved - baselineElevation[local];
                load[local] = crustDensity * IsostasyPhysics.Gravity * surfaceChange;
                var infill = carved < seaLevel ? IsostasyPhysics.WaterDensity : 0;
                restoring[local] = (mantleDensity - infill) * IsostasyPhysics.Gravity;
            }
            var rigidity = IsostasyPhysics.FlexuralRigidity(IsostasyPhysics.YoungsModulusPascals,
                IsostasyPhysics.PoissonRatio, settings.IsostasyElasticThicknessMeters);
            deflectionArray = IsostasyPhysics.SolveFlexural(load, stride, spacing, rigidity, restoring, 2);
        }

        for (var y = 0; y < stride; y++)
        for (var x = 0; x < stride; x++)
        {
            var local = x + y * stride;
            var distance = Math.Min(Math.Min(x, stride - 1 - x), Math.Min(y, stride - 1 - y));
            var t = Math.Clamp(distance / (double)bandCells, 0, 1);
            var taper = t * t * (3 - 2 * t);
            // 侵蚀增量同样在边界带内收敛到解析基线，保证相邻瓦片共享边界节点高程一致。
            var baseElevation = baselineElevation[local] + (elevation[local] - baselineElevation[local]) * taper;
            var lakeLabel = lakeLabels[local];
            var isLake = lakeLabel > 0;
            var standing = baseElevation < seaLevel || isLake;

            var sink = steepestSlope[local] <= 0 && parent[local] < 0;
            if (sink) routedOutflow += discharge[local];

            var carved = baseElevation - carve[local] * taper;
            // 均衡挠曲在边界带内随细节一起归零。
            var deflection = deflectionArray[local] * taper;
            carved -= deflection;
            var surface = baseElevation;
            var depth = 0.0;
            if (standing)
            {
                // 湖泊不参与边界带淡出：瓦片边界节点本身为开放出口（openToBoundary）不会成为湖格，
                // 因此边界处水深自然为 0，相邻瓦片共享同一 0 值；对湖深再乘淡出权重会把跨界湖泊切碎成小水坑。
                var lakeDepth = Math.Max(0.0, filled[local] - baseElevation);
                if (baseElevation < seaLevel)
                    lakeDepth = Math.Max(lakeDepth, Math.Min(1.0, filled[local] - baseElevation));
                surface = carved + lakeDepth;
                depth = lakeDepth;
            }
            else if (carve[local] * taper > 0 && filled[local] - carved >= MinimumRiverDepthMeters)
            {
                surface = filled[local];
                depth = Math.Max(0.0, surface - carved);
            }

            if (deflection != 0)
            {
                surface = Math.Max(carved, surface - deflection);
                depth = Math.Max(0.0, surface - carved);
            }
            if (isLake)
            {
                var levelChange = lakeLevelChange[lakeLabel];
                if (levelChange < 0)
                {
                    surface = Math.Max(carved, surface + levelChange);
                    depth = Math.Max(0.0, surface - carved);
                }
                // 湖泊收支按湖一次性汇总（见下方 lakeEtRate/storage 统计），避免逐格重复计入出口入流。
            }

            var localFlow = runoff[local] + (discharge[local] / cellArea - runoff[local]) * taper;
            elevation[local] = carved;
            waterSurface[local] = Math.Max(surface, carved);
            waterDepth[local] = depth;
            flow[local] = Math.Max(0.0, localFlow);
        }

        if (lakeCount > 0)
        {
            // 按湖汇总蒸发与蓄水变化：入流 = 出口总流量；蒸发受入流与可用水量限制；其余为出流或蓄水变化。
            var counts = new int[lakeCount + 1];
            var depthSums = new double[lakeCount + 1];
            var evapSums = new double[lakeCount + 1];
            var outletInflow = new double[lakeCount + 1];
            for (var i = 0; i < length; i++)
            {
                var label = lakeLabels[i];
                if (label == 0) continue;
                counts[label]++;
                depthSums[label] += Math.Max(0.0, filled[i] - elevation[i]);
                evapSums[label] += Math.Max(0.0, evaporation[i]);
                if (discharge[i] > outletInflow[label]) outletInflow[label] = discharge[i];
            }
            for (var label = 1; label <= lakeCount; label++)
            {
                var count = counts[label];
                if (count == 0) continue;
                var inflow = outletInflow[label];
                var lakeEt = lakeEtRate[label];
                var evapVolumeCell = evapSums[label] / count * 0.001 * cellArea * count;
                var overflow = Math.Max(0.0, inflow - evapVolumeCell);
                lakeEvapVolume += lakeEt;
                storageChangeVolume += inflow - lakeEt - overflow;
            }
        }
        var retained = lakeEvapVolume + storageChangeVolume;
        var balance = new CoarseTileBalance(precipVolume, evapLandVolume + lakeEvapVolume, 0.0,
            storageChangeVolume, Math.Max(0.0, routedOutflow - retained))
        {
            ErodedCubicMeters = erosionBalance.Eroded,
            DepositedCubicMeters = erosionBalance.Deposited,
            ExportedSedimentCubicMeters = erosionBalance.Exported,
            SuspendedSedimentCubicMeters = erosionBalance.Suspended
        };
        var isLakeMask = new byte[length];
        for (var i = 0; i < length; i++) isLakeMask[i] = lakeLabels[i] > 0 ? (byte)1 : (byte)0;
        return new CoarseTile(key, baseline, elevation, waterSurface, waterDepth, flow, isLakeMask, balance, length);
    }

    private static (double Eroded, double Deposited, double Exported, double Suspended) ApplyCoarseErosion(
        double[] elevation, double[] runoff, double[] hardness, int size, double spacing, double seaLevel,
        int iterations, double stepYears, CancellationToken cancellationToken)
    {
        var length = elevation.Length;
        var cellArea = spacing * spacing;
        var filled = new double[length];
        var parent = new int[length];
        var open = new bool[length];
        var bestA = new int[length];
        var bestB = new int[length];
        var bestWeightB = new double[length];
        var steepestSlope = new double[length];
        var discharge = new double[length];
        var order = new int[length];
        var flux = new double[length];
        double eroded = 0, deposited = 0, exported = 0, suspended = 0;
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FillDepressions(elevation, filled, parent, open, size, seaLevel, cancellationToken);
            for (var i = 0; i < length; i++)
            {
                order[i] = i;
                discharge[i] = runoff[i] * cellArea;
                bestA[i] = -1;
                bestB[i] = -1;
                steepestSlope[i] = 0;
            }
            Array.Sort(order, (a, b) =>
            {
                var comparison = filled[b].CompareTo(filled[a]);
                return comparison != 0 ? comparison : a.CompareTo(b);
            });

            // 与 L0 水文一致的 D-∞ 汇流：按填充高程降序把流量分配到最陡下降扇区两侧。
            for (var i = 0; i < length; i++)
            {
                var cell = order[i];
                var x = cell % size;
                var y = cell / size;
                if (elevation[cell] < seaLevel && parent[cell] >= 0)
                {
                    discharge[parent[cell]] += discharge[cell];
                    continue;
                }
                var z0 = filled[cell];
                var slopeBest = 0.0;
                var aBest = -1;
                var bBest = -1;
                var weightBest = 0.0;
                for (var k = 0; k < 8; k++)
                {
                    var aDir = k;
                    var bDir = (k + 1) & 7;
                    var ax = x + DirectionX[aDir];
                    var ay = y + DirectionY[aDir];
                    var bx = x + DirectionX[bDir];
                    var by = y + DirectionY[bDir];
                    if ((uint)ax >= (uint)size || (uint)ay >= (uint)size ||
                        (uint)bx >= (uint)size || (uint)by >= (uint)size)
                        continue;
                    var za = filled[ax + ay * size];
                    var zb = filled[bx + by * size];
                    double slope;
                    double weightB;
                    if ((k & 1) == 0)
                    {
                        var s1 = (z0 - za) / spacing;
                        var s2 = (za - zb) / spacing;
                        var angle = Math.Atan2(s2, s1);
                        if (angle < 0) { slope = s1; weightB = 0; }
                        else if (angle > QuarterTurn) { slope = (z0 - zb) / (spacing * DiagonalLength); weightB = 1; }
                        else { slope = Math.Sqrt(s1 * s1 + s2 * s2); weightB = angle / QuarterTurn; }
                    }
                    else
                    {
                        var s1 = (z0 - zb) / spacing;
                        var s2 = (zb - za) / spacing;
                        var angle = Math.Atan2(s2, s1);
                        if (angle < 0) { slope = s1; weightB = 1; }
                        else if (angle > QuarterTurn) { slope = (z0 - za) / (spacing * DiagonalLength); weightB = 0; }
                        else { slope = Math.Sqrt(s1 * s1 + s2 * s2); weightB = 1 - angle / QuarterTurn; }
                    }
                    if (slope > slopeBest)
                    {
                        slopeBest = slope;
                        aBest = ax + ay * size;
                        bBest = bx + by * size;
                        weightBest = weightB;
                    }
                }
                if (aBest >= 0 && slopeBest > 0)
                {
                    bestA[cell] = aBest;
                    bestB[cell] = bBest;
                    bestWeightB[cell] = weightBest;
                    steepestSlope[cell] = slopeBest;
                    var water = discharge[cell];
                    discharge[aBest] += water * (1 - weightBest);
                    discharge[bBest] += water * weightBest;
                }
                else if (parent[cell] >= 0)
                {
                    discharge[parent[cell]] += discharge[cell];
                }
            }

            Array.Clear(flux);
            for (var i = 0; i < length; i++)
            {
                var cell = order[i];
                var target = bestA[cell];
                var slope = steepestSlope[cell];
                if (target >= 0 && slope > 1e-5 && elevation[cell] > seaLevel && discharge[cell] > 0)
                {
                    var targetB = bestB[cell];
                    var weightB = bestWeightB[cell];
                    var targetElevation = targetB >= 0
                        ? elevation[target] * (1 - weightB) + elevation[targetB] * weightB
                        : elevation[target];
                    var actualDrop = elevation[cell] - targetElevation;
                    var h = hardness[cell];
                    var erodibility = 0.1 * BaseErodibility * (1 - 0.78 * h);
                    var sqrtDischarge = Math.Pow(discharge[cell], 0.5);
                    var capacity = 0.1 * TransportCoefficient * (1 - 0.7 * h) * sqrtDischarge * slope;
                    var incoming = flux[cell];
                    if (incoming > capacity)
                    {
                        var deposit = Math.Min((incoming - capacity) * stepYears / cellArea,
                            Math.Max(0, actualDrop) * 0.5);
                        if (deposit > 0)
                        {
                            elevation[cell] += deposit;
                            deposited += deposit * cellArea;
                            flux[cell] -= deposit * cellArea / Math.Max(1e-6, stepYears);
                        }
                    }
                    else if (actualDrop > 0.01)
                    {
                        var power = erodibility * sqrtDischarge * slope;
                        var depth = Math.Min(power * stepYears, CourantLimit * actualDrop);
                        var deficit = (capacity - flux[cell]) * stepYears / cellArea;
                        depth = Math.Min(depth, deficit);
                        if (depth > 0)
                        {
                            elevation[cell] -= depth;
                            eroded += depth * cellArea;
                            flux[cell] += depth * cellArea / Math.Max(1e-6, stepYears);
                        }
                    }
                }
                if (target >= 0)
                {
                    var targetB = bestB[cell];
                    var weightB = bestWeightB[cell];
                    var suspendedFlux = flux[cell] * SuspendedFraction;
                    suspended += suspendedFlux * stepYears;
                    var outgoing = flux[cell] - suspendedFlux;
                    if (targetB >= 0 && weightB > 0)
                    {
                        flux[target] += outgoing * (1 - weightB);
                        flux[targetB] += outgoing * weightB;
                    }
                    else
                    {
                        flux[target] += outgoing;
                    }
                }
                else
                {
                    exported += flux[cell] * stepYears;
                }
            }
        }
        return (eroded, deposited, exported, suspended);
    }

    private static double Bilerp(double[] values, int i00, int i10, int i01, int i11, double u, double v) =>
        Noise.Lerp(Noise.Lerp(values[i00], values[i10], u), Noise.Lerp(values[i01], values[i11], u), v);

    private static void FillDepressions(double[] elevation, double[] filled, int[] parent, bool[] openToBoundary,
        int size, double seaLevel, CancellationToken cancellationToken)
    {
        var length = filled.Length;
        var seen = new bool[length];
        var queue = new PriorityQueue<int, double>();
        Array.Fill(parent, -1);
        Array.Clear(openToBoundary);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (x != 0 && y != 0 && x != size - 1 && y != size - 1) continue;
            var index = x + y * size;
            var surface = Math.Max(elevation[index], seaLevel);
            filled[index] = surface;
            seen[index] = true;
            openToBoundary[index] = true;
            queue.Enqueue(index, surface);
        }

        while (queue.TryDequeue(out var current, out _))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var x = current % size;
            var y = current / size;
            for (var direction = 0; direction < 4; direction++)
            {
                var nx = x + NeighborX[direction];
                var ny = y + NeighborY[direction];
                if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                var next = nx + ny * size;
                if (seen[next]) continue;
                seen[next] = true;
                var baseLevel = Math.Max(elevation[next], seaLevel);
                var surface = Math.Max(baseLevel, filled[current] + FillEpsilon);
                filled[next] = surface;
                parent[next] = current;
                openToBoundary[next] = surface > baseLevel && openToBoundary[current];
                queue.Enqueue(next, surface);
            }
        }
    }

    private static int[] LabelLakeComponents(bool[] candidate, int size, out int lakeCount)
    {
        var length = candidate.Length;
        var labels = new int[length];
        var stack = new int[length];
        var component = new int[length];
        lakeCount = 0;
        for (var start = 0; start < length; start++)
        {
            if (!candidate[start]) continue;
            var count = 0;
            var top = 0;
            stack[top++] = start;
            candidate[start] = false;
            while (top > 0)
            {
                var cell = stack[--top];
                component[count++] = cell;
                var x = cell % size;
                var y = cell / size;
                for (var d = 0; d < 4; d++)
                {
                    var nx = x + NeighborX[d];
                    var ny = y + NeighborY[d];
                    if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                    var next = nx + ny * size;
                    if (!candidate[next]) continue;
                    candidate[next] = false;
                    stack[top++] = next;
                }
            }
            if (count < MinimumLakeCells) continue;
            lakeCount++;
            for (var i = 0; i < count; i++) labels[component[i]] = lakeCount;
        }
        return labels;
    }

    private readonly record struct BaselineNode(double Elevation, double GradX, double GradY);

    private sealed class CoarseTile
    {
        public CoarseTile(TileKey key, BaselineNode[] baseline, double[] elevation, double[] waterSurface,
            double[] waterDepth, double[] flow, byte[] isLake, CoarseTileBalance balance, int length)
        {
            Key = key;
            Baseline = baseline;
            Elevation = elevation;
            WaterSurface = waterSurface;
            WaterDepth = waterDepth;
            Flow = flow;
            IsLake = isLake;
            Balance = balance;
            // 5 个 double 数组 + 基线节点（3 double）+ 控制字段的保守估算。
            SizeBytes = (long)length * (5 * 8 + 24) + 512;
        }

        public TileKey Key { get; }
        public BaselineNode[] Baseline { get; }
        public double[] Elevation { get; }
        public double[] WaterSurface { get; }
        public double[] WaterDepth { get; }
        public double[] Flow { get; }
        public byte[] IsLake { get; }
        public CoarseTileBalance Balance { get; }
        public long SizeBytes { get; }
    }
}
