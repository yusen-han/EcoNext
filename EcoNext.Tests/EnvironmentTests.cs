using EcoNext.Environment;
using EcoNext.Processes;

namespace EcoNext.Tests;

[TestClass]
public sealed class EnvironmentTests
{
    [TestMethod]
    public void SoilPhysicsFactorsAreContinuousAndMonotonic()
    {
        var coarse = EnvironmentPhysics.SoilTexture(0.02, 0.2);
        var fine = EnvironmentPhysics.SoilTexture(0.0005, 0.8);
        Assert.AreEqual(1.0, coarse.Sand + coarse.Silt + coarse.Clay, 1e-9);
        Assert.AreEqual(1.0, fine.Sand + fine.Silt + fine.Clay, 1e-9);
        Assert.IsTrue(coarse.Sand > fine.Sand);
        Assert.IsTrue(fine.Clay > coarse.Clay);
        Assert.IsTrue(EnvironmentPhysics.SoilTexture(0.001, 0.8).Clay > EnvironmentPhysics.SoilTexture(0.001, 0.1).Clay);

        var dense = EnvironmentPhysics.BulkDensityKgPerCubicMeter(0.1, 0);
        var porous = EnvironmentPhysics.BulkDensityKgPerCubicMeter(0.4, 35);
        Assert.IsTrue(dense > porous);
        Assert.IsTrue(EnvironmentPhysics.Porosity(porous) > EnvironmentPhysics.Porosity(dense));

        var sandy = EnvironmentPhysics.WaterRetention(0.05, 0.2, 0.45);
        var clayey = EnvironmentPhysics.WaterRetention(0.55, 0.3, 0.5);
        Assert.IsTrue(sandy.WiltingPoint < sandy.FieldCapacity && sandy.FieldCapacity <= sandy.Saturation);
        Assert.IsTrue(clayey.WiltingPoint < clayey.FieldCapacity && clayey.FieldCapacity <= clayey.Saturation);
        Assert.IsTrue(clayey.WiltingPoint > sandy.WiltingPoint && clayey.FieldCapacity > sandy.FieldCapacity);

        var wetPh = EnvironmentPhysics.SoilPh(1.5, 0.4, 0.6, 0.1);
        var aridPh = EnvironmentPhysics.SoilPh(0.1, 1.5, 0.2, 0.1);
        Assert.IsTrue(wetPh < aridPh, "Leaching should acidify relative to arid conditions.");
        Assert.IsTrue(wetPh >= 4.5 && aridPh <= 9);

        Assert.IsTrue(EnvironmentPhysics.CationExchangeCapacity(0.4, 30) > EnvironmentPhysics.CationExchangeCapacity(0.1, 5));
        Assert.IsTrue(EnvironmentPhysics.TotalNitrogen(30, 15) > EnvironmentPhysics.TotalNitrogen(5, 15));
        Assert.IsTrue(EnvironmentPhysics.AvailablePhosphorus(30, 0.6, 6) > EnvironmentPhysics.AvailablePhosphorus(5, 0.2, 7));
        Assert.IsTrue(EnvironmentPhysics.AvailablePotassium(0.4, 0.6) > EnvironmentPhysics.AvailablePotassium(0.1, 0.2));
        Assert.IsTrue(EnvironmentPhysics.SoilDepthMeters(1.2, 0.4, 0.5, 0.05, 0.3) >
                      EnvironmentPhysics.SoilDepthMeters(0.2, 1.2, 0.5, 0.05, 0.3));
        Assert.IsTrue(EnvironmentPhysics.DrainageIndex(0.2, 0.01, 0.2) > EnvironmentPhysics.DrainageIndex(4, 0.2, 0.8));
    }

    [TestMethod]
    public void SaltAndNutrientBudgetsConserveMass()
    {
        var arid = EnvironmentPhysics.SaltBudget(0.1, 1.5, 0.2, 5, 0.4, 0.5);
        var wet = EnvironmentPhysics.SaltBudget(1.2, 0.4, 0.2, 5, 0.4, 3.0);
        Assert.IsTrue(arid.Input > 0 && wet.Input > 0);
        Assert.IsTrue(arid.Leaching >= 0 && wet.Leaching >= 0);
        Assert.AreEqual(arid.Input - arid.Leaching, arid.StorageChange, 1e-12);
        Assert.AreEqual(wet.Input - wet.Leaching, wet.StorageChange, 1e-12);
        Assert.IsTrue(arid.StorageChange > wet.StorageChange, "Arid climates accumulate more salt.");
        Assert.IsTrue(arid.Leaching < wet.Leaching);

        var coastal = EnvironmentPhysics.SaltBudget(0.1, 1.5, 0.9, 8, 0.4, 0.5);
        Assert.IsTrue(coastal.MarineSpray > arid.MarineSpray && coastal.Input > arid.Input);
        var drySoil = EnvironmentPhysics.SaltBudget(0.1, 1.5, 0.2, 5, 0.4, 4.0);
        Assert.IsTrue(arid.CapillaryRise > drySoil.CapillaryRise, "Shallow water table enhances capillary rise in arid climates.");

        var salineArid = EnvironmentPhysics.SalinityFromBudget(arid, 0.1, 1.5, 0.06);
        var salineWet = EnvironmentPhysics.SalinityFromBudget(wet, 1.2, 0.4, 0.75);
        Assert.IsTrue(salineArid > salineWet);

        var nitrogen = EnvironmentPhysics.NitrogenBudget(1.2, 18, 30, 0.6);
        Assert.IsTrue(nitrogen.Input > 0 && nitrogen.Leaching >= 0 && nitrogen.Denitrification >= 0);
        Assert.AreEqual(nitrogen.Input - nitrogen.Leaching - nitrogen.Denitrification, nitrogen.StorageChange, 1e-12);
        var aridNitrogen = EnvironmentPhysics.NitrogenBudget(0.1, 18, 5, 0.1);
        Assert.IsTrue(nitrogen.Fixation > aridNitrogen.Fixation);
    }

    [TestMethod]
    public void MicroclimateFactorsRespondToTemperatureSolarWindAndSlope()
    {
        Assert.IsTrue(EnvironmentPhysics.NearSurfaceTemperature(20, 0.9) > EnvironmentPhysics.NearSurfaceTemperature(20, 0.1));
        Assert.IsTrue(EnvironmentPhysics.GrowingDegreeDays(20) > EnvironmentPhysics.GrowingDegreeDays(10));
        Assert.AreEqual(0, EnvironmentPhysics.GrowingDegreeDays(2));
        Assert.IsTrue(EnvironmentPhysics.FrostFreeDays(20, 12) > EnvironmentPhysics.FrostFreeDays(0, 12));
        Assert.AreEqual(0, EnvironmentPhysics.FrostFreeDays(-30, 12));
        Assert.AreEqual(365, EnvironmentPhysics.FrostFreeDays(30, 12), 1e-9);
        Assert.IsTrue(EnvironmentPhysics.MinimumTemperature(10, 15) < 10);
        Assert.IsTrue(EnvironmentPhysics.SeasonalAmplitude(0.1, 1.5) > EnvironmentPhysics.SeasonalAmplitude(1.2, 0.4));

        var sunny = EnvironmentPhysics.SolarIllumination(0.5, 1, 1);
        var shady = EnvironmentPhysics.SolarIllumination(0.5, -1, 1);
        var shadowed = EnvironmentPhysics.SolarIllumination(0.5, 1, 0.2);
        Assert.IsTrue(sunny > shady);
        Assert.IsTrue(shadowed < sunny);
        Assert.IsTrue(sunny >= 0 && sunny <= 1);

        Assert.IsTrue(EnvironmentPhysics.WindExposure(8, 0.9) > EnvironmentPhysics.WindExposure(8, 0.2));
        Assert.IsTrue(EnvironmentPhysics.WindExposure(12, 0.5) > EnvironmentPhysics.WindExposure(4, 0.5));
        var flatStable = EnvironmentPhysics.SurfaceStability(0.05, 0.6, 0.5);
        var steepUnstable = EnvironmentPhysics.SurfaceStability(0.7, 0.6, 0.5);
        Assert.IsTrue(flatStable > steepUnstable);
        Assert.IsTrue(EnvironmentPhysics.SurfaceStability(0.5, 0.6, 0.9) > EnvironmentPhysics.SurfaceStability(0.5, 0.6, 0.1));
    }

    [TestMethod]
    public void EnvironmentSamplesAreFiniteConsistentAndPrecisionIndependent()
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
        using var world = TerrainWorld.Create(fast);
        var pipeline = TerrainPipeline.CreateDefault();
        Assert.IsTrue(pipeline.RegionScaleProcesses.Any(process => process is EnvironmentProcess));
        Assert.AreEqual(4, world.EcoCells.CellSizeMeters, 1e-9);
        Assert.AreEqual(-1, world.EcoCells.WorldToCellX(-1));
        Assert.AreEqual(0, world.EcoCells.WorldToCellX(3.9));
        Assert.AreEqual(1, world.EcoCells.WorldToCellX(4.0));

        var land = 0;
        for (var i = 0; i < 24; i++)
        {
            var wx = (i % 6) * 180.0 - 300;
            var wy = (i / 6) * 180.0 - 300;
            var env = world.SampleEnvironment(wx, wy);
            AssertEnvironmentFinite(env);
            Assert.AreEqual(1.0, env.SandFraction + env.SiltFraction + env.ClayFraction, 1e-6);
            Assert.IsTrue(env.WiltingPoint <= env.FieldCapacity + 1e-6);
            Assert.IsTrue(env.FieldCapacity <= env.SaturationMoisture + 1e-6);
            Assert.IsTrue(env.FrostFreeDays >= 0 && env.FrostFreeDays <= 365);
            Assert.IsTrue(env.SolarIllumination >= 0 && env.SolarIllumination <= 1);
            Assert.IsTrue(env.SurfaceStability >= 0 && env.SurfaceStability <= 1);
            Assert.IsTrue(env.GrowingDegreeDays >= 0);
            Assert.IsTrue(env.SoilSalinityDecisiemensPerMeter >= 0);
            Assert.IsTrue(env.DrainageIndex >= 0 && env.DrainageIndex <= 1);
            var saltChange = env.SaltStorageChangeRate;
            Assert.AreEqual(env.SaltInputRate - env.SaltLeachingRate, saltChange, 1e-5);
            if (env.ElevationMeters > 1) land++;

            var cellX = world.EcoCells.WorldToCellX(wx);
            var cellY = world.EcoCells.WorldToCellY(wy);
            var cell = world.SampleEnvironmentCell(cellX, cellY);
            var direct = world.SampleEnvironment(world.EcoCells.CellCenterWorldX(cellX), world.EcoCells.CellCenterWorldY(cellY));
            Assert.AreEqual(direct.NearSurfaceTemperatureCelsius, cell.NearSurfaceTemperatureCelsius, 1e-9);
            Assert.AreEqual(direct.SoilPh, cell.SoilPh, 1e-9);
        }

        Assert.IsTrue(land > 0, "Expected land environment samples.");

        // 0.5 m 与 4 m 精度世界在相同世界坐标的环境因子一致（环境场与体素精度解耦）。
        using var coarse = TerrainWorld.Create(fast with { VoxelSizeMeters = 4 });
        using var fine = TerrainWorld.Create(fast with { VoxelSizeMeters = 0.5 });
        for (var i = 0; i < 6; i++)
        {
            var wx = i * 64.0;
            var wy = (i % 3) * 64.0;
            var a = coarse.SampleEnvironment(wx, wy);
            var b = fine.SampleEnvironment(wx, wy);
            Assert.AreEqual(a.NearSurfaceTemperatureCelsius, b.NearSurfaceTemperatureCelsius, 1e-5);
            Assert.AreEqual(a.SoilPh, b.SoilPh, 1e-5);
            Assert.AreEqual(a.SoilMoisture, b.SoilMoisture, 1e-5);
            Assert.AreEqual(a.SolarIllumination, b.SolarIllumination, 1e-5);
            Assert.AreEqual(a.ClayFraction, b.ClayFraction, 1e-5);
        }
    }

    private static void AssertEnvironmentFinite(EnvironmentSample env)
    {
        var values = new[]
        {
            env.ElevationMeters, env.SoilDepthMeters, env.SandFraction, env.SiltFraction, env.ClayFraction,
            env.BulkDensityKgPerCubicMeter, env.OrganicMatterKgPerSquareMeter, env.TotalNitrogenGramsPerKilogram,
            env.AvailablePhosphorusMilligramsPerKilogram, env.AvailablePotassiumMilligramsPerKilogram, env.SoilPh,
            env.CationExchangeCapacityCmolPerKilogram, env.SoilSalinityDecisiemensPerMeter, env.SoilMoisture,
            env.WiltingPoint, env.FieldCapacity, env.SaturationMoisture, env.WaterTableDepthMeters, env.DrainageIndex,
            env.NearSurfaceTemperatureCelsius, env.GrowingDegreeDays, env.FrostFreeDays, env.MinimumTemperatureCelsius,
            env.SolarIllumination, env.WindSpeedMetersPerSecond, env.WindExposure, env.SlopeDegrees,
            env.SurfaceStability, env.WeatheringIndex
        };
        foreach (var value in values) Assert.IsTrue(double.IsFinite(value), $"Non-finite environment value: {value}");
    }
}
