namespace EcoNext;

/// <summary>世界级模型、不可变定义与共享边界服务的聚合上下文。</summary>
public sealed class WorldScaleContext
{
    private Func<double, double, CoarseHydrologySample>? _coarseHydrologyProvider;

    internal WorldScaleContext(
        WorldDefinition definition,
        IMacroTerrainModel macroTerrain,
        IGeologyModel geology,
        IClimateModel climate,
        IAtmosphereModel? atmosphere,
        IOceanCirculationModel? oceanCirculation,
        IGroundwaterModel? groundwater,
        ITectonicModel? tectonics)
    {
        Definition = definition;
        MacroTerrain = macroTerrain;
        Geology = geology;
        Climate = climate;
        Atmosphere = atmosphere;
        OceanCirculation = oceanCirculation;
        Groundwater = groundwater;
        Tectonics = tectonics;
    }

    /// <summary>获取当前世界定义。</summary>
    public WorldDefinition Definition { get; }
    /// <summary>获取或设置宏观地形模型。</summary>
    public IMacroTerrainModel MacroTerrain { get; set; }
    /// <summary>获取或设置地质模型。</summary>
    public IGeologyModel Geology { get; set; }
    /// <summary>获取或设置气候模型。</summary>
    public IClimateModel Climate { get; set; }
    /// <summary>获取或设置可选大气模型。</summary>
    public IAtmosphereModel? Atmosphere { get; set; }
    /// <summary>获取或设置可选洋流模型。</summary>
    public IOceanCirculationModel? OceanCirculation { get; set; }
    /// <summary>获取或设置可选地下水解析模型。</summary>
    public IGroundwaterModel? Groundwater { get; set; }
    /// <summary>获取或设置可选板块构造模型。</summary>
    public ITectonicModel? Tectonics { get; set; }

    /// <summary>采样指定世界坐标的宏观地形。</summary>
    public MacroTerrainSample SampleMacro(double worldX, double worldY) =>
        MacroTerrain.Sample(new WorldPosition(worldX, worldY, 0), Definition);

    /// <summary>采样指定世界坐标的宏观地形高程及解析梯度。</summary>
    public MacroGradient SampleMacroGradient(double worldX, double worldY) =>
        MacroTerrain.SampleGradient(new WorldPosition(worldX, worldY, 0), Definition);

    /// <summary>采样指定世界坐标的 L0 粗层水文与高程（全局一致的非局部场）。</summary>
    public CoarseHydrologySample SampleCoarseHydrology(double worldX, double worldY) =>
        (_coarseHydrologyProvider ?? throw new InvalidOperationException("The coarse tile solver is not initialized."))(
            worldX, worldY);

    internal void SetCoarseHydrologyProvider(Func<double, double, CoarseHydrologySample> provider) =>
        _coarseHydrologyProvider = provider;

    /// <summary>采样指定世界坐标的板块构造；未配置模型时返回默认值。</summary>
    public TectonicSample SampleTectonics(double worldX, double worldY) =>
        Tectonics?.Sample(new WorldPosition(worldX, worldY, 0), Definition) ?? default;

    /// <summary>按指定高程和宏观地形采样稳态气候。</summary>
    public ClimateSample SampleClimate(double worldX, double worldY, double elevation, MacroTerrainSample macro)
    {
        var wind = Definition.Settings.PrevailingWind;
        // 迎风坡抬升降水与雨影取约 3 km 的上风距离，形成大陆尺度的干湿分异而非逐像元噪声。
        var upwindDistance = Math.Max(2000, Definition.SimulationVoxelSizeMeters * 96);
        var upwindX = worldX - wind.X * upwindDistance;
        var upwindY = worldY - wind.Y * upwindDistance;
        var upwind = SampleMacro(upwindX, upwindY);
        var slope = (elevation - upwind.InitialElevationMeters) / upwindDistance;
        var position = new WorldPosition(worldX, worldY, elevation);
        var ocean = OceanCirculation?.Sample(new WorldPosition(worldX, worldY, Definition.Settings.SeaLevelMeters), 0, Definition);
        var context = new ClimateSampleContext(
            Definition,
            position,
            0,
            macro.OceanicCrustFraction,
            slope,
            upwind.OceanicCrustFraction)
        {
            Ocean = ocean
        };
        if (Atmosphere is not null) context = context with { Atmosphere = Atmosphere.Sample(context) };
        return Climate.Sample(context);
    }

    /// <summary>采样指定世界坐标和高程的大气；未配置模型时返回 null。</summary>
    public AtmosphereSample? SampleAtmosphere(double worldX, double worldY, double elevation = 0)
    {
        if (Atmosphere is null) return null;
        var macro = SampleMacro(worldX, worldY);
        var position = new WorldPosition(worldX, worldY, elevation);
        var context = new ClimateSampleContext(Definition, position, 0, macro.OceanicCrustFraction, 0,
            macro.OceanicCrustFraction)
        {
            Ocean = OceanCirculation?.Sample(new WorldPosition(worldX, worldY, Definition.Settings.SeaLevelMeters), 0, Definition)
        };
        return Atmosphere.Sample(context);
    }

    /// <summary>采样指定世界坐标和时间的洋流；未配置模型时返回 null。</summary>
    public OceanCurrentSample? SampleOceanCurrent(double worldX, double worldY, double time = 0) =>
        OceanCirculation?.Sample(new WorldPosition(worldX, worldY, Definition.Settings.SeaLevelMeters), time, Definition);

}
