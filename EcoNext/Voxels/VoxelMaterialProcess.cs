namespace EcoNext.Processes;

public sealed class VoxelMaterialProcess : ISoilFormationProcess
{
    public string Id => "terrain.voxel.material";
    public int Version => 4;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.density"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.material", "voxel.soil"];

    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        var definition = context.World.Definition;
        var settings = definition.Settings;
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
                var volcanicBase = region.ElevationMeters - region.VolcanicThicknessMeters;
                var moisture = Noise.Clamp01(region.PrecipitationMillimetersPerYear /
                    Math.Max(300, 900 + Math.Max(0, region.TemperatureCelsius) * 55));
                var deposition = Noise.SmoothStep(1.1, 0.04, region.Slope) *
                                 Noise.SmoothStep(1.0, 8.0, region.Flow);
                var soilDepth = (0.7 + moisture * 5 + deposition * 3.5) *
                                (1 - Noise.SmoothStep(0.35, 1.8, region.Slope));
                for (var z = 0; z < context.StorageSize; z++)
                {
                    var worldZ = context.WorldZ(z);
                    var density = context.GetDensity(x, y, z);
                    var index = context.StorageIndex(x, y, z);
                    if (density <= 0)
                    {
                        context.MaterialIds[index] = worldZ <= settings.SeaLevelMeters
                            ? VoxelMaterials.SaltWater
                            : region.WaterDepthMeters > 0 && worldZ <= region.WaterSurfaceElevationMeters
                                ? VoxelMaterials.FreshWater
                                : VoxelMaterials.Air;
                        continue;
                    }

                    var geology = context.World.Geology.Sample(new GeologySampleContext(definition,
                        new WorldPosition(worldX, worldY, worldZ), macro)
                    {
                        Tectonics = tectonic
                    });
                    var depth = region.ElevationMeters - worldZ;
                    var material = geology.BedrockMaterialId;
                    var iceTop = region.ElevationMeters + region.GlacierIceThicknessMeters;
                    if (region.GlacierIceThicknessMeters > 0 && worldZ > region.ElevationMeters + 0.01)
                    {
                        // 冰川冰体：顶部一层为雪，其下为冰。
                        material = worldZ > iceTop - settings.VerticalVoxelSizeMeters * 0.6
                            ? VoxelMaterials.Snow
                            : VoxelMaterials.Ice;
                    }
                    else if (region.VolcanicThicknessMeters > 0 && worldZ > volcanicBase - 0.01)
                    {
                        // 火山机构/熔岩台地：使用火山过程写入的火山岩。
                        material = region.BedrockMaterialId;
                    }
                    else if (depth <= soilDepth)
                    {
                        material = SelectSurfaceMaterial(region, settings.SeaLevelMeters, moisture, deposition);
                    }
                    if (!context.Palette.Contains(material)) throw new InvalidOperationException($"Material ID {material} is not in the configured palette.");
                    context.MaterialIds[index] = material;
                }
            }
        }
    }

    private static ushort SelectSurfaceMaterial(RegionSample region, double seaLevel,
        double moisture, double deposition)
    {
        var snow = Noise.SmoothStep(2, -7, region.TemperatureCelsius);
        if (snow > 0.55) return region.TemperatureCelsius < -22 ? VoxelMaterials.Ice : VoxelMaterials.Snow;
        var shore = (1 - Noise.SmoothStep(5, 70, Math.Abs(region.ElevationMeters - seaLevel))) *
                    (1 - Noise.SmoothStep(0.2, 0.8, region.Slope));
        var aridity = Noise.SmoothStep(550, 120, region.PrecipitationMillimetersPerYear) *
                      Noise.SmoothStep(8, 28, region.TemperatureCelsius);
        if (shore > 0.45 || aridity > 0.62) return VoxelMaterials.Sand;
        if (deposition > 0.4 || region.WaterDepthMeters > 0)
        {
            if (region.SedimentGrainSizeMeters > 0.012) return VoxelMaterials.Gravel;
            if (region.SedimentGrainSizeMeters < 0.001) return VoxelMaterials.Clay;
            return VoxelMaterials.Sand;
        }
        var exposed = Noise.SmoothStep(0.65, 1.9, region.Slope);
        if (exposed > 0.6) return region.BedrockMaterialId;
        var cover = Noise.SmoothStep(-4, 12, region.TemperatureCelsius) *
                    Noise.SmoothStep(0.18, 0.65, moisture) * (1 - aridity);
        return cover > 0.42 ? VoxelMaterials.GrassSod : VoxelMaterials.Soil;
    }
}
