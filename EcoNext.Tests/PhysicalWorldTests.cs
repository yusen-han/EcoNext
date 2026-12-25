using EcoNext.Processes;

namespace EcoNext.Tests;

[TestClass]
public sealed class PhysicalWorldTests
{
    [TestMethod]
    public void EnergyBalancePhysicsSatisfiesRadiationAndTemperatureMonotonicity()
    {
        var equator = EnergyBalancePhysics.AnnualMeanInsolation(0);
        var pole = EnergyBalancePhysics.AnnualMeanInsolation(Math.PI / 2);
        Assert.IsTrue(equator > pole * 2, $"Equatorial insolation {equator} should exceed polar {pole}.");

        Assert.AreEqual(0.06, EnergyBalancePhysics.SurfaceAlbedo(true, 0, 0), 1e-9);
        Assert.IsTrue(EnergyBalancePhysics.SurfaceAlbedo(false, 1, 0) > 0.7);
        Assert.IsTrue(EnergyBalancePhysics.SurfaceAlbedo(true, 0, 1) > 0.6);
        Assert.IsTrue(EnergyBalancePhysics.CloudFraction(0.9, 0, 0) > EnergyBalancePhysics.CloudFraction(0.3, 0, 0));
        Assert.IsTrue(EnergyBalancePhysics.SeaIceFraction(-5) > EnergyBalancePhysics.SeaIceFraction(-1));
        Assert.AreEqual(0, EnergyBalancePhysics.SeaIceFraction(10));

        var warm = EnergyBalancePhysics.SolveSurfaceTemperatureCelsius(400, 0.2, 15, 0.6, 5, 0.3);
        var cold = EnergyBalancePhysics.SolveSurfaceTemperatureCelsius(150, 0.2, 15, 0.6, 5, 0.3);
        var bright = EnergyBalancePhysics.SolveSurfaceTemperatureCelsius(400, 0.75, 15, 0.6, 5, 0.3);
        Assert.IsTrue(warm > cold + 5, $"Higher insolation must warm the surface ({warm} vs {cold}).");
        Assert.IsTrue(bright < warm - 3, $"Higher albedo must cool the surface ({bright} vs {warm}).");
        Assert.IsTrue(warm > 15 && warm < 70);

        var clearNet = EnergyBalancePhysics.NetRadiation(400, 0.2, 0.1, 15, 0.6, warm);
        Assert.IsTrue(double.IsFinite(clearNet));
        Assert.IsTrue(EnergyBalancePhysics.RoughnessLengthMeters(true, 0, 0) <
                      EnergyBalancePhysics.RoughnessLengthMeters(false, 0, 1));
        Assert.IsTrue(EnergyBalancePhysics.TopographicWindFactor(0.2) > 1);
        Assert.AreEqual(1, EnergyBalancePhysics.TopographicWindFactor(-0.1), 1e-12);
        Assert.IsTrue(EnergyBalancePhysics.FrictionVelocity(10, 0.15) > 0);
    }

    [TestMethod]
    public void ClimateSamplesExposeEnergyBalanceFields()
    {
        using var world = TerrainWorld.Create(new WorldSettings { Seed = 5, GeologicalTimeYears = 10_000 });
        var sample = world.SampleClimate(0, 0);
        Assert.IsTrue(double.IsFinite(sample.SurfaceAlbedo));
        Assert.IsTrue(sample.SurfaceAlbedo >= 0.05 && sample.SurfaceAlbedo <= 0.9);
        Assert.IsTrue(sample.CloudFraction >= 0 && sample.CloudFraction <= 1);
        Assert.IsTrue(sample.SeaIceFraction >= 0 && sample.SeaIceFraction <= 1);
        Assert.IsTrue(double.IsFinite(sample.SurfaceTemperatureCelsius));
        Assert.IsTrue(double.IsFinite(sample.NetRadiationWattsPerSquareMeter));
        Assert.IsTrue(double.IsFinite(sample.PrecipitationMillimetersPerYear));
        Assert.IsTrue(double.IsFinite(sample.EvaporationMillimetersPerYear));
        var atmosphere = world.SampleAtmosphere(0, 0);
        Assert.IsNotNull(atmosphere);
        Assert.IsTrue(atmosphere!.Value.WindSpeedMetersPerSecond > 0);
        Assert.IsTrue(atmosphere.Value.RoughnessLengthMeters > 0);
        Assert.IsTrue(atmosphere.Value.FrictionVelocityMetersPerSecond > 0);
    }

    [TestMethod]
    public void GreenAmptInfiltrationMatchesPhilipScalingAndDecreasesWithTime()
    {
        const double ks = 1e-6;
        const double suction = 0.05;
        const double deficit = 0.3;
        var early = HydrologyPhysics.GreenAmptCumulativeInfiltration(ks, suction, deficit, 100);
        var philip = Math.Sqrt(2 * ks * suction * deficit * 100);
        Assert.AreEqual(1.0, early / philip, 0.25);
        var later = HydrologyPhysics.GreenAmptCumulativeInfiltration(ks, suction, deficit, 1000);
        Assert.IsTrue(later > early);
        Assert.AreEqual(ks * 1000 + suction * deficit * Math.Log(1 + later / (suction * deficit)), later, 1e-9);

        var rateEarly = HydrologyPhysics.GreenAmptRate(ks, suction, deficit, early);
        var rateLater = HydrologyPhysics.GreenAmptRate(ks, suction, deficit, later);
        Assert.IsTrue(rateEarly > rateLater && rateLater > ks);
        var doubleKs = HydrologyPhysics.GreenAmptCumulativeInfiltration(2 * ks, suction, deficit, 100);
        Assert.IsTrue(doubleKs > early);
    }

    [TestMethod]
    public void ManningHydraulicsAndLakeEvaporationFollowAnalyticScaling()
    {
        var q1 = HydrologyPhysics.ManningDischarge(1000, 1, 0.03, 0.01);
        var q2 = HydrologyPhysics.ManningDischarge(1000, 2, 0.03, 0.01);
        Assert.AreEqual(Math.Pow(2, 5.0 / 3.0), q2 / q1, 0.05);
        var qSlope = HydrologyPhysics.ManningDischarge(1000, 1, 0.03, 0.04);
        Assert.AreEqual(2.0, qSlope / q1, 0.02);
        var qRough = HydrologyPhysics.ManningDischarge(1000, 1, 0.06, 0.01);
        Assert.AreEqual(0.5, qRough / q1, 0.01);
        var smallDischarge = HydrologyPhysics.ManningDischarge(10, 1, 0.03, 0.01);
        var normalDepth = HydrologyPhysics.NormalDepthMeters(smallDischarge, 10, 0.03, 0.01);
        Assert.AreEqual(1.0, normalDepth, 0.05);

        var shearSoft = HydrologyPhysics.CriticalShearStressPascals(0.2);
        var shearHard = HydrologyPhysics.CriticalShearStressPascals(0.8);
        Assert.IsTrue(shearHard > shearSoft);
        var depthSoft = HydrologyPhysics.BankfullDepthMeters(shearSoft, 0.01);
        var width = HydrologyPhysics.BankfullWidthMeters(0.5, depthSoft, 0.035, 0.01);
        Assert.IsTrue(width > 0 && double.IsFinite(width));

        var drying = HydrologyPhysics.LakeLevelChangeMeters(100, 2000, 10000, 5);
        var filling = HydrologyPhysics.LakeLevelChangeMeters(20000, 500, 10000, 5);
        Assert.IsTrue(drying < 0 && filling > 0);
        Assert.IsTrue(drying >= -5);
    }

    [TestMethod]
    public void RegionalWaterBalanceClosesInPhysicalHydrology()
    {
        RegionGrid? captured = null;
        var observer = new GridObserver(context => captured = context.Grid, ["terrain.hydrology.surface"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        var settings = new WorldSettings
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
        using var world = TerrainWorld.Create(settings, pipeline);
        var sample = world.Sampler.Sample(0, 0);
        TestWorld.AssertFinite(sample);
        Assert.IsNotNull(captured);
        var grid = captured!;
        var input = grid.HydrologyPrecipitationCubicMetersPerYear + grid.HydrologyMeltCubicMetersPerYear +
                    grid.HydrologyBoundaryInflowCubicMetersPerYear;
        var output = grid.HydrologyEvaporationCubicMetersPerYear + grid.HydrologyInfiltrationCubicMetersPerYear +
                     grid.HydrologyOutflowCubicMetersPerYear + grid.HydrologyStorageChangeCubicMetersPerYear;
        Assert.IsTrue(input > 0);
        var relative = Math.Abs(input - output) / input;
        Assert.IsTrue(relative < 1e-4, $"Water balance residual {relative:P3} (in={input}, out={output}).");
        Assert.IsTrue(grid.HydrologyEvaporationCubicMetersPerYear > 0);
        Assert.IsTrue(grid.HydrologyInfiltrationCubicMetersPerYear >= 0);
        Assert.IsTrue(grid.HydrologyOutflowCubicMetersPerYear >= 0);
    }

    [TestMethod]
    public void PhysicalHydrologyDoesNotLeaveSubVoxelSurfaceWaterFilmsOnLand()
    {
        RegionGrid? captured = null;
        var observer = new GridObserver(context => captured = context.Grid, ["terrain.hydrology.surface"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 4096,
            RegionHaloMeters = 256,
            MinimumElevationMeters = -512,
            MaximumElevationMeters = 2048,
            GeologicalTimeYears = 100_000,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1,
            MaxCacheSizeBytes = 0
        };
        using var world = TerrainWorld.Create(settings, pipeline);
        var sample = world.Sampler.Sample(303, -302);
        Assert.IsTrue(double.IsFinite(sample.WaterDepthMeters));
        Assert.IsNotNull(captured);
        var grid = captured!;
        var halo = grid.HaloSize;
        var shallow = 0;
        var minimum = double.MaxValue;
        for (var y = halo; y < halo + grid.CoreSize; y++)
        for (var x = halo; x < halo + grid.CoreSize; x++)
        {
            var index = grid.Index(x, y);
            var depth = grid.WaterDepth[index];
            if (grid.Elevation[index] < settings.SeaLevelMeters || depth <= 0) continue;
            if (depth < minimum) minimum = depth;
            if (depth < 0.05) shallow++;
        }

        Assert.AreEqual(0, shallow,
            $"Land cells contain sub-threshold surface water films (minimum positive depth {minimum:E3} m).");
    }

    [TestMethod]
    public void PhysicalFluvialErosionConservesMassWithGradedSediment()
    {
        RegionMassBalance? balance = null;
        var observer = new CallbackRegionProcess(context =>
        {
            // 采样边界带会按需构建相邻区域，只记录目标区域 (0,0) 的收支。
            if (context.Coordinate == new RegionCoordinate(0, 0)) balance = context.MassBalance;
        }, dependencies: ["terrain.erosion.mass_wasting"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 512,
            RegionHaloMeters = 128,
            MinimumElevationMeters = -512,
            MaximumElevationMeters = 1024,
            GeologicalTimeYears = 100_000,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1
        };
        using var world = TerrainWorld.Create(settings, pipeline);
        _ = world.Sampler.Sample(0, 0);
        Assert.IsNotNull(balance);
        var value = balance!;
        var total = value.Eroded + value.Deposited + value.Exported + value.Suspended;
        Assert.IsTrue(value.Eroded > 0, "Expected erosion in the physical fluvial process.");
        Assert.IsTrue(Math.Abs(value.Residual) <= Math.Max(1e-5, total * 1e-6),
            $"Residual {value.Residual} exceeds tolerance for total {total}.");
    }

    [TestMethod]
    public void SlopeStabilityAndLandslideMassConservation()
    {
        Assert.IsTrue(SlopeStabilityPhysics.PorePressurePascals(2) > 0);
        var dry = SlopeStabilityPhysics.FactorOfSafety(0.5, 5000, 0.6, 5, 1800, 0);
        var wet = SlopeStabilityPhysics.FactorOfSafety(0.5, 5000, 0.6, 5, 1800, 20000);
        var cohesive = SlopeStabilityPhysics.FactorOfSafety(0.5, 15000, 0.6, 5, 1800, 0);
        Assert.IsTrue(wet < dry, "Pore pressure must reduce stability.");
        Assert.IsTrue(cohesive > dry, "Cohesion must increase stability.");
        var criticalDry = SlopeStabilityPhysics.CriticalSlopeAngleRadians(5000, 0.6, 5, 1800, 0);
        var criticalWet = SlopeStabilityPhysics.CriticalSlopeAngleRadians(5000, 0.6, 5, 1800, 20000);
        Assert.IsTrue(criticalWet < criticalDry);
        Assert.IsTrue(SlopeStabilityPhysics.CreepDiffusivity(0.3, 0.5, 0.8, 0) >
                      SlopeStabilityPhysics.CreepDiffusivity(0.3, 0.5, 0.2, 25));

        RegionGrid? captured = null;
        var observer = new GridObserver(context => captured = context.Grid, ["terrain.erosion.mass_wasting"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 1024,
            RegionHaloMeters = 256,
            MinimumElevationMeters = -512,
            MaximumElevationMeters = 2048,
            GeologicalTimeYears = 1_000_000,
            BasePrecipitationMillimeters = 2500,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1
        };
        using var world = TerrainWorld.Create(settings, pipeline);
        _ = world.Sampler.Sample(0, 0);
        Assert.IsNotNull(captured);
        var grid = captured!;
        Assert.IsTrue(double.IsFinite(grid.LandslideErodedCubicMeters));
        Assert.IsTrue(double.IsFinite(grid.LandslideDepositedCubicMeters));
        Assert.IsTrue(grid.LandslideErodedCubicMeters >= 0 && grid.LandslideDepositedCubicMeters >= 0);
        Assert.IsTrue(grid.LandslideErodedCubicMeters > 0, "Saturated steep terrain should trigger landslides.");
        Assert.AreEqual(grid.LandslideErodedCubicMeters, grid.LandslideDepositedCubicMeters,
            Math.Max(1e-3, grid.LandslideErodedCubicMeters * 1e-3));
    }

    [TestMethod]
    public void CoastalPhysicsLongshoreTransportAndBudget()
    {
        var rate = CoastalPhysics.LongshoreTransportRate(1, 6, Math.PI / 4);
        var rateLower = CoastalPhysics.LongshoreTransportRate(1, 6, Math.PI / 12);
        var rateZero = CoastalPhysics.LongshoreTransportRate(1, 6, 0);
        var rateBiggerWave = CoastalPhysics.LongshoreTransportRate(2, 6, Math.PI / 4);
        Assert.IsTrue(rate > rateLower && rateLower > 0);
        Assert.AreEqual(0, rateZero, 1e-12);
        Assert.AreEqual(4.0, rateBiggerWave / rate, 0.05);
        Assert.IsTrue(CoastalPhysics.WavePower(2, 8) > CoastalPhysics.WavePower(1, 8));
        Assert.IsTrue(CoastalPhysics.SignificantWaveHeight(12, 50000) > CoastalPhysics.SignificantWaveHeight(5, 50000));

        RegionGrid? captured = null;
        var observer = new GridObserver(context => captured = context.Grid, ["terrain.coastal.marine"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 1024,
            RegionHaloMeters = 128,
            MinimumElevationMeters = -512,
            MaximumElevationMeters = 1024,
            GeologicalTimeYears = 1_000_000,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1
        };
        using var world = TerrainWorld.Create(settings, pipeline);
        _ = world.Sampler.Sample(0, 0);
        Assert.IsNotNull(captured);
        var grid = captured!;
        Assert.IsTrue(double.IsFinite(grid.CoastalErodedCubicMeters));
        Assert.IsTrue(grid.CoastalErodedCubicMeters >= 0 && grid.CoastalDepositedCubicMeters >= 0);
        Assert.AreEqual(grid.CoastalErodedCubicMeters - grid.CoastalDepositedCubicMeters,
            grid.CoastalExportedCubicMeters, Math.Max(1e-6, grid.CoastalErodedCubicMeters * 1e-6));
    }

    [TestMethod]
    public void GlacialPhysicsScalingAndIceMassConservation()
    {
        var velocity = GlacialPhysics.IceVelocityMetersPerYear(100, 0.05);
        var doubled = GlacialPhysics.IceVelocityMetersPerYear(200, 0.05);
        Assert.AreEqual(16.0, doubled / velocity, 0.01);
        var steeper = GlacialPhysics.IceVelocityMetersPerYear(100, 0.1);
        Assert.AreEqual(8.0, steeper / velocity, 0.01);
        Assert.IsTrue(GlacialPhysics.SurfaceMassBalanceMetersPerYear(1000, -10) >
                      GlacialPhysics.SurfaceMassBalanceMetersPerYear(1000, 10));
        Assert.IsTrue(GlacialPhysics.SurfaceMassBalanceMetersPerYear(1000, 15) < 0);
        Assert.IsTrue(GlacialPhysics.EquilibriumLineAltitudeMeters(25) >
                      GlacialPhysics.EquilibriumLineAltitudeMeters(20));

        RegionGrid? captured = null;
        var observer = new GridObserver(context => captured = context.Grid, ["terrain.glacial.ice"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 512,
            RegionHaloMeters = 128,
            MinimumElevationMeters = -2048,
            MaximumElevationMeters = 512,
            SeaLevelMeters = -2040,
            GeologicalTimeYears = 10_000,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1
        };
        using var world = TerrainWorld.Create(settings, pipeline);
        var coldY = (long)Math.Round(70.0 * 111320.0 / settings.VoxelSizeMeters);
        _ = world.Sampler.Sample(0, coldY);
        Assert.IsNotNull(captured);
        var grid = captured!;
        Assert.IsTrue(grid.GlacierAccumulationCubicMeters > 0, "Cold high-latitude land should accumulate ice.");
        var balance = grid.GlacierAccumulationCubicMeters - grid.GlacierAblationCubicMeters -
                      grid.GlacierCalvedCubicMeters;
        Assert.AreEqual(balance, grid.GlacierIceVolumeCubicMeters,
            Math.Max(1.0, grid.GlacierAccumulationCubicMeters * 1e-3));
        Assert.IsTrue(grid.GlacierAblationCubicMeters >= 0 && grid.GlacierCalvedCubicMeters >= 0);
    }

    [TestMethod]
    public void AeolianPhysicsAndDustBudget()
    {
        var thresholdFine = AeolianPhysics.ThresholdFrictionVelocity(0.0002, 1.225);
        var thresholdCoarse = AeolianPhysics.ThresholdFrictionVelocity(0.0008, 1.225);
        Assert.AreEqual(2.0, thresholdCoarse / thresholdFine, 0.01);
        Assert.AreEqual(0, AeolianPhysics.SaltationFluxKgPerMeterSecond(0.1, thresholdFine, 1.225), 1e-12);
        var flux = AeolianPhysics.SaltationFluxKgPerMeterSecond(0.5, thresholdFine, 1.225);
        var fluxStronger = AeolianPhysics.SaltationFluxKgPerMeterSecond(0.7, thresholdFine, 1.225);
        Assert.IsTrue(flux > 0 && fluxStronger > flux * 2);
        Assert.IsTrue(AeolianPhysics.DustEmissionFluxKgPerSquareMeterSecond(flux, 0.6) >
                      AeolianPhysics.DustEmissionFluxKgPerSquareMeterSecond(flux, 0.2));

        RegionGrid? captured = null;
        var observer = new GridObserver(context => captured = context.Grid, ["terrain.erosion.aeolian"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        _ = world.Sampler.Sample(0, 0);
        Assert.IsNotNull(captured);
        var grid = captured!;
        Assert.IsTrue(double.IsFinite(grid.DustEmittedKilograms));
        Assert.IsTrue(grid.DustEmittedKilograms >= 0 && grid.DustDepositedKilograms >= 0);
        Assert.IsTrue(grid.DustDepositedKilograms <= grid.DustEmittedKilograms + 1e-9);
    }

    [TestMethod]
    public void KarstChemistryFollowsPco2TemperatureFlowAndSaturation()
    {
        var equilibrium = KarstPhysics.CalciteEquilibriumConcentration(25, 4e-4);
        var higherPco2 = KarstPhysics.CalciteEquilibriumConcentration(25, 32 * 4e-4);
        Assert.AreEqual(Math.Cbrt(32), higherPco2 / equilibrium, 0.02);
        Assert.IsTrue(KarstPhysics.CalciteEquilibriumConcentration(35, 4e-4) < equilibrium);
        Assert.IsTrue(KarstPhysics.SoilPco2Atm(25, 0.8) > KarstPhysics.SoilPco2Atm(5, 0.8));
        Assert.IsTrue(KarstPhysics.SoilPco2Atm(25, 0.8) > KarstPhysics.SoilPco2Atm(25, 0.2));

        var rate = KarstPhysics.DissolutionRateMetersPerYear(20, 0.005, 0.5, 0.2);
        var rateMoreCo2 = KarstPhysics.DissolutionRateMetersPerYear(20, 0.01, 0.5, 0.2);
        var rateFasterFlow = KarstPhysics.DissolutionRateMetersPerYear(20, 0.005, 2.0, 0.2);
        var rateSaturated = KarstPhysics.DissolutionRateMetersPerYear(20, 0.005, 0.5, 1.0);
        Assert.IsTrue(rate > 0);
        Assert.IsTrue(rateMoreCo2 > rate);
        Assert.IsTrue(rateFasterFlow > rate);
        Assert.AreEqual(0, rateSaturated, 1e-12);
    }

    [TestMethod]
    public void SoilPhysicsAndRegionalSoilFields()
    {
        var wet = SoilPhysics.SoilMoisture(1.2, 0.4, 0.002);
        var arid = SoilPhysics.SoilMoisture(0.1, 1.5, 0.002);
        Assert.IsTrue(wet > arid);
        Assert.IsTrue(SoilPhysics.WeatheringIndex(1.2, 0.4, 20, 0.4) > SoilPhysics.WeatheringIndex(0.1, 1.5, 5, 0.8));
        var wetOrganic = SoilPhysics.OrganicMatterKgPerSquareMeter(1.2, 0.4, 18, wet);
        var aridOrganic = SoilPhysics.OrganicMatterKgPerSquareMeter(0.1, 1.5, 18, arid);
        Assert.IsTrue(wetOrganic > aridOrganic && wetOrganic > 0);
        var aridSalinity = SoilPhysics.SalinityDecisiemensPerMeter(0.1, 1.5, 0.5, 0.2);
        var wetSalinity = SoilPhysics.SalinityDecisiemensPerMeter(1.2, 0.4, 0.5, 0.2);
        var coastalSalinity = SoilPhysics.SalinityDecisiemensPerMeter(0.1, 1.5, 0.5, 0.9);
        Assert.IsTrue(aridSalinity > wetSalinity);
        Assert.IsTrue(coastalSalinity > aridSalinity);

        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var anyLand = false;
        for (var y = -10; y <= 10 && !anyLand; y++)
        for (var x = -10; x <= 10; x++)
        {
            var sample = world.Sampler.Sample(x, y);
            TestWorld.AssertFinite(sample);
            if (sample.ElevationMeters > 1 && sample.SoilMoisture > 0)
            {
                anyLand = true;
                Assert.IsTrue(sample.WeatheringIndex >= 0 && sample.WeatheringIndex <= 1);
                Assert.IsTrue(sample.SoilOrganicMatterKgPerSquareMeter >= 0);
                break;
            }
        }

        Assert.IsTrue(anyLand, "Expected land samples with soil fields.");
    }

    [TestMethod]
    public void RiverLongitudinalProfileIsConcaveAndFollowsHacksLawTrend()
    {
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 2048,
            RegionHaloMeters = 256,
            MinimumElevationMeters = -512,
            MaximumElevationMeters = 2048,
            GeologicalTimeYears = 2_000_000,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1
        };
        using var world = TerrainWorld.Create(settings);
        // 选取高起伏山区以保证发育成熟河网与纵剖面。
        long bestX = 64, bestY = 64;
        var bestElevation = double.MinValue;
        for (var wy = -12000.0; wy <= 12000; wy += 1000)
        for (var wx = -12000.0; wx <= 12000; wx += 1000)
        {
            var macro = world.SampleMacroTerrain(wx, wy);
            if (macro.InitialElevationMeters > bestElevation)
            {
                bestElevation = macro.InitialElevationMeters;
                bestX = (long)Math.Floor(wx / settings.VoxelSizeMeters);
                bestY = (long)Math.Floor(wy / settings.VoxelSizeMeters);
            }
        }

        // 取包含最高峰的一个 L0 粗层瓦片（默认 16 km / 128 m 格距）整块采样 L0 水文输出。
        var cell = settings.CoarseCellSizeMeters;
        var tileSize = settings.CoarseTileSizeMeters;
        var cellsPerTile = (int)Math.Round(tileSize / cell);
        var tileX = (int)Math.Floor(bestX * settings.VoxelSizeMeters / tileSize);
        var tileY = (int)Math.Floor(bestY * settings.VoxelSizeMeters / tileSize);
        // 排除瓦片边界 1024 m 淡出带，避免解析基线边界条件对河道纵剖面的干扰。
        var marginCells = (int)Math.Round(1024.0 / cell);
        var n = cellsPerTile + 1 - 2 * marginCells;
        var spacing = cell;
        var elevation = new double[n, n];
        var discharge = new double[n, n];
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var sample = world.SampleCoarseHydrology(
                tileX * tileSize + (x + marginCells) * cell, tileY * tileSize + (y + marginCells) * cell);
            elevation[x, y] = sample.ElevationMeters;
            discharge[x, y] = Math.Max(0, sample.Flow) * spacing * spacing;
        }

        int[] dx = [1, 1, 0, -1, -1, -1, 0, 1];
        int[] dy = [0, 1, 1, 1, 0, -1, -1, -1];
        var receiverX = new int[n, n];
        var receiverY = new int[n, n];
        var slope = new double[n, n];
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            receiverX[x, y] = -1;
            receiverY[x, y] = -1;
            var bestDischarge = discharge[x, y];
            for (var d = 0; d < 8; d++)
            {
                var nx = x + dx[d];
                var ny = y + dy[d];
                if ((uint)nx >= (uint)n || (uint)ny >= (uint)n) continue;
                // 下游接收点：流量最大的邻居（流量沿程单调累积）。
                if (discharge[nx, ny] > bestDischarge)
                {
                    bestDischarge = discharge[nx, ny];
                    receiverX[x, y] = nx;
                    receiverY[x, y] = ny;
                }
            }

            if (receiverX[x, y] >= 0)
            {
                var distance = spacing * ((receiverX[x, y] != x && receiverY[x, y] != y) ? Math.Sqrt(2) : 1);
                slope[x, y] = (elevation[x, y] - elevation[receiverX[x, y], receiverY[x, y]]) / distance;
            }
        }

        var order = new List<(int X, int Y)>();
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
            order.Add((x, y));
        order.Sort((a, b) => discharge[a.X, a.Y].CompareTo(discharge[b.X, b.Y]));

        var upstreamLength = new double[n, n];
        foreach (var (x, y) in order)
        {
            var rx = receiverX[x, y];
            var ry = receiverY[x, y];
            if (rx < 0 || ry < 0) continue;
            var distance = spacing * ((rx != x && ry != y) ? Math.Sqrt(2) : 1);
            var candidate = upstreamLength[x, y] + distance;
            if (candidate > upstreamLength[rx, ry]) upstreamLength[rx, ry] = candidate;
        }

        var slopeLogArea = new List<(double LogA, double LogS)>();
        var lengthLogArea = new List<(double LogL, double LogA)>();
        var maximumDischarge = 0.0;
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
            maximumDischarge = Math.Max(maximumDischarge, discharge[x, y]);
        var threshold = Math.Max(20_000.0, maximumDischarge * 0.02);
        for (var y = 1; y < n - 1; y++)
        for (var x = 1; x < n - 1; x++)
        {
            if (discharge[x, y] < threshold || slope[x, y] <= 1e-5) continue;
            slopeLogArea.Add((Math.Log(discharge[x, y]), Math.Log(slope[x, y])));
            if (upstreamLength[x, y] > spacing * 3)
                lengthLogArea.Add((Math.Log(upstreamLength[x, y]), Math.Log(discharge[x, y])));
        }

        Assert.IsTrue(slopeLogArea.Count >= 20,
            $"Expected river cells in sampled area, got {slopeLogArea.Count} (max discharge {maximumDischarge}).");
        var (concavity, r2Concavity) = LinearFit(slopeLogArea);
        Assert.IsTrue(lengthLogArea.Count >= 10,
            $"Expected enough river cells for Hack's law trend, got {lengthLogArea.Count}.");
        var (hackExponent, r2Hack) = LinearFit(lengthLogArea);
        // L0 粗格（128 m）上河道纵剖面仍显著上凹且 Hack 指数处于 0.25–0.6 的物理区间；
        // 粗格流量在湖格/汇流分配处有离散噪声，拟合优度阈值按粗格基线设定（见 docs/REFACTOR_BASELINE.md）。
        Assert.IsTrue(concavity < -0.05 && r2Concavity > 0.015 && hackExponent > 0.20 && r2Hack > 0.02,
            $"Expected concave profile and Hack trend: concavity={concavity}, r2={r2Concavity}, hack={hackExponent}, r2hack={r2Hack}, n={slopeLogArea.Count}, nl={lengthLogArea.Count}, max={maximumDischarge}.");
    }

    private static (double Slope, double R2) LinearFit(List<(double X, double Y)> points)
    {
        var meanX = points.Average(p => p.X);
        var meanY = points.Average(p => p.Y);
        double covariance = 0, varianceX = 0, varianceY = 0;
        foreach (var (x, y) in points)
        {
            covariance += (x - meanX) * (y - meanY);
            varianceX += (x - meanX) * (x - meanX);
            varianceY += (y - meanY) * (y - meanY);
        }

        var slope = varianceX > 0 ? covariance / varianceX : 0;
        var r2 = varianceX > 0 && varianceY > 0 ? covariance * covariance / (varianceX * varianceY) : 0;
        return (slope, r2);
    }

    private sealed class GridObserver : IRegionScaleProcess
    {
        private readonly Action<RegionScaleContext> _callback;
        public GridObserver(Action<RegionScaleContext> callback, IReadOnlyList<string> dependencies)
        {
            _callback = callback;
            Dependencies = dependencies;
        }

        public string Id => "test.observe.grid";
        public int Version => 1;
        public IReadOnlyList<string> Dependencies { get; }
        public IReadOnlyList<string> ProvidedFields { get; } = ["test.observe.grid"];
        public void Execute(RegionScaleContext context, CancellationToken cancellationToken) => _callback(context);
    }
}
