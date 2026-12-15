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
        IGroundwaterModel? groundwater)
    {
        Definition = definition;
        MacroTerrain = macroTerrain;
        Geology = geology;
        Climate = climate;
        Atmosphere = atmosphere;
        OceanCirculation = oceanCirculation;
        Groundwater = groundwater;
    }

    public WorldDefinition Definition { get; }
    public IMacroTerrainModel MacroTerrain { get; set; }
    public IGeologyModel Geology { get; set; }
    public IClimateModel Climate { get; set; }
    public IAtmosphereModel? Atmosphere { get; set; }
    public IOceanCirculationModel? OceanCirculation { get; set; }
    public IGroundwaterModel? Groundwater { get; set; }

    public MacroTerrainSample SampleMacro(double worldX, double worldY) =>
        MacroTerrain.Sample(new WorldPosition(worldX, worldY, 0), Definition);

    public ClimateSample SampleClimate(double worldX, double worldY, double elevation, MacroTerrainSample macro)
    {
        var wind = Definition.Settings.PrevailingWind;
        var upwindDistance = Math.Max(1000, Definition.Settings.HorizontalVoxelSizeMeters * 16);
        var upwindX = worldX - wind.X * upwindDistance;
        var upwindY = worldY - wind.Y * upwindDistance;
        var upwind = SampleMacro(upwindX, upwindY);
        var slope = (elevation - upwind.InitialElevationMeters) / upwindDistance;
        var ocean = OceanCirculation?.Sample(new WorldPosition(worldX, worldY, Definition.Settings.SeaLevelMeters), 0, Definition);
        return Climate.Sample(new ClimateSampleContext(
            Definition,
            new WorldPosition(worldX, worldY, elevation),
            0,
            macro.OceanicCrustFraction,
            slope,
            upwind.OceanicCrustFraction)
        {
            Ocean = ocean
        });
    }

    public OceanCurrentSample? SampleOceanCurrent(double worldX, double worldY, double time = 0) =>
        OceanCirculation?.Sample(new WorldPosition(worldX, worldY, Definition.Settings.SeaLevelMeters), time, Definition);

    public RegionBoundaryState GetBoundaryState(RegionCoordinate coordinate) =>
        (_boundaryProvider ?? throw new InvalidOperationException("The world boundary provider is not initialized."))(coordinate);

    internal void SetBoundaryProvider(Func<RegionCoordinate, RegionBoundaryState> provider) => _boundaryProvider = provider;
}
