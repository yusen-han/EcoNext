namespace EcoNext.Processes;

/// <summary>
/// 风成过程：按 Bagnold 跃移理论计算风蚀与输沙。临界摩擦速度 u*t = A·sqrt((ρs-ρa)/ρa·g·d)，
/// 摩擦速度 u* = sqrt(Cd)·U；输沙率 Q = C·(ρa/g)·u*³·(1-(u*t/u*)²)（u*>u*t），
/// 沿风向输运并在风速降低处沉积，风选粒径并记录风积厚度。时间步由地质时间决定。
/// </summary>
public sealed class AeolianErosionProcess : IAeolianProcess
{
    private const double AirDensitySeaLevel = 1.225;   // kg/m³
    private const double AirScaleHeight = 8400.0;        // m
    private const double ParticleDensity = 2650.0;       // kg/m³
    private const double Gravity = 9.81;
    private const double DragCoefficient = 0.003;      // 地表拖曳系数
    private const double BagnoldA = 0.1;               // 临界摩擦速度系数
    private const double BagnoldC = 1.8;               // 跃移输沙系数
    private const double SecondsPerYear = 31557600.0;
    private const double MaximumErodePerStep = 0.6;    // m/step，单步风蚀上限（数值稳定）

    /// <inheritdoc/>
    public string Id => "terrain.erosion.aeolian";
    /// <inheritdoc/>
    public int Version => 6;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } =
        ["terrain.erosion.mass_wasting", "terrain.coastal.marine", "terrain.glacial.ice"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.aeolian"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        UnimplementedScope = "Saltation transport and dust emission are physical; abrasion-driven yardang/mushroom erosion is scheduled for v0.6."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = (double)settings.SeaLevelMeters;
        var spacing = (double)definition.SimulationVoxelSizeMeters;
        var iterations = GeologicalTime.Iterations(settings, 24, 120);
        var stepYears = (double)GeologicalTime.StepYears(settings, iterations);
        var delta = new double[length];
        // 风场在大气模型尺度上随地形缓变，每个像元只采样一次。
        var windX = new double[length];
        var windY = new double[length];
        var windSpeed = new double[length];
        Parallel.For(1, size - 1, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = definition.GetWorldY(grid.GlobalSampleY(y));
            for (var x = 1; x < size - 1; x++)
            {
                var index = x + y * size;
                var worldX = definition.GetWorldX(grid.GlobalSampleX(x));
                var atmosphere = world.SampleAtmosphere(worldX, worldY, grid.Elevation[index]);
                if (atmosphere is null) continue;
                var wind = atmosphere.Value.WindMetersPerSecond;
                windX[index] = wind.X;
                windY[index] = wind.Y;
                windSpeed[index] = wind.Length();
            }
        });

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Array.Clear(delta);
            for (var y = 1; y < size - 1; y++)
            {
                for (var x = 1; x < size - 1; x++)
                {
                    var index = x + y * size;
                    var elevation = grid.Elevation[index];
                    if (elevation <= seaLevel + 1.0 || grid.WaterDepth[index] > 0 || grid.GlacierThickness[index] > 0.5) continue;
                    var speed = windSpeed[index];
                    if (speed < 1.5) continue;

                    var airDensity = AirDensitySeaLevel * (double)Math.Exp(-Math.Max(0, elevation - seaLevel) / AirScaleHeight);
                    var frictionVelocity = speed * (double)Math.Sqrt(DragCoefficient);
                    // 风成可搬运粒径（粉砂至细砂，5e-5..6e-4 m）。
                    var diameter = Math.Clamp(grid.SedimentGrainSize[index], 5e-5, 6e-4);
                    var threshold = BagnoldA * (double)Math.Sqrt((ParticleDensity - airDensity) / airDensity * Gravity * diameter);
                    if (frictionVelocity <= threshold) continue;

                    var ratio = threshold / frictionVelocity;
                    // Bagnold 跃移输沙率 Q [kg/(m·s)]，换算为体积输沙率 q [m²/s]。
                    var massFlux = BagnoldC * (airDensity / Gravity) * frictionVelocity * frictionVelocity * frictionVelocity *
                                   (1 - ratio * ratio);
                    var volumeFlux = massFlux / ParticleDensity;
                    var depth = volumeFlux * SecondsPerYear * stepYears / spacing;

                    // 上风遮蔽：沿风向回溯 3 格，地势越高遮蔽越强。
                    var directionX = windX[index] / speed;
                    var directionY = windY[index] / speed;
                    var shelter = 0.0;
                    for (var step = 1; step <= 3; step++)
                    {
                        var sx = Math.Clamp((int)Math.Round(x - directionX * step), 0, size - 1);
                        var sy = Math.Clamp((int)Math.Round(y - directionY * step), 0, size - 1);
                        var uphill = (double)((grid.Elevation[sx + sy * size] - elevation) / (step * spacing));
                        shelter = Math.Max(shelter, uphill);
                    }

                    var exposure = 1.0 - (double)Noise.SmoothStep(0.12, 0.7, shelter);
                    var erodibility = 0.25 + 0.75 * (double)Noise.SmoothStep(0.02, 0.001, diameter);
                    var hardness = grid.Hardness[index];
                    var moisture = grid.Precipitation[index] / Math.Max(80.0, grid.Evaporation[index] + grid.Precipitation[index]);
                    var dryness = (double)Noise.SmoothStep(0.7, 0.2, moisture);
                    var available = Math.Max(0.0, elevation - seaLevel - 0.5) * 0.25;
                    var eroded = Math.Min(Math.Min(depth, MaximumErodePerStep) * erodibility * (1 - hardness * 0.75) * exposure * dryness, available);
                    if (eroded <= 0.01) continue;

                    if (settings.PhysicalSurfaceProcessesEnabled)
                    {
                        // 粉尘释放：Gillette 通量由跃移输沙率与细粒含量决定，50% 在近源沉降、其余输出模拟区。
                        var saltationFlux = AeolianPhysics.SaltationFluxKgPerMeterSecond(frictionVelocity, threshold, airDensity);
                        var fineFraction = 1.0 - (double)Noise.SmoothStep(0.0003, 0.0015, diameter);
                        var dustFlux = AeolianPhysics.DustEmissionFluxKgPerSquareMeterSecond(saltationFlux, fineFraction);
                        var dustMass = dustFlux * spacing * spacing * SecondsPerYear * stepYears;
                        if (dustMass > 0 && double.IsFinite(dustMass))
                        {
                            context.Grid.DustEmittedKilograms += dustMass;
                            context.Grid.DustDepositedKilograms += dustMass * 0.5;
                        }
                    }

                    delta[index] -= eroded;
                    // 顺风输运 1–2 格后沉积，部分细粒吹出模拟区；风速越强输运越远。
                    var windiness = (double)Noise.SmoothStep(2, 14, speed);
                    var steps = windiness > 0.7 ? 2 : 1;
                    var targetX = Math.Clamp((int)Math.Round(x + directionX * steps), 1, size - 2);
                    var targetY = Math.Clamp((int)Math.Round(y + directionY * steps), 1, size - 2);
                    var target = targetX + targetY * size;
                    var deposited = eroded * (0.35 + 0.45 * dryness);
                    delta[target] += deposited;
                    grid.WindDeposit[target] += deposited;

                    // 风选：侵蚀区残留粗粒，沉积区为细粒（强风为沙，弱风为粉砂/黄土）。
                    grid.SedimentGrainSize[index] = Math.Max(grid.SedimentGrainSize[index], 0.012);
                    var depositedGrain = windiness > 0.75 ? 0.004 : 0.0006;
                    grid.SedimentGrainSize[target] = Math.Min(grid.SedimentGrainSize[target], depositedGrain);
                }
            }

            var minimum = settings.MinimumElevationMeters + definition.SimulationVoxelSizeMeters;
            var maximum = settings.MaximumElevationMeters - definition.SimulationVoxelSizeMeters;
            for (var i = 0; i < length; i++)
            {
                if (delta[i] == 0) continue;
                grid.Elevation[i] = (double)Math.Clamp(grid.Elevation[i] + delta[i], minimum, maximum);
            }
        }
    }
}
