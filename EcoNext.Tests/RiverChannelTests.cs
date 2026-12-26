using EcoNext.Processes;

namespace EcoNext.Tests;

/// <summary>
/// v0.17 河道专项验收：Strahler 分级宽深、中心横断面连续水体与横向水平水面、非网格锁定河曲平滑，
/// 以及冲积扇/三角洲泥沙沉积与粒径分选。全部测试在公开采样接口上验证最终场而非内部临时数组。
/// </summary>
[TestClass]
public sealed class RiverChannelTests
{
    [TestMethod]
    public void SettlingVelocityAndMeanderWavelengthFollowPhysicalScaling()
    {
        var clay = HydrologyPhysics.SettlingVelocityMetersPerSecond(0.000004);   // 4 µm 黏土
        var silt = HydrologyPhysics.SettlingVelocityMetersPerSecond(0.00002);    // 20 µm 粉砂
        var sand = HydrologyPhysics.SettlingVelocityMetersPerSecond(0.0004);     // 0.4 mm 砂
        var gravel = HydrologyPhysics.SettlingVelocityMetersPerSecond(0.004);    // 4 mm 细砾
        Assert.IsTrue(clay < silt && silt < sand && sand < gravel,
            $"沉降速度必须随粒径单调增长：{clay:E3}, {silt:E3}, {sand:E3}, {gravel:E3}");
        Assert.IsTrue(clay > 1e-6 && clay < 1e-3, $"黏土沉降速度超出物理量级：{clay:E3} m/s");
        Assert.IsTrue(sand > 0.01 && sand < 0.2, $"细砂沉降速度超出物理量级：{sand:E3} m/s");
        Assert.IsTrue(gravel > 0.2 && gravel < 2.0, $"细砾沉降速度超出物理量级：{gravel:E3} m/s");

        var wavelengthSmall = HydrologyPhysics.MeanderDominantWavelengthMeters(4.0);
        var wavelengthLarge = HydrologyPhysics.MeanderDominantWavelengthMeters(12.0);
        Assert.AreEqual(3.0, wavelengthLarge / wavelengthSmall, 1e-12);
        Assert.IsTrue(wavelengthSmall > 25.0 && wavelengthSmall < 60.0,
            $"河曲主导波长应在约 10.88·W 量级：{wavelengthSmall:F1} m");
    }

    [TestMethod]
    public void StrahlerChannelsHaveGradedWidthDischargeAndContinuousCoreWater()
    {
        using var world = TerrainWorld.Create(new WorldSettings { Seed = 5, VoxelSizeMeters = 4 });
        var widths = new Dictionary<int, List<double>>();
        var discharges = new Dictionary<int, List<double>>();
        var coreWet = 0;
        var coreTotal = 0;
        var coreSurfaceFlatnessChecks = 0;

        // 在种子 5 已知发育良好河网的两块相邻 L0 瓦片上用 8 m 间距扫描，并以 4 m 足迹解析真实横断面。
        for (var y = -16000.0; y <= 16000.0; y += 16.0)
        for (var x = -16000.0; x <= 16000.0; x += 16.0)
        {
            var c = world.SampleCoarseHydrology(x, y, 4.0);
            Assert.AreEqual(c.ElevationMeters + c.WaterDepthMeters,
                Math.Max(c.WaterSurfaceElevationMeters, c.ElevationMeters), 1e-9, "水面与高程/水深恒等式不成立");

            if (c.ChannelOrder <= 0 || c.LakeFraction > 0.01 || c.IsLake || c.ElevationMeters <= 0) continue;
            if (c.ChannelInfluence > 0.99)
            {
                coreTotal++;
                if (c.WaterDepthMeters > 0.02) coreWet++;
            }
            if (c.ChannelInfluence > 0.8)
            {
                if (!widths.TryGetValue(c.ChannelOrder, out var wl)) widths[c.ChannelOrder] = wl = new List<double>();
                wl.Add(c.ChannelWidthMeters);
                if (!discharges.TryGetValue(c.ChannelOrder, out var ql)) discharges[c.ChannelOrder] = ql = new List<double>();
                ql.Add(c.ChannelDischargeMetersPerSecond);
            }

            // 宽河横断面横向采样：水面必须横向近似水平，水深由中心向两岸递减。
            if (coreSurfaceFlatnessChecks < 40 && c.ChannelWidthMeters >= 4.0 && c.ChannelInfluence > 0.99 &&
                c.FlowDirectionX * c.FlowDirectionX + c.FlowDirectionY * c.FlowDirectionY > 0.5)
            {
                var nx = -c.FlowDirectionY;
                var ny = c.FlowDirectionX;
                var halfWidth = c.ChannelWidthMeters * 0.5;
                var surfaceMin = double.MaxValue;
                var surfaceMax = double.MinValue;
                var wetCount = 0;
                foreach (var fraction in new[] { -0.5, -0.2, 0.0, 0.2, 0.5 })
                {
                    var s = world.SampleCoarseHydrology(x + nx * halfWidth * fraction, y + ny * halfWidth * fraction, 2.0);
                    if (s.WaterDepthMeters > 0.02)
                    {
                        wetCount++;
                        surfaceMin = Math.Min(surfaceMin, s.WaterSurfaceElevationMeters);
                        surfaceMax = Math.Max(surfaceMax, s.WaterSurfaceElevationMeters);
                    }
                }
                if (wetCount >= 4)
                {
                    Assert.IsTrue(surfaceMax - surfaceMin < 0.05,
                        $"同一横断面内水面不水平：高差 {surfaceMax - surfaceMin:F3} m");
                    coreSurfaceFlatnessChecks++;
                }
            }
        }

        Assert.IsTrue(coreTotal > 200, $"河道核心横断面样本过少：{coreTotal}");
        var coreWetFraction = coreWet / (double)coreTotal;
        Assert.IsTrue(coreWetFraction > 0.97, $"河道中心横断面出现断水：湿水比例 {coreWetFraction:0.000}");
        Assert.IsTrue(coreSurfaceFlatnessChecks >= 20, $"可用于横向水平校验的宽河段不足：{coreSurfaceFlatnessChecks}");

        var orders = widths.Keys.Where(k => widths[k].Count >= 30).OrderBy(k => k).ToList();
        Assert.IsTrue(orders.Count >= 3, $"应至少发育 3 级 Strahler 河道，实际：{string.Join(",", orders)}");
        var medianWidths = orders.Select(o => Median(widths[o])).ToList();
        var medianDischarges = orders.Select(o => Median(discharges[o])).ToList();
        for (var i = 1; i < orders.Count; i++)
        {
            Assert.IsTrue(medianWidths[i] > medianWidths[i - 1] * 1.02,
                $"河宽未随 Strahler 分级增长：{string.Join(", ", medianWidths.Select(v => v.ToString("0.00")))}");
            Assert.IsTrue(medianDischarges[i] > medianDischarges[i - 1] * 1.05,
                $"满槽流量未随 Strahler 分级增长：{string.Join(", ", medianDischarges.Select(v => v.ToString("0.000")))}");
        }
        Console.WriteLine($"METRIC river grading orders={string.Join(",", orders)} " +
                          $"medianW={string.Join(",", medianWidths.Select(v => v.ToString("0.00")))} " +
                          $"coreWetFraction={coreWetFraction:0.000}");
    }

    [TestMethod]
    public void MeanderingReachesAreSmoothAndNotLockedToGridAngles()
    {
        using var world = TerrainWorld.Create(new WorldSettings { Seed = 5, VoxelSizeMeters = 4 });
        var cos8Values = new List<double>();
        var stepLengths = new List<double>();
        for (var y = -16000.0; y <= 16000.0; y += 12.0)
        for (var x = -16000.0; x <= 16000.0; x += 12.0)
        {
            var c = world.SampleCoarseHydrology(x, y, 4.0);
            if (c.ChannelOrder >= 2 && c.ChannelWidthMeters >= 2.5 && c.ChannelInfluence > 0.9 && !c.IsLake)
            {
                var angle = Math.Atan2(c.FlowDirectionY, c.FlowDirectionX);
                cos8Values.Add(Math.Cos(8.0 * angle));
            }
        }

        Assert.IsTrue(cos8Values.Count > 300, $"用于河曲方向统计的样本不足：{cos8Values.Count}");
        var gridLockMetric = Math.Abs(cos8Values.Average());
        // 严格网格 45°/90° 方向锁定时 mean(cos 8θ) 接近 ±1；平滑弯曲河道的 8 重网格方向矩接近 0。
        Assert.IsTrue(gridLockMetric < 0.35, $"河道流向仍显著锁定在网格 45°/90° 方向：mean|cos8θ|={gridLockMetric:0.000}");
        Console.WriteLine($"METRIC meander gridLockMetric={gridLockMetric:0.000} samples={cos8Values.Count}");
    }

    [TestMethod]
    public void AlluvialFansAndDeltasProduceGrainSortedSedimentLobes()
    {
        using var world = TerrainWorld.Create(new WorldSettings { Seed = 5, VoxelSizeMeters = 16 });
        var fanGrains = new List<double>();
        var fineGrains = new List<double>();
        var seaLevel = world.Definition.Settings.SeaLevelMeters;

        for (var y = -32000.0; y < 32000.0; y += 64.0)
        for (var x = -32000.0; x < 32000.0; x += 64.0)
        {
            var c = world.SampleCoarseHydrology(x, y, 32.0);
            if (c.ElevationMeters <= seaLevel + 0.2 || c.SedimentDepositFraction < 0.5) continue;
            if (c.ProluviumFraction > 0.35) fanGrains.Add(c.DepositedGrainSizeMeters);
            else if (c.ProluviumFraction < 0.05) fineGrains.Add(c.DepositedGrainSizeMeters);
        }

        Assert.IsTrue(fanGrains.Count > 200, $"冲积扇粗粒洪积沉积单元过少：{fanGrains.Count}");
        Assert.IsTrue(fineGrains.Count > 100, $"细粒冲积/三角洲沉积单元过少：{fineGrains.Count}");
        var fanMedianGrain = Median(fanGrains);
        var fineMedianGrain = Median(fineGrains);
        Assert.IsTrue(fanMedianGrain > fineMedianGrain * 5.0,
            $"洪积扇粗粒应与细粒冲积/三角洲沉积显著分选：fan={fanMedianGrain * 1000:0.00} mm, fine={fineMedianGrain * 1000:0.00} mm");

        // 种子 5 已知入海河口位置（v0.17 固定种子回归点）：入海口附近应形成高出海平面的砂/粉砂三角洲沉积平原。
        var coastalBoxes = new[] { (-49267.0, 12061.0), (10637.0, 24093.0), (-22259.0, 26525.0) };
        var totalDeltaCells = 0;
        foreach (var (cx, cy) in coastalBoxes)
        {
            var deltaCells = 0;
            for (var y = cy - 600.0; y <= cy + 600.0; y += 16.0)
            for (var x = cx - 600.0; x <= cx + 600.0; x += 16.0)
            {
                var c = world.SampleCoarseHydrology(x, y, 16.0);
                if (c.ElevationMeters > seaLevel && c.ElevationMeters < seaLevel + 5.0 &&
                    c.SedimentDepositFraction > 0.5 && c.DepositedGrainSizeMeters < 0.003)
                    deltaCells++;
            }
            totalDeltaCells += deltaCells;
            Assert.IsTrue(deltaCells >= 10, $"河口 ({cx:0},{cy:0}) 未形成可识别的三角洲沉积陆面：单元数 {deltaCells}");
        }
        Assert.IsTrue(totalDeltaCells >= 60, $"三处河口三角洲沉积陆面总量不足：{totalDeltaCells}");

        Console.WriteLine($"METRIC sediment sorting fanGrainMedian={fanMedianGrain * 1000:0.00}mm " +
                          $"fineGrainMedian={fineMedianGrain * 1000:0.000}mm");
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        return values[values.Count / 2];
    }
}
