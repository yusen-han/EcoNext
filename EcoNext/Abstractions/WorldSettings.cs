using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace EcoNext;

public sealed record WorldSettings
{
    public int Seed { get; init; } = 5;
    public int ChunkSize { get; init; } = 64;
    public int RegionSizeInChunks { get; init; } = 2;
    public int RegionHaloSize { get; init; } = 16;
    public double HorizontalVoxelSizeMeters { get; init; } = 32;
    public double VerticalVoxelSizeMeters { get; init; } = 32;
    public double MinimumElevationMeters { get; init; } = -2048;
    public double MaximumElevationMeters { get; init; } = 4096;
    public double SeaLevelMeters { get; init; }
    public int ErosionIterations { get; init; } = 12;
    public int MassWastingIterations { get; init; } = 4;
    public int DropletLifetime { get; init; } = 32;
    public double CaveStrength { get; init; } = 0.65;
    public double SurfaceDetailStrength { get; init; } = 0.5;
    public Vector2 PrevailingWind { get; init; } = Vector2.Normalize(new Vector2(0.8f, 0.6f));
    public double BasePrecipitationMillimeters { get; init; } = 1000;
    /// <summary>地质演化时间（年）：作为各过程推演次数、侵蚀/沉积/溶蚀等强度的参考，不表示短期天气变化。</summary>
    public double GeologicalTimeYears { get; init; } = 1_000_000;
    public int MaxConcurrentChunks { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    public void Validate()
    {
        if (ChunkSize < 4 || ChunkSize > 1024)
            throw new ArgumentOutOfRangeException(nameof(ChunkSize));
        if (RegionSizeInChunks < 1 || RegionSizeInChunks > 32)
            throw new ArgumentOutOfRangeException(nameof(RegionSizeInChunks));
        if (RegionHaloSize < 2 || RegionHaloSize > 128)
            throw new ArgumentOutOfRangeException(nameof(RegionHaloSize));
        if (!double.IsFinite(HorizontalVoxelSizeMeters) || HorizontalVoxelSizeMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(HorizontalVoxelSizeMeters));
        if (!double.IsFinite(VerticalVoxelSizeMeters) || VerticalVoxelSizeMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(VerticalVoxelSizeMeters));
        if (!double.IsFinite(MinimumElevationMeters) || !double.IsFinite(MaximumElevationMeters) ||
            MaximumElevationMeters <= MinimumElevationMeters)
            throw new ArgumentException("The vertical world range is invalid.");
        if (!double.IsFinite(SeaLevelMeters) || SeaLevelMeters < MinimumElevationMeters ||
            SeaLevelMeters > MaximumElevationMeters)
            throw new ArgumentOutOfRangeException(nameof(SeaLevelMeters));
        if (ErosionIterations < 0 || ErosionIterations > 1000)
            throw new ArgumentOutOfRangeException(nameof(ErosionIterations));
        if (MassWastingIterations < 0 || MassWastingIterations > 100)
            throw new ArgumentOutOfRangeException(nameof(MassWastingIterations));
        if (DropletLifetime < 1 || DropletLifetime > 512)
            throw new ArgumentOutOfRangeException(nameof(DropletLifetime));
        if (!double.IsFinite(CaveStrength) || CaveStrength < 0 || CaveStrength > 1)
            throw new ArgumentOutOfRangeException(nameof(CaveStrength));
        if (!double.IsFinite(SurfaceDetailStrength) || SurfaceDetailStrength < 0 || SurfaceDetailStrength > 1)
            throw new ArgumentOutOfRangeException(nameof(SurfaceDetailStrength));
        if (!float.IsFinite(PrevailingWind.X) || !float.IsFinite(PrevailingWind.Y) || PrevailingWind.LengthSquared() < 1e-8f)
            throw new ArgumentException("A finite, non-zero prevailing wind direction is required.", nameof(PrevailingWind));
        if (!double.IsFinite(BasePrecipitationMillimeters) || BasePrecipitationMillimeters < 0 ||
            BasePrecipitationMillimeters > 10000)
            throw new ArgumentOutOfRangeException(nameof(BasePrecipitationMillimeters));
        if (!double.IsFinite(GeologicalTimeYears) || GeologicalTimeYears < 0 || GeologicalTimeYears > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(GeologicalTimeYears));
        if (MaxConcurrentChunks < 1 || MaxConcurrentChunks > 256)
            throw new ArgumentOutOfRangeException(nameof(MaxConcurrentChunks));

        _ = checked(ChunkSize * RegionSizeInChunks + 2 * RegionHaloSize);
        _ = checked((ChunkSize + 2) * (ChunkSize + 2) * (ChunkSize + 2));
    }

    internal string GetConfigurationFingerprint()
    {
        var text = string.Join(';',
            Seed, ChunkSize, RegionSizeInChunks, RegionHaloSize,
            HorizontalVoxelSizeMeters.ToString("R", CultureInfo.InvariantCulture),
            VerticalVoxelSizeMeters.ToString("R", CultureInfo.InvariantCulture),
            MinimumElevationMeters.ToString("R", CultureInfo.InvariantCulture),
            MaximumElevationMeters.ToString("R", CultureInfo.InvariantCulture),
            SeaLevelMeters.ToString("R", CultureInfo.InvariantCulture),
            ErosionIterations, MassWastingIterations, DropletLifetime,
            CaveStrength.ToString("R", CultureInfo.InvariantCulture),
            SurfaceDetailStrength.ToString("R", CultureInfo.InvariantCulture),
            PrevailingWind.X.ToString("R", CultureInfo.InvariantCulture),
            PrevailingWind.Y.ToString("R", CultureInfo.InvariantCulture),
            BasePrecipitationMillimeters.ToString("R", CultureInfo.InvariantCulture),
            GeologicalTimeYears.ToString("R", CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

public sealed class WorldDefinition
{
    internal WorldDefinition(WorldSettings settings, string pipelineFingerprint)
    {
        Settings = settings;
        ConfigurationFingerprint = $"{settings.GetConfigurationFingerprint()}:{pipelineFingerprint}";
        RegionSize = checked(settings.ChunkSize * settings.RegionSizeInChunks);
        VerticalChunkCount = checked((int)Math.Ceiling(
            (settings.MaximumElevationMeters - settings.MinimumElevationMeters) /
            (settings.ChunkSize * settings.VerticalVoxelSizeMeters)));
    }

    public WorldSettings Settings { get; }
    public string ConfigurationFingerprint { get; }
    public int RegionSize { get; }
    public int VerticalChunkCount { get; }

    public long GetGlobalSampleX(ChunkCoordinate chunk, int localX) => checked((long)chunk.X * Settings.ChunkSize + localX);
    public long GetGlobalSampleY(ChunkCoordinate chunk, int localY) => checked((long)chunk.Y * Settings.ChunkSize + localY);
    public double GetWorldX(long globalSampleX) => globalSampleX * Settings.HorizontalVoxelSizeMeters;
    public double GetWorldY(long globalSampleY) => globalSampleY * Settings.HorizontalVoxelSizeMeters;

    public double GetWorldZ(ChunkCoordinate chunk, int localZ) =>
        Settings.MinimumElevationMeters + ((long)chunk.Z * Settings.ChunkSize + localZ) * Settings.VerticalVoxelSizeMeters;

    public void ValidateChunkCoordinate(ChunkCoordinate coordinate)
    {
        if (coordinate.Z < 0 || coordinate.Z >= VerticalChunkCount)
            throw new ArgumentOutOfRangeException(nameof(coordinate), $"Z must be in [0, {VerticalChunkCount - 1}].");
    }
}
