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
        var seaLevel = (double)settings.SeaLevelMeters;
        var spacing = (double)context.World.Definition.SimulationVoxelSizeMeters;
        var cellArea = spacing * spacing;
        var halo = grid.HaloSize;

        var elevation = new double[length];
        Array.Copy(grid.Elevation, elevation, length);
        var balance = new double[length];
        var ablationRate = new double[length];
        var rainRate = new double[length];
        for (var i = 0; i < length; i++)
        {
            var temperature = grid.Temperature[i];
            var snowFraction = (double)Noise.SmoothStep(10, 2, temperature);
            var precipitation = grid.Precipitation[i] * 0.001;
            var accumulation = precipitation * snowFraction * 0.9;
            var ablation = Math.Max(0.0, temperature - 5.5) * 0.2;
            balance[i] = elevation[i] < seaLevel ? 0.0 : accumulation - ablation;
            ablationRate[i] = ablation;
            rainRate[i] = precipitation * (1.0 - snowFraction);
        }

        var thickness = new double[length];
        var flowSpeed = new double[length];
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

                var gain = Math.Max(0.0, balance[i]) * (double)stepYears;
                var lossPotential = Math.Max(0.0, -balance[i]) * (double)stepYears;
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
                if (height <= 0.01) continue;
                var surface = elevation[cell] + height;
                var receiver = -1;
                var steepest = 0.0;
                for (var direction = 0; direction < 8; direction++)
                {
                    var nx = x + DirectionX[direction];
                    var ny = y + DirectionY[direction];
                    var next = nx + ny * size;
                    var distance = spacing * ((direction & 1) == 0 ? 1 : 1.41421356);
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
                var speed = GlacialPhysics.IceVelocityMetersPerYear(height, steepest);
                flowSpeed[cell] = (double)speed;
                var moved = height * Math.Min(0.45, (double)(speed * stepYears / spacing));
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
                if (height <= 3.0)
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
                var thicknessFactor = Math.Clamp((height - 3.0) / 60.0, 0.0, 1.0);
                var slopeFactor = Math.Clamp(surfaceSlope * 4.0, 0.2, 1.5);
                var speed = flowSpeed[local] > 0
                    ? flowSpeed[local]
                    : (double)GlacialPhysics.IceVelocityMetersPerYear(height, Math.Max(1e-4, surfaceSlope));
                var erosion = Math.Min(2.2 * 16.0, 1.2e-5 * speed * (double)durationYears * thicknessFactor * slopeFactor);

                var deposit = 0.0;
                if (height < 30.0 && balance[local] < 0.0)
                {
                    deposit = Math.Min(0.5 * 16.0, erosion * 0.35 + 0.25 * 16.0 * thicknessFactor);
                    grid.SedimentGrainSize[index] = 0.03;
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
