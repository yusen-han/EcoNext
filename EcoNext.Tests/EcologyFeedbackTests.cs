using EcoNext.Ecology;
using EcoNext.Environment;

namespace EcoNext.Tests;

[TestClass]
public sealed class EcologyFeedbackTests
{
    [TestMethod]
    public void FeedbackAggregatesTraitsAndAdjustsEnvironment()
    {
        var settings = new EcologySettings { EcologicalYears = 200, TimeStepYears = 10 };
        var simulator = new NicheSimulator(ExampleSpeciesPool.Create(), settings);
        var environment = MakeEnvironment(25, 5500, 16, 2200, 0.75);
        var grid = simulator.Simulate(0, 0, 1, 1, 16, (_, _) => environment);

        var feedback = grid.GetFeedback(0, 0);
        var sample = grid.GetCell(0, 0);
        Assert.IsTrue(sample.AbovegroundBiomassKgPerSquareMeter > 1);
        Assert.IsTrue(feedback.Coverage > 0);
        Assert.IsTrue(feedback.Albedo is > 0 and < 1);
        Assert.IsTrue(feedback.TranspirationMillimetersPerYear > 0);
        Assert.IsTrue(feedback.InterceptionFraction is > 0 and < 1);
        Assert.IsTrue(feedback.SurfaceRoughnessMeters > 0);
        Assert.IsTrue(feedback.RootCohesionKilopascals > 0);
        Assert.IsTrue(feedback.LitterKgPerSquareMeter > 0);
        Assert.AreEqual(sample.AbovegroundBiomassKgPerSquareMeter + feedback.LitterKgPerSquareMeter,
            feedback.FuelLoadKgPerSquareMeter, 1e-9);
        Assert.IsTrue(feedback.LitterfallKgPerSquareMeterPerYear > 0);
        Assert.IsTrue(feedback.OrganicMatterInputKgPerSquareMeterPerYear > 0);

        // 裸地（空物种列表）反馈为零量，耦合不改变环境。
        var bareGrid = new NicheSimulator(Array.Empty<PlantSpecies>()).Simulate(0, 0, 1, 1, 16, (_, _) => environment);
        var bare = bareGrid.GetFeedback(0, 0);
        Assert.AreEqual(VegetationFeedback.Empty, bare);
        var couplerSettings = new VegetationFeedbackSettings();
        Assert.AreEqual(environment with { WorldX = 0, WorldY = 0 },
            VegetationFeedbackCoupler.Apply(environment, bare, couplerSettings));

        // 植被反馈调整温度、土壤水、风、有机质与稳定性。
        var adjusted = VegetationFeedbackCoupler.Apply(environment, feedback, couplerSettings);
        Assert.AreEqual(environment.WorldX, adjusted.WorldX);
        Assert.AreNotEqual(environment.NearSurfaceTemperatureCelsius, adjusted.NearSurfaceTemperatureCelsius);
        Assert.IsTrue(adjusted.SoilMoisture <= environment.SoilMoisture);
        Assert.IsTrue(adjusted.WindSpeedMetersPerSecond < environment.WindSpeedMetersPerSecond);
        Assert.IsTrue(adjusted.WindExposure < environment.WindExposure);
        Assert.IsTrue(adjusted.OrganicMatterKgPerSquareMeter > environment.OrganicMatterKgPerSquareMeter);
        Assert.IsTrue(adjusted.CationExchangeCapacityCmolPerKilogram >
                      environment.CationExchangeCapacityCmolPerKilogram);
        Assert.IsTrue(adjusted.SurfaceStability > environment.SurfaceStability);
        Assert.IsTrue(adjusted.SoilDepthMeters > environment.SoilDepthMeters);
        Assert.IsTrue(adjusted.GrowingDegreeDays >= 0);

        // 死亡/凋落物分配守恒：凋落物不会凭空超过累计损失。
        Assert.IsTrue(feedback.LitterKgPerSquareMeter <= grid.CumulativeLossKgPerSquareMeter * 2 + 1e-6);
    }

    [TestMethod]
    public void FeedbackSettingsAndTraitsValidate()
    {
        var species = ExampleSpeciesPool.Create();
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new NicheSimulator(species, new EcologySettings { FireSpreadProbability = 2 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new NicheSimulator(species, new EcologySettings { FireSeverity = -0.1 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new NicheSimulator(species, new EcologySettings { LitterFallFraction = 1.5 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new NicheSimulator([new PlantSpeciesBuilder("bad", "bad", PlantFunctionalType.Tree)
                .Feedback(new SpeciesFeedbackTraits { Albedo = 2 }).Build()]));
    }

    [TestMethod]
    public void FireSpreadsAcrossFuelAndRecoversWhileConservingMass()
    {
        var species = ExampleSpeciesPool.Create();
        var baseSettings = new EcologySettings { EcologicalYears = 100, TimeStepYears = 10 };
        var fireSettings = new EcologySettings
        {
            EcologicalYears = 100,
            TimeStepYears = 10,
            FireIgnitionProbabilityPerYear = 0.02,
            FireSpreadProbability = 0.5,
            FireSeverity = 0.9
        };

        EnvironmentSample Dry(long x, long y) =>
            MakeEnvironment(28, 6000, 18, 500, 0.18 + 0.02 * (x % 2), clay: 0.25, depth: 2.2, nitrogen: 14,
                phosphorus: 5, wind: 6, slope: 3, stability: 0.9);

        var noFire = new NicheSimulator(species, baseSettings).Simulate(0, 0, 6, 6, 16, Dry);
        var withFire = new NicheSimulator(species, fireSettings).Simulate(0, 0, 6, 6, 16, Dry);
        var withFireAgain = new NicheSimulator(species, fireSettings).Simulate(0, 0, 6, 6, 16, Dry);

        // 相同输入确定性一致。
        for (long y = 0; y < 6; y++)
        for (long x = 0; x < 6; x++)
            Assert.AreEqual(withFire.GetCell(x, y), withFireAgain.GetCell(x, y));

        // 火灾消耗生物量并记录在干扰率中，火后仍有更新生物量。
        Assert.IsTrue(withFire.TotalBiomassKgPerSquareMeter < noFire.TotalBiomassKgPerSquareMeter);
        Assert.IsTrue(withFire.TotalBiomassKgPerSquareMeter > 0);
        var increasedDisturbance = false;
        for (long y = 0; y < 6; y++)
        for (long x = 0; x < 6; x++)
        {
            if (withFire.GetCell(x, y).DisturbanceRatePerYear > noFire.GetCell(x, y).DisturbanceRatePerYear + 1e-9)
                increasedDisturbance = true;
        }

        Assert.IsTrue(increasedDisturbance, "Fire events should be reflected in disturbance rate.");

        // 生物量收支仍守恒（生产 - 损失 = 最终生物量）。
        var finalBiomass = withFire.TotalBiomassKgPerSquareMeter;
        var budget = withFire.CumulativeProductionKgPerSquareMeter - withFire.CumulativeLossKgPerSquareMeter;
        Assert.AreEqual(finalBiomass, budget, 1e-5 * Math.Max(1, finalBiomass));

        // 关闭火灾（默认）时结果与基础配置一致，凋落物仍积累。
        var defaultFire = new NicheSimulator(species, baseSettings).Simulate(0, 0, 6, 6, 16, Dry);
        Assert.AreEqual(noFire.TotalBiomassKgPerSquareMeter, defaultFire.TotalBiomassKgPerSquareMeter);
        Assert.IsTrue(noFire.TotalLitterKgPerSquareMeter > 0);
        Assert.IsTrue(noFire.GetFeedback(0, 0).FuelLoadKgPerSquareMeter >
                      noFire.GetCell(0, 0).AbovegroundBiomassKgPerSquareMeter);
    }

    [TestMethod]
    public void CoupledLoopStartsUncoupledConvergesAndIsDeterministic()
    {
        var worldSettings = new WorldSettings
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
        using var world = TerrainWorld.Create(worldSettings);
        var vegetation = world.SetVegetation(ExampleSpeciesPool.Create(),
            new EcologySettings { EcologicalYears = 60, TimeStepYears = 10 });
        var coupling = new VegetationFeedbackSettings();

        var uncoupled = vegetation.GetRegionGrid(0, 0);
        var single = vegetation.GetCoupledGrid(0, 0, coupling, maxRounds: 1);
        Assert.AreEqual(1, single.Rounds);
        Assert.IsFalse(single.Converged);
        for (long y = 0; y < uncoupled.Height; y++)
        for (long x = 0; x < uncoupled.Width; x++)
            Assert.AreEqual(uncoupled.GetCell(x, y), single.Grid.GetCell(x, y),
                $"First coupled round must equal uncoupled v0.8 output at ({x},{y}).");

        var coupled = vegetation.GetCoupledGrid(0, 0, coupling, maxRounds: 3, tolerance: 0.05);
        Assert.IsTrue(coupled.Rounds is >= 1 and <= 3);
        Assert.IsTrue(coupled.RelativeChange >= 0 && double.IsFinite(coupled.RelativeChange));

        // 改变反馈配置会产生不同的耦合结果（按完整键缓存）。
        var strong = new VegetationFeedbackSettings
        {
            SoilWaterConsumptionScale = 2.0,
            CanopyWindAttenuation = 0.8
        };
        var strongCoupled = vegetation.GetCoupledGrid(0, 0, strong, maxRounds: 2, tolerance: 0.01);
        Assert.AreEqual(2, strongCoupled.Rounds);
        Assert.AreNotEqual(coupled.RelativeChange, strongCoupled.RelativeChange);

        // 同一配置重算一致；单点查询与网格查询一致。
        var before = vegetation.SampleCoupled(8, 8, strong, maxRounds: 2, tolerance: 0.01);
        vegetation.ClearCache();
        var after = vegetation.SampleCoupled(8, 8, strong, maxRounds: 2, tolerance: 0.01);
        Assert.AreEqual(before, after);
        Assert.AreEqual(strongCoupled.Grid.GetFeedback(0, 0), before.Feedback);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            vegetation.GetCoupledGrid(0, 0, coupling, maxRounds: 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            vegetation.GetCoupledGrid(0, 0, coupling, tolerance: -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            vegetation.GetCoupledGrid(0, 0, new VegetationFeedbackSettings { SoilWaterConsumptionScale = -1 }));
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
