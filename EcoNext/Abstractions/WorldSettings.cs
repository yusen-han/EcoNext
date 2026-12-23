using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace EcoNext;

/// <summary>创建世界会话所需的不可变初始化配置。</summary>
public sealed record WorldSettings
{
    private double _voxelSizeMeters = 16;

    /// <summary>世界种子。</summary>
    public int Seed { get; init; } = 5;

    /// <summary>请求的世界统一体素尺寸（米）；读取时返回按固定 64 m 区块归一化后的实际间距。</summary>
    public double VoxelSizeMeters
    {
        get => SamplesPerAxis > 0 ? WorldDefinition.ChunkPhysicalSizeMeters / SamplesPerAxis : _voxelSizeMeters;
        init => _voxelSizeMeters = value;
    }

    /// <summary>获取每个 64 m 区块每轴的完整生成采样数 N。</summary>
    public int SamplesPerAxis
    {
        get
        {
            if (!double.IsFinite(_voxelSizeMeters) || _voxelSizeMeters <= 0) return 0;
            var samples = WorldDefinition.ChunkPhysicalSizeMeters / _voxelSizeMeters;
            if (samples > 1281) return 1281;
            return Math.Max(1, (int)Math.Round(samples));
        }
    }

    /// <summary>兼容入口：区块每轴采样数；设置时换算为世界统一体素尺寸。</summary>
    public int ChunkSize
    {
        get => SamplesPerAxis;
        init => _voxelSizeMeters = WorldDefinition.ChunkPhysicalSizeMeters / value;
    }

    /// <summary>兼容入口：水平体素尺寸；新世界应使用 <see cref="VoxelSizeMeters"/>。</summary>
    public double HorizontalVoxelSizeMeters
    {
        get => VoxelSizeMeters;
        init => _voxelSizeMeters = value;
    }

    /// <summary>兼容入口：垂直体素尺寸；新世界应使用 <see cref="VoxelSizeMeters"/>。</summary>
    public double VerticalVoxelSizeMeters
    {
        get => VoxelSizeMeters;
        init => _voxelSizeMeters = value;
    }

    /// <summary>区域模拟网格的物理间距（米），与输出体素精度无关。</summary>
    public double SimulationVoxelSizeMeters { get; init; } = 16;

    /// <summary>模拟区请求的物理边长（米）。</summary>
    public double RegionSizeMeters { get; init; } = 4096;

    /// <summary>模拟区 halo 的物理宽度（米）。</summary>
    public double RegionHaloMeters { get; init; } = 384;

    /// <summary>兼容入口：模拟区每轴包含的 64 m 区块数。</summary>
    public int RegionSizeInChunks
    {
        get => (int)Math.Round(RegionSizeMeters / WorldDefinition.ChunkPhysicalSizeMeters);
        init => RegionSizeMeters = value * WorldDefinition.ChunkPhysicalSizeMeters;
    }

    /// <summary>兼容入口：按模拟网格间距换算的区域 halo 采样数。</summary>
    public int RegionHaloSize
    {
        get => (int)Math.Ceiling(RegionHaloMeters / SimulationVoxelSizeMeters);
        init => RegionHaloMeters = value * SimulationVoxelSizeMeters;
    }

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

    /// <summary>是否在完整生成后执行确定性整块减采样。</summary>
    public bool ChunkCompressionEnabled { get; init; } = true;

    /// <summary>是否启用随时间演化的板块运动（关闭时退化为 v0.3 的静态板块场）。</summary>
    public bool TectonicEvolutionEnabled { get; init; } = true;

    /// <summary>是否启用 Airy 均衡与岩石圈挠曲补偿（关闭时不做均衡调整）。</summary>
    public bool IsostasyEnabled { get; init; } = true;

    /// <summary>是否启用埋深—温度—时间控制的成岩与变质演化及新增沉积岩性。</summary>
    public bool DiagenesisEnabled { get; init; } = true;

    /// <summary>是否启用岩浆房—喷发物理过程（关闭时默认管线不产生火山堆积）。</summary>
    public bool EruptionPhysicsEnabled { get; init; } = true;

    /// <summary>是否启用断层与节理各向异性对侵蚀和岩溶的影响。</summary>
    public bool FractureAnisotropyEnabled { get; init; } = true;

    /// <summary>岩石圈有效弹性厚度（米），用于挠曲均衡。</summary>
    public double IsostasyElasticThicknessMeters { get; init; } = 20000;

    /// <summary>地壳密度（kg/m³）。</summary>
    public double CrustDensityKgPerCubicMeter { get; init; } = 2700;

    /// <summary>地幔密度（kg/m³）。</summary>
    public double MantleDensityKgPerCubicMeter { get; init; } = 3300;

    /// <summary>地温梯度（K/m）。</summary>
    public double GeothermalGradientKelvinPerMeter { get; init; } = 0.025;

    /// <summary>显式时间步长（年）；零表示由地质时间自动划分，用于时间步收敛验证。</summary>
    public double TimeStepYears { get; init; }

    /// <summary>是否启用物理化气候（地表能量平衡、反照率、云与海冰、地形风场）。</summary>
    public bool PhysicalClimateEnabled { get; init; } = true;

    /// <summary>是否启用物理化水文（Green-Ampt 入渗、Manning 河道、湖泊蒸发、分级泥沙输运）。</summary>
    public bool PhysicalHydrologyEnabled { get; init; } = true;

    /// <summary>是否启用物理化地表过程（滑坡力学触发、沿岸输沙收支、冰川物质平衡、沙尘、岩溶化学）。</summary>
    public bool PhysicalSurfaceProcessesEnabled { get; init; } = true;

    /// <summary>是否启用土壤雏形（风化、淋溶、有机质、盐分与土壤水分）。</summary>
    public bool SoilGenesisEnabled { get; init; } = true;

    /// <summary>气候↔地形、水文↔侵蚀耦合闭环轮数（1..5）；1 表示单次执行。</summary>
    public int CoupledIterations { get; init; } = 2;

    /// <summary>是否启用洞穴次生沉积（石钟乳/石笋/石柱）。</summary>
    public bool SpeleothemEnabled { get; init; } = true;

    /// <summary>是否启用风成磨蚀（近地面掏蚀与上覆硬层保护形成风蚀蘑菇/雅丹）。</summary>
    public bool AbrasionEnabled { get; init; } = true;

    /// <summary>是否启用河曲迁移与截弯取直。</summary>
    public bool MeanderMigrationEnabled { get; init; } = true;

    /// <summary>生态单元网格边长（米），与体素精度解耦；默认 4 m（≥1 m）。</summary>
    public double EcoCellSizeMeters { get; init; } = 4;

    /// <summary>减采样上采样视图允许的最大密度绝对误差（米）。</summary>
    public double CompressionDensityToleranceMeters { get; init; } = 0.25;

    /// <summary>默认内存区块缓存按压缩表示计算的最大字节数；零表示禁用默认缓存。</summary>
    public long MaxCacheSizeBytes { get; init; } = 1_000_000_000;

    /// <summary>流式生成允许的最大区块并发数。</summary>
    public int MaxConcurrentChunks { get; init; } = Math.Max(1, System.Environment.ProcessorCount / 2);

    /// <summary>L0 粗层瓦片缓存的内存预算（字节），仅内存、LRU 淘汰；0 表示禁用瓦片缓存。</summary>
    public long TileCacheBudgetBytes { get; init; } = 512L * 1024 * 1024;
    /// <summary>L0 粗层瓦片边长（米）；必须为 <see cref="CoarseCellSizeMeters"/> 的整数倍。</summary>
    public double CoarseTileSizeMeters { get; init; } = 16384;
    /// <summary>L0 粗层格距（米）。</summary>
    public double CoarseCellSizeMeters { get; init; } = 128;

    /// <summary>验证全部配置范围及数组尺寸是否可安全计算。</summary>
    public void Validate()
    {
        if (SamplesPerAxis < 1 || SamplesPerAxis > 1280)
            throw new ArgumentOutOfRangeException(nameof(VoxelSizeMeters));
        if (!double.IsFinite(SimulationVoxelSizeMeters) || SimulationVoxelSizeMeters < 1 ||
            SimulationVoxelSizeMeters > WorldDefinition.ChunkPhysicalSizeMeters)
            throw new ArgumentOutOfRangeException(nameof(SimulationVoxelSizeMeters));
        if (!double.IsFinite(RegionSizeMeters) || RegionSizeMeters < WorldDefinition.ChunkPhysicalSizeMeters ||
            RegionSizeMeters > 65536)
            throw new ArgumentOutOfRangeException(nameof(RegionSizeMeters));
        if (!double.IsFinite(RegionHaloMeters) || RegionHaloMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(RegionHaloMeters));
        if (RegionHaloSize < 2 || RegionHaloSize > 128)
            throw new ArgumentOutOfRangeException(nameof(RegionHaloMeters));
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
        if (!double.IsFinite(PrevailingWind.X) || !double.IsFinite(PrevailingWind.Y) || PrevailingWind.LengthSquared() < 1e-8)
            throw new ArgumentException("A finite, non-zero prevailing wind direction is required.", nameof(PrevailingWind));
        if (!double.IsFinite(BasePrecipitationMillimeters) || BasePrecipitationMillimeters < 0 ||
            BasePrecipitationMillimeters > 10000)
            throw new ArgumentOutOfRangeException(nameof(BasePrecipitationMillimeters));
        if (!double.IsFinite(GeologicalTimeYears) || GeologicalTimeYears < 0 || GeologicalTimeYears > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(GeologicalTimeYears));
        if (!double.IsFinite(CompressionDensityToleranceMeters) || CompressionDensityToleranceMeters < 0 ||
            CompressionDensityToleranceMeters > WorldDefinition.ChunkPhysicalSizeMeters)
            throw new ArgumentOutOfRangeException(nameof(CompressionDensityToleranceMeters));
        if (!double.IsFinite(IsostasyElasticThicknessMeters) || IsostasyElasticThicknessMeters < 0 ||
            IsostasyElasticThicknessMeters > 200000)
            throw new ArgumentOutOfRangeException(nameof(IsostasyElasticThicknessMeters));
        if (!double.IsFinite(CrustDensityKgPerCubicMeter) || CrustDensityKgPerCubicMeter < 1500 ||
            CrustDensityKgPerCubicMeter > 3500)
            throw new ArgumentOutOfRangeException(nameof(CrustDensityKgPerCubicMeter));
        if (!double.IsFinite(MantleDensityKgPerCubicMeter) ||
            MantleDensityKgPerCubicMeter <= CrustDensityKgPerCubicMeter || MantleDensityKgPerCubicMeter > 4500)
            throw new ArgumentOutOfRangeException(nameof(MantleDensityKgPerCubicMeter));
        if (!double.IsFinite(GeothermalGradientKelvinPerMeter) || GeothermalGradientKelvinPerMeter < 0.005 ||
            GeothermalGradientKelvinPerMeter > 0.2)
            throw new ArgumentOutOfRangeException(nameof(GeothermalGradientKelvinPerMeter));
        if (!double.IsFinite(TimeStepYears) || TimeStepYears < 0 || TimeStepYears > 1_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(TimeStepYears));
        if (CoupledIterations < 1 || CoupledIterations > 5)
            throw new ArgumentOutOfRangeException(nameof(CoupledIterations));
        if (!double.IsFinite(EcoCellSizeMeters) || EcoCellSizeMeters < 1 || EcoCellSizeMeters > 4096)
            throw new ArgumentOutOfRangeException(nameof(EcoCellSizeMeters));
        if (MaxCacheSizeBytes < 0 || MaxCacheSizeBytes > 1_000_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(MaxCacheSizeBytes));
        if (MaxConcurrentChunks < 1 || MaxConcurrentChunks > 256)
            throw new ArgumentOutOfRangeException(nameof(MaxConcurrentChunks));
        if (TileCacheBudgetBytes < 0 || TileCacheBudgetBytes > 1_000_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(TileCacheBudgetBytes));
        if (!double.IsFinite(CoarseTileSizeMeters) || CoarseTileSizeMeters < 1024 || CoarseTileSizeMeters > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(CoarseTileSizeMeters));
        if (!double.IsFinite(CoarseCellSizeMeters) || CoarseCellSizeMeters < 16 || CoarseCellSizeMeters > 4096)
            throw new ArgumentOutOfRangeException(nameof(CoarseCellSizeMeters));
        var coarseCells = CoarseTileSizeMeters / CoarseCellSizeMeters;
        var coarseCellsRounded = Math.Round(coarseCells);
        if (Math.Abs(coarseCells - coarseCellsRounded) > 1e-9 || coarseCellsRounded < 2 || coarseCellsRounded > 1024)
            throw new ArgumentOutOfRangeException(nameof(CoarseTileSizeMeters),
                "CoarseTileSizeMeters must be an integer multiple of CoarseCellSizeMeters between 2 and 1024 cells.");

        var regionSize = (int)Math.Round(RegionSizeMeters / SimulationVoxelSizeMeters);
        if (regionSize < 1) throw new ArgumentOutOfRangeException(nameof(RegionSizeMeters));
        _ = checked(regionSize + 2 * RegionHaloSize);
        _ = checked((SamplesPerAxis + 2) * (SamplesPerAxis + 2) * (SamplesPerAxis + 2));
    }

    internal string GetConfigurationFingerprint()
    {
        var text = string.Join(';',
            Seed, SamplesPerAxis,
            VoxelSizeMeters.ToString("R", CultureInfo.InvariantCulture),
            SimulationVoxelSizeMeters.ToString("R", CultureInfo.InvariantCulture),
            RegionSizeMeters.ToString("R", CultureInfo.InvariantCulture),
            RegionHaloMeters.ToString("R", CultureInfo.InvariantCulture),
            MinimumElevationMeters.ToString("R", CultureInfo.InvariantCulture),
            MaximumElevationMeters.ToString("R", CultureInfo.InvariantCulture),
            SeaLevelMeters.ToString("R", CultureInfo.InvariantCulture),
            ErosionIterations, MassWastingIterations, DropletLifetime,
            CaveStrength.ToString("R", CultureInfo.InvariantCulture),
            SurfaceDetailStrength.ToString("R", CultureInfo.InvariantCulture),
            PrevailingWind.X.ToString("R", CultureInfo.InvariantCulture),
            PrevailingWind.Y.ToString("R", CultureInfo.InvariantCulture),
            BasePrecipitationMillimeters.ToString("R", CultureInfo.InvariantCulture),
            GeologicalTimeYears.ToString("R", CultureInfo.InvariantCulture),
            ChunkCompressionEnabled,
            CompressionDensityToleranceMeters.ToString("R", CultureInfo.InvariantCulture),
            TectonicEvolutionEnabled, IsostasyEnabled, DiagenesisEnabled, EruptionPhysicsEnabled,
            FractureAnisotropyEnabled,
            IsostasyElasticThicknessMeters.ToString("R", CultureInfo.InvariantCulture),
            CrustDensityKgPerCubicMeter.ToString("R", CultureInfo.InvariantCulture),
            MantleDensityKgPerCubicMeter.ToString("R", CultureInfo.InvariantCulture),
            GeothermalGradientKelvinPerMeter.ToString("R", CultureInfo.InvariantCulture),
            TimeStepYears.ToString("R", CultureInfo.InvariantCulture),
            PhysicalClimateEnabled, PhysicalHydrologyEnabled, PhysicalSurfaceProcessesEnabled,
            SoilGenesisEnabled, CoupledIterations, SpeleothemEnabled, AbrasionEnabled, MeanderMigrationEnabled,
            EcoCellSizeMeters.ToString("R", CultureInfo.InvariantCulture),
            TileCacheBudgetBytes,
            CoarseTileSizeMeters.ToString("R", CultureInfo.InvariantCulture),
            CoarseCellSizeMeters.ToString("R", CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

/// <summary>由世界配置和管线指纹构成的不可变世界定义。</summary>
public sealed class WorldDefinition
{
    /// <summary>所有区块固定不变的物理边长（米）。</summary>
    public const double ChunkPhysicalSizeMeters = 64;

    internal WorldDefinition(WorldSettings settings, string pipelineFingerprint)
    {
        Settings = settings;
        ConfigurationFingerprint = $"{settings.GetConfigurationFingerprint()}:{pipelineFingerprint}";
        SamplesPerChunk = settings.SamplesPerAxis;
        VoxelSizeMeters = settings.VoxelSizeMeters;
        SimulationVoxelSizeMeters = settings.SimulationVoxelSizeMeters;
        RegionSize = Math.Max(1, (int)Math.Round(settings.RegionSizeMeters / SimulationVoxelSizeMeters));
        RegionHaloSize = settings.RegionHaloSize;
        VerticalChunkCount = checked((int)Math.Ceiling(
            (settings.MaximumElevationMeters - settings.MinimumElevationMeters) / ChunkPhysicalSizeMeters));
    }

    /// <summary>获取创建本定义的世界配置。</summary>
    public WorldSettings Settings { get; }
    /// <summary>获取由配置与过程管线共同构成的缓存指纹。</summary>
    public string ConfigurationFingerprint { get; }
    /// <summary>获取完整生成时区块每轴的采样数 N。</summary>
    public int SamplesPerChunk { get; }
    /// <summary>获取归一化后的输出与生成体素间距（米）。</summary>
    public double VoxelSizeMeters { get; }
    /// <summary>获取区域模拟网格间距（米）。</summary>
    public double SimulationVoxelSizeMeters { get; }
    /// <summary>获取模拟区核心每轴的模拟采样数。</summary>
    public int RegionSize { get; }
    /// <summary>获取模拟区每侧 halo 的模拟采样数。</summary>
    public int RegionHaloSize { get; }
    /// <summary>获取模拟区核心的实际物理边长（米）。</summary>
    public double RegionPhysicalSizeMeters => RegionSize * SimulationVoxelSizeMeters;
    /// <summary>获取世界垂直区块数。</summary>
    public int VerticalChunkCount { get; }

    /// <summary>将区块内 X 坐标换算为全局水平采样坐标。</summary>
    public long GetGlobalSampleX(ChunkCoordinate chunk, int localX) => checked((long)chunk.X * SamplesPerChunk + localX);
    /// <summary>将区块内 Y 坐标换算为全局水平采样坐标。</summary>
    public long GetGlobalSampleY(ChunkCoordinate chunk, int localY) => checked((long)chunk.Y * SamplesPerChunk + localY);
    /// <summary>将全局 X 采样坐标换算为米。</summary>
    public double GetWorldX(long globalSampleX) => globalSampleX * VoxelSizeMeters;
    /// <summary>将全局 Y 采样坐标换算为米。</summary>
    public double GetWorldY(long globalSampleY) => globalSampleY * VoxelSizeMeters;

    /// <summary>将区块内 Z 坐标换算为世界高程（米）。</summary>
    public double GetWorldZ(ChunkCoordinate chunk, int localZ) =>
        Settings.MinimumElevationMeters + ((long)chunk.Z * SamplesPerChunk + localZ) * VoxelSizeMeters;

    /// <summary>验证区块垂直坐标是否位于世界范围内。</summary>
    public void ValidateChunkCoordinate(ChunkCoordinate coordinate)
    {
        if (coordinate.Z < 0 || coordinate.Z >= VerticalChunkCount)
            throw new ArgumentOutOfRangeException(nameof(coordinate), $"Z must be in [0, {VerticalChunkCount - 1}].");
    }
}
