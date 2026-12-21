using System.Numerics;
using EcoNext.Processes;

namespace EcoNext.Tests;

[TestClass]
public sealed class SolidEarthTests
{
    [TestMethod]
    public void DefaultPipelineContainsNoMorphologyTemplates()
    {
        var pipeline = TerrainPipeline.CreateDefault();
        var processes = new List<ITerrainProcess>
        {
            pipeline.MacroTerrain, pipeline.Geology, pipeline.Climate
        };
        if (pipeline.Atmosphere is not null) processes.Add(pipeline.Atmosphere);
        if (pipeline.OceanCirculation is not null) processes.Add(pipeline.OceanCirculation);
        if (pipeline.Groundwater is not null) processes.Add(pipeline.Groundwater);
        if (pipeline.Tectonics is ITerrainProcess tectonic) processes.Add(tectonic);
        processes.AddRange(pipeline.WorldScaleProcesses);
        processes.AddRange(pipeline.RegionScaleProcesses);
        processes.AddRange(pipeline.VoxelScaleProcesses);
        foreach (var process in processes)
        {
            Assert.IsFalse(process.Capabilities.UsesMorphologyTemplate,
                $"Process '{process.Id}' uses a morphology template in the default pipeline.");
            Assert.IsTrue(process.Capabilities.IsImplemented, $"Process '{process.Id}' is not implemented.");
        }

        Assert.IsTrue(pipeline.RegionScaleProcesses.Any(process => process is MagmaEruptionProcess));
        Assert.IsTrue(pipeline.RegionScaleProcesses.Any(process => process is IsostasyProcess));
        Assert.IsFalse(pipeline.RegionScaleProcesses.Any(process => process is VolcanicProcess));
        var hydrology = pipeline.RegionScaleProcesses.OfType<SurfaceHydrologyProcess>().Single();
        Assert.IsFalse(hydrology.LegacyMeanderOffsetEnabled);

        var legacy = TerrainPipeline.CreateLegacyV03();
        Assert.IsTrue(legacy.RegionScaleProcesses.OfType<VolcanicProcess>().Single().Capabilities.UsesMorphologyTemplate);
    }

    [TestMethod]
    public void AiryAndFlexuralIsostasySatisfyLoadBalanceAndSpreadDeflection()
    {
        const double k = 3300 * IsostasyPhysics.Gravity;
        Assert.AreEqual(308.9, IsostasyPhysics.AiryDeflectionMeters(1e7, 3300, 0), 0.1);
        Assert.AreEqual(0, IsostasyPhysics.FlexuralLengthMeters(0, k));

        const int n = 64;
        const double spacing = 500;
        var load = new double[n * n];
        var restoring = new double[n * n];
        Array.Fill(restoring, k);
        load[(n / 2) + (n / 2) * n] = 1e7;
        var airyPeak = load[n / 2 + (n / 2) * n] / k;

        var local = IsostasyPhysics.SolveFlexural(load, n, spacing, 0, restoring);
        Assert.AreEqual(airyPeak, local[n / 2 + (n / 2) * n], 1e-9);

        var rigidity = IsostasyPhysics.FlexuralRigidity(IsostasyPhysics.YoungsModulusPascals,
            IsostasyPhysics.PoissonRatio, 1000);
        var flexural = IsostasyPhysics.SolveFlexural(load, n, spacing, rigidity, restoring);
        var center = flexural[n / 2 + (n / 2) * n];
        Assert.IsTrue(center < airyPeak * 0.05, $"Flexure should spread the peak ({center} vs {airyPeak}).");
        Assert.IsTrue(center > 0.01, "Flexure should retain a local depression under the load.");
        var offset = flexural[n / 2 + 3 + (n / 2) * n];
        Assert.IsTrue(offset > 0, "Flexure must spread deflection beyond the loaded cell.");

        double loadSum = 0, deflectionSum = 0;
        for (var i = 0; i < load.Length; i++)
        {
            loadSum += load[i];
            deflectionSum += flexural[i];
        }

        Assert.AreEqual(loadSum / k, deflectionSum, Math.Abs(loadSum / k) * 0.12);
    }

    [TestMethod]
    public void IsostasyProcessReboundsUnloadingAndSubsidesLoadingWhileConservingMass()
    {
        IsostasySnapshot? snapshot = null;
        var pipeline = TerrainPipelineBuilder.CreateDefault()
            .AddRegionScaleProcess(new IsostasyObserver(context => snapshot = CaptureIsostasy(context)))
            .Build();
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 512,
            RegionHaloMeters = 128,
            MinimumElevationMeters = -1024,
            MaximumElevationMeters = 1024,
            GeologicalTimeYears = 1_000_000,
            MaxConcurrentChunks = 2
        };
        using var world = TerrainWorld.Create(settings, pipeline);
        var sample = world.Sampler.Sample(0, 0);
        TestWorld.AssertFinite(sample);
        Assert.IsNotNull(snapshot);
        var observed = snapshot!;
        var area = settings.SimulationVoxelSizeMeters * settings.SimulationVoxelSizeMeters;

        double loadMoment = 0, restoringMoment = 0, signAgreement = 0, significant = 0;
        for (var i = 0; i < observed.PreIsostasyElevation.Length; i++)
        {
            var pre = observed.PreIsostasyElevation[i];
            var load = pre - observed.BaseElevation[i];
            var w = observed.Adjustment[i];
            Assert.IsTrue(double.IsFinite(load));
            Assert.IsTrue(double.IsFinite(w));
            var infill = pre < settings.SeaLevelMeters ? IsostasyPhysics.WaterDensity : 0;
            var k = (settings.MantleDensityKgPerCubicMeter - infill) * IsostasyPhysics.Gravity;
            loadMoment += settings.CrustDensityKgPerCubicMeter * IsostasyPhysics.Gravity * load * area;
            restoringMoment += k * w * area;
            if (Math.Abs(load) > 0.5)
            {
                significant++;
                if (load * w > 0) signAgreement++;
            }
        }

        double maxAdjustment = 0;
        for (var i = 0; i < observed.Adjustment.Length; i++)
            maxAdjustment = Math.Max(maxAdjustment, Math.Abs(observed.Adjustment[i]));
        Assert.IsTrue(maxAdjustment > 1e-4, "Isostasy adjustment must be non-zero.");
        Assert.IsTrue(significant > 0, "The region should contain eroded or deposited cells.");
        Assert.IsTrue(signAgreement / significant > 0.9,
            $"Loading should subside and unloading should rebound ({signAgreement}/{significant}).");
        var relative = Math.Abs(loadMoment - restoringMoment) / Math.Max(1, Math.Abs(loadMoment));
        Assert.IsTrue(relative < 0.02, $"Isostatic load balance residual {relative:P1} is too large.");
        for (var i = 0; i < observed.PreIsostasyElevation.Length; i++)
        {
            var expected = Math.Clamp(observed.PreIsostasyElevation[i] - observed.Adjustment[i],
                settings.MinimumElevationMeters + settings.SimulationVoxelSizeMeters,
                settings.MaximumElevationMeters - settings.SimulationVoxelSizeMeters);
            Assert.AreEqual(expected, observed.FinalElevation[i], 1e-3);
        }
    }

    [TestMethod]
    public void PlateEvolutionMovesBoundariesAndCoversOceanicAgeSubsidence()
    {
        var settings = new WorldSettings { Seed = 5, GeologicalTimeYears = 1_000_000 };
        using var world = TerrainWorld.Create(settings);
        using var staticWorld = TerrainWorld.Create(settings with { TectonicEvolutionEnabled = false });
        var changed = false;
        for (var y = -200000.0; y <= 200000 && !changed; y += 25000)
        for (var x = -200000.0; x <= 200000; x += 25000)
        {
            var evolved = world.SampleTectonics(x, y);
            var frozen = staticWorld.SampleTectonics(x, y);
            Assert.IsTrue(double.IsFinite(evolved.ConvergenceRate) && double.IsFinite(evolved.BoundaryDistanceMeters));
            if (evolved.BoundaryKind != frozen.BoundaryKind ||
                Math.Abs(evolved.ConvergenceRate - frozen.ConvergenceRate) > 0.005)
            {
                changed = true;
                break;
            }
        }

        Assert.IsTrue(changed, "Evolving plates must change boundary types or convergence rates over geological time.");

        // 边界不得是直线：沿多条纬线寻找最近边界位置，其相对线性拟合的残差必须显著。
        var boundaryX = new List<double>();
        for (var y = -600000.0; y <= 600000; y += 60000)
        {
            var bestX = 0.0;
            var bestDistance = double.MaxValue;
            for (var x = -600000.0; x <= 600000; x += 2000)
            {
                var sample = world.SampleTectonics(x, y);
                if (sample.BoundaryDistanceMeters < bestDistance)
                {
                    bestDistance = sample.BoundaryDistanceMeters;
                    bestX = x;
                }
            }

            if (bestDistance < 20000) boundaryX.Add(bestX);
        }

        Assert.IsTrue(boundaryX.Count >= 4, "Expected to cross plate boundaries in the sampled area.");
        var meanX = boundaryX.Average();
        var meanY = Enumerable.Range(0, boundaryX.Count).Select(i => (double)i).Average();
        var covariance = 0.0;
        var variance = 0.0;
        for (var i = 0; i < boundaryX.Count; i++)
        {
            covariance += (i - meanY) * (boundaryX[i] - meanX);
            variance += (i - meanY) * (i - meanY);
        }

        var slope = variance > 0 ? covariance / variance : 0;
        var maxResidual = 0.0;
        for (var i = 0; i < boundaryX.Count; i++)
            maxResidual = Math.Max(maxResidual, Math.Abs(boundaryX[i] - (meanX + slope * (i - meanY))));
        Assert.IsTrue(maxResidual > 15000, $"Plate boundary appears straight (max residual {maxResidual} m).");

        double previousAge = -1, previousSubsidence = -1;
        var oceanicCount = 0;
        for (var y = -400000.0; y <= 400000; y += 50000)
        for (var x = -400000.0; x <= 400000; x += 50000)
        {
            var sample = world.SampleTectonics(x, y);
            if (sample.OceanicCrustFraction < 0.5) continue;
            oceanicCount++;
            Assert.IsTrue(sample.OceanicCrustAgeYears > 0);
            var expected = 2500 + 350 * Math.Sqrt(sample.OceanicCrustAgeYears / 1_000_000.0);
            Assert.AreEqual(expected, sample.ThermalSubsidenceMeters, 1e-6);
            if (previousAge >= 0 && sample.OceanicCrustAgeYears > previousAge)
                Assert.IsTrue(sample.ThermalSubsidenceMeters >= previousSubsidence - 1e-9);
            previousAge = sample.OceanicCrustAgeYears;
            previousSubsidence = sample.ThermalSubsidenceMeters;
        }

        Assert.IsTrue(oceanicCount > 0, "Expected oceanic crust samples.");
    }

    [TestMethod]
    public void DiagenesisAndMetamorphismIncreaseWithDepthAndTimeAndAddNewLithologies()
    {
        Assert.IsTrue(DiagenesisPhysics.ThermalMaturity(100, 1_000_000) > DiagenesisPhysics.ThermalMaturity(50, 1_000_000));
        Assert.IsTrue(DiagenesisPhysics.ThermalMaturity(100, 2_000_000) > DiagenesisPhysics.ThermalMaturity(100, 1_000_000));
        Assert.IsTrue(DiagenesisPhysics.MetamorphicGrade(0.9) > DiagenesisPhysics.MetamorphicGrade(0.5));
        Assert.AreEqual(0, DiagenesisPhysics.MetamorphicGrade(0.3));

        var settings = new WorldSettings { Seed = 5, GeologicalTimeYears = 1_000_000 };
        using var enabledWorld = TerrainWorld.Create(settings);
        using var disabledWorld = TerrainWorld.Create(settings with { DiagenesisEnabled = false });
        var macro = new MacroTerrainSample(30000, 0.2, 0.001, 0.001, 0, 0.5, 0.8, 50);
        var climate = new ClimateSample(30, 101000, 0.3, Vector2.One, 100, 2000, 0, 0);
        var shallow = new GeologySampleContext(enabledWorld.Definition,
            new WorldPosition(1000, 1000, 40), macro) { Climate = climate };
        var deep = new GeologySampleContext(enabledWorld.Definition,
            new WorldPosition(1000, 1000, 50 - 4000), macro) { Climate = climate };
        var model = new LayeredGeologyModel();
        var shallowSample = model.Sample(shallow);
        var deepSample = model.Sample(deep);
        var legacySample = new LayeredGeologyModel().Sample(new GeologySampleContext(disabledWorld.Definition,
            new WorldPosition(1000, 1000, 40), macro) { Climate = climate });

        Assert.IsTrue(deepSample.BurialTemperatureCelsius > shallowSample.BurialTemperatureCelsius);
        Assert.IsTrue(deepSample.ThermalMaturity > shallowSample.ThermalMaturity);
        Assert.IsTrue(deepSample.MetamorphicGrade > shallowSample.MetamorphicGrade);
        Assert.AreEqual(0, legacySample.BurialTemperatureCelsius);
        Assert.AreEqual(0, legacySample.LithologyMix.Total - legacySample.LithologyMix.Total, 1e-12);
        Assert.AreEqual(0, legacySample.LithologyMix.RockSalt + legacySample.LithologyMix.Gypsum +
                           legacySample.LithologyMix.OrganicMudstone + legacySample.LithologyMix.Alluvium +
                           legacySample.LithologyMix.Proluvium);
        Assert.IsTrue(shallowSample.LithologyMix.RockSalt + shallowSample.LithologyMix.Gypsum > 0,
            "Arid restricted shallow seas must precipitate evaporites.");
        Assert.IsTrue(shallowSample.LithologyMix.Total > 0.999 && shallowSample.LithologyMix.Total < 1.001);

        var temperateClimate = new ClimateSample(10, 101000, 0.6, Vector2.One, 800, 500, 0, 0);
        var temperate = model.Sample(new GeologySampleContext(enabledWorld.Definition,
            new WorldPosition(1000, 1000, 40), macro) { Climate = temperateClimate });
        Assert.IsTrue(temperate.LithologyMix.Alluvium > 0, "Lowland clastic settings must form alluvium.");
        var orogenicMacro = macro with { UpliftRateMetersPerYear = 0.008, SedimentSupply = 0.9 };
        var piedmont = model.Sample(new GeologySampleContext(enabledWorld.Definition,
            new WorldPosition(1000, 1000, 40), orogenicMacro) { Climate = temperateClimate });
        Assert.IsTrue(piedmont.LithologyMix.Proluvium > 0, "Orogenic slopes must accumulate proluvium.");

        var wetClimate = new ClimateSample(25, 101000, 0.9, Vector2.One, 2200, 600, 0, 0);
        var maxOrganic = 0.0;
        for (var offset = 0; offset < 12; offset++)
        {
            var wet = model.Sample(new GeologySampleContext(enabledWorld.Definition,
                new WorldPosition(1000 + offset * 1300, 1000 - offset * 1700, 40 - offset * 2), macro) { Climate = wetClimate });
            maxOrganic = Math.Max(maxOrganic, wet.LithologyMix.OrganicMudstone);
        }

        Assert.IsTrue(maxOrganic > 0, "Wet anoxic fine-grained settings must preserve organic mud.");

        foreach (var material in new[]
                 {
                     VoxelMaterials.RockSalt, VoxelMaterials.Gypsum, VoxelMaterials.OrganicMudstone,
                     VoxelMaterials.Alluvium, VoxelMaterials.Proluvium
                 })
            Assert.IsTrue(MaterialPalette.Default.Contains(material));
    }

    [TestMethod]
    public void MagmaPhysicsRelationsAreMonotonicAndPhysical()
    {
        var lowSilica = MagmaEruptionPhysics.YieldStrengthPascals(0.5);
        var highSilica = MagmaEruptionPhysics.YieldStrengthPascals(0.68);
        Assert.IsTrue(highSilica > lowSilica * 5);
        Assert.IsTrue(MagmaEruptionPhysics.LavaFlowThicknessMeters(highSilica, 2600, 0.1) >
                      MagmaEruptionPhysics.LavaFlowThicknessMeters(lowSilica, 2600, 0.1));
        Assert.IsTrue(MagmaEruptionPhysics.LavaRunoutMeters(1e7, highSilica, 2600, 0.1) <
                      MagmaEruptionPhysics.LavaRunoutMeters(1e7, lowSilica, 2600, 0.1));
        Assert.IsTrue(MagmaEruptionPhysics.LavaRunoutMeters(1e7, lowSilica, 2600, 0.2) >
                      MagmaEruptionPhysics.LavaRunoutMeters(1e7, lowSilica, 2600, 0.05));
        Assert.IsTrue(MagmaEruptionPhysics.ExplosiveFraction(0.05, 0.65) >
                      MagmaEruptionPhysics.ExplosiveFraction(0.01, 0.5));
        Assert.IsTrue(MagmaEruptionPhysics.AshSettlingVelocity(0.0004, 2000) >
                      4 * MagmaEruptionPhysics.AshSettlingVelocity(0.0002, 2000) * 0.99);
        Assert.IsTrue(MagmaEruptionPhysics.SilicaFraction(1, 1) > MagmaEruptionPhysics.SilicaFraction(0, 0));
        Assert.IsTrue(MagmaEruptionPhysics.VolatileMassFraction(0.68, 1) > MagmaEruptionPhysics.VolatileMassFraction(0.5, 0));
    }

    [TestMethod]
    public void EruptionProcessConservesMagmaMassAndDepositsVolcanicProducts()
    {
        var settings = VolcanicSettings();
        var observer = new MagmaObserver();
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        using var world = TerrainWorld.Create(settings, pipeline);
        var site = FindActiveVolcanicSample(world);
        Assert.IsNotNull(site, "Expected a volcanic region within the scanned area.");
        var budget = site!;
        Assert.IsTrue(budget.Supplied > 0);
        Assert.IsTrue(budget.Erupted > 0);
        Assert.IsTrue(budget.Deposited > 0);
        Assert.AreEqual(budget.Supplied, budget.Stored + budget.Erupted, Math.Max(1, budget.Supplied * 1e-6));
        Assert.AreEqual(budget.Erupted, budget.Deposited + budget.Exported, Math.Max(1, budget.Erupted * 1e-6));
        Assert.AreEqual(budget.Deposited, budget.ThicknessVolume, Math.Max(1, budget.Deposited * 1e-3));
        Assert.IsTrue(budget.Exported >= 0);
        Assert.IsTrue(budget.CalderaCollapse >= 0);
    }

    [TestMethod]
    public void EruptionTimeStepHalvingConverges()
    {
        var coarse = SampleVolcanicBudget(VolcanicSettings() with { TimeStepYears = 100_000 });
        var medium = SampleVolcanicBudget(VolcanicSettings() with { TimeStepYears = 50_000 });
        var fine = SampleVolcanicBudget(VolcanicSettings() with { TimeStepYears = 25_000 });
        Assert.IsTrue(coarse.Erupted > 0 && medium.Erupted > 0 && fine.Erupted > 0);
        var coarseDifference = Math.Abs(coarse.Deposited - medium.Deposited);
        var fineDifference = Math.Abs(medium.Deposited - fine.Deposited);
        var tolerance = Math.Max(1e-3 * medium.Deposited, fineDifference * 2 + 1);
        Assert.IsTrue(coarseDifference <= tolerance,
            $"Time step halving did not converge: {coarseDifference} vs {fineDifference} (deposited {medium.Deposited}).");
        Assert.IsTrue(fineDifference <= Math.Max(coarseDifference, 1e-2 * medium.Deposited),
            $"Fine time step differs more than coarse step ({fineDifference} vs {coarseDifference}).");
    }

    [TestMethod]
    public void NewRegionFieldsMatchAcrossFourMeterAndHalfMeterWorlds()
    {
        var coarseSettings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 4,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 256,
            RegionHaloMeters = 64,
            MinimumElevationMeters = -64,
            MaximumElevationMeters = 128,
            GeologicalTimeYears = 10_000,
            MaxCacheSizeBytes = 0
        };
        using var coarse = TerrainWorld.Create(coarseSettings);
        using var fine = TerrainWorld.Create(coarseSettings with { VoxelSizeMeters = 0.5 });
        for (var i = -4; i <= 4; i++)
        {
            var a = coarse.Sampler.Sample(i, i);
            var b = fine.Sampler.Sample(i * 8, i * 8);
            Assert.AreEqual(a.FractureDensity, b.FractureDensity, 1e-5);
            Assert.AreEqual(a.BurialTemperatureCelsius, b.BurialTemperatureCelsius, 1e-3);
            Assert.AreEqual(a.ThermalMaturity, b.ThermalMaturity, 1e-5);
            Assert.AreEqual(a.CrustalRootThicknessMeters, b.CrustalRootThicknessMeters, 1e-2);
            Assert.AreEqual(a.IsostaticAdjustmentMeters, b.IsostaticAdjustmentMeters, 1e-3);
        }
    }

    [TestMethod]
    public void IsostasyWaterDepthIsConsistentWithStoredSurfaceAndElevation()
    {
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 4096,
            GeologicalTimeYears = 100_000,
            MaxCacheSizeBytes = 0
        };
        using var world = TerrainWorld.Create(settings);
        var core = world.Definition.RegionSize;
        var dryCells = 0;
        for (var y = 0; y < core; y += 3)
        for (var x = 0; x < core; x += 3)
        {
            var sample = world.Sampler.Sample(x, y);
            var expected = Math.Max(0.0, (double)(sample.WaterSurfaceElevationMeters - sample.ElevationMeters));
            Assert.AreEqual(expected, sample.WaterDepthMeters,
                $"Inconsistent water depth at simulation cell ({x}, {y}).");
            if (sample.WaterDepthMeters == 0) dryCells++;
        }
        Assert.IsTrue(dryCells > 0, "Expected dry cells in the sample region.");
    }

    private static WorldSettings VolcanicSettings() => new()
    {
        Seed = 5,
        VoxelSizeMeters = 16,
        SimulationVoxelSizeMeters = 16,
        RegionSizeMeters = 1024,
        RegionHaloMeters = 128,
        MinimumElevationMeters = -512,
        MaximumElevationMeters = 1024,
        GeologicalTimeYears = 1_000_000,
        MaxConcurrentChunks = 1,
        MaxCacheSizeBytes = 0
    };

    private static MagmaBudget? FindActiveVolcanicSample(TerrainWorld world)
    {
        for (var y = -600000.0; y <= 600000; y += 8000)
        for (var x = -600000.0; x <= 600000; x += 8000)
        {
            var tectonic = world.SampleTectonics(x, y);
            if (tectonic.VolcanicActivity < 0.25) continue;
            var simX = (int)Math.Floor(x / world.Definition.SimulationVoxelSizeMeters);
            var simY = (int)Math.Floor(y / world.Definition.SimulationVoxelSizeMeters);
            // 取该模拟区核心中心作为采样点。
            var coreSize = world.Definition.RegionSize;
            var regionX = (int)Math.Floor((double)simX / coreSize);
            var regionY = (int)Math.Floor((double)simY / coreSize);
            var centerX = regionX * coreSize + coreSize / 2;
            var centerY = regionY * coreSize + coreSize / 2;
            var observer = MagmaObserver.Last;
            if (observer is null) continue;
            observer.Reset();
            world.Sampler.Sample(centerX, centerY);
            if (observer.Budget is { Erupted: > 0 } budget) return budget;
        }

        return null;
    }

    private static MagmaBudget SampleVolcanicBudget(WorldSettings settings)
    {
        var observer = new MagmaObserver();
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        using var world = TerrainWorld.Create(settings, pipeline);
        var budget = FindActiveVolcanicSample(world);
        Assert.IsNotNull(budget, "No volcanic activity found for time step convergence test.");
        return budget!;
    }

    private sealed record IsostasySnapshot(double[] PreIsostasyElevation, double[] BaseElevation, double[] Adjustment,
        double[] FinalElevation, double[] PreIsostasyElevationFull, double[] BaseElevationFull, double[] AdjustmentFull);

    private static IsostasySnapshot CaptureIsostasy(RegionScaleContext context)
    {
        var grid = context.Grid;
        var length = grid.CoreSize * grid.CoreSize;
        var pre = new double[length];
        var baseline = new double[length];
        var adjustment = new double[length];
        var final = new double[length];
        for (var y = 0; y < grid.CoreSize; y++)
        for (var x = 0; x < grid.CoreSize; x++)
        {
            var local = x + y * grid.CoreSize;
            var index = grid.CoreIndex(x, y);
            pre[local] = grid.Elevation[index] + grid.IsostaticAdjustmentMeters[index];
            baseline[local] = grid.BaseElevation[index];
            adjustment[local] = grid.IsostaticAdjustmentMeters[index];
            final[local] = grid.Elevation[index];
        }

        var fullLength = grid.Size * grid.Size;
        var preFull = new double[fullLength];
        var baseFull = new double[fullLength];
        var adjustmentFull = new double[fullLength];
        for (var i = 0; i < fullLength; i++)
        {
            preFull[i] = grid.Elevation[i] + grid.IsostaticAdjustmentMeters[i];
            baseFull[i] = grid.BaseElevation[i];
            adjustmentFull[i] = grid.IsostaticAdjustmentMeters[i];
        }

        return new IsostasySnapshot(pre, baseline, adjustment, final, preFull, baseFull, adjustmentFull);
    }

    private sealed class IsostasyObserver : IRegionScaleProcess
    {
        private readonly Action<RegionScaleContext> _callback;

        public IsostasyObserver(Action<RegionScaleContext> callback) => _callback = callback;
        public string Id => "test.observe.isostasy";
        public int Version => 1;
        public IReadOnlyList<string> Dependencies { get; } = ["terrain.geology.isostasy"];
        public IReadOnlyList<string> ProvidedFields { get; } = ["test.observe.isostasy"];
        public void Execute(RegionScaleContext context, CancellationToken cancellationToken) => _callback(context);
    }

    private sealed record MagmaBudget(double Supplied, double Erupted, double Stored, double Deposited,
        double Exported, double ThicknessVolume, double CalderaCollapse);

    private sealed class MagmaObserver : IRegionScaleProcess
    {
        public static MagmaObserver? Last { get; private set; }
        public MagmaObserver() => Last = this;
        public string Id => "test.observe.magma";
        public int Version => 1;
        public IReadOnlyList<string> Dependencies { get; } = ["terrain.volcanic.eruption"];
        public IReadOnlyList<string> ProvidedFields { get; } = ["test.observe.magma"];
        public MagmaBudget? Budget { get; private set; }
        public void Reset() => Budget = null;

        public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
        {
            var grid = context.Grid;
            var area = context.World.Definition.SimulationVoxelSizeMeters * context.World.Definition.SimulationVoxelSizeMeters;
            double thicknessVolume = 0;
            for (var y = grid.HaloSize; y < grid.HaloSize + grid.CoreSize; y++)
            for (var x = grid.HaloSize; x < grid.HaloSize + grid.CoreSize; x++)
                thicknessVolume += Math.Max(0, grid.VolcanicThickness[grid.Index(x, y)]) * area;
            Budget = new MagmaBudget(grid.MagmaSuppliedCubicMeters, grid.MagmaEruptedCubicMeters,
                grid.MagmaStoredCubicMeters, grid.MagmaDepositedCubicMeters, grid.MagmaExportedCubicMeters,
                thicknessVolume, grid.CalderaCollapseCubicMeters);
        }
    }
}
