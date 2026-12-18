using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace EcoNext.Tests;

internal static class TestWorld
{
    public static WorldSettings FastSettings(int seed = 5) => new()
    {
        Seed = seed,
        VoxelSizeMeters = 16,
        RegionSizeMeters = 128,
        RegionHaloMeters = 64,
        MinimumElevationMeters = -256,
        MaximumElevationMeters = 256,
        GeologicalTimeYears = 1000,
        MaxConcurrentChunks = 4
    };

    public static TerrainPipeline CreateVoxelPipeline(params IVoxelScaleProcess[] processes)
    {
        var builder = new TerrainPipelineBuilder();
        foreach (var process in processes) builder.AddVoxelScaleProcess(process);
        return builder.Build();
    }

    public static string Hash(VoxelChunk chunk)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(chunk.StorageDensities.Span));
        hash.AppendData(MemoryMarshal.AsBytes(chunk.StorageMaterialIds.Span));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static void AssertSameData(VoxelChunk expected, VoxelChunk actual)
    {
        Assert.AreEqual(expected.Coordinate, actual.Coordinate);
        Assert.IsTrue(expected.StorageDensities.Span.SequenceEqual(actual.StorageDensities.Span));
        Assert.IsTrue(expected.StorageMaterialIds.Span.SequenceEqual(actual.StorageMaterialIds.Span));
    }

    public static void AssertFinite(RegionSample sample)
    {
        Assert.IsTrue(double.IsFinite(sample.ElevationMeters));
        Assert.IsTrue(double.IsFinite(sample.WaterSurfaceElevationMeters));
        Assert.IsTrue(double.IsFinite(sample.WaterDepthMeters));
        Assert.IsTrue(double.IsFinite(sample.Flow));
        Assert.IsTrue(double.IsFinite(sample.Slope));
        Assert.IsTrue(double.IsFinite(sample.RockHardness));
        Assert.IsTrue(double.IsFinite(sample.RockSolubility));
        Assert.IsTrue(double.IsFinite(sample.TalusAngleDegrees));
        Assert.IsTrue(double.IsFinite(sample.StratigraphicCoordinate));
        Assert.IsTrue(double.IsFinite(sample.SedimentGrainSizeMeters));
        Assert.IsTrue(double.IsFinite(sample.PrecipitationMillimetersPerYear));
        Assert.IsTrue(double.IsFinite(sample.TemperatureCelsius));
        Assert.IsTrue(double.IsFinite(sample.GlacierIceThicknessMeters));
        Assert.IsTrue(double.IsFinite(sample.VolcanicThicknessMeters));
        Assert.IsTrue(double.IsFinite(sample.EvaporationMillimetersPerYear));
        Assert.IsTrue(double.IsFinite(sample.Permeability));
        Assert.IsTrue(double.IsFinite(sample.WaterTableElevationMeters));
        Assert.IsTrue(double.IsFinite(sample.InfiltrationMillimetersPerYear));
        Assert.IsTrue(double.IsFinite(sample.WindDepositMeters));
        Assert.IsTrue(double.IsFinite(sample.FractureDensity));
        Assert.IsTrue(double.IsFinite(sample.BurialTemperatureCelsius));
        Assert.IsTrue(double.IsFinite(sample.ThermalMaturity));
        Assert.IsTrue(double.IsFinite(sample.CrustalRootThicknessMeters));
        Assert.IsTrue(double.IsFinite(sample.IsostaticAdjustmentMeters));
        Assert.IsTrue(double.IsFinite(sample.SoilMoisture));
        Assert.IsTrue(double.IsFinite(sample.SoilOrganicMatterKgPerSquareMeter));
        Assert.IsTrue(double.IsFinite(sample.SoilSalinityDecisiemensPerMeter));
        Assert.IsTrue(double.IsFinite(sample.WeatheringIndex));
        Assert.IsTrue(sample.SoilMoisture >= 0 && sample.SoilMoisture <= 1);
        Assert.IsTrue(sample.SoilSalinityDecisiemensPerMeter >= 0);
        Assert.IsTrue(sample.WaterDepthMeters >= 0);
        Assert.IsTrue(sample.WaterSurfaceElevationMeters >= sample.ElevationMeters);
    }
}
