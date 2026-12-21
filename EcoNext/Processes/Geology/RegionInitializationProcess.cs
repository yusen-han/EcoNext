namespace EcoNext.Processes;

/// <summary>将宏观地形、气候与连续岩性物性初始化到模拟区网格。</summary>
public sealed class RegionInitializationProcess : IRegionScaleProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.region.initialize";
    /// <inheritdoc/>
    public int Version => 5;
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.initialized"];

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        Parallel.For(0, grid.Size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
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
                grid.BaseElevation[index] = (double)macro.InitialElevationMeters;
                grid.Elevation[index] = (double)macro.InitialElevationMeters;
                grid.Hardness[index] = (double)geology.Hardness;
                grid.Solubility[index] = (double)geology.Solubility;
                grid.TalusAngleDegrees[index] = (double)geology.TalusAngleDegrees;
                grid.StratigraphicCoordinate[index] = (double)geology.StratigraphicCoordinate;
                grid.BedrockMaterialId[index] = geology.BedrockMaterialId;
                grid.SedimentGrainSize[index] = (double)geology.SedimentGrainSizeMeters;
                grid.Precipitation[index] = (double)climate.PrecipitationMillimetersPerYear;
                grid.Temperature[index] = (double)climate.TemperatureCelsius;
                grid.Evaporation[index] = (double)climate.EvaporationMillimetersPerYear;
                grid.Permeability[index] = (double)geology.Permeability;
                grid.FractureDensity[index] = (double)geology.FractureDensity;
                grid.BurialTemperature[index] = (double)geology.BurialTemperatureCelsius;
                grid.ThermalMaturity[index] = (double)geology.ThermalMaturity;
                grid.WaterTable[index] = (double)macro.InitialElevationMeters;
                grid.WaterSurface[index] = (double)macro.InitialElevationMeters;
            }
        });
    }
}
