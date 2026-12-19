namespace EcoNext.Processes;

/// <summary>
/// 海岸过程：由风场与开阔度（风区长度）用 SMB 风浪公式求有效波高与周期，
/// 深水波功率 P = ρ·g²·H_s²·T/(64π) 随地形折射（岸线法向与波向夹角）作用于海崖；
/// 海崖后退速率 = 有效波能 × 效率 /（岩石破碎能密度 × 硬度 × 崖高），
/// 波基面以上浅水按波能冲刷或沉积并分选粒径；时间尺度由地质时间决定。
/// </summary>
public sealed class CoastalErosionProcess : ICoastalProcess
{
    private const int OpennessRadius = 2;
    private const float OpennessThreshold = 0.08f;
    private const double WaterDensity = 1025;
    private const double Gravity = 9.81;
    private const double SecondsPerYear = 31557600;
    private const double FetchMeters = 50_000;          // 开阔海域等效风区长度
    private const double WaveErosionEfficiency = 0.004; // 波能转化为破碎岩石的比例
    private const double RockEnergyDensity = 5e7;       // J/m³，岩石破碎能密度量级

    /// <inheritdoc/>
    public string Id => "terrain.coastal.marine";
    /// <inheritdoc/>
    public int Version => 6;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.erosion.mass_wasting"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.coastal"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        SupportsOceanCoupling = true,
        UnimplementedScope = "Physical mode adds CERC longshore transport and sediment budget; " +
                             "explicit spit/lagoon morphodynamics and cross-shore profile evolution remain simplified."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        if (context.World.Definition.Settings.PhysicalSurfaceProcessesEnabled)
        {
            PhysicalCoastalErosion.Execute(context, cancellationToken);
            return;
        }

        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        var settings = definition.Settings;
        var seaLevel = settings.SeaLevelMeters;
        var vertical = 16.0f;
        var spacing = (float)definition.SimulationVoxelSizeMeters;
        var size = grid.Size;
        var halo = grid.HaloSize;
        var ocean = world.OceanCirculation;
        var durationYears = 30.0 * Math.Sqrt(GeologicalTime.Scale(settings));

        var upper = (float)(seaLevel + 1.5 * vertical);
        var lower = (float)(seaLevel - 2.0 * vertical);
        var elevation = new float[size * size];
        Array.Copy(grid.Elevation, elevation, elevation.Length);

        for (var y = halo; y < halo + grid.CoreSize; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = definition.GetWorldY(grid.GlobalSampleY(y));
            for (var x = halo; x < halo + grid.CoreSize; x++)
            {
                var index = grid.Index(x, y);
                var cellElevation = elevation[index];
                if (cellElevation > upper || cellElevation < lower) continue;

                // 开阔度：邻域内低于海平面的像元比例，用于估算风区长度。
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

                // 风场与波向。
                var wind = definition.Settings.PrevailingWind;
                var windSpeed = 6.0;
                if (world.Atmosphere is not null)
                {
                    var air = world.SampleAtmosphere(worldX, worldY, seaLevel);
                    if (air is { } atmosphere)
                    {
                        wind = atmosphere.WindMetersPerSecond;
                        windSpeed = Math.Max(2.0, wind.Length());
                        if (windSpeed > 0.01f) wind /= (float)windSpeed;
                    }
                }

                var currentSpeed = 0f;
                if (ocean is not null)
                {
                    var current = ocean.Sample(new WorldPosition(worldX, worldY, seaLevel), 0, definition);
                    currentSpeed = current.CurrentMetersPerSecond.Length();
                }

                // SMB 风浪公式：gH/U² = 0.283·tanh(0.4·(gF/U²)^0.75)，gT/(2πU) = 1.2·tanh(0.077·(gF/U²)^0.25)。
                var fetch = FetchMeters * Math.Max(0.15f, openness);
                var dimensionlessFetch = Gravity * fetch / (windSpeed * windSpeed);
                var waveHeight = 0.283 * windSpeed * windSpeed / Gravity *
                                 Math.Tanh(0.4 * Math.Pow(dimensionlessFetch, 0.75));
                var wavePeriod = 2 * Math.PI * windSpeed / Gravity *
                                 Math.Max(0.2, Math.Tanh(0.077 * Math.Pow(dimensionlessFetch, 0.25)));
                var wavePower = WaterDensity * Gravity * Gravity * waveHeight * waveHeight * wavePeriod / (64 * Math.PI);

                // 岸线暴露度：陆地坡向（指向海）与波向的夹角。
                var left = elevation[Math.Max(0, x - 1) + y * size];
                var right = elevation[Math.Min(size - 1, x + 1) + y * size];
                var down = elevation[x + Math.Max(0, y - 1) * size];
                var up = elevation[x + Math.Min(size - 1, y + 1) * size];
                var normalX = -(right - left);
                var normalY = -(up - down);
                var normalLength = MathF.Sqrt(normalX * normalX + normalY * normalY);
                var exposure = 1f;
                if (normalLength > 1e-5f)
                {
                    normalX /= normalLength;
                    normalY /= normalLength;
                    var alignment = normalX * wind.X + normalY * wind.Y;
                    exposure = 0.45f + 0.55f * Math.Max(0f, alignment);
                }

                var effectivePower = wavePower * exposure * (0.85f + 0.15f * Math.Min(1.5f, currentSpeed));
                var hardness = grid.Hardness[index];
                var erodibility = 1 - 0.75 * hardness;
                var waveBase = Gravity * wavePeriod * wavePeriod / (4 * Math.PI); // 波基面水深 L/2

                if (cellElevation > seaLevel)
                {
                    // 海崖后退：由波功率与岩石强度、崖高计算后退速率。
                    var cliffHeight = Math.Max(1.0, cellElevation - seaLevel);
                    var retreat = effectivePower * SecondsPerYear * WaveErosionEfficiency /
                                  (RockEnergyDensity * Math.Max(0.15, hardness) * cliffHeight) * durationYears;
                    var cut = (float)Math.Min(0.75 * vertical, Math.Max(0, retreat));
                    if (cut <= 0.02f * vertical) continue;
                    grid.Elevation[index] = cellElevation - cut;
                    grid.Hardness[index] = (float)Math.Max(0.15, hardness - cut / vertical * 0.06);
                    grid.SedimentGrainSize[index] = wavePower > 1500 ? 0.03f : 0.006f;
                }
                else
                {
                    var depth = (float)seaLevel - cellElevation;
                    if (depth > waveBase) continue; // 波基面以下不受波浪扰动
                    var depthDecay = Math.Exp(-depth / Math.Max(0.5f, (float)waveBase));
                    var energy = effectivePower * depthDecay;
                    if (energy > 1200)
                    {
                        // 浅水高能区：波浪冲刷，床面变深并残留粗颗粒。
                        var scour = Math.Min(depth, Math.Min(0.5f * vertical,
                            (float)((energy - 1200) / 1200.0) * 0.4f * vertical * (float)erodibility));
                        if (scour <= 0.02f * vertical) continue;
                        grid.Elevation[index] = cellElevation - scour;
                        grid.SedimentGrainSize[index] = 0.024f;
                    }
                    else
                    {
                        // 浅水低能区：泥沙沉积，粒径随波能降低而变细。
                        var cap = (float)(seaLevel + 0.2 * vertical) - cellElevation;
                        var deposit = Math.Min(0.6f * vertical,
                            (float)((1200 - energy) / 1200.0) * 0.5f * vertical) * (1f - 0.4f * hardness);
                        deposit = Math.Min(deposit, Math.Max(0f, cap));
                        if (deposit <= 0.02f * vertical) continue;
                        grid.Elevation[index] = cellElevation + deposit;
                        grid.SedimentGrainSize[index] = energy < 400 ? 0.0008f : 0.004f;
                    }
                }
            }
        }
    }
}
