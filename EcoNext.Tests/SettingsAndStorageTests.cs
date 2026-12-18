namespace EcoNext.Tests;

[TestClass]
public sealed class SettingsAndStorageTests
{
    [TestMethod]
    public void InvalidSettingsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TerrainWorld.Create(
            new WorldSettings { VoxelSizeMeters = 0.04 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => TerrainWorld.Create(
            new WorldSettings { VoxelSizeMeters = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => TerrainWorld.Create(
            new WorldSettings { SimulationVoxelSizeMeters = 0 }));
        Assert.Throws<ArgumentException>(() => TerrainWorld.Create(
            new WorldSettings { MinimumElevationMeters = 10, MaximumElevationMeters = 0 }));
        Assert.Throws<ArgumentException>(() => TerrainWorld.Create(
            new WorldSettings { PrevailingWind = System.Numerics.Vector2.Zero }));
    }

    [TestMethod]
    public async Task InvalidVerticalChunkCoordinatesAreRejected()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            world.GenerateChunkAsync(new ChunkCoordinate(0, 0, -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            world.GenerateChunkAsync(new ChunkCoordinate(0, 0, world.Definition.VerticalChunkCount)));
    }

    [TestMethod]
    public void MaterialPaletteRejectsDuplicateIdsAndMissingAir()
    {
        var air = MaterialPalette.Default.Get(VoxelMaterials.Air);
        Assert.Throws<ArgumentException>(() => new MaterialPalette([air, air]));
        Assert.Throws<ArgumentException>(() => new MaterialPalette(
            [MaterialPalette.Default.Get(VoxelMaterials.Granite)]));
    }

    [TestMethod]
    public void MemoryStoresAreIsolatedByWorldFingerprint()
    {
        var states = new MemoryWorldStateStore();
        var state = new RegionBoundaryState(new RegionCoordinate(-2, 3), default, default, default, default);
        states.StoreRegionBoundaries("world-a", state);
        Assert.IsTrue(states.TryGetRegionBoundaries("world-a", state.Coordinate, out var loaded));
        Assert.AreEqual(state, loaded);
        Assert.IsFalse(states.TryGetRegionBoundaries("world-b", state.Coordinate, out _));
    }
}
