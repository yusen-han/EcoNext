namespace EcoNext.Processes;

/// <summary>
/// 均衡过程：在区域地表演化（侵蚀、沉积、火山堆积）之后，按地表载荷变化求解 Airy 均衡与岩石圈挠曲，
/// 使剥蚀卸载区回弹、沉积加载区沉降，并与侵蚀/沉积双向耦合；同时记录地壳根厚度与均衡调整量。
/// 关闭 <see cref="WorldSettings.IsostasyEnabled"/> 时不做任何调整。
/// </summary>
public sealed class IsostasyProcess : IIsostasyProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.geology.isostasy";
    /// <inheritdoc/>
    public int Version => 4;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.hydrology.surface"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.isostasy"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new() { ParticipatesInCoupling = true };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        if (!settings.IsostasyEnabled) return;

        var grid = context.Grid;
        var definition = context.World.Definition;
        var spacing = definition.SimulationVoxelSizeMeters;
        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = settings.SeaLevelMeters;
        var crustDensity = settings.CrustDensityKgPerCubicMeter;
        var mantleDensity = settings.MantleDensityKgPerCubicMeter;
        var rigidity = IsostasyPhysics.FlexuralRigidity(IsostasyPhysics.YoungsModulusPascals,
            IsostasyPhysics.PoissonRatio, settings.IsostasyElasticThicknessMeters);

        var load = new double[length];
        var restoring = new double[length];
        var localAiry = new double[length];
        Parallel.For(0, size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var x = 0; x < size; x++)
            {
                var index = grid.Index(x, y);
                // 载荷：相对初始基准的地表高程变化（剥蚀为负、沉积与火山堆积为正）折算为岩石质量载荷。
                // 耦合闭环重入时先还原未做均衡前的高程（Elevation + 上次调整量），保证跨轮次幂等。
                var previousAdjustment = grid.IsostaticAdjustmentMeters[index];
                var unadjusted = grid.Elevation[index] + previousAdjustment;
                var surfaceChange = unadjusted - grid.BaseElevation[index];
                var surfaceLoad = crustDensity * IsostasyPhysics.Gravity * surfaceChange;
                var infill = unadjusted < seaLevel ? IsostasyPhysics.WaterDensity : 0;
                var k = (mantleDensity - infill) * IsostasyPhysics.Gravity;
                load[index] = surfaceLoad;
                restoring[index] = k;
                localAiry[index] = IsostasyPhysics.AiryDeflectionMeters(surfaceLoad, mantleDensity, infill);
                var worldX = grid.GlobalSampleX(x) * spacing;
                var macro = context.World.SampleMacro(worldX, worldY);
                var root = macro.CrustalThicknessMeters * crustDensity / (mantleDensity - crustDensity);
                grid.CrustalRootMeters[index] = (double)Math.Max(0, root);
            }
        });

        var deflection = IsostasyPhysics.SolveFlexural(load, size, spacing, rigidity, restoring);
        var minimum = settings.MinimumElevationMeters + spacing;
        var maximum = settings.MaximumElevationMeters - spacing;
        Parallel.For(0, size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var index = grid.Index(x, y);
                var w = deflection[index];
                if (!double.IsFinite(w)) w = 0;
                var delta = w - grid.IsostaticAdjustmentMeters[index];
                grid.IsostaticAdjustmentMeters[index] = (double)w;
                if (!grid.IsCore(x, y)) continue;
                // 向下挠曲为正：地表高程与水面同步调整，水深按写入的 double 场重算，避免 double/double 舍入残留微量水深。
                var adjusted = Math.Clamp(grid.Elevation[index] - delta, minimum, maximum);
                var elevation = (double)adjusted;
                grid.Elevation[index] = elevation;
                grid.WaterSurface[index] = (double)Math.Max(adjusted, grid.WaterSurface[index] - delta);
                grid.WaterDepth[index] = Math.Max(0.0, grid.WaterSurface[index] - elevation);
                grid.WaterTable[index] = (double)(grid.WaterTable[index] - delta);
            }
        });
    }
}
