using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace EcoNext;

/// <summary>创建世界会话所需的不可变初始化配置。</summary>
public sealed record WorldSettings
{
    /// <summary>世界种子。</summary>
    public int Seed { get; init; } = 5;
    /// <summary>区块核心每轴的体素数。</summary>
    public int ChunkSize { get; init; } = 64;
    /// <summary>每个模拟区每轴包含的区块数。</summary>
    public int RegionSizeInChunks { get; init; } = 4;
    /// <summary>模拟区每侧的高度网格 halo 采样数。</summary>
    public int RegionHaloSize { get; init; } = 24;
    /// <summary>水平体素尺寸，单位米。</summary>
    public double HorizontalVoxelSizeMeters { get; init; } = 16;
    /// <summary>垂直体素尺寸，单位米。</summary>
    public double VerticalVoxelSizeMeters { get; init; } = 16;
    /// <summary>世界最低高程，单位米。</summary>
    public double MinimumElevationMeters { get; init; } = -2048;
    /// <summary>世界最高高程，单位米。</summary>
    public double MaximumElevationMeters { get; init; } = 4096;
    /// <summary>海平面高程，单位米。</summary>
    public double SeaLevelMeters { get; init; }
    /// <summary>保留的水力侵蚀迭代配置。</summary>
    public int ErosionIterations { get; init; } = 12;
    /// <summary>保留的重力滑塌迭代配置。</summary>
    public int MassWastingIterations { get; init; } = 4;
    /// <summary>保留的雨滴寿命配置。</summary>
    public int DropletLifetime { get; init; } = 32;
    /// <summary>岩溶强度系数；零表示关闭岩溶。</summary>
    public double CaveStrength { get; init; } = 0.65;
    /// <summary>体素表面细节强度。</summary>
    public double SurfaceDetailStrength { get; init; } = 0.5;
    /// <summary>盛行风的非零水平方向。</summary>
    public Vector2 PrevailingWind { get; init; } = Vector2.Normalize(new Vector2(0.8f, 0.6f));
    /// <summary>气候模型的基准年降水量，单位毫米。</summary>
    public double BasePrecipitationMillimeters { get; init; } = 1000;
    /// <summary>地质演化时间（年）：作为各过程推演次数、侵蚀/沉积/溶蚀等强度的参考，不表示短期天气变化。</summary>
    public double GeologicalTimeYears { get; init; } = 1_000_000;
    /// <summary>流式生成允许的最大区块并发数。</summary>
    public int MaxConcurrentChunks { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>验证全部配置范围及数组尺寸是否可安全计算。</summary>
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

/// <summary>由世界配置和管线指纹构成的不可变世界定义。</summary>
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

    /// <summary>获取创建本定义的世界配置。</summary>
    public WorldSettings Settings { get; }
    /// <summary>获取由配置与过程管线共同构成的缓存指纹。</summary>
    public string ConfigurationFingerprint { get; }
    /// <summary>获取模拟区核心每轴的高度采样数。</summary>
    public int RegionSize { get; }
    /// <summary>获取世界垂直区块数。</summary>
    public int VerticalChunkCount { get; }

    /// <summary>将区块内 X 坐标换算为全局水平采样坐标。</summary>
    public long GetGlobalSampleX(ChunkCoordinate chunk, int localX) => checked((long)chunk.X * Settings.ChunkSize + localX);
    /// <summary>将区块内 Y 坐标换算为全局水平采样坐标。</summary>
    public long GetGlobalSampleY(ChunkCoordinate chunk, int localY) => checked((long)chunk.Y * Settings.ChunkSize + localY);
    /// <summary>将全局 X 采样坐标换算为米。</summary>
    public double GetWorldX(long globalSampleX) => globalSampleX * Settings.HorizontalVoxelSizeMeters;
    /// <summary>将全局 Y 采样坐标换算为米。</summary>
    public double GetWorldY(long globalSampleY) => globalSampleY * Settings.HorizontalVoxelSizeMeters;

    /// <summary>将区块内 Z 坐标换算为世界高程（米）。</summary>
    public double GetWorldZ(ChunkCoordinate chunk, int localZ) =>
        Settings.MinimumElevationMeters + ((long)chunk.Z * Settings.ChunkSize + localZ) * Settings.VerticalVoxelSizeMeters;

    /// <summary>验证区块垂直坐标是否位于世界范围内。</summary>
    public void ValidateChunkCoordinate(ChunkCoordinate coordinate)
    {
        if (coordinate.Z < 0 || coordinate.Z >= VerticalChunkCount)
            throw new ArgumentOutOfRangeException(nameof(coordinate), $"Z must be in [0, {VerticalChunkCount - 1}].");
    }
}
