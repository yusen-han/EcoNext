namespace EcoNext.Processes;

/// <summary>
/// 海岸过程：按波浪能量（开阔度、洋流流速、海陆地壳比例）对海崖进行侵蚀后退，
/// 在浅水高能区冲刷、低能区沉积，并按水动力能量分选沉积物粒径。
/// </summary>
public sealed class CoastalErosionProcess : ICoastalProcess
{
    private const int OpennessRadius = 2;
    private const float OpennessThreshold = 0.08f;

    public string Id => "terrain.coastal.marine";
    public int Version => 2;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.erosion.mass_wasting"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.coastal"];
    public TerrainProcessCapabilities Capabilities { get; } = new() { SupportsOceanCoupling = true };

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        var settings = definition.Settings;
        var seaLevel = settings.SeaLevelMeters;
        var vertical = (float)settings.VerticalVoxelSizeMeters;
        var size = grid.Size;
        var halo = grid.HaloSize;
        var ocean = world.OceanCirculation;

        var upper = (float)(seaLevel + 1.5 * vertical);
        var lower = (float)(seaLevel - 2.0 * vertical);
        var elevation = new float[grid.Size * grid.Size];
        for (var i = 0; i < elevation.Length; i++) elevation[i] = grid.Elevation[i];

        for (var y = halo; y < halo + grid.CoreSize; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = definition.GetWorldY(grid.GlobalSampleY(y));
            for (var x = halo; x < halo + grid.CoreSize; x++)
            {
                var index = grid.Index(x, y);
                var cellElevation = elevation[index];
                if (cellElevation > upper || cellElevation < lower) continue;

                // 开阔度：邻域内低于海平面的像元比例，用于区分外海海岸与内陆洼地。
                var water = 0;
                var total = 0;
                for (var dy = -OpennessRadius; dy <= OpennessRadius; dy++)
                for (var dx = -OpennessRadius; dx <= OpennessRadius; dx++)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                    total++;
                    if (elevation[nx + ny * size] < seaLevel) water++;
                }

                var openness = total > 0 ? water / (float)total : 0f;
                if (openness < OpennessThreshold) continue;

                var worldX = definition.GetWorldX(grid.GlobalSampleX(x));
                var macro = world.SampleMacro(worldX, worldY);
                var currentSpeed = 0f;
                if (ocean is not null)
                {
                    var current = ocean.Sample(new WorldPosition(worldX, worldY, seaLevel), 0, definition);
                    currentSpeed = current.CurrentMetersPerSecond.Length();
                }

                var windFactor = 1f;
                if (world.Atmosphere is not null)
                {
                    var air = world.SampleAtmosphere(worldX, worldY, seaLevel);
                    if (air is { } atmosphere)
                        windFactor = 0.55f + 0.05f * Math.Min(14f, atmosphere.WindMetersPerSecond.Length());
                }

                var waveEnergy = (0.35f + Math.Min(1.5f, currentSpeed) * 0.9f) *
                                 (0.35f + openness) *
                                 (0.6f + 0.6f * (float)macro.OceanicCrustFraction) *
                                 windFactor;
                var hardness = grid.Hardness[index];
                var erodibility = 1f - 0.55f * hardness;

                if (cellElevation > seaLevel)
                {
                    // 海崖后退：向海平面略下方的波切台地降低，单次最大切深不足一个体素，避免海岸大幅内淹。
                    var target = (float)(seaLevel - 0.2 * vertical);
                    var cliff = cellElevation - target;
                    var cut = Math.Min(0.75f * vertical, cliff * Math.Min(0.55f, waveEnergy * 0.4f * erodibility));
                    if (cut <= 0.02f * vertical) continue;
                    grid.Elevation[index] = cellElevation - cut;
                    grid.Hardness[index] = (float)Math.Max(0.15, hardness - cut / vertical * 0.06);
                    grid.SedimentGrainSize[index] = waveEnergy > 0.7f ? 0.03f : 0.006f;
                }
                else if (waveEnergy > 0.55f)
                {
                    // 浅水高能区：波浪冲刷，床面变深并残留粗颗粒。
                    var depth = (float)seaLevel - cellElevation;
                    var scour = Math.Min(depth, Math.Min(0.5f * vertical, (waveEnergy - 0.4f) * 0.4f * vertical * erodibility));
                    if (scour <= 0.02f * vertical) continue;
                    grid.Elevation[index] = cellElevation - scour;
                    grid.SedimentGrainSize[index] = 0.024f;
                }
                else
                {
                    // 浅水低能区：泥沙沉积，水浅处淤积更明显，粒径随能量降低而变细。
                    var cap = (float)(seaLevel + 0.2 * vertical) - cellElevation;
                    var deposit = Math.Min(0.6f * vertical, (0.55f - waveEnergy) * 0.8f * vertical) *
                                  (1f - 0.4f * hardness);
                    deposit = Math.Min(deposit, Math.Max(0f, cap));
                    if (deposit <= 0.02f * vertical) continue;
                    grid.Elevation[index] = cellElevation + deposit;
                    grid.SedimentGrainSize[index] = waveEnergy < 0.22f ? 0.0008f : 0.004f;
                }
            }
        }
    }
}
