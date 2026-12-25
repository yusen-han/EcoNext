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
    private const int MinimumLakeCells = 4;
    private const double QuarterTurn = Math.PI / 4;
    // L0 粗层侵蚀与均衡参数（与区域物理侵蚀同一组系数，按粗格距与固定迭代数标定）。
    private const double BaseErodibility = 3.6e-6;
    private const double TransportCoefficient = 0.25;
    private const double SuspendedFraction = 0.12;
    private const double CourantLimit = 0.45;
    private const double DiagonalLength = 1.4142135623730951;
    // L0 河道：流量超过阈值的通道格刻蚀代表河槽（1 粗格宽），深度由曼宁关系给出。
    private const double RiverDischargeThreshold = 600000.0;
    private const double MinimumRiverDepthMeters = 1.0;
    private const double MaximumRiverDepthMeters = 6.0;
    private const double MinimumRiverWidthMeters = 4.0;
    private const double MaximumRiverWidthMeters = 160.0;
    // 形成河道的最小流量（m³/yr）；河宽/河深由曼宁关系与临界剪切给出，粗格上以 1 格宽代表河槽。
    private const double MinimumChannelDischarge = 250000.0;
    private const double MinimumChannelDepthMeters = 1.0;
    private const double MaximumChannelDepthMeters = 6.0;
    private const double MinimumChannelWidthMeters = 4.0;
    private const double MaximumChannelWidthMeters = 160.0;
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
        var elevation = Bicubic(tile.Elevation, stride, localX, localY, u, v);
        var surface = Bilerp(tile.WaterSurface, index, i10, i01, i11, u, v);
        var depth = Math.Max(0, Bilerp(tile.WaterDepth, index, i10, i01, i11, u, v));
        var flow = Math.Max(0, Bilerp(tile.Flow, index, i10, i01, i11, u, v));
        var lakeFraction = Bilerp(tile.LakeMask, index, i10, i01, i11, u, v);
        var directionX = Bilerp(tile.DirectionX, index, i10, i01, i11, u, v);
        var directionY = Bilerp(tile.DirectionY, index, i10, i01, i11, u, v);
        var directionLength = Math.Sqrt(directionX * directionX + directionY * directionY);
        if (directionLength > 1e-9) { directionX /= directionLength; directionY /= directionLength; }
        var n00 = tile.Baseline[index];
        var n10 = tile.Baseline[i10];
        var n01 = tile.Baseline[i01];
        var n11 = tile.Baseline[i11];
        var gradX = Noise.Lerp(Noise.Lerp(n00.GradX, n10.GradX, u), Noise.Lerp(n01.GradX, n11.GradX, u), v);
        var gradY = Noise.Lerp(Noise.Lerp(n00.GradY, n10.GradY, u), Noise.Lerp(n01.GradY, n11.GradY, u), v);
        return new CoarseHydrologySample(elevation, Math.Max(surface, elevation), depth, flow, gradX, gradY)
        {
            IsLake = tile.LakeMask[index] > 0.5,
            LakeFraction = lakeFraction,
            FlowDirectionX = directionX,
            FlowDirectionY = directionY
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
        // 瓦片原点偏移半块：使默认视野（世界原点附近）不落在瓦片边界上。
        var half = _cellsPerTile / 2;
        var tileX = checked((int)GridMath.FloorDiv(cellX + half, _cellsPerTile));
        var tileY = checked((int)GridMath.FloorDiv(cellY + half, _cellsPerTile));
        var localX = (int)(cellX - ((long)tileX * _cellsPerTile - half));
        var localY = (int)(cellY - ((long)tileY * _cellsPerTile - half));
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
        var originX = ((double)key.TileX * _cellsPerTile - _cellsPerTile / 2) * _cellSize;
        var originY = ((double)key.TileY * _cellsPerTile - _cellsPerTile / 2) * _cellSize;

        var baseline = new BaselineNode[length];
        var elevation = new double[length];
        var hardness = new double[length];
        var precipitation = new double[length];
        var evaporation = new double[length];
        var runoff = new double[length];

        // 解析场采样：宏观高程逐节点采样（不做昂贵的自动微分），梯度由高程网格中心差分得到；
        // 气候与岩性在较粗的隔点网格上采样后双线性插值，兼顾精度与 L0 求解耗时。
        Parallel.For(0, stride, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = originY + y * _cellSize;
            for (var x = 0; x < stride; x++)
            {
                var worldX = originX + x * _cellSize;
                elevation[x + y * stride] = _context.SampleMacro(worldX, worldY).InitialElevationMeters;
            }
        });

        const int fieldStride = 2;
        var fieldNodes = (stride - 1) / fieldStride + 1;
        var nodeHardness = new double[fieldNodes * fieldNodes];
        var nodePrecip = new double[fieldNodes * fieldNodes];
        var nodeEvap = new double[fieldNodes * fieldNodes];
        Parallel.For(0, fieldNodes, new ParallelOptions { CancellationToken = cancellationToken }, ny =>
        {
            var y = Math.Min(stride - 1, ny * fieldStride);
            var worldY = originY + y * _cellSize;
            for (var nx = 0; nx < fieldNodes; nx++)
            {
                var x = Math.Min(stride - 1, nx * fieldStride);
                var worldX = originX + x * _cellSize;
                var macro = _context.SampleMacro(worldX, worldY);
                var climate = _context.SampleClimate(worldX, worldY, macro.InitialElevationMeters, macro);
                var geology = _context.Geology.Sample(new GeologySampleContext(definition,
                    new WorldPosition(worldX, worldY, macro.InitialElevationMeters), macro)
                {
                    Tectonics = _context.SampleTectonics(worldX, worldY),
                    Climate = climate
                });
                var node = nx + ny * fieldNodes;
                nodeHardness[node] = geology.Hardness;
                nodePrecip[node] = climate.PrecipitationMillimetersPerYear;
                nodeEvap[node] = climate.EvaporationMillimetersPerYear;
            }
        });

        for (var y = 0; y < stride; y++)
        {
            var ny = Math.Min(fieldNodes - 2, y / fieldStride);
            var y0 = ny * fieldStride;
            var y1 = Math.Min(stride - 1, (ny + 1) * fieldStride);
            var ty = y1 > y0 ? (y - y0) / (double)(y1 - y0) : 0.0;
            for (var x = 0; x < stride; x++)
            {
                var nx = Math.Min(fieldNodes - 2, x / fieldStride);
                var x0 = nx * fieldStride;
                var x1 = Math.Min(stride - 1, (nx + 1) * fieldStride);
                var tx = x1 > x0 ? (x - x0) / (double)(x1 - x0) : 0.0;
                var i00 = nx + ny * fieldNodes;
                var i10 = i00 + 1;
                var i01 = i00 + fieldNodes;
                var i11 = i01 + 1;
                var index = x + y * stride;
                hardness[index] = Noise.Lerp(Noise.Lerp(nodeHardness[i00], nodeHardness[i10], tx),
                    Noise.Lerp(nodeHardness[i01], nodeHardness[i11], tx), ty);
                precipitation[index] = Noise.Lerp(Noise.Lerp(nodePrecip[i00], nodePrecip[i10], tx),
                    Noise.Lerp(nodePrecip[i01], nodePrecip[i11], tx), ty);
                evaporation[index] = Noise.Lerp(Noise.Lerp(nodeEvap[i00], nodeEvap[i10], tx),
                    Noise.Lerp(nodeEvap[i01], nodeEvap[i11], tx), ty);
            }
        }

        for (var y = 0; y < stride; y++)
        for (var x = 0; x < stride; x++)
        {
            var index = x + y * stride;
            var xl = Math.Max(0, x - 1);
            var xr = Math.Min(stride - 1, x + 1);
            var yd = Math.Max(0, y - 1);
            var yu = Math.Min(stride - 1, y + 1);
            var gradX = (elevation[xr + y * stride] - elevation[xl + y * stride]) / ((xr - xl) * spacing);
            var gradY = (elevation[x + yu * stride] - elevation[x + yd * stride]) / ((yu - yd) * spacing);
            baseline[index] = new BaselineNode(elevation[index], gradX, gradY);
        }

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
        var directionX = new double[length];
        var directionY = new double[length];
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
                var px = parent[cell] % stride - x;
                var py = parent[cell] / stride - y;
                var plen = Math.Sqrt(px * px + py * py);
                if (plen > 0) { directionX[cell] = px / plen; directionY[cell] = py / plen; }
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
                var ax = bestA % stride - x;
                var ay = bestA / stride - y;
                var bx = bestB % stride - x;
                var by = bestB / stride - y;
                var dx = ax * (1 - bestWeightB) + bx * bestWeightB;
                var dy = ay * (1 - bestWeightB) + by * bestWeightB;
                var dlen = Math.Sqrt(dx * dx + dy * dy);
                if (dlen > 0) { directionX[cell] = dx / dlen; directionY[cell] = dy / dlen; }
                var water = discharge[cell];
                discharge[bestA] += water * (1 - bestWeightB);
                discharge[bestB] += water * bestWeightB;
            }
            else if (parent[cell] >= 0)
            {
                discharge[parent[cell]] += discharge[cell];
                var px = parent[cell] % stride - x;
                var py = parent[cell] / stride - y;
                var plen = Math.Sqrt(px * px + py * py);
                if (plen > 0) { directionX[cell] = px / plen; directionY[cell] = py / plen; }
            }
        }

        // 5. 河槽刻蚀：滞回阈值得到连通河道掩码（高流量为种子，低流量连通扩展，避免 D-∞ 分流造成的断点），
        // 在河道格刻蚀代表河槽（粗格上 1 格宽，大流量向邻格扩散加宽），深度由曼宁关系给出。
        var carve = new double[length];
        var roughness = HydrologyPhysics.DefaultManningRoughness;
        var channelMask = new bool[length];
        {
            var high = 1500000.0;
            var low = 350000.0;
            var queue = new Queue<int>();
            for (var i = 0; i < length; i++)
            {
                if (discharge[i] >= high && elevation[i] >= seaLevel && lakeLabels[i] == 0)
                {
                    channelMask[i] = true;
                    queue.Enqueue(i);
                }
            }
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                var cx = cell % stride;
                var cy = cell / stride;
                for (var d = 0; d < 8; d++)
                {
                    var nx = cx + DirectionX[d];
                    var ny = cy + DirectionY[d];
                    if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride) continue;
                    var next = nx + ny * stride;
                    if (channelMask[next] || discharge[next] < low) continue;
                    if (elevation[next] < seaLevel || lakeLabels[next] > 0) continue;
                    channelMask[next] = true;
                    queue.Enqueue(next);
                }
            }
        }
        for (var cell = 0; cell < length; cell++)
        {
            if ((cell & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (!channelMask[cell]) continue;
            var q = discharge[cell];
            var slope = steepestSlope[cell];
            if (slope <= 1e-5) continue;
            var qSeconds = q / HydrologyPhysics.SecondsPerYear;
            var width = Math.Clamp(8.0 * Math.Sqrt(qSeconds), MinimumRiverWidthMeters, MaximumRiverWidthMeters);
            var manningDepth = Math.Pow(qSeconds * roughness / (Math.Max(width, 1.0) * Math.Sqrt(slope)), 0.6);
            var depth = Math.Clamp(Math.Max(manningDepth, MinimumRiverDepthMeters), MinimumRiverDepthMeters,
                MaximumRiverDepthMeters);
            var radiusCells = Math.Max(0.5, width * 0.5 / spacing + 0.5);
            var reach = (int)Math.Ceiling(radiusCells) + 1;
            var x = cell % stride;
            var y = cell / stride;
            for (var dy = -reach; dy <= reach; dy++)
            {
                var ny = y + dy;
                if ((uint)ny >= (uint)stride) continue;
                for (var dx = -reach; dx <= reach; dx++)
                {
                    var nx = x + dx;
                    if ((uint)nx >= (uint)stride) continue;
                    var distanceCells = Math.Sqrt(dx * dx + dy * dy);
                    var weight = Noise.SmoothStep(radiusCells + 0.35, radiusCells - 0.35, distanceCells);
                    if (weight <= 0.001) continue;
                    var amount = depth * weight;
                    var target = nx + ny * stride;
                    if (amount > carve[target]) carve[target] = amount;
                }
            }
        }

        // 河道深度做两遍 3×3 平滑，圆化粗格折角并使河岸过渡自然。
        for (var pass = 0; pass < 2; pass++)
        {
            var smoothed = new double[length];
            for (var y = 0; y < stride; y++)
            for (var x = 0; x < stride; x++)
            {
                var i = x + y * stride;
                if (x == 0 || y == 0 || x == stride - 1 || y == stride - 1)
                {
                    smoothed[i] = carve[i];
                    continue;
                }
                smoothed[i] = 0.75 * carve[i] + 0.0625 * (carve[i - 1] + carve[i + 1] +
                                                          carve[i - stride] + carve[i + stride]);
            }
            carve = smoothed;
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

            var sink = steepestSlope[local] <= 0 && parent[local] < 0;
            if (sink) routedOutflow += discharge[local];

            // 均衡挠曲与河槽刻蚀在边界带内随细节一起归零。
            var riverDepth = carve[local] * taper;
            var carved = baseElevation - riverDepth - deflectionArray[local] * taper;
            var lakeLabel = lakeLabels[local];
            var isLake = lakeLabel > 0;
            var surface = carved;
            var depth = 0.0;
            if (baseElevation < seaLevel)
            {
                surface = Math.Max(carved, seaLevel);
                depth = Math.Max(0.0, surface - carved);
            }
            else if (isLake)
            {
                // 湖泊水位按连通湖统一演化，不参与边界带淡出（瓦片边界节点为开放出口不会成为湖格）。
                var lakeDepth = Math.Max(0.0, filled[local] - carved);
                if (lakeLevelChange[lakeLabel] < 0)
                    lakeDepth = Math.Max(0.0, lakeDepth + lakeLevelChange[lakeLabel]);
                surface = carved + lakeDepth;
                depth = lakeDepth;
            }
            else if (riverDepth > 0.05)
            {
                depth = riverDepth;
                surface = carved + riverDepth;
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
        var lakeMask = new double[length];
        for (var i = 0; i < length; i++) lakeMask[i] = lakeLabels[i] > 0 ? 1.0 : 0.0;
        return new CoarseTile(key, baseline, elevation, waterSurface, waterDepth, flow, lakeMask, directionX, directionY, balance, length);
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

    private static void ThinChannelMask(double[] mask, int stride)
    {
        var length = mask.Length;
        var remove = new List<int>();
        var changed = true;
        var iterations = 0;
        while (changed && iterations++ < 64)
        {
            changed = false;
            for (var pass = 0; pass < 2; pass++)
            {
                remove.Clear();
                for (var y = 1; y < stride - 1; y++)
                for (var x = 1; x < stride - 1; x++)
                {
                    var i = x + y * stride;
                    if (mask[i] <= 0) continue;
                    var p2 = mask[i + stride] > 0 ? 1 : 0;
                    var p3 = mask[i + stride + 1] > 0 ? 1 : 0;
                    var p4 = mask[i + 1] > 0 ? 1 : 0;
                    var p5 = mask[i - stride + 1] > 0 ? 1 : 0;
                    var p6 = mask[i - stride] > 0 ? 1 : 0;
                    var p7 = mask[i - stride - 1] > 0 ? 1 : 0;
                    var p8 = mask[i - 1] > 0 ? 1 : 0;
                    var p9 = mask[i + stride - 1] > 0 ? 1 : 0;
                    var count = p2 + p3 + p4 + p5 + p6 + p7 + p8 + p9;
                    if (count < 2 || count > 6) continue;
                    var transitions = (p2 == 0 && p3 == 1 ? 1 : 0) + (p3 == 0 && p4 == 1 ? 1 : 0) +
                                     (p4 == 0 && p5 == 1 ? 1 : 0) + (p5 == 0 && p6 == 1 ? 1 : 0) +
                                     (p6 == 0 && p7 == 1 ? 1 : 0) + (p7 == 0 && p8 == 1 ? 1 : 0) +
                                     (p8 == 0 && p9 == 1 ? 1 : 0) + (p9 == 0 && p2 == 1 ? 1 : 0);
                    if (transitions != 1) continue;
                    if (pass == 0)
                    {
                        if (p2 * p4 * p6 != 0 || p4 * p6 * p8 != 0) continue;
                    }
                    else
                    {
                        if (p2 * p4 * p8 != 0 || p2 * p6 * p8 != 0) continue;
                    }
                    remove.Add(i);
                }
                foreach (var i in remove)
                {
                    mask[i] = 0;
                    changed = true;
                }
            }
        }
    }

    private static double Bicubic(double[] values, int stride, int localX, int localY, double u, double v)
    {
        // Catmull-Rom 双三次插值：保证粗格高程 C1 连续，消除双线性面片在细精度晕渲中的块状感。
        var w0 = Cubic(u);
        Span<double> wx = stackalloc double[4] { w0.x, w0.y, w0.z, w0.w };
        Span<double> wy = stackalloc double[4];
        var wy0 = Cubic(v);
        wy[0] = wy0.x; wy[1] = wy0.y; wy[2] = wy0.z; wy[3] = wy0.w;
        var total = 0.0;
        for (var j = 0; j < 4; j++)
        {
            var yy = Math.Clamp(localY + j - 1, 0, stride - 1);
            var row = 0.0;
            for (var i = 0; i < 4; i++)
            {
                var xx = Math.Clamp(localX + i - 1, 0, stride - 1);
                row += values[xx + yy * stride] * wx[i];
            }
            total += row * wy[j];
        }
        return total;
    }

    private static (double x, double y, double z, double w) Cubic(double t)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        return (-0.5 * t3 + t2 - 0.5 * t, 1.5 * t3 - 2.5 * t2 + 1, -1.5 * t3 + 2 * t2 + 0.5 * t, 0.5 * t3 - 0.5 * t2);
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
            double[] waterDepth, double[] flow, double[] lakeMask, double[] directionX, double[] directionY,
            CoarseTileBalance balance, int length)
        {
            Key = key;
            Baseline = baseline;
            Elevation = elevation;
            WaterSurface = waterSurface;
            WaterDepth = waterDepth;
            Flow = flow;
            LakeMask = lakeMask;
            DirectionX = directionX;
            DirectionY = directionY;
            Balance = balance;
            // 7 个 double 数组（高程/水面/水深/流量/湖泊掩码/流向 X/Y）+ 基线节点（3 double）+ 控制字段的保守估算。
            SizeBytes = (long)length * (7 * 8 + 24) + 512;
        }

        public TileKey Key { get; }
        public BaselineNode[] Baseline { get; }
        public double[] Elevation { get; }
        public double[] WaterSurface { get; }
        public double[] WaterDepth { get; }
        public double[] Flow { get; }
        public double[] LakeMask { get; }
        public double[] DirectionX { get; }
        public double[] DirectionY { get; }
        public CoarseTileBalance Balance { get; }
        public long SizeBytes { get; }
    }
}
