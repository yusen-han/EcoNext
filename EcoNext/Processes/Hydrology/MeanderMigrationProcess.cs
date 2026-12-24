namespace EcoNext.Processes;

/// <summary>
/// 河曲迁移过程：在物理水文得到河网与流量后，对河道单元由流向转向估算局部曲率，
/// 弯道外岸按横向环流强化的剪切应力与河岸抗冲性（岩性硬度）发生侧蚀后退，
/// 内岸同步发生点坝沉积（沉积体积与侵蚀体积守恒），记录侵蚀/沉积体积收支。
/// 曲流波长、振幅与迁移速率由流量、河宽与岸体抗冲性自然涌现；完整截弯—牛轭湖动力学见
/// <see cref="MeanderPhysics.SimulateCenterline"/>。
/// </summary>
public sealed class MeanderMigrationProcess : IRegionScaleProcess
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    /// <inheritdoc/>
    public string Id => "terrain.hydrology.meander";
    /// <inheritdoc/>
    public int Version => 2;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.hydrology.surface"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.meander"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        UnimplementedScope = "Region-grid migration captures outer-bank erosion and point-bar deposition; " +
                             "cutoff/oxbow lake formation is resolved by the centerline physics simulator."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        if (!settings.MeanderMigrationEnabled || settings.GeologicalTimeYears <= 0) return;
        var grid = context.Grid;
        var spacing = context.World.Definition.SimulationVoxelSizeMeters;
        var size = grid.Size;
        var length = checked(size * size);
        var cellArea = spacing * spacing;
        var seaLevel = (double)settings.SeaLevelMeters;
        var durationYears = 500.0 * Math.Sqrt(GeologicalTime.Scale(settings));
        var minimumDepth = Math.Min(0.5, settings.VoxelSizeMeters * 0.5);

        var channel = new bool[length];
        for (var i = 0; i < length; i++)
            channel[i] = grid.WaterDepth[i] > 0.05 && grid.Flow[i] > 0 && grid.Elevation[i] > seaLevel;

        var cut = new double[length];
        var fill = new double[length];
        for (var y = 1; y < size - 1; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 1; x < size - 1; x++)
            {
                if (!grid.IsCore(x, y)) continue;
                var cell = x + y * size;
                if (!channel[cell]) continue;
                var elevation = grid.Elevation[cell];

                // 下游接收点（最陡下降）与上游来水最大邻居。
                var receiver = -1;
                var steepest = 0.0;
                for (var d = 0; d < 8; d++)
                {
                    var nx = x + DirectionX[d];
                    var ny = y + DirectionY[d];
                    var next = nx + ny * size;
                    var distance = spacing * ((d & 1) == 0 ? 1 : Math.Sqrt(2));
                    var slope = (elevation - grid.Elevation[next]) / distance;
                    if (slope > steepest)
                    {
                        steepest = slope;
                        receiver = next;
                    }
                }

                if (receiver < 0 || steepest <= 1e-5) continue;
                var upstream = -1;
                var upstreamFlow = grid.Flow[cell];
                for (var d = 0; d < 8; d++)
                {
                    var nx = x + DirectionX[d];
                    var ny = y + DirectionY[d];
                    var next = nx + ny * size;
                    if (next == receiver || !channel[next]) continue;
                    if (grid.Flow[next] > upstreamFlow)
                    {
                        upstreamFlow = grid.Flow[next];
                        upstream = next;
                    }
                }

                if (upstream < 0) continue;
                var ux = x - upstream % size;
                var uy = y - upstream / size;
                var rx = receiver % size - x;
                var ry = receiver / size - y;
                var uLength = Math.Sqrt(ux * ux + uy * uy);
                var rLength = Math.Sqrt(rx * rx + ry * ry);
                if (uLength < 1e-6 || rLength < 1e-6) continue;
                var d1x = ux / uLength;
                var d1y = uy / uLength;
                var d2x = rx / rLength;
                var d2y = ry / rLength;
                var turn = d1x * d2y - d1y * d2x;
                var curvature = Math.Abs(turn) / spacing;
                if (curvature < 1e-6) continue;
                var radius = 1.0 / curvature;

                var discharge = grid.Flow[cell] * cellArea / MeanderPhysics.SecondsPerYear;
                if (discharge <= 0) continue;
                var depth = Math.Max(0.1, grid.WaterDepth[cell]);
                var slopeValue = steepest;

                // 外岸位于弯道外侧（左转时在右侧）。
                var outerSign = turn > 0 ? -1.0 : 1.0;
                var lateralX = -d2y * outerSign;
                var lateralY = d2x * outerSign;
                var ox = x + (int)Math.Round(lateralX);
                var oy = y + (int)Math.Round(lateralY);
                var ix = x - (int)Math.Round(lateralX);
                var iy = y - (int)Math.Round(lateralY);
                if (!grid.IsCore(ox, oy) || !grid.IsCore(ix, iy)) continue;
                var outer = ox + oy * size;
                var inner = ix + iy * size;
                if (channel[outer] || channel[inner]) continue;

                var hardness = Math.Clamp(grid.Hardness[outer], 0, 1);
                var bankStrength = 0.4 + 1.2 * hardness;
                var migration = MeanderPhysics.MigrationRateMetersPerYear(discharge, spacing, depth, slopeValue, radius,
                    bankStrength, hardness) * durationYears;
                if (!double.IsFinite(migration) || migration <= 1e-4) continue;
                migration = Math.Min(migration, spacing * 0.3);

                var waterSurface = grid.WaterSurface[cell];
                var cutAmount = (double)Math.Min(migration, Math.Max(0, grid.Elevation[outer] - (waterSurface - 0.5)));
                if (cutAmount > 0.01 && cutAmount > cut[outer]) cut[outer] = cutAmount;
                var fillAmount = (double)Math.Min(migration * 0.8, Math.Max(0, waterSurface - grid.Elevation[inner] - 0.05));
                if (fillAmount > 0.01 && fillAmount > fill[inner]) fill[inner] = fillAmount;
            }
        }

        // 核心区边缘平滑衰减到零，避免与相邻模拟区在边界产生高程接缝。
        var transition = Math.Max(2, Math.Min(grid.HaloSize / 2, grid.CoreSize / 8));
        var halo = grid.HaloSize;
        for (var y = 0; y < grid.CoreSize; y++)
        for (var x = 0; x < grid.CoreSize; x++)
        {
            var distance = Math.Min(Math.Min(x, y), Math.Min(grid.CoreSize - 1 - x, grid.CoreSize - 1 - y));
            var weight = (double)Noise.SmoothStep(0, transition, distance);
            var index = grid.Index(x + halo, y + halo);
            cut[index] *= weight;
            fill[index] *= weight;
        }

        // 点坝沉积体积不超过外岸侵蚀体积（泥沙质量守恒）。
        double cutVolume = 0, fillVolume = 0;
        for (var i = 0; i < length; i++)
        {
            cutVolume += cut[i];
            fillVolume += fill[i];
        }

        if (fillVolume > cutVolume && fillVolume > 1e-9)
        {
            var scale = (double)(cutVolume / fillVolume);
            for (var i = 0; i < length; i++) fill[i] *= scale;
        }

        double eroded = 0, deposited = 0;
        for (var y = 1; y < size - 1; y++)
        for (var x = 1; x < size - 1; x++)
        {
            var index = x + y * size;
            if (!grid.IsCore(x, y)) continue;
            if (cut[index] > 0)
            {
                grid.Elevation[index] -= cut[index];
                eroded += cut[index] * cellArea;
            }

            if (fill[index] > 0)
            {
                grid.Elevation[index] += fill[index];
                deposited += fill[index] * cellArea;
            }

            if (cut[index] > 0 || fill[index] > 0)
            {
                var depth = Math.Max(0.0, grid.WaterSurface[index] - grid.Elevation[index]);
                // 侧蚀/点坝后清除亚体素薄膜水深，避免陆地上残留碎片化浅水。
                if (depth < minimumDepth)
                {
                    depth = 0;
                    grid.WaterSurface[index] = grid.Elevation[index];
                }
                grid.WaterDepth[index] = depth;
            }
        }

        grid.MeanderErodedCubicMeters += eroded;
        grid.MeanderDepositedCubicMeters += deposited;
    }
}
