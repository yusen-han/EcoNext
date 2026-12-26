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
    // 河槽中心线与宽深在 ChannelNetwork 中以连续解析横断面求解，查询时精确求值。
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
        // 边界带宽度取 512 m（连续二次 C1 收敛），既保证共享边界严格一致，又避免长距离切断河流。
        _taperBandMeters = Math.Min(512.0, settings.CoarseTileSizeMeters * 0.125);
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
    /// 采样指定世界坐标的 L0 粗层水文与高程：背景高程用 Catmull-Rom 插值，河道横断面按解析中心线精确求值，
    /// 水面为独立的沿程单调水面（不再取未刻蚀地面），湖泊/海洋与河道静水/动水分区处理。
    /// </summary>
    public CoarseHydrologySample SampleHydrology(double worldX, double worldY, double? footprintMeters = null)
    {
        var (tile, localX, localY, u, v) = Locate(worldX, worldY);
        var stride = _cellsPerTile + 1;
        var index = localX + localY * stride;
        var i10 = index + 1;
        var i01 = index + stride;
        var i11 = i01 + 1;
        var ground = Bicubic(tile.Elevation, stride, localX, localY, u, v);
        // 连续 C1 边界收敛权重：与网格节点 taper 在边界处同为 0，保证相邻瓦片共享边界极值一致。
        var nodeX = localX + u;
        var nodeY = localY + v;
        var edgeMeters = Math.Min(Math.Min(nodeX, stride - 1 - nodeX), Math.Min(nodeY, stride - 1 - nodeY)) * _cellSize;
        var taper = Noise.SmoothStep(0.0, _taperBandMeters, edgeMeters);

        var footprint = footprintMeters ?? _cellSize * 0.5;
        var channel = SampleChannelsMerged(tile, worldX, worldY, ground, footprint, stride, edgeMeters);

        // 解析河槽不参与瓦片边界 taper：中心线跨边界连续延伸，水深由独立沿程水面与抛物线床面直接给出。
        var elevation = ground - channel.CarveMeters;
        var seaLevel = _context.Definition.Settings.SeaLevelMeters;
        var lakeFraction = BilerpF(tile.LakeMask, index, i10, i01, i11, u, v);
        var lakeSurface = Bilerp(tile.WaterSurface, index, i10, i01, i11, u, v);

        double depth;
        double surface;
        if (elevation < seaLevel)
        {
            surface = seaLevel;
            depth = seaLevel - elevation;
        }
        else if (lakeFraction > 0.01 && lakeSurface > elevation)
        {
            // 湖岸直接按平滑地形与统一湖面等高线求交，不再乘 32 m 掩码 gate（消除方形阶梯岸线）。
            depth = lakeSurface - elevation;
            surface = elevation + depth;
        }
        else if (channel.Found && channel.RiverWaterDepthMeters > 0.0)
        {
            // 河道水面直接采用平滑水力水面（横断面横向严格水平），水深由水面与刻蚀后平滑床面之差给出，
            // 既满足 surface = elevation + depth 恒等式，又不在窄河外溢出幻影深水。
            surface = channel.WaterSurfaceElevationMeters;
            depth = Math.Max(0.0, surface - elevation);
        }
        else
        {
            depth = 0.0;
            surface = elevation;
        }
        var isLake = lakeFraction > 0.5 && depth > 0.0 && lakeSurface > elevation;

        var flow = Math.Max(0.0, BilerpF(tile.Flow, index, i10, i01, i11, u, v));
        var directionX = BilerpF(tile.DirectionX, index, i10, i01, i11, u, v);
        var directionY = BilerpF(tile.DirectionY, index, i10, i01, i11, u, v);
        var directionLength = Math.Sqrt(directionX * directionX + directionY * directionY);
        if (directionLength > 1e-9) { directionX /= directionLength; directionY /= directionLength; }
        var channelDirWeight = channel.Influence;
        if (channelDirWeight > 0.01)
        {
            directionX = Noise.Lerp(directionX, channel.DirectionX, channelDirWeight);
            directionY = Noise.Lerp(directionY, channel.DirectionY, channelDirWeight);
            directionLength = Math.Sqrt(directionX * directionX + directionY * directionY);
            if (directionLength > 1e-9) { directionX /= directionLength; directionY /= directionLength; }
        }
        var n00 = tile.Baseline[index];
        var n10 = tile.Baseline[i10];
        var n01 = tile.Baseline[i01];
        var n11 = tile.Baseline[i11];
        var gradX = Noise.Lerp(Noise.Lerp(n00.GradX, n10.GradX, u), Noise.Lerp(n01.GradX, n11.GradX, u), v);
        var gradY = Noise.Lerp(Noise.Lerp(n00.GradY, n10.GradY, u), Noise.Lerp(n01.GradY, n11.GradY, u), v);

        // 冲积/洪积/三角洲网格沉积与河漫滩越岸沉积合并为连续覆盖权重与分选粒径。
        var gridDeposit = BilerpF(tile.DepositFraction, index, i10, i01, i11, u, v) * taper;
        var proluvium = BilerpF(tile.ProluviumFraction, index, i10, i01, i11, u, v) * taper;
        var gridGrain = BilerpF(tile.DepositGrainMeters, index, i10, i01, i11, u, v);
        var floodplain = channel.FloodplainWeight * taper * (lakeFraction <= 0.01 ? 1.0 : 0.0);
        var depositFraction = Math.Clamp(Math.Max(gridDeposit, floodplain), 0.0, 1.0);
        var channelBarWeight = Noise.SmoothStep(0.4, 0.9, channel.ChannelInfluence) * channel.Influence;
        const double floodplainFineGrain = 0.00006; // 河漫滩粉砂—黏土
        var barOrFineGrain = channel.Influence > 0.05
            ? Noise.Lerp(floodplainFineGrain, channel.GrainSizeMeters, channelBarWeight)
            : floodplainFineGrain;
        var gridGrainWeight = Noise.SmoothStep(0.02, 0.35, gridDeposit);
        var depositedGrain = Noise.Lerp(barOrFineGrain, gridGrain, gridGrainWeight);

        return new CoarseHydrologySample(elevation, Math.Max(surface, elevation), depth, flow, gradX, gradY)
        {
            IsLake = isLake,
            LakeFraction = lakeFraction,
            FlowDirectionX = directionX,
            FlowDirectionY = directionY,
            ChannelInfluence = channel.ChannelInfluence,
            ChannelValleyInfluence = channel.ValleyInfluence,
            ChannelDischargeMetersPerSecond = channel.DischargeCubicMetersPerSecond,
            ChannelWidthMeters = channel.WidthMeters,
            ChannelOrder = channel.Influence > 0.2 ? channel.Order : 0,
            SedimentDepositFraction = depositFraction,
            ProluviumFraction = Math.Clamp(proluvium, 0.0, 1.0),
            DepositedGrainSizeMeters = depositedGrain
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

    private ChannelSample SampleChannelsMerged(CoarseTile tile, double worldX, double worldY,
        double ground, double footprint, int stride, double edgeMeters)
    {
        if (tile.Channels == null || edgeMeters >= 256.0)
            return tile.Channels?.Sample(worldX, worldY, ground, footprint) ?? default;

        var fields = new ChannelNetworkField?[4];
        fields[0] = tile.Channels;
        var fieldCount = 1;
        var tileKeyX = tile.Key.TileX;
        var tileKeyY = tile.Key.TileY;
        var tileOriginX = ((double)tileKeyX * _cellsPerTile - _cellsPerTile / 2) * _cellSize;
        var tileOriginY = ((double)tileKeyY * _cellsPerTile - _cellsPerTile / 2) * _cellSize;
        var spanMeters = (stride - 1) * _cellSize;
        var nearLeft = worldX - tileOriginX < 256.0;
        var nearRight = tileOriginX + spanMeters - worldX < 256.0;
        var nearBottom = worldY - tileOriginY < 256.0;
        var nearTop = tileOriginY + spanMeters - worldY < 256.0;
        var xSteps = nearLeft && nearRight ? new[] { -1, 0, 1 } : nearLeft ? new[] { -1, 0 } : nearRight ? new[] { 0, 1 } : new[] { 0 };
        var ySteps = nearBottom && nearTop ? new[] { -1, 0, 1 } : nearBottom ? new[] { -1, 0 } : nearTop ? new[] { 0, 1 } : new[] { 0 };
        foreach (var dx in xSteps)
        foreach (var dy in ySteps)
        {
            if (dx == 0 && dy == 0) continue;
            var neighbor = _cache.GetOrAdd(new TileKey(0, tileKeyX + dx, tileKeyY + dy),
                key => SolveTile(key, CancellationToken.None), static t => t.SizeBytes);
            if (neighbor.Channels != null && fieldCount < 4) fields[fieldCount++] = neighbor.Channels;
        }
        return ChannelNetworkField.SampleMerged(fields, fieldCount, worldX, worldY, ground, footprint);
    }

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

        // 1. 产流：Budyko–Fu 长期水量平衡估算实际蒸散发（受降水与土壤供水限制，而非把潜在蒸发全额扣光），
        // 剩余水量形成地表/壤中产流进入汇流。否则潜在蒸发略大于降水的湿润区会被错误算成全年零径流。
        const double budykoOmega = 2.6;
        var precipVolume = 0.0;
        var evapLandVolume = 0.0;
        for (var i = 0; i < length; i++)
        {
            var precipMeters = Math.Max(0.0, precipitation[i]) * 0.001;
            var petMeters = Math.Max(0.0, evaporation[i]) * 0.001;
            // 海洋格不产流：海面为基准水位，降水直接并入海洋，不进入陆面汇流与收支。
            if (elevation[i] > seaLevel && precipMeters > 1e-6)
            {
                var petOverP = petMeters / precipMeters;
                var evaporativeIndex = 1.0 + petOverP - Math.Pow(1.0 + Math.Pow(petOverP, budykoOmega), 1.0 / budykoOmega);
                var actualEvap = precipMeters * Math.Clamp(evaporativeIndex, 0.0, 1.0);
                runoff[i] = Math.Max(0.0, precipMeters - actualEvap);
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
        var directionX = new float[length];
        var directionY = new float[length];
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
                if (plen > 0) { directionX[cell] = (float)(px / plen); directionY[cell] = (float)(py / plen); }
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
                if (dlen > 0) { directionX[cell] = (float)(dx / dlen); directionY[cell] = (float)(dy / dlen); }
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
                if (plen > 0) { directionX[cell] = (float)(px / plen); directionY[cell] = (float)(py / plen); }
            }
        }

        // 5. 边界收敛权重、岩石圈挠曲均衡与河道前的背景地面（河槽改由解析中心线在查询时精确刻蚀）。
        var bandCells = Math.Max(1, Math.Min(_cellsPerTile / 4, (int)Math.Round(_taperBandMeters / spacing)));
        var taper = new double[length];
        for (var y = 0; y < stride; y++)
        for (var x = 0; x < stride; x++)
        {
            var distance = Math.Min(Math.Min(x, stride - 1 - x), Math.Min(y, stride - 1 - y));
            taper[x + y * stride] = Noise.SmoothStep(0.0, bandCells, distance);
        }

        var deflectionArray = new double[length];
        if (settings.IsostasyEnabled)
        {
            var load = new double[length];
            var restoring = new double[length];
            var crustDensity = settings.CrustDensityKgPerCubicMeter;
            var mantleDensity = settings.MantleDensityKgPerCubicMeter;
            for (var i = 0; i < length; i++)
            {
                var baseElevation = baselineElevation[i] + (elevation[i] - baselineElevation[i]) * taper[i];
                var surfaceChange = baseElevation - baselineElevation[i];
                load[i] = crustDensity * IsostasyPhysics.Gravity * surfaceChange;
                var infill = baseElevation < seaLevel ? IsostasyPhysics.WaterDensity : 0;
                restoring[i] = (mantleDensity - infill) * IsostasyPhysics.Gravity;
            }
            var rigidity = IsostasyPhysics.FlexuralRigidity(IsostasyPhysics.YoungsModulusPascals,
                IsostasyPhysics.PoissonRatio, settings.IsostasyElasticThicknessMeters);
            deflectionArray = IsostasyPhysics.SolveFlexural(load, stride, spacing, rigidity, restoring, 2);
        }

        var backgroundGround = new double[length];
        for (var i = 0; i < length; i++)
        {
            var baseElevation = baselineElevation[i] + (elevation[i] - baselineElevation[i]) * taper[i];
            backgroundGround[i] = baseElevation - deflectionArray[i] * taper[i];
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

        // 7. 河网树分级、冲积扇/三角洲泥沙沉积与物理河曲中心线；再汇总湖泊水位、地表流量与收支。
        var channelResult = ChannelNetworkBuilder.Build(backgroundGround, filled, runoff, hardness, taper,
            lakeLabels, parent, order, stride, spacing, originX, originY, seaLevel, settings.GeologicalTimeYears,
            settings.Seed, cancellationToken);

        var waterSurface = new double[length];
        var flow = new float[length];
        var routedOutflow = 0.0;
        var lakeEvapVolume = 0.0;
        var storageChangeVolume = 0.0;

        var lakeLevels = new double[lakeCount + 1];
        var lakeLevelFound = new bool[lakeCount + 1];
        for (var local = 0; local < length; local++)
        {
            var label = lakeLabels[local];
            if (label == 0 || lakeLevelFound[label]) continue;
            lakeLevelFound[label] = true;
            lakeLevels[label] = filled[local] + Math.Min(0.0, lakeLevelChange[label]);
        }

        // 湖面高程数组在湖格上取统一湖面，并向外延拓 3 格：双线性插值在湖内部恒为同一湖面，绝不混入岸坡地面高程。
        var lakeSurfaceNodes = new double[length];
        var hasLakeLevel = new bool[length];
        for (var local = 0; local < length; local++)
        {
            var label = lakeLabels[local];
            if (label > 0)
            {
                lakeSurfaceNodes[local] = lakeLevels[label];
                hasLakeLevel[local] = true;
            }
        }
        for (var ring = 0; ring < 3; ring++)
        {
            var added = new List<(int Index, double Level)>();
            for (var y = 1; y < stride - 1; y++)
            for (var x = 1; x < stride - 1; x++)
            {
                var local = x + y * stride;
                if (hasLakeLevel[local]) continue;
                if (hasLakeLevel[local - 1]) added.Add((local, lakeSurfaceNodes[local - 1]));
                else if (hasLakeLevel[local + 1]) added.Add((local, lakeSurfaceNodes[local + 1]));
                else if (hasLakeLevel[local - stride]) added.Add((local, lakeSurfaceNodes[local - stride]));
                else if (hasLakeLevel[local + stride]) added.Add((local, lakeSurfaceNodes[local + stride]));
            }
            foreach (var (index, level) in added)
            {
                lakeSurfaceNodes[index] = level;
                hasLakeLevel[index] = true;
            }
        }

        for (var y = 0; y < stride; y++)
        for (var x = 0; x < stride; x++)
        {
            var local = x + y * stride;
            if (steepestSlope[local] <= 0 && parent[local] < 0) routedOutflow += discharge[local];
            var ground = channelResult.GroundElevation[local];
            var localFlow = runoff[local] + (channelResult.StreamDischargeCubicMetersPerYear[local] / cellArea - runoff[local]) * taper[local];
            elevation[local] = ground;
            waterSurface[local] = hasLakeLevel[local] ? lakeSurfaceNodes[local] : ground;
            flow[local] = (float)Math.Max(0.0, localFlow);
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
        var lakeMask = new float[length];
        for (var i = 0; i < length; i++) lakeMask[i] = lakeLabels[i] > 0 ? 1f : 0f;
        return new CoarseTile(key, baseline, elevation, waterSurface, flow, lakeMask, directionX, directionY,
            channelResult.DepositFraction, channelResult.ProluviumFraction, channelResult.DepositGrainMeters,
            channelResult.Channels, balance, length);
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

    private static double BilerpF(float[] values, int i00, int i10, int i01, int i11, double u, double v) =>
        Noise.Lerp(Noise.Lerp(values[i00], values[i10], u), Noise.Lerp(values[i01], values[i11], u), v);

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
            float[] flow, float[] lakeMask, float[] directionX, float[] directionY,
            float[] depositFraction, float[] proluviumFraction, float[] depositGrain, ChannelNetworkField? channels,
            CoarseTileBalance balance, int length)
        {
            Key = key;
            Baseline = baseline;
            Elevation = elevation;
            WaterSurface = waterSurface;
            Flow = flow;
            LakeMask = lakeMask;
            DirectionX = directionX;
            DirectionY = directionY;
            DepositFraction = depositFraction;
            ProluviumFraction = proluviumFraction;
            DepositGrainMeters = depositGrain;
            Channels = channels;
            Balance = balance;
            // 7 个 double 数组 + 基线节点（3 double）+ 3 个 float 沉积数组 + 解析河道段索引。
            SizeBytes = (long)length * (5 * 8 + 7 * 4) + (channels?.SizeBytes ?? 0) + 512;
        }

        public TileKey Key { get; }
        public BaselineNode[] Baseline { get; }
        public double[] Elevation { get; }
        public double[] WaterSurface { get; }
        public float[] Flow { get; }
        public float[] LakeMask { get; }
        public float[] DirectionX { get; }
        public float[] DirectionY { get; }
        public float[] DepositFraction { get; }
        public float[] ProluviumFraction { get; }
        public float[] DepositGrainMeters { get; }
        public ChannelNetworkField? Channels { get; }
        public CoarseTileBalance Balance { get; }
        public long SizeBytes { get; }
    }
}
