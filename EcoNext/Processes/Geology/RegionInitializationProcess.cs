namespace EcoNext.Processes;

/// <summary>将宏观地形、气候与连续岩性物性初始化到模拟区网格。</summary>
public sealed class RegionInitializationProcess : IRegionScaleProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.region.initialize";
    /// <inheritdoc/>
    public int Version => 4;
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.initialized"];

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        for (var y = 0; y < grid.Size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = grid.GlobalSampleY(y) * definition.SimulationVoxelSizeMeters;
            for (var x = 0; x < grid.Size; x++)
            {
                var index = grid.Index(x, y);
                var worldX = grid.GlobalSampleX(x) * definition.SimulationVoxelSizeMeters;
                var macro = world.SampleMacro(worldX, worldY);
                var position = new WorldPosition(worldX, worldY, macro.InitialElevationMeters);
                var climate = world.SampleClimate(worldX, worldY, macro.InitialElevationMeters, macro);
                var geology = world.Geology.Sample(new GeologySampleContext(definition, position, macro)
                {
                    Tectonics = world.SampleTectonics(worldX, worldY),
                    Climate = climate
                });
                grid.BaseElevation[index] = (float)macro.InitialElevationMeters;
                grid.Elevation[index] = (float)macro.InitialElevationMeters;
                grid.Hardness[index] = (float)geology.Hardness;
                grid.Solubility[index] = (float)geology.Solubility;
                grid.TalusAngleDegrees[index] = (float)geology.TalusAngleDegrees;
                grid.StratigraphicCoordinate[index] = (float)geology.StratigraphicCoordinate;
                grid.BedrockMaterialId[index] = geology.BedrockMaterialId;
                grid.SedimentGrainSize[index] = (float)geology.SedimentGrainSizeMeters;
                grid.Precipitation[index] = (float)climate.PrecipitationMillimetersPerYear;
                grid.Temperature[index] = (float)climate.TemperatureCelsius;
                grid.Evaporation[index] = (float)climate.EvaporationMillimetersPerYear;
                grid.Permeability[index] = (float)geology.Permeability;
                grid.FractureDensity[index] = (float)geology.FractureDensity;
                grid.BurialTemperature[index] = (float)geology.BurialTemperatureCelsius;
                grid.ThermalMaturity[index] = (float)geology.ThermalMaturity;
                grid.WaterTable[index] = (float)macro.InitialElevationMeters;
                grid.WaterSurface[index] = (float)macro.InitialElevationMeters;
            }
        }
    }
}
