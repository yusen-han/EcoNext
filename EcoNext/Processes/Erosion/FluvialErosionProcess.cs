namespace EcoNext.Processes;

public sealed class FluvialErosionProcess : IFluvialErosionProcess, ISedimentTransportProcess
{
    private const string InitializationId = "terrain.region.initialize";

    public string Id => "terrain.erosion.fluvial";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } = [InitializationId];
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.fluvial_erosion", "region.sediment_transport"];
    public TerrainProcessCapabilities Capabilities { get; } = new() { RequiresNonLocalDrainage = true };

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        var grid = context.Grid;
        var dropletCount = checked(grid.CoreSize * grid.CoreSize * settings.ErosionIterations);
        double eroded = 0;
        double deposited = 0;
        double exported = 0;
        double suspended = 0;
        var seed = settings.Seed ^ (context.Coordinate.X * 73856093) ^ (context.Coordinate.Y * 19349663);

        for (var drop = 0; drop < dropletCount; drop++)
        {
            if ((drop & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var x = grid.HaloSize + Noise.Hash01(context.Coordinate.X, context.Coordinate.Y, drop * 2, seed) * (grid.CoreSize - 1);
            var y = grid.HaloSize + Noise.Hash01(context.Coordinate.X, context.Coordinate.Y, drop * 2 + 1, seed) * (grid.CoreSize - 1);
            var directionX = 0.0;
            var directionY = 0.0;
            var speed = 1.0;
            var water = 1.0;
            var sediment = 0.0;

            for (var lifetime = 0; lifetime < settings.DropletLifetime; lifetime++)
            {
                var cellX = (int)Math.Floor(x);
                var cellY = (int)Math.Floor(y);
                if (cellX < 0 || cellY < 0 || cellX >= grid.Size - 1 || cellY >= grid.Size - 1)
                {
                    exported += sediment;
                    sediment = 0;
                    break;
                }

                var sample = Sample(grid.Elevation, grid.Size, x, y, cellX, cellY);
                var gradientX = SampleGradient(grid.Elevation, grid.Size, x, y, cellX, cellY, true);
                var gradientY = SampleGradient(grid.Elevation, grid.Size, x, y, cellX, cellY, false);
                directionX = directionX * 0.65 - gradientX * 0.35;
                directionY = directionY * 0.65 - gradientY * 0.35;
                var directionLength = Math.Sqrt(directionX * directionX + directionY * directionY);
                if (directionLength < 1e-8)
                {
                    var angle = Noise.Hash01(drop, lifetime, context.Coordinate.X, seed) * Math.Tau;
                    directionX = Math.Cos(angle);
                    directionY = Math.Sin(angle);
                }
                else
                {
                    directionX /= directionLength;
                    directionY /= directionLength;
                }

                var nextX = x + directionX;
                var nextY = y + directionY;
                if (nextX < 0 || nextY < 0 || nextX >= grid.Size - 1 || nextY >= grid.Size - 1)
                {
                    exported += sediment;
                    sediment = 0;
                    break;
                }

                var nextCellX = (int)nextX;
                var nextCellY = (int)nextY;
                var next = Sample(grid.Elevation, grid.Size, nextX, nextY, nextCellX, nextCellY);
                var heightDifference = next - sample;
                var capacity = Math.Max(0.002, -heightDifference) * speed * water * 0.18;
                if (heightDifference > 0 || sediment > capacity)
                {
                    var amount = heightDifference > 0
                        ? Math.Min(heightDifference, sediment)
                        : (sediment - capacity) * 0.3;
                    amount = Math.Max(0, Math.Min(amount, sediment));
                    AddHeight(grid.Elevation, grid.Size, x, y, cellX, cellY, amount);
                    sediment -= amount;
                    deposited += amount;
                }
                else
                {
                    var hardness = Sample(grid.Hardness, grid.Size, x, y, cellX, cellY);
                    var amount = Math.Min(0.22, ((capacity - sediment) * 0.22 + 0.002) * (1 - hardness * 0.78));
                    amount = Math.Max(0, amount);
                    AddHeight(grid.Elevation, grid.Size, x, y, cellX, cellY, -amount);
                    sediment += amount;
                    eroded += amount;
                }

                speed = Math.Sqrt(Math.Max(0.01, speed * speed - heightDifference * 0.18));
                water *= 0.986;
                x = nextX;
                y = nextY;
                if (water < 0.015)
                {
                    AddHeight(grid.Elevation, grid.Size, x, y, (int)x, (int)y, sediment);
                    deposited += sediment;
                    sediment = 0;
                    break;
                }
            }
            suspended += sediment;
        }
        var residual = eroded - deposited - exported - suspended;
        context.MassBalance = new RegionMassBalance(eroded, deposited, exported, suspended, 0, residual);
    }

    private static double Sample(float[] values, int size, double x, double y, int cellX, int cellY)
    {
        var tx = x - cellX;
        var ty = y - cellY;
        var i = cellX + cellY * size;
        return Noise.Lerp(Noise.Lerp(values[i], values[i + 1], tx),
            Noise.Lerp(values[i + size], values[i + size + 1], tx), ty);
    }

    private static double SampleGradient(float[] values, int size, double x, double y, int cellX, int cellY, bool xAxis)
    {
        var tx = x - cellX;
        var ty = y - cellY;
        var i = cellX + cellY * size;
        if (xAxis)
            return Noise.Lerp(values[i + 1] - values[i], values[i + size + 1] - values[i + size], ty);
        return Noise.Lerp(values[i + size] - values[i], values[i + size + 1] - values[i + 1], tx);
    }

    private static void AddHeight(float[] values, int size, double x, double y, int cellX, int cellY, double amount)
    {
        if (amount == 0) return;
        var tx = x - cellX;
        var ty = y - cellY;
        var i = cellX + cellY * size;
        values[i] += (float)(amount * (1 - tx) * (1 - ty));
        values[i + 1] += (float)(amount * tx * (1 - ty));
        values[i + size] += (float)(amount * (1 - tx) * ty);
        values[i + size + 1] += (float)(amount * tx * ty);
    }
}
