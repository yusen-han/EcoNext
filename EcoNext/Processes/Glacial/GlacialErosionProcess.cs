namespace EcoNext.Processes;

/// <summary>
/// 冰川与冰川侵蚀：度日模型计算积累/消融物质平衡；冰流采用 Glen 流变定律（n=3）的深度平均流速
/// u = (2A/(n+2))·(ρg)^n·H^(n+1)·S^n 并沿表面最陡下降输运（入海崩解损失）；
/// 侵蚀为磨蚀速率与滑动速度成正比的冰川磨蚀（受单步上限约束），冰缘与消融区沉积冰碛。
/// </summary>
public sealed class GlacialErosionProcess : IGlacialProcess
{
    private const double SnowLineHighCelsius = 10.0;
    private const double SnowLineLowCelsius = 2.0;
    private const double MeltThresholdCelsius = 5.5;
    private const double DegreeDayMeltFactor = 0.2;      // m/yr/°C
    private const double IceDensityRatio = 0.9;
    private const double IceDensityKgM3 = 900.0;
    private const double Gravity = 9.81;
    private const double GlenExponent = 3.0;
    private const double GlenA = 2.4e-24;               // Pa^-3 s^-1
    private const double SecondsPerYear = 31557600.0;
    private const double PseudoTimeStepYears = 10.0;      // 冰流松弛步长（年）
    private const double AbrasionCoefficient = 1.2e-5;  // 磨蚀系数（m 侵蚀 / m 滑动 · 年）
    private const double MaximumErodeVoxels = 2.2;
    private const double MinimumGlacierThickness = 3.0;
    private const double MoraineThreshold = 30.0;

    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    /// <inheritdoc/>
    public string Id => "terrain.glacial.ice";
    /// <inheritdoc/>
    public int Version => 6;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } =
        ["terrain.erosion.mass_wasting", "terrain.coastal.marine"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.glacier"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        SupportsOceanCoupling = true,
        UnimplementedScope = "Physical mode adds Glen ice flow, surface mass balance and calving mass conservation; " +
                             "full ice-sheet dynamics and glacial sediment entrainment remain simplified."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        if (context.World.Definition.Settings.PhysicalSurfaceProcessesEnabled)
        {
            PhysicalGlacier.Execute(context, cancellationToken);
            return;
        }

        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        var size = grid.Size;
        var length = size * size;
        var seaLevel = (double)settings.SeaLevelMeters;
        var vertical = 16.0;
        var spacing = (double)context.World.Definition.SimulationVoxelSizeMeters;
        var halo = grid.HaloSize;

        var elevation = new double[length];
        Array.Copy(grid.Elevation, elevation, length);
        var balance = new double[length];
        var ablationRate = new double[length];
        var rainRate = new double[length];
        for (var i = 0; i < length; i++)
        {
            var temperature = grid.Temperature[i];
            var snowFraction = (double)Noise.SmoothStep(SnowLineHighCelsius, SnowLineLowCelsius, temperature);
            var precipitation = grid.Precipitation[i] * 0.001;
            var accumulation = precipitation * snowFraction * IceDensityRatio;
            var ablation = Math.Max(0.0, temperature - MeltThresholdCelsius) * DegreeDayMeltFactor;
            balance[i] = elevation[i] < seaLevel ? 0.0 : accumulation - ablation;
            ablationRate[i] = ablation;
            rainRate[i] = precipitation * (1.0 - snowFraction);
        }

        // 冰流：Glen 流变给出深度平均流速，按 Courant 限制的比例向最陡表面坡向输运，迭代至准稳态。
        var thickness = new double[length];
        var flowSpeed = new double[length];
        var iterations = GeologicalTime.Iterations(settings, 80, 220);
        var glenFactor = (2 * GlenA / (GlenExponent + 2)) * SecondsPerYear *
                         (double)Math.Pow(IceDensityKgM3 * Gravity, GlenExponent);
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < length; i++)
            {
                if (elevation[i] < seaLevel)
                {
                    thickness[i] = 0.0;
                    flowSpeed[i] = 0.0;
                    continue;
                }

                var value = thickness[i] + balance[i] * PseudoTimeStepYears;
                thickness[i] = Math.Max(0.0, value);
                flowSpeed[i] = 0.0;
            }

            for (var y = 1; y < size - 1; y++)
            for (var x = 1; x < size - 1; x++)
            {
                var cell = x + y * size;
                var height = thickness[cell];
                if (height <= 0.01) continue;
                var surface = elevation[cell] + height;
                var receiver = -1;
                var steepest = 0.0;
                for (var direction = 0; direction < 8; direction++)
                {
                    var nx = x + DirectionX[direction];
                    var ny = y + DirectionY[direction];
                    var next = nx + ny * size;
                    var distance = (direction & 1) == 0 ? spacing : spacing * 1.41421356;
                    var drop = surface - (elevation[next] + thickness[next]);
                    if (drop <= 0.0) continue;
                    var slope = drop / distance;
                    if (slope > steepest)
                    {
                        steepest = slope;
                        receiver = next;
                    }
                }

                if (receiver < 0) continue;
                // Glen 流变：u = (2A/(n+2))·(ρg)^n·H^(n+1)·S^n
                var speed = glenFactor * (double)Math.Pow(height, GlenExponent + 1) *
                            (double)Math.Pow(steepest, GlenExponent);
                speed = Math.Min(speed, 2000.0);
                flowSpeed[cell] = speed;
                var moved = height * Math.Min(0.45, speed * PseudoTimeStepYears / spacing);
                thickness[cell] -= moved;
                if (elevation[receiver] >= seaLevel) thickness[receiver] += moved;
            }
        }

        // 冰川磨蚀与冰碛：磨蚀量 ∝ 滑动速度 × 作用时长（由地质时间参考）。
        var durationYears = 20_000.0 * (double)Math.Sqrt(GeologicalTime.Scale(settings));
        for (var y = halo; y < halo + grid.CoreSize; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = halo; x < halo + grid.CoreSize; x++)
            {
                var index = grid.Index(x, y);
                var local = x + y * size;
                var height = thickness[local];
                if (height <= MinimumGlacierThickness)
                {
                    grid.GlacierThickness[index] = 0.0;
                    grid.GlacierMelt[index] = 0.0;
                    continue;
                }

                var left = elevation[Math.Max(0, x - 1) + y * size];
                var right = elevation[Math.Min(size - 1, x + 1) + y * size];
                var down = elevation[x + Math.Max(0, y - 1) * size];
                var up = elevation[x + Math.Min(size - 1, y + 1) * size];
                var surfaceSlope = (double)(Math.Sqrt(Math.Pow(right - left, 2) + Math.Pow(up - down, 2)) * 0.5 / spacing);
                var thicknessFactor = Math.Clamp((height - MinimumGlacierThickness) / 60.0, 0.0, 1.0);
                var slopeFactor = Math.Clamp(surfaceSlope * 4.0, 0.2, 1.5);
                var speed = flowSpeed[local] > 0
                    ? flowSpeed[local]
                    : glenFactor * (double)Math.Pow(height, GlenExponent + 1) * (double)Math.Pow(Math.Max(1e-4, surfaceSlope), GlenExponent);
                var erosion = Math.Min(MaximumErodeVoxels * vertical,
                    AbrasionCoefficient * speed * durationYears * thicknessFactor * slopeFactor);

                // 冰川边缘与消融区：冰碛物堆积，粒径为未分选的粗粒冰碛。
                var deposit = 0.0;
                if (height < MoraineThreshold && balance[local] < 0.0)
                {
                    deposit = Math.Min(0.5 * vertical, erosion * 0.35 + 0.25 * vertical * thicknessFactor);
                    grid.SedimentGrainSize[index] = 0.03;
                }

                grid.Elevation[index] = elevation[local] - erosion + deposit;
                grid.GlacierThickness[index] = height;
                grid.GlacierMelt[index] = ablationRate[local] + rainRate[local];
            }
        }
    }
}
