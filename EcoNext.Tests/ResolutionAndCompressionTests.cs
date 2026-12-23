namespace EcoNext.Tests;

[TestClass]
public sealed class ResolutionAndCompressionTests
{
    [TestMethod]
    public void PresetsUseFixedPhysicalChunksAndExpectedSampleCounts()
    {
        double[] resolutions = [16, 8, 4, 2, 1, 0.5, 0.25, 0.125, 0.0625, 0.05];
        foreach (var resolution in resolutions)
        {
            using var world = TerrainWorld.Create(new WorldSettings { VoxelSizeMeters = resolution });
            var expected = (int)Math.Round(64 / resolution);
            Assert.AreEqual(expected, world.Definition.SamplesPerChunk);
            Assert.AreEqual(64.0, WorldDefinition.ChunkPhysicalSizeMeters);
            Assert.AreEqual(64.0 / expected, world.Definition.VoxelSizeMeters);
            Assert.AreEqual(96, world.Definition.VerticalChunkCount);
        }

        using var preset = TerrainWorld.Create(new WorldSettings
        {
            VoxelSizeMeters = TerrainResolution.Meters0_5
        });
        Assert.AreEqual(128, preset.Definition.SamplesPerChunk);
    }

    [TestMethod]
    public void CustomResolutionIsNormalizedToFixedChunk()
    {
        using var world = TerrainWorld.Create(new WorldSettings { VoxelSizeMeters = 0.3 });
        Assert.AreEqual(213, world.Definition.SamplesPerChunk);
        Assert.AreEqual(64.0 / 213, world.Definition.VoxelSizeMeters);
    }

    [TestMethod]
    public void AirWaterAndSingleMaterialConstantBlocksUseOneSample()
    {
        foreach (var (material, density) in new[]
                 {
                     (VoxelMaterials.Air, -1.0), (VoxelMaterials.FreshWater, -1.0),
                     (VoxelMaterials.SaltWater, -1.0), (VoxelMaterials.Granite, 1.0)
                 })
        {
            const int n = 4;
            var length = (n + 2) * (n + 2) * (n + 2);
            var densities = new double[length];
            var materials = new ushort[length];
            Array.Fill(densities, density);
            Array.Fill(materials, material);
            var representation = ChunkCompression.Compress(densities, materials, n);
            Assert.AreEqual(ChunkRepresentationKind.Constant, representation.Kind);
            Assert.AreEqual(1, representation.SampleCountPerAxis);
            Assert.AreEqual(1, representation.Densities.Length);
            Assert.AreEqual(1, representation.MaterialIds.Length);
            Assert.AreEqual(64.0, representation.CompressionRatio);
            for (var z = -1; z <= n; z++)
            for (var y = -1; y <= n; y++)
            for (var x = -1; x <= n; x++)
                Assert.AreEqual(new VoxelCell(density, material), representation.SampleSource(x, y, z));
        }
    }

    [TestMethod]
    public void LinearSingleMaterialBlockDownsamplesWithoutVisibleError()
    {
        const int n = 4;
        var size = n + 2;
        var densities = new double[size * size * size];
        var materials = new ushort[densities.Length];
        for (var z = -1; z <= n; z++)
        for (var y = -1; y <= n; y++)
        for (var x = -1; x <= n; x++)
        {
            var index = x + 1 + size * (y + 1 + size * (z + 1));
            densities[index] = x + 2 * y + 3 * z;
            materials[index] = VoxelMaterials.Granite;
        }

        var representation = ChunkCompression.Compress(densities, materials, n, 1e-6);
        Assert.AreEqual(ChunkRepresentationKind.Downsampled, representation.Kind);
        Assert.AreEqual(1, representation.SampleCountPerAxis);
        Assert.IsTrue(representation.MaxDensityErrorMeters <= 1e-6);
        Assert.AreEqual(0, representation.MaterialMismatchCount);
        for (var z = -1; z <= n; z++)
        for (var y = -1; y <= n; y++)
        for (var x = -1; x <= n; x++)
        {
            var cell = representation.SampleSource(x, y, z);
            Assert.AreEqual(x + 2 * y + 3 * z, cell.Density, 1e-5);
            Assert.AreEqual(VoxelMaterials.Granite, cell.MaterialId);
        }
    }

    [TestMethod]
    public void HighFrequencyDensityAndMaterialTransitionsRemainFullPrecision()
    {
        const int n = 4;
        var size = n + 2;
        var densities = new double[size * size * size];
        var materials = new ushort[densities.Length];
        for (var i = 0; i < densities.Length; i++)
        {
            densities[i] = (i * 17 % 31) * 0.37;
            materials[i] = i % 2 == 0 ? VoxelMaterials.Granite : VoxelMaterials.Basalt;
        }

        var first = ChunkCompression.Compress(densities, materials, n, 0.01);
        var second = ChunkCompression.Compress(densities, materials, n, 0.01);
        Assert.AreEqual(ChunkRepresentationKind.Full, first.Kind);
        Assert.AreEqual(n, first.SampleCountPerAxis);
        Assert.AreEqual(first.ContentFingerprint, second.ContentFingerprint);
        Assert.IsTrue(first.Densities.Span.SequenceEqual(densities));
        Assert.IsTrue(first.MaterialIds.Span.SequenceEqual(materials));
    }

    [TestMethod]
    public async Task ConstantChunkExposesCompressedAndFullViews()
    {
        var process = new UniformVoxelProcess();
        var settings = TestWorld.FastSettings() with { VoxelSizeMeters = 4 };
        using var world = TerrainWorld.Create(settings, TestWorld.CreateVoxelPipeline(process));
        var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 0));
        Assert.AreEqual(16, chunk.CoreSize);
        Assert.AreEqual(18, chunk.StorageSize);
        Assert.AreEqual(ChunkRepresentationKind.Constant, chunk.Representation.Kind);
        Assert.AreEqual(1, chunk.Representation.Densities.Length);
        Assert.AreEqual(18 * 18 * 18, chunk.StorageDensities.Length);
        Assert.AreEqual(new VoxelCell(-1, VoxelMaterials.Air), chunk.GetCell(15, 15, 15));
    }

    [TestMethod]
    public async Task LruCacheEvictsByCompressedSizeAndRebuildsIdentically()
    {
        var settings = TestWorld.FastSettings() with { VoxelSizeMeters = 4 };
        var pipeline = TestWorld.CreateVoxelPipeline(new UniformVoxelProcess());
        using var initialWorld = TerrainWorld.Create(settings, pipeline);
        var initial = await initialWorld.GenerateChunkAsync(new ChunkCoordinate(0, 0, 0));
        var store = new MemoryChunkStore(initial.CompressedSizeInBytes * 2);
        using var world = TerrainWorld.Create(settings, pipeline, store);
        var first = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 0));
        var second = await world.GenerateChunkAsync(new ChunkCoordinate(1, 0, 0));
        var third = await world.GenerateChunkAsync(new ChunkCoordinate(2, 0, 0));

        Assert.AreEqual(2, store.Count);
        Assert.IsTrue(store.CurrentSizeInBytes <= store.MaxSizeInBytes);
        Assert.IsFalse(store.TryGet(first.WorldFingerprint, first.Coordinate, out _));
        Assert.IsTrue(store.TryGet(second.WorldFingerprint, second.Coordinate, out _));
        Assert.IsTrue(store.TryGet(third.WorldFingerprint, third.Coordinate, out _));
        var rebuilt = await world.GenerateChunkAsync(first.Coordinate);
        TestWorld.AssertSameData(first, rebuilt);
        Assert.AreEqual(2, store.Count);
    }

    [TestMethod]
    public async Task ZeroCapacityCacheStillKeepsGenerationDeterministic()
    {
        var process = new UniformVoxelProcess();
        var settings = TestWorld.FastSettings() with { MaxCacheSizeBytes = 0 };
        using var world = TerrainWorld.Create(settings, TestWorld.CreateVoxelPipeline(process));
        var coordinate = new ChunkCoordinate(0, 0, 0);
        var first = await world.GenerateChunkAsync(coordinate);
        var second = await world.GenerateChunkAsync(coordinate);
        Assert.AreNotSame(first, second);
        Assert.AreEqual(2, process.ExecutionCount);
        TestWorld.AssertSameData(first, second);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task QuarterMeterWorldFullyGenerates256CubedSamples()
    {
        var process = new UniformVoxelProcess();
        var settings = TestWorld.FastSettings() with { VoxelSizeMeters = 0.25 };
        using var world = TerrainWorld.Create(settings, TestWorld.CreateVoxelPipeline(process));
        var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 0));
        Assert.AreEqual(256, chunk.CoreSize);
        Assert.AreEqual(258 * 258 * 258, process.LastGeneratedSampleCount);
        Assert.AreEqual(ChunkRepresentationKind.Constant, chunk.Representation.Kind);
        Assert.AreEqual(1, chunk.Representation.Densities.Length);
        Assert.AreEqual(new VoxelCell(-1, VoxelMaterials.Air), chunk.GetCell(255, 255, 255));
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task HalfMeterChunkWithAndWithoutCompressionHaveIdenticalFullSamples()
    {
        var settings = TestWorld.FastSettings() with
        {
            VoxelSizeMeters = 0.5,
            ChunkCompressionEnabled = true,
            MaxCacheSizeBytes = 0
        };
        using var compressedWorld = TerrainWorld.Create(settings);
        using var fullWorld = TerrainWorld.Create(settings with { ChunkCompressionEnabled = false });
        var coordinate = new ChunkCoordinate(0, 0, 0);
        var compressed = await compressedWorld.GenerateChunkAsync(coordinate);
        var full = await fullWorld.GenerateChunkAsync(coordinate);
        // 细精度单遍生成后压缩的结果必须与对完整存储调用公开压缩接口逐位一致。
        var expected = ChunkCompression.Compress(full.StorageDensities.Span, full.StorageMaterialIds.Span,
            full.CoreSize, settings.CompressionDensityToleranceMeters);
        Assert.AreEqual(expected.Kind, compressed.Representation.Kind);
        Assert.AreEqual(expected.SampleCountPerAxis, compressed.Representation.SampleCountPerAxis);
        Assert.AreEqual(expected.MaxDensityErrorMeters, compressed.Representation.MaxDensityErrorMeters);
        Assert.AreEqual(expected.ContentFingerprint, compressed.Representation.ContentFingerprint);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task FourMeterAndHalfMeterWorldsMatchAtSharedPhysicalSamples()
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
            GeologicalTimeYears = 1000,
            ChunkCompressionEnabled = false,
            MaxCacheSizeBytes = 0
        };
        var fineSettings = coarseSettings with { VoxelSizeMeters = 0.5 };
        using var coarse = TerrainWorld.Create(coarseSettings);
        using var fine = TerrainWorld.Create(fineSettings);
        var coordinate = new ChunkCoordinate(0, 0, 1);
        var coarseChunk = await coarse.GenerateChunkAsync(coordinate);
        var fineChunk = await fine.GenerateChunkAsync(coordinate);

        for (var z = 0; z < 16; z++)
        for (var y = 0; y < 16; y++)
        for (var x = 0; x < 16; x++)
        {
            var expected = coarseChunk.GetCell(x, y, z);
            var actual = fineChunk.GetCell(x * 8, y * 8, z * 8);
            Assert.AreEqual(expected.Density, actual.Density, 1e-4);
            Assert.AreEqual(expected.MaterialId, actual.MaterialId);
        }
    }

    [TestMethod]
    public async Task SampledAndFullStoragePipelinesMatchExactly()
    {
        var settings = TestWorld.FastSettings() with
        {
            VoxelSizeMeters = 4,
            ChunkCompressionEnabled = false,
            MaxCacheSizeBytes = 0
        };
        using var sampled = TerrainWorld.Create(settings);
        var fullPipeline = TerrainPipelineBuilder.CreateDefault().AddVoxelScaleProcess(new NoOpVoxelProcess
        {
            Id = "test.voxel.force_full_storage",
            Dependencies = ["terrain.voxel.karst"],
            ProvidedFields = ["test.force_full_storage"]
        }).Build();
        using var full = TerrainWorld.Create(settings, fullPipeline);
        var coordinate = new ChunkCoordinate(0, 0, 4);
        var expected = await full.GenerateChunkAsync(coordinate);
        var actual = await sampled.GenerateChunkAsync(coordinate);
        TestWorld.AssertSameData(expected, actual);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DefaultSampledPipelineCompressesPureAirWithoutFullOutput()
    {
        var settings = new WorldSettings { VoxelSizeMeters = 0.25, MaxCacheSizeBytes = 0 };
        using var world = TerrainWorld.Create(settings);
        var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0,
            world.Definition.VerticalChunkCount - 1));
        Assert.AreEqual(256, chunk.CoreSize);
        Assert.AreEqual(ChunkRepresentationKind.Constant, chunk.Representation.Kind);
        Assert.AreEqual(1, chunk.Representation.Densities.Length);
        Assert.AreEqual(VoxelMaterials.Air, chunk.GetCell(0, 0, 0).MaterialId);
    }

    private sealed class UniformVoxelProcess : IVoxelScaleProcess
    {
        public string Id => "test.voxel.uniform";
        public int Version => 1;
        public IReadOnlyList<string> ProvidedFields { get; } = ["test.uniform"];
        public int ExecutionCount { get; private set; }
        public int LastGeneratedSampleCount { get; private set; }

        public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
        {
            ExecutionCount++;
            LastGeneratedSampleCount = context.Densities.Length;
            for (var i = 0; i < context.Densities.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                context.Densities[i] = -1;
                context.MaterialIds[i] = VoxelMaterials.Air;
            }
        }
    }
}
