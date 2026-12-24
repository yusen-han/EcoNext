using EcoNext.Ecology;
using EcoNext.Serialization;

namespace EcoNext.Tests;

[TestClass]
public sealed class SerializationTests
{
    [TestMethod]
    public async Task SnapshotRoundTripPreservesChunksAndImportsIntoMatchingWorld()
    {
        var pipeline = TerrainPipeline.CreateDefault();
        var settings = TestWorld.FastSettings();
        using var world = TerrainWorld.Create(settings, pipeline);
        var vegetation = world.SetVegetation(ExampleSpeciesPool.Create(),
            new EcologySettings { EcologicalYears = 30, TimeStepYears = 10 });

        ChunkCoordinate? surfaceCoordinate = null;
        ChunkCoordinate? constantCoordinate = null;
        for (var z = 0; z < world.Definition.VerticalChunkCount; z++)
        {
            var coordinate = new ChunkCoordinate(0, 0, z);
            var chunk = await world.GenerateChunkAsync(coordinate);
            if (chunk.Representation.Kind == ChunkRepresentationKind.Constant)
                constantCoordinate ??= coordinate;
            else
                surfaceCoordinate ??= coordinate;
        }
        Assert.IsNotNull(constantCoordinate, "Expected at least one constant chunk.");
        Assert.IsNotNull(surfaceCoordinate, "Expected at least one non-constant chunk.");

        var coordinates = new List<ChunkCoordinate>
        {
            surfaceCoordinate.Value,
            constantCoordinate.Value,
            new(-1, 0, surfaceCoordinate.Value.Z)
        };
        var snapshot = await world.CaptureSnapshotAsync(coordinates);

        Assert.AreEqual(settings.Seed, snapshot.Seed);
        Assert.AreEqual(world.Definition.ConfigurationFingerprint, snapshot.WorldFingerprint);
        Assert.AreEqual(world.Definition.SamplesPerChunk, snapshot.SamplesPerChunk);
        Assert.AreEqual(world.Definition.VoxelSizeMeters, snapshot.VoxelSizeMeters);
        Assert.AreEqual(settings.MinimumElevationMeters, snapshot.MinimumElevationMeters);
        Assert.AreEqual(settings.MaximumElevationMeters, snapshot.MaximumElevationMeters);
        Assert.AreEqual(world.Definition.VerticalChunkCount, snapshot.VerticalChunkCount);
        Assert.AreEqual(vegetation.SpeciesFingerprint, snapshot.SpeciesFingerprint);
        Assert.AreEqual(17, snapshot.ProcessVersions["terrain.hydrology.surface"]);
        Assert.AreEqual(6, snapshot.ProcessVersions["terrain.voxel.density"]);
        CollectionAssert.AreEqual(
            coordinates.Distinct().OrderBy(c => c.X).ThenBy(c => c.Y).ThenBy(c => c.Z).ToArray(),
            snapshot.Chunks.Select(c => c.Coordinate).ToArray());

        using var stream = new MemoryStream();
        snapshot.Write(stream);
        Assert.IsTrue(stream.Length > 0);
        stream.Position = 0;
        var restored = TerrainSnapshot.Read(stream);

        Assert.AreEqual(snapshot.Seed, restored.Seed);
        Assert.AreEqual(snapshot.WorldFingerprint, restored.WorldFingerprint);
        Assert.AreEqual(snapshot.SpeciesFingerprint, restored.SpeciesFingerprint);
        Assert.AreEqual(snapshot.VoxelSizeMeters, restored.VoxelSizeMeters);
        Assert.AreEqual(snapshot.SimulationVoxelSizeMeters, restored.SimulationVoxelSizeMeters);
        Assert.AreEqual(snapshot.MinimumElevationMeters, restored.MinimumElevationMeters);
        Assert.AreEqual(snapshot.MaximumElevationMeters, restored.MaximumElevationMeters);
        Assert.AreEqual(snapshot.SamplesPerChunk, restored.SamplesPerChunk);
        Assert.AreEqual(snapshot.VerticalChunkCount, restored.VerticalChunkCount);
        CollectionAssert.AreEqual(snapshot.ProcessVersions.ToArray(), restored.ProcessVersions.ToArray());
        Assert.AreEqual(snapshot.Palette.Materials.Count, restored.Palette.Materials.Count);
        Assert.AreEqual(snapshot.Chunks.Count, restored.Chunks.Count);
        for (var i = 0; i < snapshot.Chunks.Count; i++)
        {
            var expected = snapshot.Chunks[i];
            var actual = restored.Chunks[i];
            Assert.AreEqual(expected.Coordinate, actual.Coordinate);
            Assert.AreEqual(expected.Origin, actual.Origin);
            Assert.AreEqual(expected.Representation.Kind, actual.Representation.Kind);
            Assert.AreEqual(expected.Representation.SourceSampleCountPerAxis,
                actual.Representation.SourceSampleCountPerAxis);
            Assert.AreEqual(expected.Representation.SampleCountPerAxis, actual.Representation.SampleCountPerAxis);
            Assert.AreEqual(expected.Representation.MaxDensityErrorMeters,
                actual.Representation.MaxDensityErrorMeters);
            Assert.AreEqual(expected.Representation.MaterialMismatchCount,
                actual.Representation.MaterialMismatchCount);
            Assert.AreEqual(expected.Representation.ContentFingerprint,
                actual.Representation.ContentFingerprint);
            Assert.IsTrue(expected.Representation.Densities.Span.SequenceEqual(actual.Representation.Densities.Span));
            Assert.IsTrue(expected.Representation.MaterialIds.Span.SequenceEqual(actual.Representation.MaterialIds.Span));
            Assert.IsTrue(expected.StorageDensities.Span.SequenceEqual(actual.StorageDensities.Span));
        }

        using var loaded = TerrainWorld.Create(settings, pipeline);
        restored.ImportInto(loaded);
        using var regenerated = TerrainWorld.Create(settings, pipeline);
        foreach (var coordinate in coordinates)
        {
            var expected = await world.GenerateChunkAsync(coordinate);
            var loadedChunk = await loaded.GenerateChunkAsync(coordinate);
            var regeneratedChunk = await regenerated.GenerateChunkAsync(coordinate);
            Assert.AreEqual(expected.CacheFingerprint, loadedChunk.CacheFingerprint);
            TestWorld.AssertSameData(expected, loadedChunk);
            Assert.AreEqual(TestWorld.Hash(expected), TestWorld.Hash(regeneratedChunk));
        }

        using var mismatched = TerrainWorld.Create(new WorldSettings
        {
            Seed = settings.Seed + 1,
            VoxelSizeMeters = settings.VoxelSizeMeters,
            SimulationVoxelSizeMeters = settings.SimulationVoxelSizeMeters,
            RegionSizeMeters = settings.RegionSizeMeters,
            RegionHaloMeters = settings.RegionHaloMeters,
            MinimumElevationMeters = settings.MinimumElevationMeters,
            MaximumElevationMeters = settings.MaximumElevationMeters,
            GeologicalTimeYears = settings.GeologicalTimeYears,
            MaxConcurrentChunks = settings.MaxConcurrentChunks,
            MaxCacheSizeBytes = settings.MaxCacheSizeBytes
        }, pipeline);
        Assert.ThrowsExactly<InvalidOperationException>(() => restored.ImportInto(mismatched));
    }

    [TestMethod]
    public async Task SnapshotReadRejectsInvalidAndTruncatedData()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var coordinate = new ChunkCoordinate(0, 0, 0);
        var snapshot = await world.CaptureSnapshotAsync([coordinate]);
        using var stream = new MemoryStream();
        snapshot.Write(stream);
        var bytes = stream.ToArray();

        Assert.ThrowsExactly<InvalidDataException>(() =>
            TerrainSnapshot.Read(new MemoryStream("NOPE"u8.ToArray())));
        var badVersion = (byte[])bytes.Clone();
        BitConverter.TryWriteBytes(badVersion.AsSpan(4, 4), TerrainSnapshot.FormatVersion + 1);
        Assert.ThrowsExactly<InvalidDataException>(() => TerrainSnapshot.Read(new MemoryStream(badVersion)));
        Assert.ThrowsExactly<InvalidDataException>(() =>
            TerrainSnapshot.Read(new MemoryStream(bytes[..(bytes.Length / 2)])));
        Assert.ThrowsExactly<InvalidDataException>(() =>
            TerrainSnapshot.Read(new MemoryStream(bytes[..8])));
    }
}
