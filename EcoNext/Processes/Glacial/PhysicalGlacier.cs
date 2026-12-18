namespace EcoNext.Processes;

/// <summary>
/// 物理化冰川过程：度日物质平衡（积累/消融逐年计入）、Glen 流变冰流输运、入海崩解，
/// 并严格守恒冰体积：累计积累 − 累计消融 − 崩解 = 期末冰体积；输出磨蚀与冰碛。
/// </summary>
internal static class PhysicalGlacier
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    public static void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = (float)settings.SeaLevelMeters;
        var spacing = (float)context.World.Definition.SimulationVoxelSizeMeters;
        var cellArea = spacing * spacing;
        var halo = grid.HaloSize;

        var elevation = new float[length];
        Array.Copy(grid.Elevation, elevation, length);
        var balance = new float[length];
        var ablationRate = new float[length];
        var rainRate = new float[length];
        for (var i = 0; i < length; i++)
        {
            var temperature = grid.Temperature[i];
            var snowFraction = (float)Noise.SmoothStep(10, 2, temperature);
            var precipitation = grid.Precipitation[i] * 0.001f;
            var accumulation = precipitation * snowFraction * 0.9f;
            var ablation = Math.Max(0f, temperature - 5.5f) * 0.2f;
            balance[i] = elevation[i] < seaLevel ? 0f : accumulation - ablation;
            ablationRate[i] = ablation;
            rainRate[i] = precipitation * (1f - snowFraction);
        }

        var thickness = new float[length];
        var flowSpeed = new float[length];
        var iterations = GeologicalTime.Iterations(settings, 80, 220);
        var stepYears = 10.0;
        double accumulated = 0, ablated = 0, calved = 0;

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < length; i++)
            {
                if (elevation[i] < seaLevel)
                {
                    thickness[i] = 0;
                    flowSpeed[i] = 0;
                    continue;
                }

                var gain = Math.Max(0f, balance[i]) * (float)stepYears;
                var lossPotential = Math.Max(0f, -balance[i]) * (float)stepYears;
                thickness[i] += gain;
                accumulated += gain * cellArea;
                var loss = Math.Min(thickness[i], lossPotential);
                thickness[i] -= loss;
                ablated += loss * cellArea;
                flowSpeed[i] = 0;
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
                    var distance = spacing * ((direction & 1) == 0 ? 1 : 1.41421356f);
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
                var speed = GlacialPhysics.IceVelocityMetersPerYear(height, steepest);
                flowSpeed[cell] = (float)speed;
                var moved = height * Math.Min(0.45f, (float)(speed * stepYears / spacing));
                thickness[cell] -= moved;
                if (elevation[receiver] >= seaLevel) thickness[receiver] += moved;
                else calved += moved * cellArea;
            }
        }

        var durationYears = 20_000.0 * Math.Sqrt(GeologicalTime.Scale(settings));
        var finalVolume = 0.0;
        for (var i = 0; i < length; i++) finalVolume += Math.Max(0, thickness[i]) * cellArea;

        for (var y = halo; y < halo + grid.CoreSize; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = halo; x < halo + grid.CoreSize; x++)
            {
                var index = grid.Index(x, y);
                var local = x + y * size;
                var height = thickness[local];
                if (height <= 3f)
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
                var thicknessFactor = Math.Clamp((height - 3f) / 60f, 0f, 1f);
                var slopeFactor = Math.Clamp(surfaceSlope * 4f, 0.2f, 1.5f);
                var speed = flowSpeed[local] > 0
                    ? flowSpeed[local]
                    : (float)GlacialPhysics.IceVelocityMetersPerYear(height, Math.Max(1e-4f, surfaceSlope));
                var erosion = Math.Min(2.2f * 16f, 1.2e-5f * speed * (float)durationYears * thicknessFactor * slopeFactor);

                var deposit = 0f;
                if (height < 30f && balance[local] < 0f)
                {
                    deposit = Math.Min(0.5f * 16f, erosion * 0.35f + 0.25f * 16f * thicknessFactor);
                    grid.SedimentGrainSize[index] = 0.03f;
                }

                grid.Elevation[index] = elevation[local] - erosion + deposit;
                grid.GlacierThickness[index] = height;
                grid.GlacierMelt[index] = ablationRate[local] + rainRate[local];
            }
        }

        context.Grid.GlacierAccumulationCubicMeters += accumulated;
        context.Grid.GlacierAblationCubicMeters += ablated;
        context.Grid.GlacierCalvedCubicMeters += calved;
        context.Grid.GlacierIceVolumeCubicMeters = finalVolume;
    }
}
