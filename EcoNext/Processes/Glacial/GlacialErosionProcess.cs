namespace EcoNext.Processes;

/// <summary>
/// 冰川与冰川侵蚀：按气温与降水计算积累/消融平衡（平衡线高度），以冰川表面坡度驱动的冰流迭代求冰厚分布，
/// 再按冰厚与坡度侵蚀冰下基岩（U 形谷、冰蚀洼地），在冰川边缘与消融区沉积冰碛物，并为下游水文提供融水径流。
/// </summary>
public sealed class GlacialErosionProcess : IGlacialProcess
{
    private const float SnowLineHighCelsius = 10f;
    private const float SnowLineLowCelsius = 2f;
    private const float MeltThresholdCelsius = 5.5f;
    private const float MeltFactorMetersPerYearPerDegree = 0.2f;
    private const float IceDensityRatio = 0.9f;
    private const float YearsPerIteration = 5f;
    private const int FlowIterations = 90;
    private const float FlowCoefficient = 0.025f;
    private const float MaximumMoveFraction = 0.45f;
    private const float MinimumGlacierThickness = 3f;
    private const float MoraineThreshold = 30f;

    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    public string Id => "terrain.glacial.ice";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } =
        ["terrain.erosion.mass_wasting", "terrain.coastal.marine"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.glacier"];
    public TerrainProcessCapabilities Capabilities { get; } = new() { SupportsOceanCoupling = true };

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        var size = grid.Size;
        var length = size * size;
        var seaLevel = (float)settings.SeaLevelMeters;
        var vertical = (float)settings.VerticalVoxelSizeMeters;
        var spacing = (float)settings.HorizontalVoxelSizeMeters;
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
            var ablation = Math.Max(0f, temperature - MeltThresholdCelsius) * MeltFactorMetersPerYearPerDegree;
            balance[i] = elevation[i] < seaLevel ? 0f : accumulation - ablation;
            ablationRate[i] = ablation;
            rainRate[i] = precipitation * (1f - snowFraction);
        }

        // 冰流迭代：质量平衡 + 向表面最陡下降邻元的冰量输送（冰入海视为崩解损失）。
        var thickness = new float[length];
        for (var iteration = 0; iteration < FlowIterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < length; i++)
            {
                if (elevation[i] < seaLevel)
                {
                    thickness[i] = 0f;
                    continue;
                }

                var value = thickness[i] + balance[i] * YearsPerIteration;
                thickness[i] = Math.Max(0f, value);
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
                var moved = height * Math.Min(MaximumMoveFraction, FlowCoefficient * steepest * height);
                thickness[cell] -= moved;
                if (elevation[receiver] >= seaLevel) thickness[receiver] += moved;
            }
        }

        // 冰川侵蚀与冰碛沉积：写回核心区。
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
                var erosion = Math.Min(2.2f * vertical, 0.15f * height * thicknessFactor * slopeFactor);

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
