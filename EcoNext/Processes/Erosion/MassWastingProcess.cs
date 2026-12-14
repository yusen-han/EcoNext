namespace EcoNext.Processes;

public sealed class MassWastingProcess : IMassWastingProcess
{
    public string Id => "terrain.erosion.mass_wasting";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.erosion.fluvial"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.mass_wasting"];

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var spacing = context.World.Definition.Settings.HorizontalVoxelSizeMeters;
        var iterations = context.World.Definition.Settings.MassWastingIterations;
        var delta = new float[grid.Elevation.Length];
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Array.Clear(delta);
            for (var y = 1; y < grid.Size - 1; y++)
            for (var x = 1; x < grid.Size - 1; x++)
            {
                var index = grid.Index(x, y);
                Transfer(grid, delta, index, grid.Index(x + 1, y), spacing);
                Transfer(grid, delta, index, grid.Index(x, y + 1), spacing);
            }
            for (var i = 0; i < delta.Length; i++) grid.Elevation[i] += delta[i];
        }
        ApplyBoundaryBlend(context);
    }

    private static void Transfer(RegionGrid grid, float[] delta, int a, int b, double spacing)
    {
        var difference = grid.Elevation[a] - grid.Elevation[b];
        var high = a;
        var low = b;
        if (difference < 0)
        {
            high = b;
            low = a;
            difference = -difference;
        }
        var angle = grid.TalusAngleDegrees[high] * Math.PI / 180;
        var stableDifference = Math.Tan(angle) * spacing;
        var excess = difference - stableDifference;
        if (excess <= 0) return;
        var amount = (float)(excess * 0.16 * (1 - grid.Hardness[high] * 0.35));
        delta[high] -= amount;
        delta[low] += amount;
    }

    private static void ApplyBoundaryBlend(RegionScaleContext context)
    {
        var grid = context.Grid;
        var transition = Math.Max(2, Math.Min(grid.HaloSize, grid.CoreSize / 4));
        double adjustment = 0;
        for (var y = 0; y < grid.CoreSize; y++)
        for (var x = 0; x < grid.CoreSize; x++)
        {
            var distance = Math.Min(Math.Min(x, y), Math.Min(grid.CoreSize - 1 - x, grid.CoreSize - 1 - y));
            var weight = Noise.SmoothStep(0, transition, distance);
            var index = grid.CoreIndex(x, y);
            var before = grid.Elevation[index];
            var after = (float)Noise.Lerp(grid.BaseElevation[index], before, weight);
            grid.Elevation[index] = after;
            adjustment += after - before;
        }
        var balance = context.MassBalance;
        context.MassBalance = balance with { BoundaryAdjustment = adjustment };
    }
}
