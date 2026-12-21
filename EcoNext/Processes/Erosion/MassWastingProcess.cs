namespace EcoNext.Processes;

/// <summary>
/// 重力地貌过程：坡面扩散（线性扩散方程 ∂h/∂t = D∇²h，扩散系数随岩性硬度与渗透性变化）
/// 与临界坡角滑塌（超过岩性安息角即向低处搬运）联合演化，迭代次数与时间步由地质时间决定。
/// </summary>
public sealed class MassWastingProcess : IMassWastingProcess
{
    private const double BaseDiffusivity = 0.006; // m²/yr，坡面扩散系数基准

    /// <inheritdoc/>
    public string Id => "terrain.erosion.mass_wasting";
    /// <inheritdoc/>
    public int Version => 7;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.erosion.fluvial"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.mass_wasting"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new() { ParticipatesInCoupling = true };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        if (settings.PhysicalSurfaceProcessesEnabled)
        {
            PhysicalMassWasting.Execute(context, cancellationToken);
            return;
        }

        var grid = context.Grid;
        var spacing = context.World.Definition.SimulationVoxelSizeMeters;
        var iterations = GeologicalTime.Iterations(settings, 40, 160);
        var stepYears = GeologicalTime.StepYears(settings, iterations);
        var delta = new double[grid.Elevation.Length];
        var size = grid.Size;

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // 1) 坡面扩散：D 随硬度降低、随渗透性增大；显式扩散 Courant 数 r = D·Δt/Δx² ≤ 0.2。
            Array.Clear(delta);
            for (var y = 1; y < size - 1; y++)
            for (var x = 1; x < size - 1; x++)
            {
                var index = grid.Index(x, y);
                var diffusivity = BaseDiffusivity * (1 - 0.5 * grid.Hardness[index]) *
                                  (0.5 + grid.Permeability[index]);
                var rate = (double)Math.Min(0.2, diffusivity * stepYears / (spacing * spacing));
                var laplacian = grid.Elevation[index - 1] + grid.Elevation[index + 1] +
                                grid.Elevation[index - size] + grid.Elevation[index + size] -
                                4 * grid.Elevation[index];
                delta[index] += laplacian * rate;
            }
            for (var i = 0; i < delta.Length; i++) grid.Elevation[i] += delta[i];

            // 2) 临界坡角滑塌：超过安息角的部分向低处搬运（在扩散后的地形上独立更新，避免算子叠加失稳）。
            Array.Clear(delta);
            for (var y = 1; y < size - 1; y++)
            for (var x = 1; x < size - 1; x++)
            {
                var index = grid.Index(x, y);
                Transfer(grid, delta, index, grid.Index(x + 1, y), spacing);
                Transfer(grid, delta, index, grid.Index(x, y + 1), spacing);
            }
            for (var i = 0; i < delta.Length; i++) grid.Elevation[i] += delta[i];
        }

        ApplyBoundaryBlend(context);
    }

    private static void Transfer(RegionGrid grid, double[] delta, int a, int b, double spacing)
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
        var amount = (double)(excess * 0.16 * (1 - grid.Hardness[high] * 0.35));
        delta[high] -= amount;
        delta[low] += amount;
    }

    private static void ApplyBoundaryBlend(RegionScaleContext context)
    {
        var grid = context.Grid;
        var transition = Math.Max(2, Math.Min(grid.HaloSize / 2, grid.CoreSize / 8));
        double adjustment = 0;
        for (var y = 0; y < grid.CoreSize; y++)
        for (var x = 0; x < grid.CoreSize; x++)
        {
            var distance = Math.Min(Math.Min(x, y), Math.Min(grid.CoreSize - 1 - x, grid.CoreSize - 1 - y));
            var weight = Noise.SmoothStep(0, transition, distance);
            var index = grid.CoreIndex(x, y);
            var before = grid.Elevation[index];
            var after = (double)Noise.Lerp(grid.BaseElevation[index], before, weight);
            grid.Elevation[index] = after;
            adjustment += after - before;
        }
        var balance = context.MassBalance;
        context.MassBalance = balance with { BoundaryAdjustment = adjustment };
    }
}
