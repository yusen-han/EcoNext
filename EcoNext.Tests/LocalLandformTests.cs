using EcoNext.Processes;

namespace EcoNext.Tests;

[TestClass]
public sealed class LocalLandformTests
{
    [TestMethod]
    public void NoiseIsFiniteBoundedAndIsotropicAcrossOctaves()
    {
        double max2 = 0, max3 = 0, maxF2 = 0, maxF3 = 0;
        double gradX2 = 0, gradY2 = 0, gradX3 = 0, gradZ3 = 0;
        double sum = 0;
        var count = 0;
        for (var i = 0; i < 64; i++)
        for (var j = 0; j < 64; j++)
        {
            double x = i * 0.173 + 0.31, y = j * 0.173 - 0.57;
            var v2 = TerrainNoise.Simplex2(x, y, 5);
            var f2 = TerrainNoise.Fbm2(x / 8.0, y / 8.0, 5, 4);
            var v3 = TerrainNoise.Simplex3(x, y, i * 0.07 + 0.11, 5);
            var f3 = TerrainNoise.Fbm3(x / 8.0, y / 8.0, j * 0.173 - 0.3, 5, 3);
            Assert.IsTrue(double.IsFinite(v2) && double.IsFinite(v3) && double.IsFinite(f2) && double.IsFinite(f3));
            max2 = Math.Max(max2, Math.Abs(v2));
            max3 = Math.Max(max3, Math.Abs(v3));
            maxF2 = Math.Max(maxF2, Math.Abs(f2));
            maxF3 = Math.Max(maxF3, Math.Abs(f3));
            sum += f2;
            count++;
            var dx2 = TerrainNoise.Fbm2((x + 0.01) / 8.0, y / 8.0, 5, 4) - f2;
            var dy2 = TerrainNoise.Fbm2(x / 8.0, (y + 0.01) / 8.0, 5, 4) - f2;
            gradX2 += dx2 * dx2;
            gradY2 += dy2 * dy2;
            var dx3 = TerrainNoise.Fbm3((x + 0.01) / 8.0, y / 8.0, 0.3, 5, 3) - TerrainNoise.Fbm3(x / 8.0, y / 8.0, 0.3, 5, 3);
            var dz3 = TerrainNoise.Fbm3(x / 8.0, y / 8.0, (0.3 + 0.01) / 8.0, 5, 3) - TerrainNoise.Fbm3(x / 8.0, y / 8.0, 0.3 / 8.0, 5, 3);
            gradX3 += dx3 * dx3;
            gradZ3 += dz3 * dz3;
        }

        Assert.IsTrue(max2 <= 1.15 && max2 > 0.5, $"Simplex2 range abnormal: {max2}");
        Assert.IsTrue(max3 <= 1.15 && max3 > 0.5, $"Simplex3 range abnormal: {max3}");
        Assert.IsTrue(maxF2 <= 1.0 && maxF3 <= 1.0);
        Assert.IsTrue(Math.Abs(sum / count) < 0.05, "Fbm2 mean should be near zero.");
        var ratio2 = gradX2 / gradY2;
        var ratio3 = gradX3 / gradZ3;
        Assert.IsTrue(ratio2 > 0.75 && ratio2 < 1.33, $"Fbm2 gradient anisotropy ratio {ratio2}.");
        Assert.IsTrue(ratio3 > 0.6 && ratio3 < 1.67, $"Fbm3 gradient anisotropy ratio {ratio3}.");
    }

    [TestMethod]
    public void SpeleothemPhysicsIsMonotonicInDripCo2AndTime()
    {
        var dripLow = SpeleothemPhysics.DripRateLitersPerYear(1000, 0.5, 0.001, 50);
        var dripHigh = SpeleothemPhysics.DripRateLitersPerYear(1500, 0.7, 0.002, 100);
        Assert.IsTrue(dripHigh > dripLow && dripLow > 0);
        Assert.AreEqual(0, SpeleothemPhysics.DripRateLitersPerYear(0, 0.5, 0.001, 50));

        var calciumDry = SpeleothemPhysics.DripCalciumMolPerLiter(15, 0.2);
        var calciumWet = SpeleothemPhysics.DripCalciumMolPerLiter(15, 0.8);
        var superDry = SpeleothemPhysics.SupersaturationMolPerLiter(15, calciumDry);
        var superWet = SpeleothemPhysics.SupersaturationMolPerLiter(15, calciumWet);
        Assert.IsTrue(superWet > superDry && superDry > 0);

        var rateLow = SpeleothemPhysics.DepositionRateMetersPerYear(dripLow, superWet);
        var rateHigh = SpeleothemPhysics.DepositionRateMetersPerYear(dripHigh, superWet);
        Assert.IsTrue(rateHigh > rateLow && rateLow > 0);
        Assert.IsTrue(SpeleothemPhysics.DepositionRateMetersPerYear(dripLow, superDry) < rateLow);
        Assert.IsTrue(SpeleothemPhysics.GrowthLengthMeters(rateLow, 2e4) > SpeleothemPhysics.GrowthLengthMeters(rateLow, 1e4));
        Assert.IsTrue(SpeleothemPhysics.ColumnRadiusMeters(dripHigh, superWet, 2e4, 5) >
                      SpeleothemPhysics.ColumnRadiusMeters(dripLow, superWet, 2e4, 5));

        var columns = 16;
        var spacing = 1.0;
        var caveHeight = 4.0;
        var lowDrips = Enumerable.Repeat(dripLow, columns).ToArray();
        var highDrips = Enumerable.Repeat(dripHigh, columns).ToArray();
        var statsLow = SpeleothemPhysics.Simulate(columns, spacing, lowDrips, caveHeight, 15, 0.6, 3e4, competition: false);
        var statsHigh = SpeleothemPhysics.Simulate(columns, spacing, highDrips, caveHeight, 15, 0.6, 3e4, competition: false);
        Assert.IsTrue(statsHigh.MaxStalactiteLengthMeters > statsLow.MaxStalactiteLengthMeters);
        Assert.IsTrue(statsHigh.TotalDepositedVolumeCubicMeters > statsLow.TotalDepositedVolumeCubicMeters);

        var statsLonger = SpeleothemPhysics.Simulate(columns, spacing, highDrips, caveHeight, 15, 0.6, 1.2e5, competition: false);
        Assert.IsTrue(statsLonger.MaxStalactiteLengthMeters > statsHigh.MaxStalactiteLengthMeters);
        Assert.IsTrue(statsLonger.ColumnCount >= statsHigh.ColumnCount);
        Assert.IsTrue(statsLonger.ColumnCount > 0 && statsLonger.MeanColumnDiameterMeters > 0);

        var statsWet = SpeleothemPhysics.Simulate(columns, spacing, highDrips, caveHeight, 15, 0.9, 3e4, competition: false);
        var statsDry = SpeleothemPhysics.Simulate(columns, spacing, highDrips, caveHeight, 15, 0.15, 3e4, competition: false);
        Assert.IsTrue(statsWet.TotalDepositedVolumeCubicMeters > statsDry.TotalDepositedVolumeCubicMeters);

        // 滴水点竞争：强弱相间时弱滴点被抑制，总沉积量下降。
        var alternating = new double[columns];
        for (var i = 0; i < columns; i++) alternating[i] = i % 2 == 0 ? dripHigh * 3 : dripLow * 0.3;
        var withCompetition = SpeleothemPhysics.Simulate(columns, spacing, alternating, caveHeight, 15, 0.6, 3e4, true);
        var withoutCompetition = SpeleothemPhysics.Simulate(columns, spacing, alternating, caveHeight, 15, 0.6, 3e4, false);
        Assert.IsTrue(withCompetition.TotalDepositedVolumeCubicMeters < withoutCompetition.TotalDepositedVolumeCubicMeters);
        Assert.IsTrue(withCompetition.StalactiteCount <= withoutCompetition.StalactiteCount);
    }

    [TestMethod]
    public void AbrasionPhysicsProducesUndercutAndMushroomWithHardCap()
    {
        var fluxGround = 0.08;
        Assert.AreEqual(fluxGround, AbrasionPhysics.FluxAtHeight(fluxGround, 0), 1e-12);
        Assert.IsTrue(AbrasionPhysics.FluxAtHeight(fluxGround, 0.5) < AbrasionPhysics.FluxAtHeight(fluxGround, 0.1));
        var rateSoft = AbrasionPhysics.AbrasionRateMetersPerYear(fluxGround, 0.25, 0.3);
        var rateHard = AbrasionPhysics.AbrasionRateMetersPerYear(fluxGround, 0.85, 0.3);
        var rateDefect = AbrasionPhysics.AbrasionRateMetersPerYear(fluxGround, 0.25, 0.9);
        Assert.IsTrue(rateSoft > rateHard * 5);
        Assert.IsTrue(rateDefect > rateSoft);

        var rows = 20;
        var uniform = Enumerable.Repeat(0.5, rows).ToArray();
        var uniformStats = AbrasionPhysics.SimulateOutcrop(120, rows, 0.05, uniform, fluxGround, 0.3, 5000);
        Assert.IsTrue(uniformStats.UndercutDepthMeters > 0, "Height-decaying flux should erode near-ground rows more.");

        // 下部软岩 + 上部硬帽：下部近地面通量大且软，优先被掏蚀形成硬帽悬挑。
        var layered = new double[rows];
        for (var r = 0; r < rows; r++) layered[r] = r < 10 ? 0.25 : 0.85;
        var mushroom = AbrasionPhysics.SimulateOutcrop(120, rows, 0.05, layered, fluxGround, 0.3, 5000);
        Assert.IsTrue(mushroom.CapOverhangMeters > uniformStats.CapOverhangMeters,
            "Hard cap over soft base must produce stronger overhang than uniform rock.");
        Assert.IsTrue(mushroom.MushroomWidthMeters > 0);
        Assert.IsTrue(mushroom.UndercutDepthMeters > 0);

        var strongerContrast = new double[rows];
        for (var r = 0; r < rows; r++) strongerContrast[r] = r < 10 ? 0.12 : 0.92;
        var mushroomContrast = AbrasionPhysics.SimulateOutcrop(120, rows, 0.05, strongerContrast, fluxGround, 0.3, 5000);
        Assert.IsTrue(mushroomContrast.CapOverhangMeters > mushroom.CapOverhangMeters);

        var mushroomWindier = AbrasionPhysics.SimulateOutcrop(120, rows, 0.05, layered, fluxGround * 2, 0.3, 5000);
        Assert.IsTrue(mushroomWindier.UndercutDepthMeters > mushroom.UndercutDepthMeters);
        var mushroomDefect = AbrasionPhysics.SimulateOutcrop(120, rows, 0.05, layered, fluxGround, 0.8, 5000);
        Assert.IsTrue(mushroomDefect.UndercutDepthMeters > mushroom.UndercutDepthMeters);
        var mushroomLonger = AbrasionPhysics.SimulateOutcrop(120, rows, 0.05, layered, fluxGround, 0.3, 10000);
        Assert.IsTrue(mushroomLonger.UndercutDepthMeters > mushroom.UndercutDepthMeters);
    }

    [TestMethod]
    public void MeanderPhysicsWavelengthAndMigrationRespondToFlowAndBankResistance()
    {
        var softBank = HydrologyPhysics.CriticalShearStressPascals(0.25);
        var hardBank = HydrologyPhysics.CriticalShearStressPascals(0.85);
        var depthSoft = HydrologyPhysics.BankfullDepthMeters(softBank, 0.001);
        var depthHard = HydrologyPhysics.BankfullDepthMeters(hardBank, 0.001);
        var widthSoft = HydrologyPhysics.BankfullWidthMeters(120, depthSoft, 0.035, 0.001);
        var widthHard = HydrologyPhysics.BankfullWidthMeters(120, depthHard, 0.035, 0.001);
        var widthHighFlow = HydrologyPhysics.BankfullWidthMeters(300, depthSoft, 0.035, 0.001);
        Assert.IsTrue(widthSoft > widthHard, "Resistant banks should form narrower channels.");
        Assert.IsTrue(widthHighFlow > widthSoft);

        var migrationSoft = MeanderPhysics.MigrationRateMetersPerYear(120, 50, 3, 0.001, 200, 0.6, 0.25);
        var migrationHard = MeanderPhysics.MigrationRateMetersPerYear(120, 50, 3, 0.001, 200, 1.5, 0.85);
        var migrationHighFlow = MeanderPhysics.MigrationRateMetersPerYear(300, 70, 4, 0.001, 200, 0.6, 0.25);
        Assert.IsTrue(migrationSoft > migrationHard);
        Assert.IsTrue(migrationHighFlow > migrationSoft);
        var straight = MeanderPhysics.MigrationRateMetersPerYear(120, 50, 3, 0.001, 100000, 0.6, 0.25);
        var tightBend = MeanderPhysics.MigrationRateMetersPerYear(120, 50, 3, 0.001, 60, 0.6, 0.25);
        Assert.IsTrue(tightBend > straight, "Tighter bends must erode faster.");

        const int points = 65;
        var spacing = 12.0;
        var softStats = MeanderPhysics.SimulateCenterline(points, spacing, 60, 120, 0.8, 0.001, 3000, 7);
        var hardStats = MeanderPhysics.SimulateCenterline(points, spacing, 30, 120, 3.0, 0.001, 3000, 7);
        var highFlowStats = MeanderPhysics.SimulateCenterline(points, spacing, 90, 300, 0.8, 0.001, 3000, 7);
        Assert.IsTrue(softStats.DominantWavelengthMeters > 0);
        Assert.IsTrue(softStats.DominantWavelengthMeters > hardStats.DominantWavelengthMeters,
            $"Wavelength should grow with channel width: soft {softStats.DominantWavelengthMeters}, hard {hardStats.DominantWavelengthMeters}.");
        Assert.IsTrue(highFlowStats.DominantWavelengthMeters > softStats.DominantWavelengthMeters,
            "Higher discharge (wider channel) should lengthen meander wavelength.");
        Assert.IsTrue(softStats.MeanMigrationMeters > hardStats.MeanMigrationMeters,
            "Resistant banks should slow lateral migration.");
        var longStats = MeanderPhysics.SimulateCenterline(points, spacing, 60, 120, 0.5, 0.001, 12000, 7);
        Assert.IsTrue(longStats.CutoffCount > 0, "Long-term low-resistance meandering should produce cutoffs/oxbows.");
    }

    [TestMethod]
    public async Task V06ProcessesAreRegisteredAndDisabledFlagsLeaveNoFeatures()
    {
        var pipeline = TerrainPipeline.CreateDefault();
        Assert.IsTrue(pipeline.RegionScaleProcesses.Any(process => process is MeanderMigrationProcess));
        Assert.IsTrue(pipeline.VoxelScaleProcesses.Any(process => process is SpeleothemProcess));
        Assert.IsTrue(pipeline.VoxelScaleProcesses.Any(process => process is AeolianAbrasionProcess));
        foreach (var process in pipeline.VoxelScaleProcesses)
            Assert.IsFalse(process.Capabilities.UsesMorphologyTemplate);

        var settings = TestWorld.FastSettings() with { AbrasionEnabled = false, SpeleothemEnabled = false };
        var withoutAbrasion = TerrainPipelineBuilder.CreateDefault().RemoveProcess("terrain.voxel.abrasion").Build();
        var withoutSpeleothem = TerrainPipelineBuilder.CreateDefault().RemoveProcess("terrain.voxel.speleothem").Build();
        var coordinate = new ChunkCoordinate(0, 0, 4);
        using var disabledWorld = TerrainWorld.Create(settings);
        using var noAbrasionWorld = TerrainWorld.Create(settings, withoutAbrasion);
        using var noSpeleothemWorld = TerrainWorld.Create(settings, withoutSpeleothem);
        var disabledHash = TestWorld.Hash(await disabledWorld.GenerateChunkAsync(coordinate));
        Assert.AreEqual(disabledHash, TestWorld.Hash(await noAbrasionWorld.GenerateChunkAsync(coordinate)));
        Assert.AreEqual(disabledHash, TestWorld.Hash(await noSpeleothemWorld.GenerateChunkAsync(coordinate)));
    }

    [TestMethod]
    public async Task SpeleothemDepositsCalciteInCavesAndIsDeterministic()
    {
        var settings = new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            SimulationVoxelSizeMeters = 16,
            RegionSizeMeters = 512,
            RegionHaloMeters = 128,
            MinimumElevationMeters = -2048,
            MaximumElevationMeters = 1024,
            SeaLevelMeters = -1000,
            GeologicalTimeYears = 50_000_000,
            CaveStrength = 1.0,
            CoupledIterations = 1,
            MaxConcurrentChunks = 1,
            MaxCacheSizeBytes = 0
        };
        var pipeline = TerrainPipelineBuilder.CreateDefault().UseGeologyModel(new LimestoneGeology()).Build();
        using var world = TerrainWorld.Create(settings, pipeline);
        using var disabled = TerrainWorld.Create(settings with { SpeleothemEnabled = false }, pipeline);
        // 用世界层解析模型寻找陆地位置，避免为搜索而构建大量模拟区。
        long siteGx = 0, siteGy = 0;
        var foundLand = false;
        for (var wy = -20000.0; wy <= 20000 && !foundLand; wy += 800)
        for (var wx = -20000.0; wx <= 20000; wx += 800)
        {
            if (world.SampleMacroTerrain(wx, wy).InitialElevationMeters > 150)
            {
                siteGx = (long)Math.Floor(wx / settings.VoxelSizeMeters);
                siteGy = (long)Math.Floor(wy / settings.VoxelSizeMeters);
                foundLand = true;
                break;
            }
        }

        Assert.IsTrue(foundLand, "Expected land terrain for cave formation.");
        var elevation = world.Sampler.Sample(siteGx, siteGy).ElevationMeters;
        var chunkX = (int)Math.Floor(siteGx / 4.0);
        var chunkY = (int)Math.Floor(siteGy / 4.0);
        var baseChunkZ = Math.Clamp((int)Math.Floor((elevation - 24 - settings.MinimumElevationMeters) /
                                                   WorldDefinition.ChunkPhysicalSizeMeters), 3, 40);
        var found = 0;
        var foundDisabled = 0;
        var hashes = new List<string>();
        var airTotal = 0;
        var waterTotal = 0;
        for (var dz = 0; dz < 8 && found == 0; dz++)
        {
            var z = baseChunkZ - dz;
            if (z < 0) break;
            var coordinate = new ChunkCoordinate(chunkX, chunkY, z);
            var chunk = await world.GenerateChunkAsync(coordinate);
            var off = await disabled.GenerateChunkAsync(coordinate);
            for (var i = 0; i < chunk.Core.MaterialIds.Length; i++)
            {
                var mat = chunk.Core.MaterialIds.Span[i];
                if (mat == VoxelMaterials.Calcite) found++;
                if (mat == VoxelMaterials.Air) airTotal++;
                if (mat == VoxelMaterials.FreshWater) waterTotal++;
                if (off.Core.MaterialIds.Span[i] == VoxelMaterials.Calcite) foundDisabled++;
            }

            hashes.Add(TestWorld.Hash(chunk));
        }

        Assert.AreEqual(0, foundDisabled, "Disabling speleothem must leave no calcite deposits.");
        Assert.IsTrue(found > 0, $"Caves with long geological time should accumulate calcite speleothems (elev={elevation}, air={airTotal}, water={waterTotal}, found={found}).");

        // 确定性：清缓存重建一致。
        world.ClearVolatileCaches();
        var rebuilt = await world.GenerateChunkAsync(new ChunkCoordinate(chunkX, chunkY, baseChunkZ));
        Assert.AreEqual(hashes[0], TestWorld.Hash(rebuilt));
    }

    [TestMethod]
    public void MeanderMigrationProcessConservesMassAndRecordsBudget()
    {
        RegionGrid? captured = null;
        var observer = new CallbackRegionProcess(context => captured = context.Grid,
            dependencies: ["terrain.hydrology.meander"]);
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
        Assert.IsTrue(double.IsFinite(grid.MeanderErodedCubicMeters));
        Assert.IsTrue(double.IsFinite(grid.MeanderDepositedCubicMeters));
        Assert.IsTrue(grid.MeanderErodedCubicMeters >= 0 && grid.MeanderDepositedCubicMeters >= 0);
        Assert.IsTrue(grid.MeanderDepositedCubicMeters <= grid.MeanderErodedCubicMeters + 1e-6);

        RegionGrid? disabledGrid = null;
        var disabledObserver = new CallbackRegionProcess(context => disabledGrid = context.Grid,
            dependencies: ["terrain.hydrology.meander"]);
        var disabledPipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(disabledObserver).Build();
        using var disabledWorld = TerrainWorld.Create(settings with { MeanderMigrationEnabled = false }, disabledPipeline);
        _ = disabledWorld.Sampler.Sample(0, 0);
        Assert.IsNotNull(disabledGrid);
        Assert.AreEqual(0, disabledGrid!.MeanderErodedCubicMeters);
        Assert.AreEqual(0, disabledGrid.MeanderDepositedCubicMeters);
    }

    /// <summary>测试用可溶岩地质模型：全区域为高溶解度石灰岩，确保岩溶洞穴发育。</summary>
    private sealed class LimestoneGeology : IGeologyModel
    {
        public string Id => "test.geology.limestone";
        public int Version => 1;
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.lithology", "field.resistance"];

        public GeologySample Sample(GeologySampleContext context) =>
            new(0.58, 0.9, 38, context.Position.Z, VoxelMaterials.Limestone, 0.004)
            {
                Lithology = LithologyClass.Sedimentary,
                LithologyMix = new LithologyMix(0, 0, 0, 0, 0, 1, 0, 0, 0),
                Permeability = 0.5,
                FractureDensity = 0.4
            };
    }
}
