namespace EcoNext.Processes;

public sealed class SurfaceHydrologyProcess : ISurfaceHydrologyModel
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    public string Id => "terrain.hydrology.surface";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.erosion.mass_wasting"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.drainage", "region.surface_water"];
    public TerrainProcessCapabilities Capabilities { get; } = new() { RequiresNonLocalDrainage = true };

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var size = grid.CoreSize;
        var length = checked(size * size);
        var filled = new float[length];
        var parent = new int[length];
        var seen = new bool[length];
        var flow = new float[length];
        var queue = new PriorityQueue<int, float>();
        Array.Fill(parent, -1);
        var seaLevel = (float)context.World.Definition.Settings.SeaLevelMeters;

        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var index = x + y * size;
            var elevation = grid.Elevation[grid.CoreIndex(x, y)];
            filled[index] = elevation;
            flow[index] = Math.Max(0.00001f, grid.Precipitation[grid.CoreIndex(x, y)] * 0.000001f);
            if (x == 0 || y == 0 || x == size - 1 || y == size - 1)
            {
                var surface = Math.Max(elevation, seaLevel);
                filled[index] = surface;
                seen[index] = true;
                queue.Enqueue(index, surface);
            }
        }

        AddIncoming(flow, size, context.Boundaries.West, 0);
        AddIncoming(flow, size, context.Boundaries.East, 1);
        AddIncoming(flow, size, context.Boundaries.South, 2);
        AddIncoming(flow, size, context.Boundaries.North, 3);

        while (queue.TryDequeue(out var current, out _))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var x = current % size;
            var y = current / size;
            for (var direction = 0; direction < 8; direction += 2)
            {
                var nx = x + DirectionX[direction];
                var ny = y + DirectionY[direction];
                if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                var next = nx + ny * size;
                if (seen[next]) continue;
                seen[next] = true;
                var elevation = grid.Elevation[grid.CoreIndex(nx, ny)];
                var surface = Math.Max(Math.Max(elevation, seaLevel), filled[current] + 0.0001f);
                filled[next] = surface;
                parent[next] = current;
                queue.Enqueue(next, surface);
            }
        }

        var order = new int[length];
        for (var i = 0; i < length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var comparison = filled[b].CompareTo(filled[a]);
            return comparison != 0 ? comparison : a.CompareTo(b);
        });

        var spacing = context.World.Definition.Settings.HorizontalVoxelSizeMeters;
        foreach (var cell in order)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var x = cell % size;
            var y = cell / size;
            var waterDepth = filled[cell] - grid.Elevation[grid.CoreIndex(x, y)];
            if (waterDepth > 0.001 && parent[cell] >= 0)
            {
                flow[parent[cell]] += flow[cell];
                continue;
            }
            RouteCell(grid, filled, flow, size, x, y, spacing);
        }

        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var local = x + y * size;
            var index = grid.CoreIndex(x, y);
            grid.Flow[index] = flow[local];
            grid.WaterSurface[index] = filled[local];
            grid.WaterDepth[index] = Math.Max(0, filled[local] - grid.Elevation[index]);
        }
    }

    private static void AddIncoming(float[] flow, int size, BoundaryFlux flux, int edge)
    {
        var incoming = Math.Max(0, -flux.WaterFlow) * 0.00001;
        if (incoming <= 0) return;
        var addition = (float)(incoming / size);
        for (var i = 0; i < size; i++)
        {
            var index = edge switch
            {
                0 => i * size,
                1 => size - 1 + i * size,
                2 => i,
                _ => (size - 1) * size + i
            };
            flow[index] += addition;
        }
    }

    private static void RouteCell(RegionGrid grid, float[] filled, float[] flow,
        int size, int x, int y, double spacing)
    {
        var cell = x + y * size;
        var gradientX = (Value(filled, size, x + 1, y) - Value(filled, size, x - 1, y)) / (2 * spacing);
        var gradientY = (Value(filled, size, x, y + 1) - Value(filled, size, x, y - 1)) / (2 * spacing);
        if (Math.Abs(gradientX) + Math.Abs(gradientY) < 1e-12) return;
        var angle = Math.Atan2(-gradientY, -gradientX);
        if (angle < 0) angle += Math.Tau;
        var sector = angle / (Math.Tau / 8);
        var first = (int)Math.Floor(sector) % 8;
        var fraction = sector - Math.Floor(sector);
        RouteDirection(grid, filled, flow, size, x, y, first, 1 - fraction);
        RouteDirection(grid, filled, flow, size, x, y, (first + 1) % 8, fraction);
    }

    private static void RouteDirection(RegionGrid grid, float[] filled, float[] flow,
        int size, int x, int y, int direction, double weight)
    {
        if (weight <= 0) return;
        var nx = x + DirectionX[direction];
        var ny = y + DirectionY[direction];
        if (nx < 0 || ny < 0 || nx >= size || ny >= size) return;
        var cell = x + y * size;
        var next = nx + ny * size;
        if (filled[next] >= filled[cell] - 1e-7) return;
        flow[next] += (float)(flow[cell] * weight);
    }

    private static float Value(float[] values, int size, int x, int y) =>
        values[Math.Clamp(x, 0, size - 1) + Math.Clamp(y, 0, size - 1) * size];
}
