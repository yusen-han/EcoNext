namespace EcoNext;

public sealed class WorldScaleContext
{
    private Func<RegionCoordinate, RegionBoundaryState>? _boundaryProvider;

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

    public WorldDefinition Definition { get; }
    public IMacroTerrainModel MacroTerrain { get; set; }
    public IGeologyModel Geology { get; set; }
    public IClimateModel Climate { get; set; }
    public IAtmosphereModel? Atmosphere { get; set; }
    public IOceanCirculationModel? OceanCirculation { get; set; }
    public IGroundwaterModel? Groundwater { get; set; }
    public ITectonicModel? Tectonics { get; set; }

    public MacroTerrainSample SampleMacro(double worldX, double worldY) =>
        MacroTerrain.Sample(new WorldPosition(worldX, worldY, 0), Definition);

    public TectonicSample SampleTectonics(double worldX, double worldY) =>
        Tectonics?.Sample(new WorldPosition(worldX, worldY, 0), Definition) ?? default;

    public ClimateSample SampleClimate(double worldX, double worldY, double elevation, MacroTerrainSample macro)
    {
        var wind = Definition.Settings.PrevailingWind;
        // 迎风坡抬升降水与雨影取约 3 km 的上风距离，形成大陆尺度的干湿分异而非逐像元噪声。
        var upwindDistance = Math.Max(2000, Definition.Settings.HorizontalVoxelSizeMeters * 96);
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

    public OceanCurrentSample? SampleOceanCurrent(double worldX, double worldY, double time = 0) =>
        OceanCirculation?.Sample(new WorldPosition(worldX, worldY, Definition.Settings.SeaLevelMeters), time, Definition);

    public RegionBoundaryState GetBoundaryState(RegionCoordinate coordinate) =>
        (_boundaryProvider ?? throw new InvalidOperationException("The world boundary provider is not initialized."))(coordinate);

    internal void SetBoundaryProvider(Func<RegionCoordinate, RegionBoundaryState> provider) => _boundaryProvider = provider;
}
