using EcoNext.Ecology;
using EcoNext.Environment;
using EcoNext.Processes;

namespace EcoNext.Tests;

[TestClass]
public sealed class EcologyTests
{
    [TestMethod]
    public void ExampleSpeciesPoolEmergesStructureAlongClimateAndMoistureGradients()
    {
        var simulator = new NicheSimulator(ExampleSpeciesPool.Create(),
            new EcologySettings { EcologicalYears = 500, TimeStepYears = 10 });
        var environments = new Dictionary<(long, long), EnvironmentSample>
        {
            [(0, 0)] = MakeEnvironment(27, 6500, 18, 2800, 0.8),
            [(1, 0)] = MakeEnvironment(12, 2200, -5, 1100, 0.62),
            [(2, 0)] = MakeEnvironment(1, 800, -25, 700, 0.55),
            [(3, 0)] = MakeEnvironment(-6, 200, -35, 300, 0.65),
            [(4, 0)] = MakeEnvironment(26, 4600, 8, 80, 0.12, clay: 0.18, depth: 0.3, nitrogen: 2.5, phosphorus: 0.8,
                ph: 8.1, sal: 8, wind: 6, slope: 8, stability: 0.85)
        };
        var grid = simulator.Simulate(0, 0, 5, 1, 16, (x, y) => environments[(x, y)]);

        var tropical = grid.GetCell(0, 0);
        Assert.AreEqual("evergreen-broadleaf", tropical.DominantSpeciesId);
        Assert.IsTrue(tropical.TreeShare > 0.8, $"Tropical wet climate should be tree dominated, got {tropical.TreeShare}.");
        Assert.IsTrue(tropical.LeafAreaIndex > 3.0, $"Tropical forest should have high LAI, got {tropical.LeafAreaIndex}.");
        Assert.IsTrue(tropical.AbovegroundBiomassKgPerSquareMeter > 15);
        Assert.IsTrue(tropical.SpeciesRichness >= 2, "Tropical forest should support an understory layer (multi-layer canopy).");

        var temperate = grid.GetCell(1, 0);
        Assert.AreEqual("deciduous-broadleaf", temperate.DominantSpeciesId);
        Assert.IsTrue(temperate.TreeShare > 0.7);
        Assert.IsTrue(temperate.AbovegroundBiomassKgPerSquareMeter > 10);

        var cold = grid.GetCell(2, 0);
        Assert.IsTrue(cold.TreeShare > 0.5, "Cold temperate/boreal climate should support conifers.");

        var tundra = grid.GetCell(3, 0);
        Assert.IsTrue(tundra.TreeShare < 0.05, $"Trees must fail in tundra, got tree share {tundra.TreeShare}.");
        Assert.IsTrue(tundra.DominantSpeciesIndex >= 0 && grid.SpeciesIds[tundra.DominantSpeciesIndex] != "cold-conifer");
        Assert.IsTrue(tundra.ShrubShare + tundra.MossShare + tundra.LichenShare > 0.8);
        Assert.IsTrue(tundra.CanopyHeightMeters < 3);
        Assert.IsTrue(tundra.SpeciesRichness >= 1);

        var arid = grid.GetCell(4, 0);
        Assert.IsTrue(arid.TreeShare < 0.05, "Arid environment should not support closed forest.");
        Assert.IsTrue(arid.TotalCoverage < 0.55 || arid.LeafAreaIndex < 1.0,
            $"Arid vegetation should be sparse, got cover {arid.TotalCoverage}, LAI {arid.LeafAreaIndex}.");
        Assert.IsTrue(arid.AbovegroundBiomassKgPerSquareMeter < tropical.AbovegroundBiomassKgPerSquareMeter * 0.2);

        // 非空模拟区域外访问应抛异常。
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => grid.GetCell(99, 0));
    }

    [TestMethod]
    public void ChangingSpeciesPoolChangesEmergentComposition()
    {
        var environment = MakeEnvironment(27, 6500, 18, 2800, 0.8);
        EnvironmentSample Sampler(long x, long y) => environment;
        var settings = new EcologySettings { EcologicalYears = 400, TimeStepYears = 10 };

        var full = new NicheSimulator(ExampleSpeciesPool.Create(), settings);
        var fullGrid = full.Simulate(0, 0, 1, 1, 16, Sampler);
        Assert.AreEqual("evergreen-broadleaf", fullGrid.GetCell(0, 0).DominantSpeciesId);

        // 替换为耐寒针叶乔木 + 苔藓/地衣的物种池：同一环境由性状决定结果改变，而非固定映射。
        var coldPool = ExampleSpeciesPool.Create()
            .Where(species => species.Id is "cold-conifer" or "tundra-moss" or "tundra-lichen")
            .ToArray();
        var coldSimulator = new NicheSimulator(coldPool, settings);
        var coldGrid = coldSimulator.Simulate(0, 0, 1, 1, 16, Sampler);
        Assert.AreNotEqual("evergreen-broadleaf", coldGrid.GetCell(0, 0).DominantSpeciesId);
        Assert.IsTrue(coldGrid.GetCell(0, 0).AbovegroundBiomassKgPerSquareMeter <
                      fullGrid.GetCell(0, 0).AbovegroundBiomassKgPerSquareMeter * 0.2,
            "Cold-adapted pool should not form forest in a tropical environment.");
        Assert.AreNotEqual(full.SpeciesFingerprint, coldSimulator.SpeciesFingerprint);

        // 改变性状参数（最适温度）同样改变结果与指纹：同一耐寒物种池中把针叶乔木的最适温度移向高温。
        var shifted = coldPool
            .Select(species => species.Id == "cold-conifer"
                ? new PlantSpeciesBuilder(species.Id, species.Name, species.FunctionalType)
                    .Lifespan(species.LifespanYears).Height(species.MaxHeightMeters).CrownRadius(species.MaxCrownRadiusMeters)
                    .MatureBiomass(species.MatureBiomassKgPerSquareMeter).LeafAreaIndex(species.MaxLeafAreaIndex)
                    .SpecificLeafArea(species.SpecificLeafAreaSquareMetersPerKilogram).RootingDepth(species.RootingDepthMeters)
                    .GrowthRate(species.GrowthRatePerYear).Fecundity(species.FecundityPerYear)
                    .DispersalDistance(species.DispersalDistanceMeters).ShadeTolerance(species.ShadeTolerance)
                    .FireResistance(species.FireResistance).DisturbanceTolerance(species.DisturbanceTolerance)
                    .Fitness(new SpeciesFitnessProfile
                    {
                        Temperature = FitnessCurve.Gaussian(5, 27, 40),
                        GrowingDegreeDays = FitnessCurve.Gaussian(2000, 6000, 10000),
                        MinimumTemperature = FitnessCurve.Gaussian(-5, 15, 30),
                        Precipitation = FitnessCurve.Gaussian(1000, 2500, 5000),
                        SoilMoisture = FitnessCurve.Gaussian(0.4, 0.78, 1.0),
                        Light = FitnessCurve.Gaussian(0.1, 0.45, 1.0),
                        SoilDepth = FitnessCurve.Gaussian(0.7, 3, 20),
                        SoilTexture = FitnessCurve.Gaussian(0.05, 0.35, 0.85),
                        Nitrogen = FitnessCurve.Gaussian(6, 22, 60),
                        Phosphorus = FitnessCurve.Gaussian(1.5, 8, 40),
                        Potassium = FitnessCurve.Gaussian(20, 120, 400),
                        SoilPh = FitnessCurve.Gaussian(4.3, 6.0, 7.6),
                        Salinity = FitnessCurve.Gaussian(0, 1, 4),
                        Slope = FitnessCurve.Gaussian(0, 8, 34),
                        SurfaceStability = FitnessCurve.Gaussian(0.25, 0.9, 1.0),
                        WindExposure = FitnessCurve.Gaussian(0, 5, 16)
                    })
                    .Build()
                : species)
            .ToArray();
        var shiftedSimulator = new NicheSimulator(shifted, settings);
        var shiftedGrid = shiftedSimulator.Simulate(0, 0, 1, 1, 16, Sampler);
        Assert.AreEqual("cold-conifer", shiftedGrid.GetCell(0, 0).DominantSpeciesId);
        Assert.IsTrue(shiftedGrid.GetCell(0, 0).AbovegroundBiomassKgPerSquareMeter >
                      coldGrid.GetCell(0, 0).AbovegroundBiomassKgPerSquareMeter + 1,
            "Warm-shifted conifer should establish forest where the cold-adapted pool could not.");
        Assert.AreNotEqual(coldSimulator.SpeciesFingerprint, shiftedSimulator.SpeciesFingerprint);
    }

    [TestMethod]
    public void EmptySpeciesListYieldsBareGround()
    {
        var simulator = new NicheSimulator(Array.Empty<PlantSpecies>());
        var grid = simulator.Simulate(0, 0, 3, 2, 16, (_, _) => MakeEnvironment(20, 3000, 5, 1200, 0.6));
        Assert.AreEqual(0, grid.SpeciesCount);
        for (long x = 0; x < 3; x++)
        for (long y = 0; y < 2; y++)
        {
            var cell = grid.GetCell(x, y);
            Assert.AreEqual(0, cell.TotalCoverage);
            Assert.AreEqual(0, cell.LeafAreaIndex);
            Assert.AreEqual(0, cell.AbovegroundBiomassKgPerSquareMeter);
            Assert.AreEqual(0, cell.SpeciesRichness);
            Assert.AreEqual(-1, cell.DominantSpeciesIndex);
            Assert.IsNull(cell.DominantSpeciesId);
        }

        Assert.AreEqual(0, grid.TotalBiomassKgPerSquareMeter);
        Assert.AreEqual(0, grid.CumulativeProductionKgPerSquareMeter);
        Assert.AreEqual(0, grid.CumulativeLossKgPerSquareMeter);
    }

    [TestMethod]
    public void BiomassCarbonAndProductionBudgetsConserveMass()
    {
        var simulator = new NicheSimulator(ExampleSpeciesPool.Create(),
            new EcologySettings { EcologicalYears = 300, TimeStepYears = 10 });
        var grid = simulator.Simulate(0, 0, 4, 3, 16, (x, y) =>
            MakeEnvironment(24 - x * 9, 5500 - x * 1400, 14 - x * 12, 2200 - x * 550, 0.75 - x * 0.14,
                depth: 2.0 - x * 0.4, nitrogen: 16 - x * 3, phosphorus: 5 - x, sal: 0.4 + x * 1.5, wind: 3 + y * 2,
                slope: 3 + y * 6, stability: 0.92 - y * 0.12));
        var finalBiomass = grid.TotalBiomassKgPerSquareMeter;
        Assert.IsTrue(finalBiomass > 0);
        var budget = grid.CumulativeProductionKgPerSquareMeter - grid.CumulativeLossKgPerSquareMeter;
        Assert.AreEqual(finalBiomass, budget, 1e-5 * Math.Max(1, finalBiomass));
        Assert.AreEqual(finalBiomass * 0.47, grid.TotalCarbonKgPerSquareMeter, 1e-9);
        Assert.IsTrue(grid.CumulativeProductionKgPerSquareMeter >= 0);
        Assert.IsTrue(grid.CumulativeLossKgPerSquareMeter >= 0);
        double speciesSum = 0;
        for (var x = 0; x < 4; x++)
        for (var y = 0; y < 3; y++)
        {
            var cell = grid.GetCell(x, y);
            Assert.IsTrue(double.IsFinite(cell.AbovegroundBiomassKgPerSquareMeter));
            Assert.IsTrue(cell.TotalCoverage >= 0 && cell.TotalCoverage <= 1 + 1e-6);
            Assert.IsTrue(cell.LeafAreaIndex >= 0);
            Assert.IsTrue(cell.TreeShare + cell.ShrubShare + cell.HerbShare + cell.GrassShare + cell.MossShare +
                        cell.LichenShare <= 1.0001);
            Assert.AreEqual(cell.AbovegroundBiomassKgPerSquareMeter * 0.47, cell.CarbonKgPerSquareMeter, 1e-9);
            var sum = 0.0;
            for (var s = 0; s < grid.SpeciesCount; s++) sum += grid.GetSpeciesBiomass(x, y, s);
            Assert.AreEqual(cell.AbovegroundBiomassKgPerSquareMeter, sum, 1e-6);
            speciesSum += sum;
        }

        Assert.AreEqual(finalBiomass, speciesSum, 1e-6 * Math.Max(1, finalBiomass));
    }

    [TestMethod]
    public void SimulatorIsDeterministic()
    {
        var settings = new EcologySettings { EcologicalYears = 250, TimeStepYears = 10 };
        var species = ExampleSpeciesPool.Create();
        var first = new NicheSimulator(species, settings).Simulate(0, 0, 4, 4, 16, (x, y) =>
            MakeEnvironment(26 - x * 8, 6000 - x * 1500, 15 - x * 12, 2400 - x * 600, 0.75 - x * 0.15,
                wind: 3 + y, slope: 3 + y * 4, stability: 0.9 - y * 0.1));
        var second = new NicheSimulator(species, settings).Simulate(0, 0, 4, 4, 16, (x, y) =>
            MakeEnvironment(26 - x * 8, 6000 - x * 1500, 15 - x * 12, 2400 - x * 600, 0.75 - x * 0.15,
                wind: 3 + y, slope: 3 + y * 4, stability: 0.9 - y * 0.1));
        Assert.AreEqual(first.SpeciesFingerprint, second.SpeciesFingerprint);
        Assert.AreEqual(first.CumulativeProductionKgPerSquareMeter, second.CumulativeProductionKgPerSquareMeter);
        for (long x = 0; x < 4; x++)
        for (long y = 0; y < 4; y++)
        {
            var a = first.GetCell(x, y);
            var b = second.GetCell(x, y);
            Assert.AreEqual(a, b);
            for (var s = 0; s < first.SpeciesCount; s++)
                Assert.AreEqual(first.GetSpeciesBiomass(x, y, s), second.GetSpeciesBiomass(x, y, s));
        }
    }

    [TestMethod]
    public void VegetationWorldCachesInvalidatesAndIsPrecisionIndependent()
    {
        var fast = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 512,
            RegionHaloMeters = 128,
            MinimumElevationMeters = -512,
            MaximumElevationMeters = 1024,
            GeologicalTimeYears = 10_000,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1
        };
        var settings = new EcologySettings { EcologicalYears = 160, TimeStepYears = 10 };
        var species = ExampleSpeciesPool.Create();
        using var world = TerrainWorld.Create(fast);
        Assert.IsNull(world.Vegetation);
        var bare = world.SampleVegetation(0, 0);
        Assert.AreEqual(0, bare.AbovegroundBiomassKgPerSquareMeter);
        Assert.AreEqual(-1, bare.DominantSpeciesIndex);

        var vegetation = world.SetVegetation(species, settings);
        Assert.AreSame(vegetation, world.Vegetation);
        var fingerprint = vegetation.SpeciesFingerprint;
        var samples = new List<(double X, double Y, VegetationSample Sample)>();
        for (var i = 0; i < 6; i++)
        {
            var x = (i % 3) * 120.0 - 120;
            var y = (i / 3) * 120.0 - 120;
            samples.Add((x, y, world.SampleVegetation(x, y)));
        }

        // 清缓存重算一致。
        world.ClearVolatileCaches();
        for (var i = 0; i < samples.Count; i++)
            Assert.AreEqual(samples[i].Sample, world.SampleVegetation(samples[i].X, samples[i].Y));

        // 生态单元坐标查询与中心世界坐标一致。
        var cellX = world.EcoCells.WorldToCellX(samples[0].X);
        var cellY = world.EcoCells.WorldToCellY(samples[0].Y);
        var byCell = world.SampleVegetationCell(cellX, cellY);
        var direct = world.SampleVegetation(world.EcoCells.CellCenterWorldX(cellX), world.EcoCells.CellCenterWorldY(cellY));
        Assert.AreEqual(direct, byCell);

        // 更换物种列表使缓存指纹与结果失效。
        var subset = species.Take(2).ToArray();
        var changed = world.SetVegetation(subset, settings);
        Assert.AreNotEqual(fingerprint, changed.SpeciesFingerprint);
        Assert.AreNotEqual(species.Count, changed.Species.Count);
        var changedSample = world.SampleVegetation(samples[0].X, samples[0].Y);
        Assert.IsTrue(changedSample.SpeciesRichness <= 2);

        // 0.5 m 与 4 m 体素精度下植被模拟（固定 16 m 生态模拟网格）宏观一致。
        using var coarse = TerrainWorld.Create(fast with { VoxelSizeMeters = 4 });
        using var fine = TerrainWorld.Create(fast with { VoxelSizeMeters = 0.5 });
        coarse.SetVegetation(species, settings);
        fine.SetVegetation(species, settings);
        for (var i = 0; i < 3; i++)
        {
            var x = i * 128.0 - 128;
            var y = 64.0 - i * 64;
            var a = coarse.SampleVegetation(x, y);
            var b = fine.SampleVegetation(x, y);
            Assert.AreEqual(a.TotalCoverage, b.TotalCoverage, 0.05);
            Assert.AreEqual(a.LeafAreaIndex, b.LeafAreaIndex, 0.2);
            Assert.AreEqual(a.DominantSpeciesIndex, b.DominantSpeciesIndex);
        }
    }

    [TestMethod]
    public void FitnessCurveBuilderAndValidation()
    {
        var linear = FitnessCurve.Linear(0, 10, 20);
        Assert.AreEqual(0, linear.Evaluate(0));
        Assert.AreEqual(0.5, linear.Evaluate(5), 1e-12);
        Assert.AreEqual(1, linear.Evaluate(10), 1e-12);
        Assert.AreEqual(0.5, linear.Evaluate(15), 1e-12);
        Assert.AreEqual(0, linear.Evaluate(25));
        var gaussian = FitnessCurve.Gaussian(0, 10, 20);
        Assert.AreEqual(1, gaussian.Evaluate(10), 1e-12);
        Assert.IsTrue(gaussian.Evaluate(5) > gaussian.Evaluate(1));
        Assert.AreEqual(0, gaussian.Evaluate(-1));
        Assert.AreEqual(1, FitnessCurve.Unconstrained.Evaluate(-999));
        Assert.ThrowsExactly<ArgumentException>(() => FitnessCurve.Gaussian(10, 5, 20));

        // 自定义 IFitnessFunction。
        var custom = new ThresholdFitness(0.5);
        var profile = new SpeciesFitnessProfile { Light = custom, Temperature = FitnessCurve.Gaussian(0, 20, 40) };
        var species = new PlantSpeciesBuilder("custom", "自定义", PlantFunctionalType.Herb)
            .Lifespan(10).Height(1).CrownRadius(0.2).MatureBiomass(1).LeafAreaIndex(2)
            .SpecificLeafArea(20).RootingDepth(0.5).GrowthRate(0.2).Fecundity(0.1).DispersalDistance(10)
            .ShadeTolerance(0.5).FireResistance(0.1).DisturbanceTolerance(0.1)
            .Fitness(profile).Build();
        Assert.AreEqual(0, custom.Evaluate(0.4));
        Assert.AreEqual(1, custom.Evaluate(0.7));
        Assert.ThrowsExactly<ArgumentException>(() => new NicheSimulator([species, species]));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new NicheSimulator([species], new EcologySettings { EcologicalYears = 0 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new PlantSpeciesBuilder("bad", "bad", PlantFunctionalType.Tree).Lifespan(0).Build());
    }

    private sealed class ThresholdFitness(double threshold) : IFitnessFunction
    {
        public double Evaluate(double value) => value >= threshold ? 1 : 0;
    }

    private static EnvironmentSample MakeEnvironment(double temperature, double gdd, double minTemperature,
        double precipitation, double moisture, double clay = 0.3, double depth = 2.0, double nitrogen = 12,
        double phosphorus = 4, double potassium = 80, double ph = 6.2, double sal = 0.5, double waterTable = 3,
        double light = 0.8, double wind = 4, double slope = 5, double stability = 0.9)
    {
        return new EnvironmentSample(
            0, 0, 100, depth, 0.3, 0.4, clay, 1300, 20, nitrogen, phosphorus, potassium, ph, 20, sal, moisture,
            0.1, 0.3, 0.45, waterTable, 0.6, temperature, gdd, 200, minTemperature, light, wind, wind, slope,
            stability, 0.5, 0.01, 0.005, 0.005, precipitation, 0, 0);
    }
}
