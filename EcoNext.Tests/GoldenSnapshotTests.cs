using System.Text.Json;

namespace EcoNext.Tests;

[TestClass]
public sealed class GoldenSnapshotTests
{
    private const string UpdateVariable = "ECONEXT_UPDATE_GOLDEN";
    private static readonly string ProjectDirectory = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
    private static readonly string SourceSnapshotPath = Path.Combine(ProjectDirectory, "Snapshots", "v0.5.json");
    private static readonly string OutputSnapshotPath = Path.Combine(AppContext.BaseDirectory, "Snapshots", "v0.5.json");
    private static readonly string LegacySnapshotPath = Path.Combine(AppDirectory(), "Snapshots", "v0.3.json");

    private static string AppDirectory() => AppContext.BaseDirectory;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    [TestMethod]
    public async Task FixedWorldMatchesGoldenStatisticsAndChunkHashes()
    {
        var actual = await Capture();
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SourceSnapshotPath)!);
            await File.WriteAllTextAsync(SourceSnapshotPath,
                JsonSerializer.Serialize(actual, JsonOptions) + Environment.NewLine);
            return;
        }

        var expected = JsonSerializer.Deserialize<GoldenSnapshot>(
            await File.ReadAllTextAsync(OutputSnapshotPath)) ?? throw new InvalidOperationException("Invalid snapshot.");
        Assert.AreEqual(1, expected.SchemaVersion);
        Assert.AreEqual(expected.WorldFingerprint, actual.WorldFingerprint);
        Assert.AreEqual(expected.Region.SampleCount, actual.Region.SampleCount);
        Assert.AreEqual(expected.Region.LandCount, actual.Region.LandCount);
        Assert.AreEqual(expected.Region.RiverCount, actual.Region.RiverCount);
        Assert.AreEqual(expected.Region.MaximumElevationMeters, actual.Region.MaximumElevationMeters);
        Assert.AreEqual(expected.Region.MeanElevationMeters, actual.Region.MeanElevationMeters);
        Assert.AreEqual(expected.Region.MeanPrecipitationMillimetersPerYear,
            actual.Region.MeanPrecipitationMillimetersPerYear);
        Assert.HasCount(expected.Chunks.Length, actual.Chunks);
        for (var i = 0; i < expected.Chunks.Length; i++)
        {
            Assert.AreEqual(expected.Chunks[i].Coordinate, actual.Chunks[i].Coordinate);
            Assert.AreEqual(expected.Chunks[i].Sha256, actual.Chunks[i].Sha256);
            Assert.AreEqual(expected.Chunks[i].OutputSamples, actual.Chunks[i].OutputSamples);
            Assert.AreEqual(expected.Chunks[i].RepresentationKind, actual.Chunks[i].RepresentationKind);
            Assert.AreEqual(expected.Chunks[i].ContentFingerprint, actual.Chunks[i].ContentFingerprint);
            CollectionAssert.AreEqual(expected.Chunks[i].MaterialCounts, actual.Chunks[i].MaterialCounts);
        }
    }

    [TestMethod]
    public async Task LegacyPipelineWithV04CapabilitiesDisabledReproducesV03Output()
    {
        var settings = new WorldSettings
        {
            Seed = 5,
            MaxConcurrentChunks = 4,
            TectonicEvolutionEnabled = false,
            IsostasyEnabled = false,
            DiagenesisEnabled = false,
            EruptionPhysicsEnabled = false,
            FractureAnisotropyEnabled = false,
            PhysicalClimateEnabled = false,
            PhysicalHydrologyEnabled = false,
            PhysicalSurfaceProcessesEnabled = false,
            SoilGenesisEnabled = false,
            CoupledIterations = 1
        };
        using var world = TerrainWorld.Create(settings, TerrainPipeline.CreateLegacyV03());
        var expected = JsonSerializer.Deserialize<GoldenSnapshot>(
            await File.ReadAllTextAsync(LegacySnapshotPath)) ?? throw new InvalidOperationException("Invalid snapshot.");
        var actual = await Capture(world, settings);

        Assert.AreEqual(expected.Region.SampleCount, actual.Region.SampleCount);
        Assert.AreEqual(expected.Region.LandCount, actual.Region.LandCount);
        Assert.AreEqual(expected.Region.RiverCount, actual.Region.RiverCount);
        Assert.AreEqual(expected.Region.MaximumElevationMeters, actual.Region.MaximumElevationMeters, 1e-4);
        Assert.AreEqual(expected.Region.MeanElevationMeters, actual.Region.MeanElevationMeters, 1e-4);
        Assert.AreEqual(expected.Region.MeanPrecipitationMillimetersPerYear,
            actual.Region.MeanPrecipitationMillimetersPerYear, 1e-4);
        Assert.HasCount(expected.Chunks.Length, actual.Chunks);
        for (var i = 0; i < expected.Chunks.Length; i++)
        {
            Assert.AreEqual(expected.Chunks[i].Coordinate, actual.Chunks[i].Coordinate);
            Assert.AreEqual(expected.Chunks[i].Sha256, actual.Chunks[i].Sha256);
            Assert.AreEqual(expected.Chunks[i].OutputSamples, actual.Chunks[i].OutputSamples);
            Assert.AreEqual(expected.Chunks[i].RepresentationKind, actual.Chunks[i].RepresentationKind);
            Assert.AreEqual(expected.Chunks[i].ContentFingerprint, actual.Chunks[i].ContentFingerprint);
        }
    }

    private static async Task<GoldenSnapshot> Capture()
    {
        var settings = new WorldSettings { Seed = 5, MaxConcurrentChunks = 4 };
        using var world = TerrainWorld.Create(settings);
        return await Capture(world, settings);
    }

    private static async Task<GoldenSnapshot> Capture(TerrainWorld world, WorldSettings settings)
    {
        var sampleCount = 0;
        var landCount = 0;
        var riverCount = 0;
        var maximumElevation = double.NegativeInfinity;
        var elevationTotal = 0.0;
        var precipitationTotal = 0.0;
        for (var y = -128; y < 128; y++)
        for (var x = -128; x < 128; x++)
        {
            var sample = world.Sampler.Sample(x, y);
            TestWorld.AssertFinite(sample);
            sampleCount++;
            if (sample.ElevationMeters > settings.SeaLevelMeters) landCount++;
            if (sample.Flow * settings.HorizontalVoxelSizeMeters * settings.HorizontalVoxelSizeMeters >= 700000)
                riverCount++;
            maximumElevation = Math.Max(maximumElevation, sample.ElevationMeters);
            elevationTotal += sample.ElevationMeters;
            precipitationTotal += sample.PrecipitationMillimetersPerYear;
        }

        ChunkCoordinate[] coordinates = [new(0, 0, 32), new(-1, -1, 32), new(1, -1, 32)];
        var chunks = new List<ChunkSnapshot>();
        foreach (var coordinate in coordinates)
        {
            var chunk = await world.GenerateChunkAsync(coordinate);
            var counts = new long[MaterialPalette.Default.Materials.Max(material => material.Id) + 1];
            foreach (var material in chunk.Core.MaterialIds.Span) counts[material]++;
            chunks.Add(new ChunkSnapshot(coordinate, TestWorld.Hash(chunk), chunk.OutputSampleCountPerAxis,
                chunk.Representation.Kind.ToString(), chunk.Representation.ContentFingerprint, counts));
        }

        return new GoldenSnapshot(
            1,
            world.Definition.ConfigurationFingerprint,
            new RegionSnapshot(sampleCount, landCount, riverCount, maximumElevation,
                elevationTotal / sampleCount, precipitationTotal / sampleCount),
            chunks.ToArray());
    }

    private sealed record GoldenSnapshot(
        int SchemaVersion,
        string WorldFingerprint,
        RegionSnapshot Region,
        ChunkSnapshot[] Chunks);

    private sealed record RegionSnapshot(
        int SampleCount,
        int LandCount,
        int RiverCount,
        double MaximumElevationMeters,
        double MeanElevationMeters,
        double MeanPrecipitationMillimetersPerYear);

    private sealed record ChunkSnapshot(
        ChunkCoordinate Coordinate,
        string Sha256,
        int OutputSamples,
        string RepresentationKind,
        string ContentFingerprint,
        long[] MaterialCounts);
}
