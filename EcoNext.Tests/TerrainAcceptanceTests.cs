namespace EcoNext.Tests;

[TestClass]
public sealed class TerrainAcceptanceTests
{
    private static readonly ChunkCoordinate[] Coordinates =
    [
        new(0, 0, 1), new(1, 0, 1), new(-1, 0, 1), new(0, -1, 1)
    ];

    [TestMethod]
    public async Task SequentialParallelAndCacheRebuildProduceIdenticalChunks()
    {
        var sequentialSettings = TestWorld.FastSettings() with { MaxConcurrentChunks = 1 };
        using var sequential = TerrainWorld.Create(sequentialSettings);
        var expected = new Dictionary<ChunkCoordinate, string>();
        foreach (var coordinate in Coordinates)
            expected.Add(coordinate, TestWorld.Hash(await sequential.GenerateChunkAsync(coordinate)));

        using var parallel = TerrainWorld.Create(TestWorld.FastSettings());
        var actual = new Dictionary<ChunkCoordinate, string>();
        await foreach (var chunk in parallel.StreamChunksAsync(Coordinates.Reverse().Concat(Coordinates)))
            actual[chunk.Coordinate] = TestWorld.Hash(chunk);
        Assert.AreEqual(expected.Count, actual.Count);
        foreach (var pair in expected) Assert.AreEqual(pair.Value, actual[pair.Key]);

        sequential.ClearVolatileCaches();
        foreach (var coordinate in Coordinates.Reverse())
            Assert.AreEqual(expected[coordinate], TestWorld.Hash(await sequential.GenerateChunkAsync(coordinate)));
    }

    [TestMethod]
    public async Task AdjacentChunksShareExactDensityAndMaterialSamples()
    {
        // 关闭整块压缩以检验原始精度下的逐采样接缝一致性（压缩表示的边界容差由压缩测试覆盖）。
        using var world = TerrainWorld.Create(TestWorld.FastSettings() with { ChunkCompressionEnabled = false });
        var center = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 0));
        var east = await world.GenerateChunkAsync(new ChunkCoordinate(1, 0, 0));
        var north = await world.GenerateChunkAsync(new ChunkCoordinate(0, 1, 0));
        var above = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 1));

        for (var z = 0; z < center.CoreSize; z++)
        for (var y = 0; y < center.CoreSize; y++)
        {
            Assert.AreEqual(center.GetCell(center.CoreSize, y, z), east.GetCell(0, y, z));
            Assert.AreEqual(center.GetCell(center.CoreSize - 1, y, z), east.GetCell(-1, y, z));
        }

        for (var z = 0; z < center.CoreSize; z++)
        for (var x = 0; x < center.CoreSize; x++)
        {
            Assert.AreEqual(center.GetCell(x, center.CoreSize, z), north.GetCell(x, 0, z));
            Assert.AreEqual(center.GetCell(x, center.CoreSize - 1, z), north.GetCell(x, -1, z));
        }

        for (var y = 0; y < center.CoreSize; y++)
        for (var x = 0; x < center.CoreSize; x++)
        {
            Assert.AreEqual(center.GetCell(x, y, center.CoreSize), above.GetCell(x, y, 0));
            Assert.AreEqual(center.GetCell(x, y, center.CoreSize - 1), above.GetCell(x, y, -1));
        }
    }

    [TestMethod]
    public async Task DifferentSeedsChangeTerrainInPositiveAndNegativeCoordinates()
    {
        using var first = TerrainWorld.Create(TestWorld.FastSettings(5));
        using var second = TerrainWorld.Create(TestWorld.FastSettings(17));
        foreach (var coordinate in Coordinates)
        {
            var a = await first.GenerateChunkAsync(coordinate);
            var b = await second.GenerateChunkAsync(coordinate);
            Assert.AreNotEqual(TestWorld.Hash(a), TestWorld.Hash(b));
        }
    }

    [TestMethod]
    public async Task DefaultChunkContainsBothSidesOfTerrainInterface()
    {
        using var world = TerrainWorld.Create(new WorldSettings());
        var surface = world.Sampler.Sample(0, 0).ElevationMeters;
        var z = Math.Clamp((int)Math.Floor((surface - world.Definition.Settings.MinimumElevationMeters) /
            WorldDefinition.ChunkPhysicalSizeMeters), 0, world.Definition.VerticalChunkCount - 1);
        var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, z));
        var hasSolid = false;
        var hasNonSolid = false;
        for (var i = 0; i < chunk.Core.Densities.Length; i++)
        {
            var density = chunk.Core.Densities.Span[i];
            Assert.IsTrue(double.IsFinite(density));
            Assert.IsTrue(chunk.Palette.Contains(chunk.Core.MaterialIds.Span[i]));
            hasSolid |= density > 0;
            hasNonSolid |= density <= 0;
        }
        Assert.IsTrue(hasSolid);
        Assert.IsTrue(hasNonSolid);
    }

    [TestMethod]
    public async Task RegionAndVoxelOutputsAreFiniteAndInternallyConsistent()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        for (var y = -20; y <= 20; y += 2)
        for (var x = -20; x <= 20; x += 2)
        {
            var sample = world.Sampler.Sample(x, y);
            TestWorld.AssertFinite(sample);
            Assert.IsTrue(MaterialPalette.Default.Contains(sample.BedrockMaterialId));
        }

        foreach (var coordinate in Coordinates)
        {
            var chunk = await world.GenerateChunkAsync(coordinate);
            for (var i = 0; i < chunk.StorageDensities.Length; i++)
            {
                Assert.IsTrue(double.IsFinite(chunk.StorageDensities.Span[i]));
                var material = chunk.Palette.Get(chunk.StorageMaterialIds.Span[i]);
                if (material.IsAir || material.IsFluid) Assert.IsTrue(chunk.StorageDensities.Span[i] <= 0);
            }
        }
    }

    [TestMethod]
    public void SharedBoundaryFluxesAreEqualAndOpposite()
    {
        var capture = new CaptureWorldProcess();
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddWorldScaleProcess(capture).Build();
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        var context = capture.Context!;
        var origin = context.GetBoundaryState(new RegionCoordinate(0, 0));
        var east = context.GetBoundaryState(new RegionCoordinate(1, 0));
        var west = context.GetBoundaryState(new RegionCoordinate(-1, 0));
        var north = context.GetBoundaryState(new RegionCoordinate(0, 1));
        var south = context.GetBoundaryState(new RegionCoordinate(0, -1));

        AssertOpposite(origin.East, east.West, 1, 0);
        AssertOpposite(origin.West, west.East, -1, 0);
        AssertOpposite(origin.North, north.South, 0, 1);
        AssertOpposite(origin.South, south.North, 0, -1);
        Assert.AreSame(origin, context.GetBoundaryState(new RegionCoordinate(0, 0)));
    }

    [TestMethod]
    public void ErosionAndDepositionMassBalanceClosesWithinNumericalTolerance()
    {
        RegionMassBalance? balance = null;
        var observer = new CallbackRegionProcess(context => balance = context.MassBalance,
            dependencies: ["terrain.hydrology.surface"]);
        var pipeline = TerrainPipelineBuilder.CreateDefault().AddRegionScaleProcess(observer).Build();
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        _ = world.Sampler.Sample(0, 0);
        Assert.IsNotNull(balance);
        var total = balance.Eroded + balance.Deposited + balance.Exported + balance.Suspended;
        Assert.IsTrue(total > 0);
        Assert.IsTrue(Math.Abs(balance.Residual) <= Math.Max(1e-5, total * 1e-6),
            $"Residual {balance.Residual} exceeds tolerance for mass total {total}.");
    }

    private static void AssertOpposite(BoundaryFlux first, BoundaryFlux second, double directionX, double directionY)
    {
        Assert.AreEqual(first.WaterFlow, -second.WaterFlow);
        Assert.AreEqual(first.SedimentFlow, -second.SedimentFlow);
        Assert.AreEqual(first.WaterSurfaceElevationMeters, second.WaterSurfaceElevationMeters);
        Assert.AreEqual(directionX, first.DirectionX);
        Assert.AreEqual(directionY, first.DirectionY);
        Assert.AreEqual(-directionX, second.DirectionX);
        Assert.AreEqual(-directionY, second.DirectionY);
    }
}
