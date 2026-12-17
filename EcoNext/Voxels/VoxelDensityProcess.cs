namespace EcoNext.Processes;

public sealed class VoxelDensityProcess : IVoxelScaleProcess
{
    public string Id => "terrain.voxel.density";
    public int Version => 3;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.hydrology.surface"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.density"];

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
                var talusSlope = Math.Tan(region.TalusAngleDegrees * Math.PI / 180);
                var exposed = Noise.SmoothStep(talusSlope * 0.12, talusSlope * 0.85, region.Slope);
                var amplitude = settings.HorizontalVoxelSizeMeters * 0.42 * settings.SurfaceDetailStrength *
                                exposed * (0.5 + region.RockHardness * 0.5);
                // 冰川冰覆盖处顶面取基岩高程 + 冰厚，冰面比岩面平滑。
                var iceThickness = region.GlacierIceThicknessMeters;
                if (iceThickness > 0) amplitude *= 0.3;
                var surfaceElevation = region.ElevationMeters + iceThickness;
                for (var z = 0; z < context.StorageSize; z++)
                {
                    var worldZ = context.WorldZ(z);
                    var baseDensity = surfaceElevation - worldZ;
                    var attenuation = Math.Exp(-Math.Abs(baseDensity) / (settings.VerticalVoxelSizeMeters * 1.5));
                    var detail = Noise.Fbm3(worldX / (settings.HorizontalVoxelSizeMeters * 2.7),
                        worldY / (settings.HorizontalVoxelSizeMeters * 2.7),
                        worldZ / (settings.VerticalVoxelSizeMeters * 3.5), settings.Seed + 131, 3);
                    var density = baseDensity + detail * amplitude * attenuation;
                    if (worldZ > settings.MaximumElevationMeters) density = Math.Min(density, -1);
                    if (worldZ < settings.MinimumElevationMeters) density = Math.Max(density, 1);
                    context.SetDensity(x, y, z, (float)density);
                }
            }
        }
    }
}
