namespace EcoNext.Processes;

/// <summary>
/// 风成过程：依据大气风场（风向、风速）、干旱度、粒径、岩石硬度与上风地形遮蔽计算风蚀，
/// 将剥蚀物沿风向输运并沉积为风积物（粗砂或黄土质细粒），记录风积厚度供地表材料与土壤使用。
/// </summary>
public sealed class AeolianErosionProcess : IAeolianProcess
{
    public string Id => "terrain.erosion.aeolian";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } =
        ["terrain.erosion.mass_wasting", "terrain.coastal.marine", "terrain.glacial.ice"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.aeolian"];

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = (float)settings.SeaLevelMeters;
        var spacing = (float)settings.HorizontalVoxelSizeMeters;
        var delta = new float[length];

        for (var y = 1; y < size - 1; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = definition.GetWorldY(grid.GlobalSampleY(y));
            for (var x = 1; x < size - 1; x++)
            {
                var index = x + y * size;
                var elevation = grid.Elevation[index];
                if (elevation <= seaLevel + 1f || grid.WaterDepth[index] > 0 || grid.GlacierThickness[index] > 0.5f) continue;
                var worldX = definition.GetWorldX(grid.GlobalSampleX(x));
                var atmosphere = world.SampleAtmosphere(worldX, worldY, elevation);
                if (atmosphere is null) continue;
                var wind = atmosphere.Value.WindMetersPerSecond;
                var speed = wind.Length();
                if (speed < 1.5f) continue;
                var windiness = (float)Noise.SmoothStep(2, 14, speed);
                var moisture = grid.Precipitation[index] / Math.Max(80f, grid.Evaporation[index] + grid.Precipitation[index]);
                var aridity = (float)Noise.SmoothStep(0.7, 0.2, moisture);
                if (aridity <= 0.02) continue;

                // 细粒（沙/粉砂）更易起沙，基岩硬度抑制风蚀。
                var grain = grid.SedimentGrainSize[index];
                var erodibility = 0.25f + 0.75f * (float)Noise.SmoothStep(0.02, 0.001, grain);
                var hardness = grid.Hardness[index];

                // 上风地形遮蔽：沿风向回溯 3 格，地势越高遮蔽越强。
                var directionX = wind.X / speed;
                var directionY = wind.Y / speed;
                var shelter = 0f;
                for (var step = 1; step <= 3; step++)
                {
                    var sx = Math.Clamp((int)Math.Round(x - directionX * step), 0, size - 1);
                    var sy = Math.Clamp((int)Math.Round(y - directionY * step), 0, size - 1);
                    var uphill = (float)((grid.Elevation[sx + sy * size] - elevation) / (step * spacing));
                    shelter = Math.Max(shelter, uphill);
                }

                var exposure = 1f - (float)Noise.SmoothStep(0.12f, 0.7f, shelter);
                var potential = windiness * aridity * erodibility * (1 - hardness * 0.75f) * exposure * 2.4f;
                if (potential <= 0.02f) continue;
                var available = Math.Max(0f, elevation - seaLevel - 0.5f) * 0.25f;
                var eroded = Math.Min(potential, available);
                if (eroded <= 0.01f) continue;

                delta[index] -= eroded;
                // 顺风输运 1–2 格后沉积，部分细粒被吹出模拟区。
                var steps = windiness > 0.7f ? 2 : 1;
                var targetX = Math.Clamp((int)Math.Round(x + directionX * steps), 1, size - 2);
                var targetY = Math.Clamp((int)Math.Round(y + directionY * steps), 1, size - 2);
                var target = targetX + targetY * size;
                var deposited = eroded * (0.35f + 0.45f * aridity);
                delta[target] += deposited;
                grid.WindDeposit[target] += deposited;

                // 风选：侵蚀区残留粗粒，沉积区为细粒（强风为沙，弱风为粉砂/黄土）。
                grid.SedimentGrainSize[index] = Math.Max(grid.SedimentGrainSize[index], 0.012f);
                var depositedGrain = windiness > 0.75f ? 0.004f : 0.0006f;
                grid.SedimentGrainSize[target] = Math.Min(grid.SedimentGrainSize[target], depositedGrain);
            }
        }

        var minimum = settings.MinimumElevationMeters + settings.VerticalVoxelSizeMeters;
        var maximum = settings.MaximumElevationMeters - settings.VerticalVoxelSizeMeters;
        for (var i = 0; i < length; i++)
        {
            if (delta[i] == 0) continue;
            grid.Elevation[i] = (float)Math.Clamp(grid.Elevation[i] + delta[i], minimum, maximum);
        }
    }
}
