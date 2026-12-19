namespace EcoNext.Processes;

/// <summary>
/// 冰川与冰川侵蚀：度日模型计算积累/消融物质平衡；冰流采用 Glen 流变定律（n=3）的深度平均流速
/// u = (2A/(n+2))·(ρg)^n·H^(n+1)·S^n 并沿表面最陡下降输运（入海崩解损失）；
/// 侵蚀为磨蚀速率与滑动速度成正比的冰川磨蚀（受单步上限约束），冰缘与消融区沉积冰碛。
/// </summary>
public sealed class GlacialErosionProcess : IGlacialProcess
{
    private const float SnowLineHighCelsius = 10f;
    private const float SnowLineLowCelsius = 2f;
    private const float MeltThresholdCelsius = 5.5f;
    private const float DegreeDayMeltFactor = 0.2f;      // m/yr/°C
    private const float IceDensityRatio = 0.9f;
    private const float IceDensityKgM3 = 900f;
    private const float Gravity = 9.81f;
    private const float GlenExponent = 3f;
    private const float GlenA = 2.4e-24f;               // Pa^-3 s^-1
    private const float SecondsPerYear = 31557600f;
    private const float PseudoTimeStepYears = 10f;      // 冰流松弛步长（年）
    private const float AbrasionCoefficient = 1.2e-5f;  // 磨蚀系数（m 侵蚀 / m 滑动 · 年）
    private const float MaximumErodeVoxels = 2.2f;
    private const float MinimumGlacierThickness = 3f;
    private const float MoraineThreshold = 30f;

    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    /// <inheritdoc/>
    public string Id => "terrain.glacial.ice";
    /// <inheritdoc/>
    public int Version => 5;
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
        var seaLevel = (float)settings.SeaLevelMeters;
        var vertical = 16.0f;
        var spacing = (float)context.World.Definition.SimulationVoxelSizeMeters;
        var halo = grid.HaloSize;

        var elevation = new float[length];
        Array.Copy(grid.Elevation, elevation, length);
        var balance = new float[length];
        var ablationRate = new float[length];
        var rainRate = new float[length];
        for (var i = 0; i < length; i++)
        {
            var temperature = grid.Temperature[i];
            var snowFraction = (float)Noise.SmoothStep(SnowLineHighCelsius, SnowLineLowCelsius, temperature);
            var precipitation = grid.Precipitation[i] * 0.001f;
            var accumulation = precipitation * snowFraction * IceDensityRatio;
            var ablation = Math.Max(0f, temperature - MeltThresholdCelsius) * DegreeDayMeltFactor;
            balance[i] = elevation[i] < seaLevel ? 0f : accumulation - ablation;
            ablationRate[i] = ablation;
            rainRate[i] = precipitation * (1f - snowFraction);
        }

        // 冰流：Glen 流变给出深度平均流速，按 Courant 限制的比例向最陡表面坡向输运，迭代至准稳态。
        var thickness = new float[length];
        var flowSpeed = new float[length];
        var iterations = GeologicalTime.Iterations(settings, 80, 220);
        var glenFactor = (2 * GlenA / (GlenExponent + 2)) * SecondsPerYear *
                         (float)Math.Pow(IceDensityKgM3 * Gravity, GlenExponent);
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < length; i++)
            {
                if (elevation[i] < seaLevel)
                {
                    thickness[i] = 0f;
                    flowSpeed[i] = 0f;
                    continue;
                }

                var value = thickness[i] + balance[i] * PseudoTimeStepYears;
                thickness[i] = Math.Max(0f, value);
                flowSpeed[i] = 0f;
            }

            for (var y = 1; y < size - 1; y++)
            for (var x = 1; x < size - 1; x++)
            {
                var cell = x + y * size;
                var height = thickness[cell];
                if (height <= 0.01f) continue;
                var surface = elevation[cell] + height;
                var receiver = -1;
                var steepest = 0f;
                for (var direction = 0; direction < 8; direction++)
                {
                    var nx = x + DirectionX[direction];
                    var ny = y + DirectionY[direction];
                    var next = nx + ny * size;
                    var distance = (direction & 1) == 0 ? spacing : spacing * 1.41421356f;
                    var drop = surface - (elevation[next] + thickness[next]);
                    if (drop <= 0f) continue;
                    var slope = drop / distance;
                    if (slope > steepest)
                    {
                        steepest = slope;
                        receiver = next;
                    }
                }

                if (receiver < 0) continue;
                // Glen 流变：u = (2A/(n+2))·(ρg)^n·H^(n+1)·S^n
                var speed = glenFactor * (float)Math.Pow(height, GlenExponent + 1) *
                            (float)Math.Pow(steepest, GlenExponent);
                speed = Math.Min(speed, 2000f);
                flowSpeed[cell] = speed;
                var moved = height * Math.Min(0.45f, speed * PseudoTimeStepYears / spacing);
                thickness[cell] -= moved;
                if (elevation[receiver] >= seaLevel) thickness[receiver] += moved;
            }
        }

        // 冰川磨蚀与冰碛：磨蚀量 ∝ 滑动速度 × 作用时长（由地质时间参考）。
        var durationYears = 20_000f * (float)Math.Sqrt(GeologicalTime.Scale(settings));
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
                    grid.GlacierThickness[index] = 0f;
                    grid.GlacierMelt[index] = 0f;
                    continue;
                }

                var left = elevation[Math.Max(0, x - 1) + y * size];
                var right = elevation[Math.Min(size - 1, x + 1) + y * size];
                var down = elevation[x + Math.Max(0, y - 1) * size];
                var up = elevation[x + Math.Min(size - 1, y + 1) * size];
                var surfaceSlope = (float)(Math.Sqrt(Math.Pow(right - left, 2) + Math.Pow(up - down, 2)) * 0.5 / spacing);
                var thicknessFactor = Math.Clamp((height - MinimumGlacierThickness) / 60f, 0f, 1f);
                var slopeFactor = Math.Clamp(surfaceSlope * 4f, 0.2f, 1.5f);
                var speed = flowSpeed[local] > 0
                    ? flowSpeed[local]
                    : glenFactor * (float)Math.Pow(height, GlenExponent + 1) * (float)Math.Pow(Math.Max(1e-4f, surfaceSlope), GlenExponent);
                var erosion = Math.Min(MaximumErodeVoxels * vertical,
                    AbrasionCoefficient * speed * durationYears * thicknessFactor * slopeFactor);

                // 冰川边缘与消融区：冰碛物堆积，粒径为未分选的粗粒冰碛。
                var deposit = 0f;
                if (height < MoraineThreshold && balance[local] < 0f)
                {
                    deposit = Math.Min(0.5f * vertical, erosion * 0.35f + 0.25f * vertical * thicknessFactor);
                    grid.SedimentGrainSize[index] = 0.03f;
                }

                grid.Elevation[index] = elevation[local] - erosion + deposit;
                grid.GlacierThickness[index] = height;
                grid.GlacierMelt[index] = ablationRate[local] + rainRate[local];
            }
        }
    }
}
