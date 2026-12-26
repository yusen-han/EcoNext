using EcoNext.Processes;

namespace EcoNext;

/// <summary>解析河槽在查询点的连续横断面与水力采样结果。</summary>
internal readonly record struct ChannelSample(
    double CarveMeters,
    double WaterSurfaceElevationMeters,
    double Influence,
    double ChannelInfluence,
    double DischargeCubicMetersPerSecond,
    double WidthMeters,
    int Order,
    double GrainSizeMeters,
    double FloodplainWeight,
    double DirectionX,
    double DirectionY)
{
    public bool Found { get; init; }
    public double NormalizedDistance { get; init; }
    public double RiverWaterDepthMeters { get; init; }
    public double ValleyInfluence { get; init; }
}

internal sealed class ChannelNetworkResult
{
    public required ChannelNetworkField? Channels { get; init; }
    public required double[] GroundElevation { get; init; }
    public required float[] DepositFraction { get; init; }
    public required float[] ProluviumFraction { get; init; }
    public required float[] DepositGrainMeters { get; init; }
    /// <summary>单向下游树汇流水量（m³/yr），沿下游接收点单调不减，适合树枝状河网与 Hack 标度统计。</summary>
    public required double[] StreamDischargeCubicMetersPerYear { get; init; }
}

internal readonly record struct ChannelVertex(
    double X, double Y, double WaterSurface, double Width, double Depth, double BankSlope,
    double BankOuter, double BankfullDischarge, double GrainSize, int Order, double DirX, double DirY);

/// <summary>
/// 查询时按解析中心线段精确求值的河道场。相比把几米宽的河槽栅格化到 32 m 粗格，
/// 解析横断面在任意体素精度下都保持分级宽度、水深与平滑岸线，不在格点间产生锯齿/断流。
/// </summary>
internal readonly struct ChannelContribution
    {
        public double CarveCandidate { get; init; }
        public double Weight { get; init; }
        public double Coverage { get; init; }
        public double ValleyCoverage { get; init; }
        public double Ws { get; init; }
        public double DepthProfile { get; init; }
        public double U { get; init; }
        public double BankWeight { get; init; }
        public double Q { get; init; }
        public double Grain { get; init; }
        public double HalfWidthPhysical { get; init; }
        public int Order { get; init; }
        public double DirX { get; init; }
        public double DirY { get; init; }
    }


internal sealed class ChannelNetworkField
{
    private const double SmoothMaxK = 0.6;
    private const double BucketPad = 256.0;

    private readonly Segment[] _segments;
    private readonly int[] _bucketStart;
    private readonly int[] _bucketSegments;
    private readonly int _bucketsPerSide;
    private readonly double _originX;
    private readonly double _originY;
    private readonly double _bucketSize;

    [ThreadStatic] private static List<ChannelContribution>? _scratch;

    public long SizeBytes => (long)_segments.Length * 200 + (long)_bucketStart.Length * 4 +
                             (long)_bucketSegments.Length * 4 + 1024;

    private readonly record struct Segment(
        double Ax, double Ay, double Dx, double Dy, double InvLengthSquared,
        double Ws0, double Ws1, double HalfWidth0, double HalfWidth1,
        double Depth0, double Depth1, double BankSlope0, double BankSlope1,
        double BankOuter0, double BankOuter1, double Q0, double Q1,
        double Grain0, double Grain1, double MinX, double MinY, double MaxX, double MaxY,
        int Order, double TangentX, double TangentY);

    public ChannelNetworkField(List<List<ChannelVertex>> links, double originX, double originY,
        double spacing, int cellsPerTile)
    {
        _originX = originX - BucketPad;
        _originY = originY - BucketPad;
        _bucketSize = spacing;
        _bucketsPerSide = Math.Max(1, (int)Math.Ceiling((cellsPerTile * spacing + 2.0 * BucketPad) / _bucketSize));
        var segmentList = new List<Segment>();
        foreach (var link in links)
        {
            for (var i = 0; i + 1 < link.Count; i++)
            {
                var a = link[i];
                var b = link[i + 1];
                var dx = b.X - a.X;
                var dy = b.Y - a.Y;
                var lengthSquared = dx * dx + dy * dy;
                if (lengthSquared < 1e-4) continue;
                var bankOuterMax = Math.Max(Math.Max(a.BankOuter, b.BankOuter), 28.0 + Math.Max(a.Width, b.Width) * 3.0) + 8.0;
                var segLength = Math.Sqrt(lengthSquared);
                segmentList.Add(new Segment(a.X, a.Y, dx, dy, 1.0 / lengthSquared,
                    a.WaterSurface, b.WaterSurface, a.Width * 0.5, b.Width * 0.5,
                    a.Depth, b.Depth, a.BankSlope, b.BankSlope, a.BankOuter, b.BankOuter,
                    a.BankfullDischarge, b.BankfullDischarge, a.GrainSize, b.GrainSize,
                    Math.Min(a.X, b.X) - bankOuterMax, Math.Min(a.Y, b.Y) - bankOuterMax,
                    Math.Max(a.X, b.X) + bankOuterMax, Math.Max(a.Y, b.Y) + bankOuterMax,
                    Math.Max(a.Order, b.Order), dx / segLength, dy / segLength));
            }
        }

        _segments = segmentList.ToArray();
        var bucketCount = _bucketsPerSide * _bucketsPerSide;
        var counts = new int[bucketCount + 1];
        for (var i = 0; i < _segments.Length; i++)
        {
            var s = _segments[i];
            var x0 = Math.Clamp((int)Math.Floor((s.MinX - _originX) / _bucketSize), 0, _bucketsPerSide - 1);
            var x1 = Math.Clamp((int)Math.Floor((s.MaxX - _originX) / _bucketSize), 0, _bucketsPerSide - 1);
            var y0 = Math.Clamp((int)Math.Floor((s.MinY - _originY) / _bucketSize), 0, _bucketsPerSide - 1);
            var y1 = Math.Clamp((int)Math.Floor((s.MaxY - _originY) / _bucketSize), 0, _bucketsPerSide - 1);
            for (var by = y0; by <= y1; by++)
            for (var bx = x0; bx <= x1; bx++)
                counts[bx + by * _bucketsPerSide + 1]++;
        }

        _bucketStart = new int[bucketCount + 1];
        for (var i = 1; i <= bucketCount; i++) _bucketStart[i] = _bucketStart[i - 1] + counts[i];
        _bucketSegments = new int[_bucketStart[bucketCount]];
        var cursor = (int[])_bucketStart.Clone();
        for (var i = 0; i < _segments.Length; i++)
        {
            var s = _segments[i];
            var x0 = Math.Clamp((int)Math.Floor((s.MinX - _originX) / _bucketSize), 0, _bucketsPerSide - 1);
            var x1 = Math.Clamp((int)Math.Floor((s.MaxX - _originX) / _bucketSize), 0, _bucketsPerSide - 1);
            var y0 = Math.Clamp((int)Math.Floor((s.MinY - _originY) / _bucketSize), 0, _bucketsPerSide - 1);
            var y1 = Math.Clamp((int)Math.Floor((s.MaxY - _originY) / _bucketSize), 0, _bucketsPerSide - 1);
            for (var by = y0; by <= y1; by++)
            for (var bx = x0; bx <= x1; bx++)
                _bucketSegments[cursor[bx + by * _bucketsPerSide]++] = i;
        }
    }

    public ChannelSample Sample(double worldX, double worldY, double groundElevation, double footprintMeters)
    {
        var list = _scratch ??= new List<ChannelContribution>();
        list.Clear();
        CollectCore(worldX, worldY, groundElevation, footprintMeters, list);
        return Combine(list, groundElevation);
    }

    private void CollectCore(double worldX, double worldY, double groundElevation, double footprintMeters,
        List<ChannelContribution> sink)
    {
        var bx = (int)Math.Floor((worldX - _originX) / _bucketSize);
        var by = (int)Math.Floor((worldY - _originY) / _bucketSize);
        if ((uint)bx >= (uint)_bucketsPerSide || (uint)by >= (uint)_bucketsPerSide) return;

        var start = _bucketStart[bx + by * _bucketsPerSide];
        var end = _bucketStart[bx + by * _bucketsPerSide + 1];
        var spread = Math.Max(0.0, footprintMeters) * 0.5;

        for (var index = start; index < end; index++)
        {
            ref readonly var s = ref _segments[_bucketSegments[index]];
            if (worldX < s.MinX || worldX > s.MaxX || worldY < s.MinY || worldY > s.MaxY) continue;
            var t = ((worldX - s.Ax) * s.Dx + (worldY - s.Ay) * s.Dy) * s.InvLengthSquared;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            var rx = worldX - (s.Ax + s.Dx * t);
            var ry = worldY - (s.Ay + s.Dy * t);
            var rSquared = rx * rx + ry * ry;
            var rawHalfWidth = Math.Max(0.5, Noise.Lerp(s.HalfWidth0, s.HalfWidth1, t));
            // 像素盒式低通支撑半径 hw + footprint/2：亚像素细河按断面积守恒展宽，细精度还原真实河宽。
            var halfWidth = Math.Max(0.5, rawHalfWidth + spread);
            var bankOuter = Math.Max(halfWidth + 1.0,
                Noise.Lerp(s.BankOuter0, s.BankOuter1, t) + (halfWidth - rawHalfWidth));
            var valleyWidthOuter = Math.Max(halfWidth, 28.0 + rawHalfWidth * 6.0);
            var outerRadius = Math.Max(bankOuter, valleyWidthOuter);
            if (rSquared >= outerRadius * outerRadius) continue;

            var r = Math.Sqrt(rSquared);
            var u = r / halfWidth;
            var bankWeight = Noise.SmoothStep(bankOuter, halfWidth, r);
            var waterSurface = Noise.Lerp(s.Ws0, s.Ws1, t);
            var depthParam = Math.Max(0.03, Noise.Lerp(s.Depth0, s.Depth1, t)) * (rawHalfWidth / halfWidth);
            var bankSlope = Noise.Lerp(s.BankSlope0, s.BankSlope1, t);
            var targetBed = u < 1.0 ? waterSurface - depthParam * (1.0 - u * u)
                : waterSurface + bankSlope * (r - halfWidth);
            var carveCandidate = Math.Max(0.0, groundElevation - targetBed) * bankWeight;
            var weight = bankWeight * bankWeight;

            var valleyWidth = Math.Max(halfWidth, 28.0 + rawHalfWidth * 6.0);
            sink.Add(new ChannelContribution
            {
                CarveCandidate = carveCandidate,
                Weight = weight,
                Coverage = Noise.SmoothStep(1.05, 0.62, u),
                ValleyCoverage = Noise.SmoothStep(valleyWidth, halfWidth, r),
                Ws = waterSurface,
                DepthProfile = u < 1.0 ? Math.Max(0.0, depthParam * (1.0 - u * u)) : 0.0,
                U = u,
                BankWeight = bankWeight,
                Q = Noise.Lerp(s.Q0, s.Q1, t),
                Grain = Noise.Lerp(s.Grain0, s.Grain1, t),
                HalfWidthPhysical = rawHalfWidth,
                Order = s.Order,
                DirX = s.TangentX,
                DirY = s.TangentY
            });
        }
    }

    public void AppendCandidates(double worldX, double worldY, double groundElevation, double footprintMeters,
        List<ChannelContribution> sink) => CollectCore(worldX, worldY, groundElevation, footprintMeters, sink);

    private static List<ChannelContribution> SharedScratch => _scratch ??= new List<ChannelContribution>();

    public static ChannelSample SampleMerged(IReadOnlyList<ChannelNetworkField?> fields, int fieldCount,
        double worldX, double worldY, double groundElevation, double footprintMeters)
    {
        var list = SharedScratch;
        list.Clear();
        for (var i = 0; i < fieldCount; i++)
            fields[i]?.CollectCore(worldX, worldY, groundElevation, footprintMeters, list);
        return Combine(list, groundElevation);
    }

    private static ChannelSample Combine(List<ChannelContribution> list, double groundElevation)
    {
        if (list.Count == 0) return default;
        var carve = 0.0;
        var notCoveredProduct = 1.0;
        var valleyProduct = 1.0;
        var wsSum = 0.0;
        var depthSum = 0.0;
        var qSum = 0.0;
        var grainSum = 0.0;
        var halfWidthSum = 0.0;
        var orderSum = 0.0;
        var dirXSum = 0.0;
        var dirYSum = 0.0;
        var weightSum = 0.0;
        var minU = double.MaxValue;
        var maxBankWeight = 0.0;
        // C1 平滑最大刻蚀（log-sum-exp 的平滑多项式形式）：相邻段交叠处床面无折坎。
        carve = 0.0;
        var first = true;
        notCoveredProduct = 1.0;
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            if (c.Weight <= 1e-6) continue;
            if (first) { carve = c.CarveCandidate; first = false; }
            else
            {
                var h = Math.Max(SmoothMaxK - Math.Abs(carve - c.CarveCandidate), 0.0) / SmoothMaxK;
                carve = Math.Max(carve, c.CarveCandidate) + h * h * SmoothMaxK * 0.25;
            }
        }
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            // 概率并集覆盖率与宽谷过渡权重：支撑边界处 C1 归零，不依赖横断面 Weight 截断。
            notCoveredProduct *= 1.0 - c.Coverage;
            valleyProduct *= 1.0 - c.ValleyCoverage;
            wsSum += c.Ws * c.Weight;
            depthSum += c.DepthProfile * c.Weight;
            qSum += c.Q * c.Weight;
            grainSum += c.Grain * c.Weight;
            halfWidthSum += c.HalfWidthPhysical * c.Weight;
            orderSum += c.Order * c.Weight;
            dirXSum += c.DirX * c.Weight;
            dirYSum += c.DirY * c.Weight;
            weightSum += c.Weight;
            if (c.Weight > 0 && c.U < minU) minU = c.U;
            if (c.BankWeight > maxBankWeight) maxBankWeight = c.BankWeight;
        }
        if (weightSum <= 1e-12) minU = 0.0;

        var inv = 1.0 / Math.Max(1e-12, weightSum);
        var ws = weightSum > 1e-12 ? wsSum * inv : groundElevation;
        var riverDepth = weightSum > 1e-12 ? Math.Max(0.0, depthSum * inv) : 0.0;
        var influence = Math.Clamp(1.0 - notCoveredProduct, 0.0, 1.0);
        var valleyInfluence = Math.Clamp(1.0 - valleyProduct, 0.0, 1.0);
        var physicalHalfWidth = Math.Max(0.5, halfWidthSum * inv);
        var rEff = minU * physicalHalfWidth;
        var floodplainReach = physicalHalfWidth * 3.0 + 18.0;
        var heightAboveWater = groundElevation - ws;
        var floodplain = 0.8 * Noise.SmoothStep(floodplainReach, physicalHalfWidth, rEff) *
                         Noise.SmoothStep(3.0, 0.4, heightAboveWater);

        var tx = dirXSum * inv;
        var ty = dirYSum * inv;
        var tlen = Math.Sqrt(tx * tx + ty * ty);
        if (tlen > 1e-9) { tx /= tlen; ty /= tlen; } else { tx = 0; ty = 0; }

        return new ChannelSample(carve, ws, Math.Clamp(maxBankWeight, 0.0, 1.0), influence, Math.Max(0.0, qSum * inv),
            physicalHalfWidth * 2.0, Math.Max(1, (int)Math.Round(orderSum * inv)),
            Math.Clamp(grainSum * inv, 0.000002, 0.05), Math.Clamp(floodplain, 0.0, 1.0), tx, ty)
        {
            Found = true,
            NormalizedDistance = minU,
            RiverWaterDepthMeters = riverDepth,
            ValleyInfluence = valleyInfluence
        };
    }
}

/// <summary>
/// L0 河网树、Strahler 分级、河曲横向迁移平滑与冲积扇/三角洲泥沙沉积求解。
/// 全部为 (seed, 瓦片坐标, 解析/粗层输入) 的纯函数，固定归约顺序保证跨并行与缓存逐位确定。
/// </summary>
internal static class ChannelNetworkBuilder
{
    private const double MinimumSedimentChannelDischarge = 600000.0; // m³/yr，泥沙输移评价的最小流量量级
    private const double BankfullDischargeFactor = 2.0;      // 平滩流量约为多年平均流量的 2 倍
    private const double ChannelRoughness = 0.035;
    private const double SedimentPorosity = 0.4;

    private static readonly int[] DirX = [1, 0, -1, 0];
    private static readonly int[] DirY = [0, 1, 0, -1];
    private static readonly int[] NeighborX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] NeighborY = [0, 1, 1, 1, 0, -1, -1, -1];

    public static ChannelNetworkResult Build(
        double[] groundInput, double[] filled, double[] runoff, double[] hardness,
        double[] taper, int[] lakeLabels, int[] parent, int[] order, int stride, double spacing,
        double originX, double originY, double seaLevel, double geologicalTimeYears, int seed,
        CancellationToken cancellationToken)
    {
        var length = stride * stride;
        var cellArea = spacing * spacing;
        var ground = (double[])groundInput.Clone();
        var cellsPerTile = stride - 1;

        // 1. 单一下游接收树：严格按填充高程下降（平局/湖泊/海洋用优先洪泛 parent），保证无环且拓扑有序。
        var receiver = new int[length];
        var treeSlope = new double[length];
        for (var cell = 0; cell < length; cell++)
        {
            var x = cell % stride;
            var y = cell / stride;
            var best = -1;
            var bestFill = double.MaxValue;
            for (var k = 0; k < 8; k++)
            {
                var nx = x + NeighborX[k];
                var ny = y + NeighborY[k];
                if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride) continue;
                var candidate = nx + ny * stride;
                if (filled[candidate] >= filled[cell] - 1e-12) continue;
                if (filled[candidate] < bestFill - 1e-12 ||
                    (Math.Abs(filled[candidate] - bestFill) <= 1e-12 && (best < 0 || candidate < best)))
                {
                    best = candidate;
                    bestFill = filled[candidate];
                }
            }

            var downstream = best >= 0 ? best : parent[cell];
            receiver[cell] = downstream;
            if (downstream >= 0)
            {
                var dx = downstream % stride - x;
                var dy = downstream / stride - y;
                var distance = spacing * Math.Sqrt(dx * dx + dy * dy);
                treeSlope[cell] = Math.Max(0.0, (filled[cell] - filled[downstream]) / Math.Max(spacing, distance));
            }
        }

        var streamDischarge = new double[length];
        for (var i = 0; i < length; i++) streamDischarge[i] = Math.Max(0.0, runoff[i]) * cellArea;
        for (var k = 0; k < length; k++)
        {
            var cell = order[k];
            var target = receiver[cell];
            if (target >= 0) streamDischarge[target] += streamDischarge[cell];
        }

        // 河道阈值在集水面积累积完成后按临界面积—比径流关系判定（见下）。
        var channel = new bool[length];
        var upCount = new int[length];

        // 2. 流域产沙与集水坡度累积（用于输沙能力跌落与河口泥沙通量）。
        var sedimentLoad = new double[length];
        var areaSum = new double[length];
        var slopeSum = new double[length];
        for (var i = 0; i < length; i++)
        {
            if (ground[i] <= seaLevel) continue;
            var x = i % stride;
            var y = i / stride;
            var xl = Math.Max(0, x - 1);
            var xr = Math.Min(stride - 1, x + 1);
            var yd = Math.Max(0, y - 1);
            var yu = Math.Min(stride - 1, y + 1);
            var gx = (ground[xr + y * stride] - ground[xl + y * stride]) / ((xr - xl) * spacing);
            var gy = (ground[x + yu * stride] - ground[x + yd * stride]) / ((yu - yd) * spacing);
            var slope = Math.Sqrt(gx * gx + gy * gy);
            var specificErosion = 0.0016 * Math.Pow(Math.Clamp(slope, 0.001, 0.4), 0.55) *
                                  (1.0 - 0.4 * Math.Clamp(hardness[i], 0, 1)); // m/yr 物理产沙速率量级
            sedimentLoad[i] = specificErosion * cellArea; // m³/yr
            areaSum[i] = cellArea;
            slopeSum[i] = slope * cellArea;
        }
        for (var k = 0; k < length; k++)
        {
            var cell = order[k];
            var target = receiver[cell];
            if (target < 0) continue;
            sedimentLoad[target] += sedimentLoad[cell];
            areaSum[target] += areaSum[cell];
            slopeSum[target] += slopeSum[cell];
        }

        // 河道起始临界集水面积：A_crit ∝ Q_ref·R^(-0.5)（面积阈值随比径流次线性变化，湿润区河网更密、干旱区更稀疏）。
        for (var i = 0; i < length; i++)
        {
            var meanSpecificRunoff = streamDischarge[i] / Math.Max(cellArea, areaSum[i]); // m/yr
            var criticalArea = Math.Clamp(600000.0 * Math.Pow(0.35 / Math.Max(0.03, meanSpecificRunoff), 0.5),
                220000.0, 2_800000.0);
            channel[i] = ground[i] > seaLevel && lakeLabels[i] == 0 && areaSum[i] >= criticalArea;
        }
        for (var i = 0; i < length; i++)
            if (channel[i] && receiver[i] >= 0)
                upCount[receiver[i]]++;

        // Strahler 分级：两个最大上游等级相等时 +1，否则取最大上游等级；河源为 1。
        var strahler = new int[length];
        for (var k = 0; k < length; k++)
        {
            var cell = order[k];
            if (!channel[cell]) continue;
            var m1 = 0;
            var m2 = 0;
            var x = cell % stride;
            var y = cell / stride;
            for (var d = 0; d < 8; d++)
            {
                var nx = x + NeighborX[d];
                var ny = y + NeighborY[d];
                if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride) continue;
                var next = nx + ny * stride;
                if (!channel[next] || receiver[next] != cell) continue;
                var value = strahler[next];
                if (value > m1) { m2 = m1; m1 = value; }
                else if (value > m2) { m2 = value; }
            }
            strahler[cell] = m1 > 0 && m2 == m1 ? m1 + 1 : Math.Max(1, m1);
        }

        var depositFraction = new float[length];
        var proluviumFraction = new float[length];
        var depositGrain = new float[length];
        for (var i = 0; i < length; i++) depositGrain[i] = 0.0005f;

        // 3. 冲积扇：坡脚输沙能力骤降处的粗/细两组分推移—沉积与选择性分选（粗粒迁移慢、近端富集）。
        ApplyAlluvialFans(ground, taper, sedimentLoad, streamDischarge, treeSlope, lakeLabels, areaSum,
            slopeSum, stride, spacing, seaLevel, geologicalTimeYears, depositFraction, proluviumFraction,
            depositGrain);

        // 4. 河口三角洲：河道入湖/入海射流驱动的有限体积平流—扩散—沉降羽流（砂与黏土两种沉降速度）。
        ApplyDeltas(ground, filled, taper, sedimentLoad, streamDischarge, lakeLabels, receiver, channel, areaSum, slopeSum, stride,
            spacing, originX, originY, seaLevel, geologicalTimeYears, cancellationToken,
            depositFraction, depositGrain);

        // 5. 河道链追踪、物理河曲横向迁移演化与水力宽深。
        var links = BuildLinks(ground, filled, hardness, streamDischarge, channel, upCount,
            strahler, lakeLabels, receiver, order, stride, spacing, originX, originY, seaLevel, seed);
        SmoothFloatField(depositFraction, stride, 2);
        SmoothFloatField(proluviumFraction, stride, 2);
        SmoothFloatField(depositGrain, stride, 1);
        var field = links.Count == 0 ? null : new ChannelNetworkField(links, originX, originY, spacing, cellsPerTile);
        return new ChannelNetworkResult
        {
            Channels = field,
            GroundElevation = ground,
            DepositFraction = depositFraction,
            ProluviumFraction = proluviumFraction,
            DepositGrainMeters = depositGrain,
            StreamDischargeCubicMetersPerYear = streamDischarge
        };
    }

    private static void ApplyAlluvialFans(
        double[] ground, double[] taper, double[] sedimentLoad, double[] streamDischarge,
        double[] treeSlope, int[] lakeLabels, double[] areaSum, double[] slopeSum, int stride, double spacing,
        double seaLevel, double geologicalTimeYears, float[] depositFraction, float[] proluviumFraction,
        float[] depositGrain)
    {
        var length = ground.Length;
        var cellArea = spacing * spacing;
        var coarseMobile = new double[length];
        var fineMobile = new double[length];
        var coarseDeposited = new double[length];
        var fineDeposited = new double[length];
        var active = new List<int>();

        for (var i = 0; i < length; i++)
        {
            if (!channelLike(ground, lakeLabels, seaLevel, streamDischarge, i)) continue;
            var meanCatchmentSlope = slopeSum[i] / Math.Max(cellArea, areaSum[i]);
            var localSlope = treeSlope[i];
            // 山口坡脚：上游流域陡、局地坡度显著放缓时输沙能力跌落，粗粒先沉积形成冲积扇/洪积扇。
            if (meanCatchmentSlope > 0.10 && localSlope < meanCatchmentSlope * 0.55 && localSlope < 0.055)
            {
                var capacityRatio = Math.Clamp(localSlope * 4.0 / Math.Max(1e-4, meanCatchmentSlope), 0.0, 1.0);
                var excessMass = sedimentLoad[i] * (1.0 - capacityRatio);
                coarseMobile[i] = excessMass * 0.68;
                fineMobile[i] = excessMass * 0.32;
                active.Add(i);
            }
        }

        if (active.Count == 0) return;
        var nextCoarse = new double[length];
        var nextFine = new double[length];
        Span<double> weights = stackalloc double[4];
        const int steps = 30;
        for (var step = 0; step < steps; step++)
        {
            Array.Clear(nextCoarse);
            Array.Clear(nextFine);
            // 遍历全部格点固定顺序归约：未沉降部分一部分继续迁移、一部分留待下一步，只有沉降部分入库。
            for (var i = 0; i < length; i++)
            {
                var mc = coarseMobile[i];
                var mf = fineMobile[i];
                if (mc <= 0 && mf <= 0) continue;
                var standingWater = ground[i] <= seaLevel || lakeLabels[i] != 0;
                var settleC = mc * (standingWater ? 0.45 : 0.055);
                var settleF = mf * (standingWater ? 0.06 : 0.028);
                coarseDeposited[i] += settleC;
                fineDeposited[i] += settleF;
                var remainC = mc - settleC;
                var remainF = mf - settleF;

                var moveC = remainC * 0.42;
                var moveF = remainF * 0.52;
                nextCoarse[i] += remainC - moveC;
                nextFine[i] += remainF - moveF;

                var x = i % stride;
                var y = i / stride;
                var weightSum = 0.0;
                for (var d = 0; d < 4; d++)
                {
                    var nx = x + DirX[d];
                    var ny = y + DirY[d];
                    var w = 0.0;
                    if ((uint)nx < (uint)stride && (uint)ny < (uint)stride)
                    {
                        var n = nx + ny * stride;
                        w = 0.10 + Math.Max(0.0, (ground[i] - ground[n]) / spacing) * 5.0;
                    }
                    weights[d] = w;
                    weightSum += w;
                }

                for (var d = 0; d < 4; d++)
                {
                    var nx = x + DirX[d];
                    var ny = y + DirY[d];
                    if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride || weights[d] <= 0) continue;
                    var n = nx + ny * stride;
                    nextCoarse[n] += moveC * weights[d] / weightSum;
                    nextFine[n] += moveF * weights[d] / weightSum;
                }
            }

            (coarseMobile, nextCoarse) = (nextCoarse, coarseMobile);
            (fineMobile, nextFine) = (nextFine, fineMobile);
        }

        for (var i = 0; i < length; i++)
        {
            coarseDeposited[i] += coarseMobile[i];
            fineDeposited[i] += fineMobile[i];
        }

        // 把沉积体积换算为地质时间内的有效堆积厚度：全局统一比例（不改变空间形态，只标定总沉积量）。
        var rawThickness = new double[length];
        var nonzero = new List<double>();
        for (var i = 0; i < length; i++)
        {
            var bulk = (coarseDeposited[i] + fineDeposited[i]) / ((1.0 - SedimentPorosity) * cellArea);
            rawThickness[i] = bulk;
            if (bulk > 1e-6 && ground[i] > seaLevel && lakeLabels[i] == 0) nonzero.Add(bulk);
        }
        if (nonzero.Count < 8) return;
        nonzero.Sort();
        var reference = nonzero[(int)((nonzero.Count - 1) * 0.98)];
        if (reference <= 0) return;
        var targetThickness = Math.Clamp(geologicalTimeYears / 1_000_000.0, 0.05, 20.0) * 10.0;
        var scale = targetThickness / reference;

        for (var i = 0; i < length; i++)
        {
            if (ground[i] <= seaLevel || lakeLabels[i] != 0) continue;
            var thickness = Math.Min(rawThickness[i] * scale * 0.5, 25.0);
            if (thickness < 0.04) continue;
            ground[i] += thickness * taper[i];
            var total = coarseDeposited[i] + fineDeposited[i];
            var coarseShare = total > 0 ? Math.Clamp(coarseDeposited[i] / total, 0, 1) : 0.5;
            var fraction = Noise.SmoothStep(0.04, 0.5, thickness);
            if (fraction > depositFraction[i])
            {
                proluviumFraction[i] = (float)(fraction * coarseShare);
                depositGrain[i] = (float)(0.00035 + 0.018 * Math.Pow(coarseShare, 2.0));
                depositFraction[i] = (float)fraction;
            }
        }
    }

    private static bool channelLike(double[] ground, int[] lakeLabels, double seaLevel, double[] streamDischarge,
        int i) =>
        ground[i] > seaLevel && lakeLabels[i] == 0 && streamDischarge[i] >= MinimumSedimentChannelDischarge;

    private static void ApplyDeltas(
        double[] ground, double[] filled, double[] taper, double[] sedimentLoad, double[] streamDischarge,
        int[] lakeLabels, int[] receiver, bool[] channel, double[] areaSum, double[] slopeSum, int stride, double spacing,
        double originX, double originY, double seaLevel, double geologicalTimeYears, CancellationToken cancellationToken,
        float[] depositFraction, float[] depositGrain)
    {
        var length = ground.Length;
        var cellArea = spacing * spacing;
        var mouths = new List<(int Cell, double DirX, double DirY, double Level, double Qwater, double SedRate, double SandFraction, double Width)>();
        for (var cell = 0; cell < length; cell++)
        {
            if (!channel[cell]) continue;
            // 河口为常年河道链的末端：沿下游接收链向下追踪至首个海/湖水面节点（最多 16 格），
            // 解决缓坡海岸平原河床在入水前高于海平面几十厘米、邻域内找不到水面的问题。
            if (receiver[cell] >= 0 && channel[receiver[cell]]) continue;
            var entryLand = cell;
            var waterCell = -1;
            var cursor = cell;
            for (var hop = 0; hop < 16; hop++)
            {
                var next = receiver[cursor];
                if (next < 0) break;
                if (lakeLabels[next] > 0 || ground[next] <= seaLevel)
                {
                    waterCell = next;
                    break;
                }
                entryLand = next;
                cursor = next;
            }
            if (waterCell < 0) continue;

            var ex = entryLand % stride;
            var ey = entryLand / stride;
            var wx = waterCell % stride;
            var wy = waterCell / stride;
            var dxSum = (double)(wx - ex);
            var dySum = (double)(wy - ey);
            // 混入河口周围水面格平均方向，让射流初始方向平滑。
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                var nx = wx + dx;
                var ny = wy + dy;
                if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride) continue;
                var n = nx + ny * stride;
                if (lakeLabels[n] <= 0 && ground[n] >= seaLevel) continue;
                var dl = Math.Sqrt(dx * dx + dy * dy);
                if (dl > 0) { dxSum += 0.25 * dx / dl; dySum += 0.25 * dy / dl; }
            }
            var dirLength = Math.Sqrt(dxSum * dxSum + dySum * dySum);
            if (dirLength < 1e-6) continue;
            var level = lakeLabels[waterCell] > 0 ? filled[waterCell] : seaLevel;
            var qWater = streamDischarge[entryLand] / HydrologyPhysics.SecondsPerYear;
            var qBankfull = qWater * BankfullDischargeFactor;
            var width = Math.Clamp(5.8 * Math.Sqrt(qBankfull), 3.0, 120.0);
            var meanSlope = slopeSum[entryLand] / Math.Max(cellArea, areaSum[entryLand]);
            var sandFraction = Math.Clamp(0.68 - meanSlope * 2.4, 0.15, 0.62);
            mouths.Add((waterCell, dxSum / dirLength, dySum / dirLength, level, qWater, sedimentLoad[entryLand], sandFraction, width));
        }

        if (mouths.Count == 0) return;
        mouths.Sort((a, b) => b.SedRate.CompareTo(a.SedRate));
        var filteredMouths = new List<(int Cell, double DirX, double DirY, double Level, double Qwater, double SedRate, double SandFraction, double Width)>();
        foreach (var candidate in mouths)
        {
            var cx = candidate.Cell % stride;
            var cy = candidate.Cell / stride;
            var tooClose = false;
            foreach (var existing in filteredMouths)
            {
                var ex = existing.Cell % stride;
                var ey = existing.Cell / stride;
                if (Math.Abs(cx - ex) <= 4 && Math.Abs(cy - ey) <= 4) { tooClose = true; break; }
            }
            if (!tooClose) filteredMouths.Add(candidate);
        }
        mouths = filteredMouths;

        // 活跃水域网格（各河口羽流影响域的并集）：只在这些格子上做平流—扩散—沉降。
        var domain = new bool[length];
        var plumeRadiusCells = 48;
        foreach (var mouth in mouths)
        {
            var mx = mouth.Cell % stride;
            var my = mouth.Cell / stride;
            var reach = Math.Min(plumeRadiusCells, (int)Math.Ceiling(25.0 * mouth.Width / spacing));
            reach = Math.Clamp(reach, 16, plumeRadiusCells);
            for (var dy = -reach; dy <= reach; dy++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var nx = mx + dx;
                var ny = my + dy;
                if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride) continue;
                var n = nx + ny * stride;
                var isWater = lakeLabels[n] > 0 || ground[n] < mouth.Level;
                // 岸线陆带（高出基准面 3 m 以内）也纳入三角洲顶面加积域，泥沙可在三角洲平原上沉积。
                var isShoreBand = Math.Abs(ground[n] - mouth.Level) < 3.0;
                if (isWater || isShoreBand) domain[n] = true;
            }
        }

        var activeMap = new int[length];
        Array.Fill(activeMap, -1);
        var activeCells = new List<int>();
        for (var i = 0; i < length; i++)
            if (domain[i]) { activeMap[i] = activeCells.Count; activeCells.Add(i); }
        if (activeCells.Count == 0) return;
        cancellationToken.ThrowIfCancellationRequested();

        var count = activeCells.Count;
        var ux = new double[count];
        var uy = new double[count];
        var depth = new double[count];
        var waterVolume = new double[count];
        var maxVelocity = 0.0;
        for (var index = 0; index < count; index++)
        {
            var cell = activeCells[index];
            var wx = originX + (cell % stride) * spacing;
            var wy = originY + (cell / stride) * spacing;
            var vx = 0.0;
            var vy = 0.0;
            foreach (var mouth in mouths)
            {
                var mx = originX + (mouth.Cell % stride) * spacing;
                var my = originY + (mouth.Cell / stride) * spacing;
                var ox = wx - mx;
                var oy = wy - my;
                var along = ox * mouth.DirX + oy * mouth.DirY;
                if (along < -mouth.Width * 0.5 || along > 4000.0) continue;
                var cross = Math.Abs(ox * mouth.DirY - oy * mouth.DirX);
                var sigma = 0.6 * mouth.Width + 0.14 * Math.Max(0.0, along);
                if (cross > 4.0 * sigma) continue;
                var area = mouth.Width * Math.Max(0.5, mouth.Width * 0.12);
                var centerVelocity = mouth.Qwater / Math.Max(0.5, area) *
                                     (0.6 * mouth.Width / (0.6 * mouth.Width + 0.12 * Math.Max(0.0, along)));
                var profile = Math.Exp(-0.5 * (cross / sigma) * (cross / sigma));
                vx += mouth.DirX * centerVelocity * profile;
                vy += mouth.DirY * centerVelocity * profile;
            }
            var speed = Math.Sqrt(vx * vx + vy * vy);
            ux[index] = vx;
            uy[index] = vy;
            maxVelocity = Math.Max(maxVelocity, speed);
            var level = lakeLabels[cell] > 0 ? filled[cell] : seaLevel;
            depth[index] = Math.Clamp(level - ground[cell], 0.5, 200.0);
            // 在露出水面的三角洲顶面上水深取薄层片流尺度并衰减射流速度，泥沙在陆面上快速减速沉积。
            var submergence = Math.Clamp((level - ground[cell]) / 2.0, 0.2, 1.0);
            ux[index] *= submergence;
            uy[index] *= submergence;
            waterVolume[index] = cellArea * depth[index];
        }

        if (maxVelocity < 1e-4)
        {
            // 极弱射流仍给一个很小的向外漂移尺度，保证细粒可随扩散输运。
            maxVelocity = 0.05;
        }
        var dt = Math.Clamp(0.22 * spacing / maxVelocity, 0.5, 120.0);
        var diffusivity = 0.14 * cellArea / dt; // m²/s 湍流扩散系数，保证扩散数 0.05 无条件稳定

        // 预计算每个活跃水域格四个方向邻居的活跃索引（-1 表示边界/陆地，陆地通量为 0）。
        var neighbors = new int[count * 4];
        for (var index = 0; index < count; index++)
        {
            var cell = activeCells[index];
            var x = cell % stride;
            var y = cell / stride;
            for (var d = 0; d < 4; d++)
            {
                var nx = x + DirX[d];
                var ny = y + DirY[d];
                neighbors[index * 4 + d] = (uint)nx < (uint)stride && (uint)ny < (uint)stride
                    ? activeMap[nx + ny * stride]
                    : -1;
            }
        }

        // 河口泥沙入流源项（按注入格权重分摊，单位 m³/s 固体体积率）。
        var sourceSandRate = new double[count];
        var sourceMudRate = new double[count];
        foreach (var mouth in mouths)
        {
            var mx = mouth.Cell % stride;
            var my = mouth.Cell / stride;
            var indices = new List<int>();
            var weights = new List<double>();
            var weightSum = 0.0;
            for (var dy = -3; dy <= 3; dy++)
            for (var dx = -3; dx <= 3; dx++)
            {
                var nx = mx + dx;
                var ny = my + dy;
                if ((uint)nx >= (uint)stride || (uint)ny >= (uint)stride) continue;
                var idx = activeMap[nx + ny * stride];
                if (idx < 0) continue;
                // 更偏向射流前缘水域注入。
                var along = dx * mouth.DirX + dy * mouth.DirY;
                var w = Math.Exp(-(dx * dx + dy * dy) / 4.0) * (along >= -1 ? 1.0 : 0.35);
                indices.Add(idx);
                weights.Add(w);
                weightSum += w;
            }
            for (var i = 0; i < indices.Count; i++)
            {
                var share = weights[i] / Math.Max(1e-12, weightSum);
                sourceSandRate[indices[i]] += mouth.SedRate * mouth.SandFraction / HydrologyPhysics.SecondsPerYear * share;
                sourceMudRate[indices[i]] += mouth.SedRate * (1.0 - mouth.SandFraction) / HydrologyPhysics.SecondsPerYear * share;
            }
        }

        var wSand = HydrologyPhysics.SettlingVelocityMetersPerSecond(0.0004);   // 0.4 mm 细—中砂
        var wMud = HydrologyPhysics.SettlingVelocityMetersPerSecond(0.000008);  // 8 µm 粉砂—黏土
        var sandSuspended = new double[count];
        var mudSuspended = new double[count];
        var sandDelta = new double[count];
        var mudDelta = new double[count];
        var sandSettled = new double[count];
        var mudSettled = new double[count];
        const int totalSteps = 72;
        var measureStart = 24;
        var concentrationSand = new double[count];
        var concentrationMud = new double[count];

        for (var step = 0; step < totalSteps; step++)
        {
            if ((step & 7) == 0) cancellationToken.ThrowIfCancellationRequested();
            Array.Clear(sandDelta);
            Array.Clear(mudDelta);
            for (var i = 0; i < count; i++)
            {
                sandSuspended[i] += sourceSandRate[i] * dt;
                mudSuspended[i] += sourceMudRate[i] * dt;
            }

            for (var i = 0; i < count; i++) concentrationSand[i] = sandSuspended[i] / waterVolume[i];
            for (var i = 0; i < count; i++) concentrationMud[i] = mudSuspended[i] / waterVolume[i];

            // 对称面通量：每条内部边只计算一次并等量反向施加，质量机器精度守恒且顺序固定。
            for (var i = 0; i < count; i++)
            {
                var cSandI = concentrationSand[i];
                var cMudI = concentrationMud[i];
                for (var d = 0; d < 2; d++) // d=0: +X 邻居（DirX[1]=0,DirY[1]=1? 用显式右/上）
                {
                    var j = neighbors[i * 4 + (d == 0 ? 0 : 1)];
                    if (j < 0) continue;
                    var normalVelocity = (ux[i] + ux[j]) * 0.5 * (d == 0 ? 1 : 0) +
                                         (uy[i] + uy[j]) * 0.5 * (d == 1 ? 1 : 0);
                    var faceDepth = Math.Min(depth[i], depth[j]);
                    var qFace = normalVelocity * faceDepth * spacing; // m³/s，正号表示 i→j
                    var donorSand = qFace >= 0 ? cSandI : concentrationSand[j];
                    var donorMud = qFace >= 0 ? cMudI : concentrationMud[j];
                    var diffFactor = diffusivity * faceDepth * spacing / spacing;
                    var fluxSand = (qFace * donorSand + diffFactor * (cSandI - concentrationSand[j])) * dt;
                    var fluxMud = (qFace * donorMud + diffFactor * (cMudI - concentrationMud[j])) * dt;
                    sandDelta[i] -= fluxSand;
                    sandDelta[j] += fluxSand;
                    mudDelta[i] -= fluxMud;
                    mudDelta[j] += fluxMud;
                }
            }

            var measure = step >= measureStart;
            for (var i = 0; i < count; i++)
            {
                sandSuspended[i] = Math.Max(0.0, sandSuspended[i] + sandDelta[i]);
                mudSuspended[i] = Math.Max(0.0, mudSuspended[i] + mudDelta[i]);
                var settleSand = 1.0 - Math.Exp(-wSand * dt / depth[i]);
                var settleMud = 1.0 - Math.Exp(-wMud * dt / depth[i]);
                var massSand = sandSuspended[i] * settleSand;
                var massMud = mudSuspended[i] * settleMud;
                sandSuspended[i] -= massSand;
                mudSuspended[i] -= massMud;
                if (measure)
                {
                    sandSettled[i] += massSand;
                    mudSettled[i] += massMud;
                }
            }
        }

        var measureSeconds = (totalSteps - measureStart) * dt;
        var rawThickness = new double[length];
        var maxRaw = 0.0;
        for (var i = 0; i < count; i++)
        {
            var cell = activeCells[i];
            var sandBulk = sandSettled[i] / measureSeconds * HydrologyPhysics.SecondsPerYear /
                           ((1.0 - SedimentPorosity) * cellArea);
            var mudBulk = mudSettled[i] / measureSeconds * HydrologyPhysics.SecondsPerYear /
                          ((1.0 - SedimentPorosity) * cellArea);
            var total = sandBulk + mudBulk;
            // 先存单位换算后的年沉积厚度速率（m/yr），稍后统一乘以有效沉积历时。
            rawThickness[cell] = total;
            maxRaw = Math.Max(maxRaw, total);
        }

        if (maxRaw <= 1e-20) return;
        var targetMaxDelta = Math.Clamp(geologicalTimeYears / 1_000_000.0, 0.05, 20.0) * 16.0;
        // 将最大年堆积厚度标定到物理目标厚度，保持羽流相对空间分布完全由沉降动力学给出。
        var scale = targetMaxDelta / maxRaw;

        for (var i = 0; i < count; i++)
        {
            var cell = activeCells[i];
            if (rawThickness[cell] <= 0) continue;
            var supplyShare = Math.Clamp(rawThickness[cell] * scale / targetMaxDelta, 0.0, 1.0);
            // 泥沙优先填充沉积供给最强（河口主流线附近）的局部水深容积水体：供给充足处填成高出水面 1.2 m 的三角洲平原，
            // 外缘低供给处形成向海倾斜的三角洲前缘浅滩；空间分布完全由射流—沉降相对供给场决定。
            var fillFraction = Math.Clamp(Math.Pow(supplyShare, 0.55) * 1.35 - 0.18, 0.0, 1.0);
            var baseLevel = lakeLabels[cell] > 0 ? filled[cell] : seaLevel;
            var targetSurface = baseLevel + (lakeLabels[cell] > 0 ? 0.4 : 0.9);
            var targetGround = ground[cell] + (targetSurface - ground[cell]) * fillFraction;
            var applied = Math.Max(0.0, targetGround - ground[cell]) * taper[cell];
            if (applied <= 0.03) continue;
            ground[cell] += applied;
            var sandVolume = sandSettled[i];
            var mudVolume = mudSettled[i];
            var sandShare = sandVolume / Math.Max(1e-12, sandVolume + mudVolume);
            var grain = (float)Math.Clamp(0.000004 + 0.00065 * Math.Pow(sandShare, 1.6), 0.000003, 0.0008);
            var fraction = Math.Max(Noise.SmoothStep(0.04, 0.55, applied), Noise.SmoothStep(0.15, 0.75, fillFraction) * taper[cell]);
            depositFraction[cell] = (float)Math.Max(depositFraction[cell], fraction);
            depositGrain[cell] = grain;
        }
    }

    private static List<List<ChannelVertex>> BuildLinks(
        double[] ground, double[] filled, double[] hardness, double[] streamDischarge,
        bool[] channel, int[] upCount, int[] strahler, int[] lakeLabels, int[] receiver, int[] order,
        int stride, double spacing, double originX, double originY, double seaLevel, int seed)
    {
        var result = new List<List<ChannelVertex>>();
        var ds = Math.Clamp(spacing * 0.75, 20.0, 40.0);
        var topologicalPosition = new int[ground.Length];
        for (var k = 0; k < order.Length; k++) topologicalPosition[order[k]] = k;

        // 主支流延续长链：每个汇流格只让流量最大的上游支链作为下游干流的延续，其余支链在汇流点终止。
        // 整条链从河源一直延伸到河口/湖岸，主干不在汇流处被打断，河曲横向迁移在长链上连续发育。
        var bestUpstreamQ = new double[ground.Length];
        var bestUpstream = new int[ground.Length];
        Array.Fill(bestUpstream, -1);
        for (var i = 0; i < ground.Length; i++)
        {
            if (!channel[i] || receiver[i] < 0 || !channel[receiver[i]]) continue;
            var target = receiver[i];
            if (streamDischarge[i] > bestUpstreamQ[target] + 1e-6 ||
                (Math.Abs(streamDischarge[i] - bestUpstreamQ[target]) <= 1e-6 && (bestUpstream[target] < 0 || i < bestUpstream[target])))
            {
                bestUpstreamQ[target] = streamDischarge[i];
                bestUpstream[target] = i;
            }
        }
        var isContinuation = new bool[ground.Length];
        for (var i = 0; i < ground.Length; i++)
            if (bestUpstream[i] >= 0) isContinuation[bestUpstream[i]] = true;

        var visited = new bool[ground.Length];
        var rawLinks = new List<(int StartCell, int EndCell, List<(double X, double Y, int Cell)> Points, int Topo)>();
        for (var cell = 0; cell < ground.Length; cell++)
        {
            if (!channel[cell] || isContinuation[cell] || visited[cell]) continue;
            var path = new List<(double X, double Y, int Cell)>
            {
                (originX + (cell % stride) * spacing, originY + (cell / stride) * spacing, cell)
            };
            visited[cell] = true;
            var current = cell;
            while (true)
            {
                var next = receiver[current];
                if (next < 0 || !channel[next] || visited[next])
                {
                    // 终止于已访问主链节点或下游非河道格时，将该接收格中心纳入路径末端：
                    // 主链折线经过其中心节点，支流末端由此精确搭接到汇合中心线，不再差一格悬空。
                    if (next >= 0 && (visited[next] || lakeLabels[next] > 0 || ground[next] <= seaLevel))
                        path.Add((originX + (next % stride) * spacing, originY + (next / stride) * spacing, next));
                    break;
                }
                path.Add((originX + (next % stride) * spacing, originY + (next / stride) * spacing, next));
                visited[next] = true;
                current = next;
            }
            if (path.Count >= 2)
                rawLinks.Add((cell, path[^1].Cell, path, topologicalPosition[cell]));
        }

        var ordered = rawLinks.OrderBy(item => item.Topo).ThenBy(item => item.StartCell).ToList();

        foreach (var raw in ordered)
        {
            var polyline = Deduplicate(raw.Points);
            if (polyline.Count < 2) continue;
            var resampled = ResampleLinear(polyline.Select(p => (p.X, p.Y)).ToList(), ds);
            if (resampled.Count < 2) continue;

            // 轻度的弦线平滑去除 8 邻域格心阶梯。
            for (var pass = 0; pass < 6; pass++) resampled = SmoothPolyline(resampled, 0.25);
            var originalSmooth = (List<(double X, double Y)>)resampled.ToList();

            var qAtPoints = new double[resampled.Count];
            var qTotal = 0.0;
            for (var i = 0; i < resampled.Count; i++)
            {
                qAtPoints[i] = Math.Max(0.0, SampleBilinear(streamDischarge, stride, spacing, originX, originY, resampled[i].X, resampled[i].Y));
                qTotal += qAtPoints[i];
            }
            var meanQAnnual = qTotal / qAtPoints.Length;
            var meanQBankfull = meanQAnnual / HydrologyPhysics.SecondsPerYear * BankfullDischargeFactor;

            // 横向偏移 PDE：y_t = A·y_ss − B·y_ssss（横向环流侧蚀与河宽尺度平滑竞争，最快增长波长 λ*≈10.88W）。
            // 沿局部法向的曲率迁移与曲线平滑：v_n = M·κ_smoothed（M 与河宽/流量成正比、与岸体抗冲性成反比），
            // 每步位移限幅在 ds 的小比例内并叠加拉普拉斯曲线扩散，严格避免跨弦偏移导致的回折与尖角。
            var meanSlope = EstimateSlope(originalSmooth, ground, stride, spacing, originX, originY);
            var widthEstimate = Math.Clamp(6.2 * Math.Sqrt(Math.Max(0.005, meanQBankfull)) /
                                           Math.Sqrt(1.0 + 18.0 * meanSlope), 1.2, 180.0);
            // 最低弯曲度下限（15% 迁移率）让窄溪也有自然微波而非尺量直线，缓坡宽河为 1 倍全迁移率。
            var mobilityScale = 0.15 + 0.85 * (Noise.SmoothStep(0.06, 0.012, meanSlope) *
                                               Noise.SmoothStep(1.2, 3.0, widthEstimate));
            if (mobilityScale > 0.02 && originalSmooth.Count >= 4)
            {
                var hardnessValue = Math.Clamp(hardness[raw.StartCell], 0, 1);
                var bankStrength = 0.6 + 1.2 * hardnessValue;
                // MeanderPhysics 迁移系数标定的横向迁移率尺度（m²/yr）：k_m = C · W · √Qbf / 岸体抗冲强度。
                var migrationMobility = MeanderPhysics.MigrationCoefficient * widthEstimate *
                                        Math.Sqrt(Math.Max(0.02, meanQBankfull)) / bankStrength * mobilityScale;
                // 有效迁移历时对应曲率半径 ~6W 的弯道产生约 1.5W 量级侧向位移所需的时间（自然随 Q/W 标度）。
                var effectiveYears = 9.0 * widthEstimate * widthEstimate / Math.Max(1e-5, migrationMobility);
                const int migrationSteps = 10;
                var stepYears = effectiveYears / migrationSteps;
                var pts = (List<(double X, double Y)>)originalSmooth.ToList();
                // 初始微扰（河床抗冲性/局部微地形不均匀性，与 MeanderPhysics.SimulateCenterline 初始模态微扰同理）：
                // 幅值不超过 0.45·ds 且随河宽与弯曲潜力缩放，保证折线初始即无自交；随后由曲率迁移与平滑动力学塑造形态。
                var perturbAmplitude = Math.Clamp(widthEstimate * 0.9 * (0.55 + 0.45 * mobilityScale), 0.6, 24.0);
                for (var i = 1; i < pts.Count - 1; i++)
                {
                    var tx = pts[i + 1].X - pts[i - 1].X;
                    var ty = pts[i + 1].Y - pts[i - 1].Y;
                    var tl = Math.Sqrt(tx * tx + ty * ty);
                    if (tl < 1e-6) continue;
                    var nx0 = -ty / tl;
                    var ny0 = tx / tl;
                    var corrLength = Math.Max(40.0, widthEstimate * 11.0);
                    var nVal = Noise.Fbm2(pts[i].X / corrLength, pts[i].Y / corrLength, seed + 613, 2);
                    pts[i] = (pts[i].X + nx0 * nVal * perturbAmplitude, pts[i].Y + ny0 * nVal * perturbAmplitude);
                }
                pts = SmoothPolyline(pts, 0.25);

                for (var step = 0; step < migrationSteps; step++)
                {
                    var curvature = new double[pts.Count];
                    var smoothedCurvature = new double[pts.Count];
                    for (var i = 1; i < pts.Count - 1; i++)
                    {
                        var (ax, ay) = pts[i - 1];
                        var (bx, by) = pts[i];
                        var (cx, cy) = pts[i + 1];
                        var ux1 = bx - ax;
                        var uy1 = by - ay;
                        var ux2 = cx - bx;
                        var uy2 = cy - by;
                        var len1 = Math.Sqrt(ux1 * ux1 + uy1 * uy1);
                        var len2 = Math.Sqrt(ux2 * ux2 + uy2 * uy2);
                        var chord = Math.Sqrt(Math.Pow(cx - ax, 2) + Math.Pow(cy - ay, 2));
                        // Menger 曲率（外接圆曲率 4·面积/(边长乘积)），带转向正负号。
                        var cross = ux1 * uy2 - uy1 * ux2;
                        curvature[i] = len1 > 1e-4 && len2 > 1e-4 && chord > 1e-4
                            ? 2.0 * cross / (len1 * len2 * chord)
                            : 0.0;
                    }
                    curvature[0] = 0;
                    curvature[^1] = 0;
                    // 横向环流的弯道长度尺度滤波（高斯权重，尺度 ~2W）。
                    var sigma = Math.Max(ds * 1.2, 2.5 * widthEstimate);
                    var radius = Math.Clamp((int)Math.Ceiling(3.0 * sigma / ds), 2, 12);
                    for (var i = 0; i < pts.Count; i++)
                    {
                        var sum = 0.0;
                        var wsum = 0.0;
                        for (var k = -radius; k <= radius; k++)
                        {
                            var idx = Math.Clamp(i + k, 0, pts.Count - 1);
                            var w = Math.Exp(-0.5 * (k * ds / sigma) * (k * ds / sigma));
                            sum += curvature[idx] * w;
                            wsum += w;
                        }
                        smoothedCurvature[i] = sum / Math.Max(1e-12, wsum);
                    }

                    var moved = new List<(double X, double Y)>(pts.Count) { pts[0] };
                    for (var i = 1; i < pts.Count - 1; i++)
                    {
                        var tx = pts[i + 1].X - pts[i - 1].X;
                        var ty = pts[i + 1].Y - pts[i - 1].Y;
                        var tlen = Math.Sqrt(tx * tx + ty * ty);
                        if (tlen < 1e-6) { moved.Add(pts[i]); continue; }
                        tx /= tlen; ty /= tlen;
                        // 左法向 (-ty, tx)；曲率符号约定 cross>0 为左转 -> 向左迁移。
                        var nx = -ty;
                        var ny = tx;
                        var shift = migrationMobility * stepYears * smoothedCurvature[i];
                        // 单步位移不超过局部间距的 28% 且不超过曲率半径的一半，确保曲线永不自交折叠。
                        var curvatureRadius = Math.Abs(smoothedCurvature[i]) > 1e-6 ? 1.0 / Math.Abs(smoothedCurvature[i]) : double.MaxValue;
                        shift = Math.Clamp(shift, -Math.Min(ds * 0.28, curvatureRadius * 0.45), Math.Min(ds * 0.28, curvatureRadius * 0.45));
                        var candidate = (pts[i].X + nx * shift, pts[i].Y + ny * shift);
                        var valleyGround = SampleBilinear(ground, stride, spacing, originX, originY, pts[i].X, pts[i].Y);
                        var candidateGround = SampleBilinear(ground, stride, spacing, originX, originY, candidate.Item1, candidate.Item2);
                        var allowance = valleyGround + Math.Max(5.0, 1.2 * widthEstimate);
                        if (candidateGround > allowance)
                        {
                            // 超出谷地约束的部分按地形抬高程度平滑削减，避免硬切换产生折角。
                            var excess = candidateGround - allowance;
                            var damp = Math.Clamp(1.0 - excess / Math.Max(3.0, widthEstimate * 0.5), 0.0, 1.0);
                            candidate = (pts[i].X + nx * shift * damp, pts[i].Y + ny * shift * damp);
                        }
                        moved.Add(candidate);
                    }
                    moved.Add(pts[^1]);
                    // 曲线扩散（拉普拉斯圆滑）+ 定弧长重采样：消除格心阶梯并保持顶点分布均匀。
                    pts = SmoothPolyline(moved, 0.25);
                    pts = ResampleLinear(pts, ds);
                }
                resampled = ResampleLinear(pts, ds);
            }

            // 弧长高斯曲率平滑：按下游宽度缩放平滑尺度（sigma ≈ 2.2·W，上限 65 m），彻底消除 8 邻域折线的直角/锐角拐点，
            // 端点保持不动以保证汇流处几何衔接。
            if (resampled.Count >= 5)
            {
                var wApprox = Math.Clamp(6.2 * Math.Sqrt(Math.Max(0.005, meanQBankfull)), 1.2, 60.0);
                var sigma = Math.Clamp(wApprox * 2.2, ds * 1.1, 65.0);
                var radius = Math.Clamp((int)Math.Ceiling(3.0 * sigma / ds), 1, 10);
                var weightsG = new double[radius * 2 + 1];
                for (var k = -radius; k <= radius; k++)
                    weightsG[k + radius] = Math.Exp(-0.5 * (k * ds / sigma) * (k * ds / sigma));
                var smoothedG = new List<(double X, double Y)>(resampled.Count) { resampled[0] };
                for (var i = 1; i < resampled.Count - 1; i++)
                {
                    var gx = 0.0;
                    var gy = 0.0;
                    var gw = 0.0;
                    for (var k = -radius; k <= radius; k++)
                    {
                        var idx = Math.Clamp(i + k, 0, resampled.Count - 1);
                        var w = weightsG[k + radius];
                        gx += resampled[idx].X * w;
                        gy += resampled[idx].Y * w;
                        gw += w;
                    }
                    smoothedG.Add((gx / gw, gy / gw));
                }
                smoothedG.Add(resampled[^1]);
                resampled = ResampleLinear(smoothedG, ds);
            }

            var vertices = ComputeHydraulics(resampled, raw.StartCell, raw.EndCell, ground, filled,
                streamDischarge, strahler, lakeLabels, stride, spacing, originX, originY, seaLevel);
            if (vertices.Count < 2) continue;
            result.Add(vertices);
        }

        return result;
    }

    private static List<ChannelVertex> ComputeHydraulics(
        List<(double X, double Y)> points, int startCell, int endCell, double[] ground, double[] filled,
        double[] streamDischarge, int[] strahler, int[] lakeLabels,
        int stride, double spacing, double originX, double originY, double seaLevel)
    {
        var n = points.Count;
        var qAnnual = new double[n];
        for (var i = 0; i < n; i++)
            qAnnual[i] = Math.Max(0.0, SampleBilinear(streamDischarge, stride, spacing, originX, originY,
                points[i].X, points[i].Y));

        // 沿程累积流量平滑（窗口 ±2），消除汇流处宽度突跳。
        var qSmooth = SmoothArray(qAnnual, 2);
        var groundCenter = new double[n];
        for (var i = 0; i < n; i++)
            groundCenter[i] = SampleBilinear(ground, stride, spacing, originX, originY, points[i].X, points[i].Y);
        groundCenter = SmoothArray(groundCenter, 2);
        groundCenter = SmoothArray(groundCenter, 2);
        groundCenter = SmoothArray(groundCenter, 2);
        groundCenter = SmoothArray(groundCenter, 2);

        // 累计水平弧长。
        var arc = new double[n];
        for (var i = 1; i < n; i++)
            arc[i] = arc[i - 1] + Math.Sqrt(Math.Pow(points[i].X - points[i - 1].X, 2) +
                                            Math.Pow(points[i].Y - points[i - 1].Y, 2));
        var totalLength = arc[^1];
        var width = new double[n];
        var depth = new double[n];
        var slopes = new double[n];
        for (var i = 0; i < n; i++)
        {
            var window = 220.0;
            var targetBack = Math.Max(0.0, arc[i] - window);
            var targetForward = Math.Min(totalLength, arc[i] + window);
            var backIndex = FindIndexAtArc(arc, targetBack);
            var forwardIndex = FindIndexAtArc(arc, targetForward);
            var horizontalSpan = Math.Max(1.0, Math.Sqrt(
                Math.Pow(points[forwardIndex].X - points[backIndex].X, 2) +
                Math.Pow(points[forwardIndex].Y - points[backIndex].Y, 2)));
            var slope = Math.Clamp((groundCenter[backIndex] - groundCenter[forwardIndex]) / horizontalSpan, 0.0005, 0.25);
            slopes[i] = slope;
            var qBankfull = qSmooth[i] / HydrologyPhysics.SecondsPerYear * BankfullDischargeFactor;
            // 下游水力几何 W ∝ Q^0.5，受峡谷约束修正（坡度越陡河谷越窄，宽深比越小）。
            var widthValue = Math.Clamp(6.2 * Math.Sqrt(Math.Max(0.004, qBankfull)) / Math.Sqrt(1.0 + 18.0 * slope),
                1.2, 180.0);
            width[i] = widthValue;
            var manningDepth = HydrologyPhysics.NormalDepthMeters(qBankfull, widthValue, ChannelRoughness, slope, 40.0);
            // 下游水力几何标度律 D ∝ Qbf^0.4（Leopold–Maddock）与局部 Manning 水深融合：既反映坡度效应又保证沿级平滑增长。
            var scalingDepth = 0.62 * Math.Pow(Math.Max(0.004, qBankfull), 0.42);
            var blendedDepth = 0.35 * manningDepth + 0.65 * scalingDepth;
            depth[i] = Math.Clamp(blendedDepth, 0.25, Math.Max(0.25, Math.Min(24.0, widthValue * 0.85)));
        }

        width = SmoothArray(width, 2);
        depth = SmoothArray(depth, 2);

        var meanCatchmentSlope = 0.0;
        for (var i = 0; i < n; i++) meanCatchmentSlope += slopes[i];
        meanCatchmentSlope /= n;
        var baseGrain = Math.Clamp(0.00022 + 0.0028 * meanCatchmentSlope, 0.00018, 0.006);

        var ws = new double[n];
        var bankSlope = new double[n];
        var bankOuter = new double[n];
        for (var i = 0; i < n; i++)
        {
            var freeboard = Math.Clamp(0.38 * depth[i], 0.35, 3.0);
            ws[i] = groundCenter[i] - freeboard;
            bankSlope[i] = Math.Clamp(depth[i] / Math.Max(3.0, width[i] * 0.5), 0.25, 1.2);
            var halfWidth = width[i] * 0.5;
            bankOuter[i] = halfWidth + Math.Max(7.0, halfWidth * 1.5);
        }

        // 水面沿程总体不增，但任何点不得低于局部平滑地面以下 2.2D+2 m（有界槽深），避免深槽峡谷黑影。
        ws = EnforceMonotoneNonIncreasing(ws);
        for (var i = 1; i < n; i++)
        {
            var wsFloor = groundCenter[i] - (depth[i] * 2.2 + 2.0);
            if (ws[i] < wsFloor) ws[i] = wsFloor;
            if (ws[i] > ws[i - 1]) ws[i] = ws[i - 1];
        }
        ws = SmoothArray(ws, 1);
        ws = EnforceMonotoneNonIncreasing(ws);

        // 入湖/入海端向静水位平滑衔接，保证河口无瀑布式台阶。
        var terminalIsWater = ground[endCell] <= seaLevel || lakeLabels[endCell] > 0;
        if (terminalIsWater)
        {
            var targetLevel = lakeLabels[endCell] > 0 ? filled[endCell] : seaLevel;
            var blendVertices = Math.Min(n - 1, Math.Max(3, (int)Math.Ceiling(350.0 / Math.Max(1.0, totalLength / (n - 1)))));
            for (var i = n - blendVertices; i < n; i++)
            {
                var t = (i - (n - blendVertices)) / (double)Math.Max(1, blendVertices - 1);
                var weight = t * t * (3 - 2 * t);
                ws[i] = Noise.Lerp(ws[i], targetLevel, weight);
            }
            ws = EnforceMonotoneNonIncreasing(ws);
        }

        var vertices = new List<ChannelVertex>(n);
        for (var i = 0; i < n; i++)
        {
            var gx = Math.Clamp((int)Math.Round((points[i].X - originX) / spacing), 0, stride - 1);
            var gy = Math.Clamp((int)Math.Round((points[i].Y - originY) / spacing), 0, stride - 1);
            var order = Math.Max(1, strahler[gx + gy * stride]);
            var sortingLength = Math.Clamp(12000.0 + 5000.0 * Math.Sqrt(Math.Max(0.05, qSmooth[i] / HydrologyPhysics.SecondsPerYear)),
                10000.0, 70000.0);
            var grain = Math.Max(0.000035, baseGrain * Math.Exp(-arc[i] / sortingLength));
            var qBankfullCubicMetersPerSecond = qSmooth[i] / HydrologyPhysics.SecondsPerYear * BankfullDischargeFactor;
            var prev = points[Math.Max(0, i - 1)];
            var nextP = points[Math.Min(n - 1, i + 1)];
            var tdx = nextP.X - prev.X;
            var tdy = nextP.Y - prev.Y;
            var tdl = Math.Sqrt(tdx * tdx + tdy * tdy);
            if (tdl < 1e-9) { tdx = 1; tdy = 0; tdl = 1; }
            vertices.Add(new ChannelVertex(points[i].X, points[i].Y, ws[i], width[i], depth[i],
                bankSlope[i], bankOuter[i], qBankfullCubicMetersPerSecond, grain, order, tdx / tdl, tdy / tdl));
        }
        return vertices;
    }

    private static double EstimateSlope(List<(double X, double Y)> points, double[] ground, int stride,
        double spacing, double originX, double originY)
    {
        var z0 = SampleBilinear(ground, stride, spacing, originX, originY, points[0].X, points[0].Y);
        var z1 = SampleBilinear(ground, stride, spacing, originX, originY, points[^1].X, points[^1].Y);
        var length = Math.Sqrt(Math.Pow(points[^1].X - points[0].X, 2) + Math.Pow(points[^1].Y - points[0].Y, 2));
        return Math.Clamp(Math.Abs(z0 - z1) / Math.Max(1.0, length), 0.001, 0.2);
    }

    private static List<(double X, double Y, int Cell)> Deduplicate(List<(double X, double Y, int Cell)> points)
    {
        var result = new List<(double X, double Y, int Cell)>(points.Count);
        foreach (var p in points)
        {
            if (result.Count > 0)
            {
                var last = result[^1];
                if (Math.Abs(last.X - p.X) < 1e-6 && Math.Abs(last.Y - p.Y) < 1e-6) continue;
            }
            result.Add(p);
        }
        return result;
    }

    private static List<(double X, double Y)> SmoothPolyline(List<(double X, double Y)> points, double weight)
    {
        var result = (List<(double X, double Y)>)points.ToList();
        if (points.Count < 3) return result;
        for (var i = 1; i < points.Count - 1; i++)
        {
            result[i] = (Noise.Lerp(points[i].X, (points[i - 1].X + points[i + 1].X) * 0.5, 2 * weight),
                Noise.Lerp(points[i].Y, (points[i - 1].Y + points[i + 1].Y) * 0.5, 2 * weight));
        }
        return result;
    }

    private static List<(double X, double Y)> ResampleLinear(List<(double X, double Y)> points, double spacingMeters)
    {
        var n = points.Count;
        if (n < 2) return points;
        var cumulative = new double[n];
        for (var i = 1; i < n; i++)
            cumulative[i] = cumulative[i - 1] + Math.Sqrt(Math.Pow(points[i].X - points[i - 1].X, 2) +
                                                          Math.Pow(points[i].Y - points[i - 1].Y, 2));
        var total = cumulative[^1];
        if (total < spacingMeters) return new List<(double X, double Y)> { points[0], points[^1] };
        var count = Math.Max(2, (int)Math.Ceiling(total / spacingMeters) + 1);
        var result = new List<(double X, double Y)>(count);
        var segment = 0;
        for (var i = 0; i < count; i++)
        {
            var target = total * i / (count - 1);
            while (segment + 1 < n - 1 && cumulative[segment + 1] < target) segment++;
            var span = cumulative[segment + 1] - cumulative[segment];
            var t = span > 1e-9 ? (target - cumulative[segment]) / span : 0.0;
            result.Add((Noise.Lerp(points[segment].X, points[segment + 1].X, t),
                Noise.Lerp(points[segment].Y, points[segment + 1].Y, t)));
        }
        result[0] = points[0];
        result[^1] = points[^1];
        return result;
    }

    private static double[] SmoothArray(double[] values, int radius)
    {
        if (values.Length < 3) return values;
        var result = new double[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var sum = 0.0;
            var weight = 0.0;
            for (var k = -radius; k <= radius; k++)
            {
                var index = Math.Clamp(i + k, 0, values.Length - 1);
                var w = radius + 1 - Math.Abs(k);
                sum += values[index] * w;
                weight += w;
            }
            result[i] = sum / weight;
        }
        return result;
    }

    private static int FindIndexAtArc(double[] arc, double target)
    {
        var lo = 0;
        var hi = arc.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (arc[mid] <= target) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>加权最小二乘保序回归（PAVA，池相邻违例合并）：求单调不增的最接近水面线，不产生下切棘轮。</summary>
    private static double[] EnforceMonotoneNonIncreasing(double[] values)
    {
        var n = values.Length;
        if (n < 2) return values;
        var blockValue = new double[n];
        var blockWeight = new double[n];
        var blockCount = new int[n];
        var blocks = 0;
        for (var i = 0; i < n; i++)
        {
            blockValue[blocks] = values[i];
            blockWeight[blocks] = 1.0;
            blockCount[blocks] = 1;
            blocks++;
            while (blocks >= 2 && blockValue[blocks - 2] < blockValue[blocks - 1] - 1e-12)
            {
                var w1 = blockWeight[blocks - 2];
                var w2 = blockWeight[blocks - 1];
                var mergedWeight = w1 + w2;
                var mergedValue = (blockValue[blocks - 2] * w1 + blockValue[blocks - 1] * w2) / mergedWeight;
                var mergedCount = blockCount[blocks - 2] + blockCount[blocks - 1];
                blocks--;
                blockValue[blocks - 1] = mergedValue;
                blockWeight[blocks - 1] = mergedWeight;
                blockCount[blocks - 1] = mergedCount;
            }
        }

        var result = new double[n];
        var position = 0;
        for (var b = 0; b < blocks; b++)
            for (var k = 0; k < blockCount[b]; k++)
                result[position++] = blockValue[b];
        return result;
    }

    private static void SmoothFloatField(float[] field, int stride, int passes)
    {
        var temp = new float[field.Length];
        for (var pass = 0; pass < passes; pass++)
        {
            for (var y = 1; y < stride - 1; y++)
            for (var x = 1; x < stride - 1; x++)
            {
                var i = x + y * stride;
                temp[i] = 0.25f * field[i] + 0.125f * (field[i - 1] + field[i + 1] + field[i - stride] + field[i + stride]) +
                          0.0625f * (field[i - stride - 1] + field[i - stride + 1] + field[i + stride - 1] + field[i + stride + 1]);
            }
            Array.Copy(temp, field, field.Length);
        }
    }

    private static double SampleBilinear(double[] values, int stride, double spacing, double originX, double originY,
        double worldX, double worldY)
    {
        var fx = (worldX - originX) / spacing;
        var fy = (worldY - originY) / spacing;
        var x0 = Math.Clamp((int)Math.Floor(fx), 0, stride - 2);
        var y0 = Math.Clamp((int)Math.Floor(fy), 0, stride - 2);
        var tx = Math.Clamp(fx - x0, 0.0, 1.0);
        var ty = Math.Clamp(fy - y0, 0.0, 1.0);
        var i00 = x0 + y0 * stride;
        return Noise.Lerp(Noise.Lerp(values[i00], values[i00 + 1], tx),
            Noise.Lerp(values[i00 + stride], values[i00 + stride + 1], tx), ty);
    }
}
