using EcoNext.Ecology;
using EcoNext.Query;

namespace EcoNext.Tests;

[TestClass]
public sealed class QueryTests
{
    [TestMethod]
    public async Task ColumnQueryMatchesChunkStorageIncludingNegativeCoordinates()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var definition = world.Definition;
        var samples = definition.SamplesPerChunk;
        var size = samples + 2;
        var spacing = definition.VoxelSizeMeters;

        foreach (var (worldX, worldY) in new[] { (0.0, 0.0), (32.0, 32.0), (-17.0, -40.0) })
        {
            var column = await world.QueryColumnAsync(worldX, worldY);
            Assert.AreEqual(definition.VerticalChunkCount * samples, column.Count);
            Assert.AreEqual(spacing, column.VoxelSizeMeters);
            Assert.AreEqual(definition.Settings.MinimumElevationMeters, column.OriginZ);

            var globalX = (long)Math.Round(worldX / spacing, MidpointRounding.AwayFromZero);
            var globalY = (long)Math.Round(worldY / spacing, MidpointRounding.AwayFromZero);
            Assert.AreEqual(globalX * spacing, column.WorldX, 1e-12);
            Assert.AreEqual(globalY * spacing, column.WorldY, 1e-12);
            var chunkX = (int)Math.Floor((double)globalX / samples);
            var chunkY = (int)Math.Floor((double)globalY / samples);
            var localX = (int)(globalX - chunkX * samples);
            var localY = (int)(globalY - chunkY * samples);

            for (var chunkZ = 0; chunkZ < definition.VerticalChunkCount; chunkZ++)
            {
                var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(chunkX, chunkY, chunkZ));
                var densities = chunk.StorageDensities.Span;
                var materials = chunk.StorageMaterialIds.Span;
                for (var localZ = 0; localZ < samples; localZ++)
                {
                    var columnIndex = chunkZ * samples + localZ;
                    var storageIndex = (localX + 1) + size * ((localY + 1) + size * (localZ + 1));
                    Assert.AreEqual(densities[storageIndex], column.GetDensity(columnIndex));
                    Assert.AreEqual(materials[storageIndex], column.GetMaterialId(columnIndex));
                    Assert.AreEqual(column.GetCell(columnIndex).Density, column.GetDensity(columnIndex));
                }
            }

            var surface = column.SurfaceIndex;
            if (surface >= 0)
            {
                Assert.IsTrue(column.GetDensity(surface) > 0);
                Assert.IsTrue(surface == column.Count - 1 || column.GetDensity(surface + 1) <= 0);
                Assert.AreEqual(column.GetElevationMeters(surface), column.SurfaceElevationMeters!.Value, 1e-12);
            }
            else
            {
                Assert.IsNull(column.SurfaceElevationMeters);
            }
        }
    }

    [TestMethod]
    public async Task RaycastFindsTerrainSurfaceAndRespectsDirectionAndEmbeddedOrigin()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var column = await world.QueryColumnAsync(32, 32);
        var surfaceIndex = column.SurfaceIndex;
        Assert.IsTrue(surfaceIndex >= 0, "Expected a solid surface in the selected column.");
        var surfaceZ = column.GetElevationMeters(surfaceIndex);
        var spacing = column.VoxelSizeMeters;

        var origin = new WorldPosition(column.WorldX, column.WorldY,
            world.Definition.Settings.MaximumElevationMeters + 64);
        var hit = await world.RaycastAsync(origin, new WorldPosition(0, 0, -1), 2048);
        Assert.IsNotNull(hit);
        var value = hit!.Value;
        Assert.AreEqual(column.WorldX, value.Position.X, 1e-6);
        Assert.AreEqual(column.WorldY, value.Position.Y, 1e-6);
        Assert.IsTrue(value.Position.Z > surfaceZ - 1e-6 && value.Position.Z <= surfaceZ + spacing + 1e-6,
            $"Hit Z {value.Position.Z} should lie between surface sample {surfaceZ} and next sample.");
        Assert.AreEqual(origin.Z - value.Position.Z, value.DistanceMeters, 1e-6);
        var normalLength = Math.Sqrt(value.Normal.X * value.Normal.X +
                                     value.Normal.Y * value.Normal.Y +
                                     value.Normal.Z * value.Normal.Z);
        Assert.AreEqual(1.0, normalLength, 1e-9);
        Assert.IsTrue(value.Normal.Z > 0, "Top surface normal should point upward.");

        var upward = await world.RaycastAsync(origin, new WorldPosition(0, 0, 1), 256);
        Assert.IsNull(upward, "Ray pointing away from terrain should not hit.");

        var embedded = await world.RaycastAsync(
            new WorldPosition(column.WorldX, column.WorldY, surfaceZ - spacing * 0.5),
            new WorldPosition(0, 0, 1), 64);
        Assert.IsNotNull(embedded);
        Assert.AreEqual(0, embedded!.Value.DistanceMeters);
        Assert.AreEqual(surfaceZ - spacing * 0.5, embedded.Value.Position.Z, 1e-9);
    }

    [TestMethod]
    public async Task SearchVoxelsAppliesBoundsMaterialElevationAndLimitFilters()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var column = await world.QueryColumnAsync(32, 32);
        var surfaceIndex = column.SurfaceIndex;
        Assert.IsTrue(surfaceIndex >= 0);
        var surfaceZ = column.GetElevationMeters(surfaceIndex);
        var surfaceCell = column.GetCell(surfaceIndex);
        var point = new WorldPosition(column.WorldX, column.WorldY, surfaceZ);
        var exactBounds = new WorldBounds(point.X, point.Y, point.Z, point.X, point.Y, point.Z);

        var filtered = await world.SearchVoxelsAsync(exactBounds, new VoxelQueryFilter
        {
            MaterialIds = [surfaceCell.MaterialId],
            MinimumDensity = 0
        });
        Assert.AreEqual(1, filtered.Count);
        Assert.AreEqual(point, filtered[0].Position);
        Assert.AreEqual(surfaceCell, filtered[0].Cell);
        Assert.AreEqual(new ChunkCoordinate(0, 0, (int)Math.Floor((surfaceZ + 256) / 64)), filtered[0].Chunk);

        var missing = await world.SearchVoxelsAsync(exactBounds, new VoxelQueryFilter
        {
            MaterialIds = [ushort.MaxValue]
        });
        Assert.AreEqual(0, missing.Count);

        var elevationFiltered = await world.SearchVoxelsAsync(exactBounds, new VoxelQueryFilter
        {
            MinimumElevationMeters = surfaceZ + 1
        });
        Assert.AreEqual(0, elevationFiltered.Count);
        var densityFiltered = await world.SearchVoxelsAsync(exactBounds, new VoxelQueryFilter
        {
            MaximumDensity = surfaceCell.Density - 1
        });
        Assert.AreEqual(0, densityFiltered.Count);

        var wideBounds = new WorldBounds(16, 16, surfaceZ - 16, 48, 48, surfaceZ + 16);
        var limited = await world.SearchVoxelsAsync(wideBounds, new VoxelQueryFilter { Limit = 3 });
        Assert.AreEqual(3, limited.Count);
        Assert.IsTrue(limited.All(match => wideBounds.Contains(match.Position)));
    }

    [TestMethod]
    public void SamplerExposesEnvironmentAndVegetationAndVegetationRangeQueries()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var environment = world.SampleEnvironment(12, 20);
        var samplerEnvironment = world.Sampler.SampleEnvironment(12, 20);
        Assert.AreEqual(environment.PrecipitationMillimetersPerYear, samplerEnvironment.PrecipitationMillimetersPerYear);
        Assert.AreEqual(environment.SoilPh, samplerEnvironment.SoilPh);

        var vegetation = world.SetVegetation(ExampleSpeciesPool.Create(),
            new EcologySettings { EcologicalYears = 30, TimeStepYears = 10 });
        var sample = world.SampleVegetation(12, 20);
        var samplerVegetation = world.Sampler.SampleVegetation(12, 20);
        Assert.AreEqual(sample.TotalCoverage, samplerVegetation.TotalCoverage);
        Assert.AreEqual(sample.LeafAreaIndex, samplerVegetation.LeafAreaIndex);

        var range = vegetation.QueryRange(-32, -32, 32, 32, _ => true);
        Assert.AreEqual(25, range.Count);
        Assert.AreEqual(25, range.Select(match => (match.CellX, match.CellY)).Distinct().Count());
        Assert.IsTrue(range.All(match =>
            Math.Abs(match.WorldX - (match.CellX + 0.5) * vegetation.CellSizeMeters) < 1e-12 &&
            Math.Abs(match.WorldY - (match.CellY + 0.5) * vegetation.CellSizeMeters) < 1e-12 &&
            match.Sample.LeafAreaIndex >= 0));
        var filtered = vegetation.QueryRange(-32, -32, 32, 32,
            s => s.TotalCoverage > 0.5 + 1e9);
        Assert.AreEqual(0, filtered.Count);
        var center = range.Single(match => match.CellX == 0 && match.CellY == 0);
        Assert.AreEqual(vegetation.Sample(center.WorldX, center.WorldY).TotalCoverage,
            center.Sample.TotalCoverage);
    }
}
