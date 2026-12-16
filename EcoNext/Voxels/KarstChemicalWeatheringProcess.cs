namespace EcoNext.Processes;

public sealed class KarstChemicalWeatheringProcess : IChemicalWeatheringProcess
{
    public string Id => "terrain.voxel.karst";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.material"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.chemical_weathering"];

    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        var definition = context.World.Definition;
        var settings = definition.Settings;
        if (settings.CaveStrength <= 0) return;
        for (var y = 0; y < context.StorageSize; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var globalY = context.GlobalSampleY(y);
            var worldY = definition.GetWorldY(globalY);
            for (var x = 0; x < context.StorageSize; x++)
            {
                var globalX = context.GlobalSampleX(x);
                var worldX = definition.GetWorldX(globalX);
                var region = context.RegionSampler.Sample(globalX, globalY);
                var macro = context.World.SampleMacro(worldX, worldY);
                var tectonic = context.World.SampleTectonics(worldX, worldY);
                var climate = new ClimateSample(region.TemperatureCelsius, 101325, 0.5, default,
                    region.PrecipitationMillimetersPerYear, region.EvaporationMillimetersPerYear, 0, 0);
                for (var z = 0; z < context.StorageSize; z++)
                {
                    var index = context.StorageIndex(x, y, z);
                    if (context.Densities[index] <= 0) continue;
                    var worldZ = context.WorldZ(z);
                    var depth = region.ElevationMeters - worldZ;
                    var minimumDepth = Math.Max(30, settings.VerticalVoxelSizeMeters * 4);
                    if (depth < minimumDepth || depth > 1400) continue;
                    var position = new WorldPosition(worldX, worldY, worldZ);
                    var geology = context.World.Geology.Sample(new GeologySampleContext(definition, position, macro)
                    {
                        Tectonics = tectonic,
                        Climate = climate
                    });
                    if (geology.Solubility < 0.2) continue;
                    // 区域地下水过程给出的地下水位优先；未提供时回退到解析地下水模型。
                    var groundwater = context.World.Groundwater?.Sample(new GroundwaterSampleContext(
                        definition, position, region.ElevationMeters, geology.Solubility,
                        region.PrecipitationMillimetersPerYear));
                    var waterTable = region.WaterTableElevationMeters > settings.SeaLevelMeters - 1
                        ? region.WaterTableElevationMeters
                        : groundwater?.WaterTableElevationMeters ?? Math.Min(
                            region.ElevationMeters - minimumDepth * 0.25,
                            settings.SeaLevelMeters + Math.Sqrt(Math.Max(0, region.ElevationMeters - settings.SeaLevelMeters)) * 9 +
                            region.PrecipitationMillimetersPerYear * 0.004);
                    var saturation = groundwater?.Saturation ?? Math.Exp(-Math.Abs(worldZ - waterTable) / 180);
                    var depthFactor = Noise.SmoothStep(minimumDepth, minimumDepth + 100, depth) *
                                      (1 - Noise.SmoothStep(900, 1400, depth));
                    var permeability = geology.Solubility * (0.25 + saturation * 0.75) * depthFactor * settings.CaveStrength;
                    if (permeability < 0.04) continue;
                    var primary = Noise.Fbm3(worldX / 180, worldY / 180, worldZ / 105, settings.Seed + 151, 3);
                    if (Math.Abs(primary) > 0.045 * permeability) continue;
                    var secondary = Noise.Fbm3(worldX / 230 + 19, worldY / 230 - 7, worldZ / 130,
                        settings.Seed + 157, 3);
                    if (secondary < 0.08 - permeability * 0.25) continue;
                    context.Densities[index] = (float)(-settings.VerticalVoxelSizeMeters * 0.25);
                    context.MaterialIds[index] = worldZ <= waterTable ? VoxelMaterials.FreshWater : VoxelMaterials.Air;
                }
            }
        }
    }
}
