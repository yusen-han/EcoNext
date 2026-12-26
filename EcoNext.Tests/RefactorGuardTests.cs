using System.Collections.Concurrent;
using System.Diagnostics;

namespace EcoNext.Tests;

/// <summary>
/// 重构护栏（REFACTOR_PLAN Phase 0/1）：记录边界连续性、湖泊碎片化等基线指标，
/// 并验证宏观解析梯度、采样顺序/缓存无关性等确定性约束。
/// </summary>
[TestClass]
public sealed class RefactorGuardTests
{
    private static readonly (double X, double Y)[] GradientPoints =
    [
        (0, 0), (2048, 2048), (-87760, -69031), (738146, -515862), (12345.5, -6789.25), (500000, -300000)
    ];

    [TestMethod]
    public void MacroGradientMatchesScalarElevationAndCentralDifference()
    {
        using var world = TerrainWorld.Create(new WorldSettings { Seed = 5, VoxelSizeMeters = 16 });
        const double h = 0.5;
        var maxRelativeError = 0.0;
        foreach (var (x, y) in GradientPoints)
        {
            var scalar = world.SampleMacroTerrain(x, y);
            var gradient = world.SampleMacroWithGradient(x, y);
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(scalar.InitialElevationMeters),
                BitConverter.DoubleToInt64Bits(gradient.Elevation),
                $"解析梯度的高程必须与标量采样逐位一致：({x}, {y})");

            var right = world.SampleMacroTerrain(x + h, y).InitialElevationMeters;
            var left = world.SampleMacroTerrain(x - h, y).InitialElevationMeters;
            var up = world.SampleMacroTerrain(x, y + h).InitialElevationMeters;
            var down = world.SampleMacroTerrain(x, y - h).InitialElevationMeters;
            var finiteX = (right - left) / (2 * h);
            var finiteY = (up - down) / (2 * h);
            var error = Math.Sqrt(Math.Pow(gradient.GradX - finiteX, 2) + Math.Pow(gradient.GradY - finiteY, 2));
            var scale = Math.Max(1.0, Math.Sqrt(finiteX * finiteX + finiteY * finiteY));
            maxRelativeError = Math.Max(maxRelativeError, error / scale);
            Assert.IsTrue(error / scale < 5e-3,
                $"解析梯度与中心差分偏差过大：({x}, {y}) analytic=({gradient.GradX:0.######}, {gradient.GradY:0.######}) " +
                $"finite=({finiteX:0.######}, {finiteY:0.000000})");
        }
        Console.WriteLine($"METRIC gradientMaxRelativeError={maxRelativeError:E3}");
    }

    [TestMethod]
    public void RegionSamplingIsIndependentOfOrderParallelismAndCaches()
    {
        // 使用较小区域（32² @ 16 m）让测试保持快速，同时覆盖区域边界两侧与四角。
        var settings = new WorldSettings
        {
            Seed = 5, VoxelSizeMeters = 16, SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 512, RegionHaloMeters = 128,
            MinimumElevationMeters = -512, MaximumElevationMeters = 1024,
            GeologicalTimeYears = 100_000, MaxCacheSizeBytes = 0, MaxConcurrentChunks = 1
        };
        var points = new List<(long X, long Y)>();
        var random = new Random(1234);
        for (var i = 0; i < 16; i++)
            points.Add((random.NextInt64(-32, 32 * 3), random.NextInt64(-32, 32 * 3)));
        points.Add((31, 10));
        points.Add((32, 10));
        points.Add((32, 31));
        points.Add((32, 32));

        using var first = TerrainWorld.Create(settings);
        var forward = points.Select(p => first.Sampler.Sample(p.X, p.Y)).ToArray();
        first.ClearVolatileCaches();
        var backward = new RegionSample[points.Count];
        for (var i = points.Count - 1; i >= 0; i--) backward[i] = first.Sampler.Sample(points[i].X, points[i].Y);
        for (var i = 0; i < points.Count; i++) AssertSameRegionSample(forward[i], backward[i], $"顺序/清缓存 {points[i]}");

        using var second = TerrainWorld.Create(settings);
        var parallel = new ConcurrentBag<(int Index, RegionSample Sample)>();
        Parallel.For(0, points.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            parallel.Add((i, second.Sampler.Sample(points[i].X, points[i].Y)));
        });
        foreach (var (index, sample) in parallel)
            AssertSameRegionSample(forward[index], sample, $"并行 {points[index]}");

        // 不同种子必须产生不同结果，避免测试退化为常量。
        using var otherSeed = TerrainWorld.Create(settings with { Seed = 6 });
        var other = otherSeed.Sampler.Sample(points[0].X, points[0].Y);
        Assert.AreNotEqual(BitConverter.DoubleToInt64Bits(forward[0].ElevationMeters),
            BitConverter.DoubleToInt64Bits(other.ElevationMeters));
    }

    [TestMethod]
    public void RegionBoundaryContinuityMetricsStayWithinInteriorVariation()
    {
        var settings = new WorldSettings
        {
            Seed = 5, VoxelSizeMeters = 16, SimulationVoxelSizeMeters = 16, GeologicalTimeYears = 1_000_000
        };
        using var world = TerrainWorld.Create(settings);
        var spacing = world.Definition.SimulationVoxelSizeMeters;
        double worstElevationRatio = 0, worstSurfaceRatio = 0, worstFlowRatio = 0;
        double worstElevationStep = 0, worstSurfaceStep = 0;
        var samples = 0;
        var materialFlips = 0;

        // 沿区域边界两侧各取 16 个采样点：比较边界相邻格跳变与该剖面内部相邻格跳变的中位数之比。
        for (var boundary = -1; boundary <= 1; boundary++)
        foreach (var offset in new[] { 0.5 })
        foreach (var horizontal in new[] { true, false })
        {
            var line = boundary * 4096.0 + offset * 4096.0;
            var steps = new List<double>();
            var surfaceSteps = new List<double>();
            var flowSteps = new List<double>();
            var boundaryElevationStep = 0.0;
            var boundarySurfaceStep = 0.0;
            var boundaryFlowStep = 0.0;
            RegionSample? previous = null;
            for (var i = -24; i <= 24; i++)
            {
                var position = i * spacing;
                var x = horizontal ? position : line;
                var y = horizontal ? line : position;
                var sample = world.Sampler.Sample(x / spacing, y / spacing);
                if (previous is { } prev)
                {
                    var elevationStep = Math.Abs(sample.ElevationMeters - prev.ElevationMeters);
                    var surfaceStep = Math.Abs(sample.WaterSurfaceElevationMeters - prev.WaterSurfaceElevationMeters);
                    var flowStep = Math.Abs(sample.Flow - prev.Flow) / Math.Max(1.0, Math.Max(sample.Flow, prev.Flow));
                    if (i == 0)
                    {
                        boundaryElevationStep = elevationStep;
                        boundarySurfaceStep = surfaceStep;
                        boundaryFlowStep = flowStep;
                        if (sample.BedrockMaterialId != prev.BedrockMaterialId) materialFlips++;
                    }
                    else
                    {
                        steps.Add(elevationStep);
                        surfaceSteps.Add(surfaceStep);
                        flowSteps.Add(flowStep);
                    }
                }
                previous = sample;
                samples++;
            }

            var medianElevation = Median(steps);
            var medianSurface = Median(surfaceSteps);
            var medianFlow = Median(flowSteps);
            worstElevationStep = Math.Max(worstElevationStep, boundaryElevationStep);
            worstSurfaceStep = Math.Max(worstSurfaceStep, boundarySurfaceStep);
            worstElevationRatio = Math.Max(worstElevationRatio,
                boundaryElevationStep / Math.Max(0.5, medianElevation));
            worstSurfaceRatio = Math.Max(worstSurfaceRatio,
                boundarySurfaceStep / Math.Max(0.5, medianSurface));
            worstFlowRatio = Math.Max(worstFlowRatio, boundaryFlowStep / Math.Max(0.05, medianFlow));
        }

        Console.WriteLine(
            $"METRIC boundary samples={samples} elevRatio={worstElevationRatio:0.00} surfRatio={worstSurfaceRatio:0.00} " +
            $"flowRatio={worstFlowRatio:0.00} elevStep={worstElevationStep:0.0}m surfStep={worstSurfaceStep:0.0}m materialFlips={materialFlips}");

        // 基线护栏（当前区域独立求解 + 边界淡入的实测水平：高程 ~15、水面 ~22、流量 ~19）。
        // Phase 3/4 引入 L0/L1 分层瓦片后，边界处跳变应降到与内部相邻格同量级，届时收紧到 < 3。
        Assert.IsTrue(worstElevationRatio < 25, $"区域边界高程跳变异常：ratio={worstElevationRatio:0.00}");
        Assert.IsTrue(worstSurfaceRatio < 30, $"区域边界水面跳变异常：ratio={worstSurfaceRatio:0.00}");
        Assert.IsTrue(worstFlowRatio < 30, $"区域边界流量跳变异常：ratio={worstFlowRatio:0.00}");
    }

    [TestMethod]
    public void LakeFragmentationMetricsRemainBounded()
    {
        var settings = new WorldSettings
        {
            Seed = 5, VoxelSizeMeters = 16, SimulationVoxelSizeMeters = 16, GeologicalTimeYears = 1_000_000
        };
        using var world = TerrainWorld.Create(settings);
        // 在 L0 粗格上统计湖泊较多区域（区域 (-2,-1) 附近 64×64 粗格）的湖泊连通性与碎片化。
        const int n = 64;
        var cell = world.Definition.Settings.CoarseCellSizeMeters;
        var originX = -2.0 * 4096;
        var originY = -1.0 * 4096;
        var wet = new bool[n * n];
        var depths = new double[n * n];
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var sample = world.SampleCoarseHydrology(originX + x * cell, originY + y * cell);
            depths[x + y * n] = sample.WaterDepthMeters;
            wet[x + y * n] = sample.IsLake && sample.WaterDepthMeters > 0.05 && sample.ElevationMeters > settings.SeaLevelMeters;
        }

        var lakeCells = 0;
        var components = 0;
        var smallComponents = 0;
        var maxDepth = 0.0;
        var visited = new bool[n * n];
        var stack = new int[n * n];
        for (var i = 0; i < n * n; i++)
        {
            if (!wet[i]) continue;
            lakeCells++;
            maxDepth = Math.Max(maxDepth, depths[i]);
            if (visited[i]) continue;
            var count = 0;
            var touchesEdge = false;
            var top = 0;
            stack[top++] = i;
            visited[i] = true;
            while (top > 0)
            {
                var index = stack[--top];
                count++;
                var x = index % n;
                var y = index / n;
                if (x == 0 || y == 0 || x == n - 1 || y == n - 1) touchesEdge = true;
                for (var d = 0; d < 4; d++)
                {
                    var nx = x + (d == 0 ? 1 : d == 2 ? -1 : 0);
                    var ny = y + (d == 1 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || ny < 0 || nx >= n || ny >= n) continue;
                    var next = nx + ny * n;
                    if (!wet[next] || visited[next]) continue;
                    visited[next] = true;
                    stack[top++] = next;
                }
            }
            // 被统计窗口边缘截断的连通块不计入碎片化统计。
            if (touchesEdge) continue;
            components++;
            if (count < 4) smallComponents++;
        }

        var smallFraction = components == 0 ? 0 : smallComponents / (double)components;
        Console.WriteLine(
            $"METRIC lakes L0 64x64 cells={lakeCells} components={components} " +
            $"smallComponents={smallComponents} smallFraction={smallFraction:0.000} maxDepth={maxDepth:0.0}m");
        Assert.IsTrue(components > 0, "测试区域应存在湖泊，否则指标失去意义。");
        Assert.IsTrue(smallFraction < 0.5, $"湖泊碎片化比例过高：{smallFraction:0.000}");
        Assert.IsTrue(lakeCells / (double)components < 500, $"平均湖泊连通块过大，可能存在贴边巨型湖：{lakeCells / (double)components:0.0}");
    }

    [TestMethod]
    public void CoarseHydrologyTilesAreContinuousAndMassBalanced()
    {
        var settings = new WorldSettings
        {
            Seed = 5, VoxelSizeMeters = 16,
            CoarseTileSizeMeters = 16384, CoarseCellSizeMeters = 128
        };
        using var world = TerrainWorld.Create(settings);
        const double tile = 16384;

        // 跨 L0 瓦片共享边界（x = tile）连续：高程/水面/水深/流量均无跳变。
        const double epsilon = 1e-4;
        foreach (var y in new[] { 1234.5, -8000.25 })
        {
            var left = world.SampleCoarseHydrology(tile - epsilon, y);
            var at = world.SampleCoarseHydrology(tile, y);
            var right = world.SampleCoarseHydrology(tile + epsilon, y);
            Assert.IsTrue(Math.Abs(left.ElevationMeters - at.ElevationMeters) < 1e-3 &&
                          Math.Abs(right.ElevationMeters - at.ElevationMeters) < 1e-3,
                $"L0 瓦片边界高程不连续 y={y}: {left.ElevationMeters} / {at.ElevationMeters} / {right.ElevationMeters}");
            Assert.IsTrue(Math.Abs(left.WaterDepthMeters - at.WaterDepthMeters) < 1e-3 &&
                          Math.Abs(right.WaterDepthMeters - at.WaterDepthMeters) < 1e-3,
                $"L0 瓦片边界水深不连续 y={y}: {left.WaterDepthMeters} / {at.WaterDepthMeters} / {right.WaterDepthMeters}");
            // 边界带内流量按 1024 m 收敛到局地产流，边界节点两侧极限一致；用 1e-4 m 偏移验证无阶跃。
            Assert.IsTrue(Math.Abs(left.Flow - at.Flow) < 1e-3 && Math.Abs(right.Flow - at.Flow) < 1e-3,
                $"L0 瓦片边界流量不连续 y={y}: {left.Flow} / {at.Flow} / {right.Flow}");
        }

        // 瓦片水量收支闭合：降水 = 蒸发 + 深层入渗 + 蓄水变化 + 出流。
        var balance = world.GetCoarseTileBalance(0, 0);
        var residual = balance.PrecipitationCubicMetersPerYear - balance.EvaporationCubicMetersPerYear -
                       balance.InfiltrationCubicMetersPerYear - balance.StorageChangeCubicMetersPerYear -
                       balance.OutflowCubicMetersPerYear;
        var relative = Math.Abs(residual) / Math.Max(1.0, balance.PrecipitationCubicMetersPerYear);
        Console.WriteLine($"METRIC coarseBalance precip={balance.PrecipitationCubicMetersPerYear:E3} " +
                          $"evap={balance.EvaporationCubicMetersPerYear:E3} storage={balance.StorageChangeCubicMetersPerYear:E3} " +
                          $"outflow={balance.OutflowCubicMetersPerYear:E3} relResidual={relative:E3}");
        Assert.IsTrue(balance.PrecipitationCubicMetersPerYear > 0, "瓦片应有降水体积。");
        Assert.IsTrue(relative < 1e-9, $"L0 瓦片水量收支不闭合：相对残差 {relative:E3}");

        // 泥沙收支闭合：侵蚀 = 淤积 + 输出 + 悬移输出。
        var sedimentTotal = Math.Max(1.0, balance.ErodedCubicMeters);
        var sedimentRelative = Math.Abs(balance.SedimentBalanceResidual) / sedimentTotal;
        Console.WriteLine($"METRIC coarseSediment eroded={balance.ErodedCubicMeters:E3} " +
                          $"deposited={balance.DepositedCubicMeters:E3} exported={balance.ExportedSedimentCubicMeters:E3} " +
                          $"suspended={balance.SuspendedSedimentCubicMeters:E3} relResidual={sedimentRelative:E3}");
        Assert.IsTrue(balance.ErodedCubicMeters > 0, "L0 瓦片应发生河流侵蚀。");
        Assert.IsTrue(sedimentRelative < 1e-9, $"L0 瓦片泥沙收支不闭合：相对残差 {sedimentRelative:E3}");
    }

    [TestMethod]
    public void CoarseHydrologySamplingIsIndependentOfCachesAndParallelism()
    {
        var settings = new WorldSettings
        {
            Seed = 5, VoxelSizeMeters = 16,
            CoarseTileSizeMeters = 16384, CoarseCellSizeMeters = 128
        };
        var points = new List<(double X, double Y)>();
        var random = new Random(4242);
        for (var i = 0; i < 24; i++)
            points.Add((random.NextDouble() * 40000 - 20000, random.NextDouble() * 40000 - 20000));
        points.Add((16384, 1234.5));
        points.Add((-16384 + 1e-4, -8000.25));

        using var cached = TerrainWorld.Create(settings);
        var sequential = points.Select(p => cached.SampleCoarseHydrology(p.X, p.Y)).ToArray();
        cached.ClearVolatileCaches();
        for (var i = points.Count - 1; i >= 0; i--)
            AssertSameHydrology(sequential[i], cached.SampleCoarseHydrology(points[i].X, points[i].Y), $"清缓存逆序 {points[i]}");

        using var uncached = TerrainWorld.Create(settings with { TileCacheBudgetBytes = 0 });
        for (var i = 0; i < points.Count; i++)
            AssertSameHydrology(sequential[i], uncached.SampleCoarseHydrology(points[i].X, points[i].Y), $"禁用缓存 {points[i]}");

        using var parallelWorld = TerrainWorld.Create(settings);
        var parallel = new ConcurrentBag<(int Index, CoarseHydrologySample Sample)>();
        Parallel.For(0, points.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            parallel.Add((i, parallelWorld.SampleCoarseHydrology(points[i].X, points[i].Y)));
        });
        foreach (var (index, sample) in parallel)
            AssertSameHydrology(sequential[index], sample, $"并行 {points[index]}");
    }

    [TestMethod]
    public void FlexuralIsostasyOnCoarseTilesKeepsBoundariesContinuous()
    {
        var settings = new WorldSettings
        {
            Seed = 5, VoxelSizeMeters = 16,
            CoarseTileSizeMeters = 16384, CoarseCellSizeMeters = 128,
            IsostasyEnabled = true, IsostasyElasticThicknessMeters = 5000
        };
        using var flexural = TerrainWorld.Create(settings);
        using var rigid = TerrainWorld.Create(settings with { IsostasyEnabled = false });
        const double tile = 16384;
        var differs = false;
        foreach (var (x, y) in new[] { (1000.0, 2000.0), (8000.5, 4000.25), (-6000.0, 9000.0), (tile, 1234.5) })
        {
            var a = flexural.SampleCoarseHydrology(x, y);
            var b = rigid.SampleCoarseHydrology(x, y);
            Assert.IsTrue(double.IsFinite(a.ElevationMeters) && double.IsFinite(a.WaterDepthMeters));
            if (Math.Abs(a.ElevationMeters - b.ElevationMeters) > 1e-6) differs = true;
        }
        Assert.IsTrue(differs, "启用岩石圈挠曲均衡后瓦片高程应发生变化。");
        // 挠曲均衡量同样在边界带归零，共享边界保持连续。
        const double epsilon = 1e-4;
        var left = flexural.SampleCoarseHydrology(tile - epsilon, 1234.5);
        var at = flexural.SampleCoarseHydrology(tile, 1234.5);
        var right = flexural.SampleCoarseHydrology(tile + epsilon, 1234.5);
        Assert.IsTrue(Math.Abs(left.ElevationMeters - at.ElevationMeters) < 1e-3 &&
                      Math.Abs(right.ElevationMeters - at.ElevationMeters) < 1e-3,
            $"挠曲均衡后 L0 瓦片边界高程不连续：{left.ElevationMeters} / {at.ElevationMeters} / {right.ElevationMeters}");
    }

    private static void AssertSameHydrology(CoarseHydrologySample expected, CoarseHydrologySample actual, string context)
    {
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.ElevationMeters),
            BitConverter.DoubleToInt64Bits(actual.ElevationMeters), $"{context} Elevation");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.WaterSurfaceElevationMeters),
            BitConverter.DoubleToInt64Bits(actual.WaterSurfaceElevationMeters), $"{context} WaterSurface");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.WaterDepthMeters),
            BitConverter.DoubleToInt64Bits(actual.WaterDepthMeters), $"{context} WaterDepth");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.Flow),
            BitConverter.DoubleToInt64Bits(actual.Flow), $"{context} Flow");
        Assert.AreEqual(expected.IsLake, actual.IsLake, $"{context} IsLake");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.ChannelDischargeMetersPerSecond),
            BitConverter.DoubleToInt64Bits(actual.ChannelDischargeMetersPerSecond), $"{context} ChannelDischarge");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.ChannelWidthMeters),
            BitConverter.DoubleToInt64Bits(actual.ChannelWidthMeters), $"{context} ChannelWidth");
        Assert.AreEqual(expected.ChannelOrder, actual.ChannelOrder, $"{context} ChannelOrder");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.SedimentDepositFraction),
            BitConverter.DoubleToInt64Bits(actual.SedimentDepositFraction), $"{context} SedimentDepositFraction");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.ProluviumFraction),
            BitConverter.DoubleToInt64Bits(actual.ProluviumFraction), $"{context} ProluviumFraction");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.DepositedGrainSizeMeters),
            BitConverter.DoubleToInt64Bits(actual.DepositedGrainSizeMeters), $"{context} DepositedGrainSize");
    }

    [TestMethod]
    public void CoarseBaselineTilesAreInfiniteContinuousAndCacheIndependent()
    {
        var settings = new WorldSettings
        {
            Seed = 5, VoxelSizeMeters = 16,
            CoarseTileSizeMeters = 16384, CoarseCellSizeMeters = 128
        };
        using var cached = TerrainWorld.Create(settings);
        using var uncached = TerrainWorld.Create(settings with { TileCacheBudgetBytes = 0 });
        const double tile = 16384;
        const double cell = 128;

        // 任意坐标（负坐标、远坐标、跨瓦片）可查询，且网格节点处与解析宏观高程逐位一致。
        (double X, double Y)[] nodes =
        [
            (0, 0), (-cell, cell), (tile, -tile), (-tile, tile),
            (9645 * cell, -59799 * cell), (-771 * cell, 337 * cell)
        ];
        foreach (var (x, y) in nodes)
        {
            var baseline = cached.SampleCoarseBaseline(x, y);
            Assert.IsTrue(double.IsFinite(baseline.Elevation) && double.IsFinite(baseline.GradX) &&
                          double.IsFinite(baseline.GradY), $"非有限基线：({x}, {y})");
            var expected = cached.SampleMacroTerrain(x, y).InitialElevationMeters;
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected),
                BitConverter.DoubleToInt64Bits(baseline.Elevation), $"网格节点基线应等于解析高程：({x}, {y})");
        }

        // 非网格点（含小数坐标）也应返回有限值。
        foreach (var (x, y) in new[] { (1234567.5, -7654321.25), (-98765.0, 43210.0) })
        {
            var baseline = cached.SampleCoarseBaseline(x, y);
            Assert.IsTrue(double.IsFinite(baseline.Elevation) && double.IsFinite(baseline.GradX) &&
                          double.IsFinite(baseline.GradY), $"非有限基线：({x}, {y})");
        }

        // 跨瓦片与跨粗格边界连续：边界两侧极近采样点差值应仅为梯度量级（远小于 1 m）。
        foreach (var boundary in new[] { tile, -tile, 2 * tile, -2 * tile })
        {
            const double epsilon = 1e-4;
            var left = cached.SampleCoarseBaseline(boundary - epsilon, 1234.5).Elevation;
            var at = cached.SampleCoarseBaseline(boundary, 1234.5).Elevation;
            var right = cached.SampleCoarseBaseline(boundary + epsilon, 1234.5).Elevation;
            Assert.IsTrue(Math.Abs(left - at) < 1e-3 && Math.Abs(right - at) < 1e-3,
                $"瓦片边界不连续 x={boundary}: left={left} at={at} right={right}");
        }

        // 缓存命中、清空重建、禁用缓存与并行乱序结果逐位一致。
        var points = new List<(double X, double Y)>();
        var random = new Random(77);
        for (var i = 0; i < 32; i++)
            points.Add((random.NextDouble() * 6 * tile - 3 * tile, random.NextDouble() * 6 * tile - 3 * tile));
        var sequential = points.Select(p => cached.SampleCoarseBaseline(p.X, p.Y)).ToArray();
        Assert.IsTrue(cached.CachedCoarseTileCount > 0, "默认预算下应实际缓存瓦片。");
        Assert.AreEqual(0, uncached.CachedCoarseTileCount);
        for (var i = 0; i < points.Count; i++)
        {
            var fromUncached = uncached.SampleCoarseBaseline(points[i].X, points[i].Y);
            AssertSameGradient(sequential[i], fromUncached, $"禁用缓存 {points[i]}");
        }
        cached.ClearVolatileCaches();
        Assert.AreEqual(0, cached.CachedCoarseTileCount);
        for (var i = points.Count - 1; i >= 0; i--)
            AssertSameGradient(sequential[i], cached.SampleCoarseBaseline(points[i].X, points[i].Y), $"清缓存逆序 {points[i]}");

        using var parallelWorld = TerrainWorld.Create(settings);
        var parallel = new ConcurrentBag<(int Index, MacroGradient Value)>();
        Parallel.For(0, points.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            parallel.Add((i, parallelWorld.SampleCoarseBaseline(points[i].X, points[i].Y)));
        });
        foreach (var (index, value) in parallel)
            AssertSameGradient(sequential[index], value, $"并行 {points[index]}");

        // 缓存淘汰不影响结果：预算仅够 2 个瓦片时，跨多个瓦片查询后缓存项受限且结果逐位一致。
        // 预算按不含解析段索引的基础数组字节数的两倍计；加上段索引开销后单块略超预算一半，最多驻留 1–2 块，覆盖 LRU 淘汰路径。
        var perTileBytes = (long)(129 * 129) * (5 * 8 + 7 * 4) + 512;
        using var small = TerrainWorld.Create(settings with { TileCacheBudgetBytes = perTileBytes * 2 });
        var wide = new List<(double X, double Y)>();
        for (var i = 0; i < 12; i++) wide.Add((i * tile + 100.5, (i % 3 - 1) * tile + 200.25));
        foreach (var (x, y) in wide) small.SampleCoarseBaseline(x, y);
        Assert.IsTrue(small.CachedCoarseTileCount <= 2, $"LRU 淘汰后缓存项应不超过预算：{small.CachedCoarseTileCount}");
        for (var i = 0; i < wide.Count; i++)
            AssertSameGradient(cached.SampleCoarseBaseline(wide[i].X, wide[i].Y),
                small.SampleCoarseBaseline(wide[i].X, wide[i].Y), $"缓存淘汰 {wide[i]}");

        // 配置校验：瓦片边长必须是格距的整数倍。
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new WorldSettings { CoarseTileSizeMeters = 10000, CoarseCellSizeMeters = 128 }.Validate());
    }

    private static void AssertSameGradient(MacroGradient expected, MacroGradient actual, string context)
    {
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.Elevation),
            BitConverter.DoubleToInt64Bits(actual.Elevation), $"{context} Elevation");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.GradX),
            BitConverter.DoubleToInt64Bits(actual.GradX), $"{context} GradX");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.GradY),
            BitConverter.DoubleToInt64Bits(actual.GradY), $"{context} GradY");
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0) return 0;
        values.Sort();
        return values[values.Count / 2];
    }

    private static void AssertSameRegionSample(RegionSample expected, RegionSample actual, string context)
    {
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.ElevationMeters),
            BitConverter.DoubleToInt64Bits(actual.ElevationMeters), $"{context} Elevation");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.WaterSurfaceElevationMeters),
            BitConverter.DoubleToInt64Bits(actual.WaterSurfaceElevationMeters), $"{context} WaterSurface");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.WaterDepthMeters),
            BitConverter.DoubleToInt64Bits(actual.WaterDepthMeters), $"{context} WaterDepth");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.Flow),
            BitConverter.DoubleToInt64Bits(actual.Flow), $"{context} Flow");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.Slope),
            BitConverter.DoubleToInt64Bits(actual.Slope), $"{context} Slope");
        Assert.AreEqual(expected.BedrockMaterialId, actual.BedrockMaterialId, $"{context} BedrockMaterial");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.SoilDepthMeters),
            BitConverter.DoubleToInt64Bits(actual.SoilDepthMeters), $"{context} SoilDepth");
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.WaterTableElevationMeters),
            BitConverter.DoubleToInt64Bits(actual.WaterTableElevationMeters), $"{context} WaterTable");
    }
}
