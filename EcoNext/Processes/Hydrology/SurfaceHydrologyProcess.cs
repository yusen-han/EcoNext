namespace EcoNext.Processes;

/// <summary>
/// 区域尺度地表水文：调用物理化地表水文实现（填洼、D-∞ 汇流、湖泊与河道刻蚀），
/// 流量以等效产流深度（m/yr）写入 <see cref="RegionGrid.Flow"/>。
/// 区域边界与跨区一致的非局部场由 L0 粗层瓦片统一提供，见 <see cref="WorldTileSolver"/>。
/// </summary>
public sealed class SurfaceHydrologyProcess : ISurfaceHydrologyModel
{
    /// <inheritdoc/>
    public string Id => "terrain.hydrology.surface";
    /// <inheritdoc/>
    public int Version => 16;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } =
        ["terrain.erosion.mass_wasting", "terrain.coastal.marine", "terrain.glacial.ice", "terrain.groundwater.recharge"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } =
        ["region.drainage", "region.surface_water", "region.river_network"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        RequiresNonLocalDrainage = true,
        ParticipatesInCoupling = true,
        UnimplementedScope = "Physical mode uses Green-Ampt runoff, critical-shear/Manning channel geometry and lake evaporation; " +
                             "full shallow-water overbank flood routing remains simplified to depression storage."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var definition = context.World.Definition;
        var spacing = definition.SimulationVoxelSizeMeters;
        var seaLevel = (double)definition.Settings.SeaLevelMeters;
        var cellArea = spacing * spacing;

        // 区域不再独立做填洼/汇流/湖泊/刻蚀：水位、水深与流量直接读取 L0 粗层瓦片的全局一致解，
        // 保证下游区域过程（河曲、土壤、环境）与对外采样看到同一套连续场，且不引入区域边界接缝。
        Parallel.For(0, grid.Size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var x = 0; x < grid.Size; x++)
            {
                var worldX = grid.GlobalSampleX(x) * spacing;
                var coarse = context.World.SampleCoarseHydrology(worldX, worldY);
                var index = grid.Index(x, y);
                var minimumDepth = Math.Min(0.5, definition.VoxelSizeMeters * 0.5);
                // 区域网格高程含局部侵蚀细节：以区域高程与 L0 水面的实际高差确定水深，避免残留亚体素水膜。
                var surface = coarse.WaterSurfaceElevationMeters;
                var depth = coarse.WaterDepthMeters > 0 ? surface - grid.Elevation[index] : 0;
                if (depth < minimumDepth) depth = 0;
                grid.WaterDepth[index] = depth;
                grid.WaterSurface[index] = depth > 0 ? surface : grid.Elevation[index];
                grid.Flow[index] = coarse.Flow;
            }
        });

        // 诊断收支：以区域网格上的降水与实际蒸发统计陆面水量，其余按汇流输出计入出流。
        var precipVolume = 0.0;
        var evapVolume = 0.0;
        for (var y = 0; y < grid.Size; y++)
        for (var x = 0; x < grid.Size; x++)
        {
            if (!grid.IsCore(x, y)) continue;
            var index = grid.Index(x, y);
            if (grid.Elevation[index] <= seaLevel) continue;
            var precipMeters = Math.Max(0.0, grid.Precipitation[index]) * 0.001;
            var evapMeters = Math.Min(Math.Max(0.0, grid.Evaporation[index]) * 0.001, precipMeters);
            precipVolume += precipMeters * cellArea;
            evapVolume += evapMeters * cellArea;
        }
        grid.HydrologyPrecipitationCubicMetersPerYear = precipVolume;
        grid.HydrologyMeltCubicMetersPerYear = 0;
        grid.HydrologyBoundaryInflowCubicMetersPerYear = 0;
        grid.HydrologyEvaporationCubicMetersPerYear = evapVolume;
        grid.HydrologyInfiltrationCubicMetersPerYear = 0;
        grid.HydrologyStorageChangeCubicMetersPerYear = 0;
        grid.HydrologyOutflowCubicMetersPerYear = Math.Max(0.0, precipVolume - evapVolume);
    }
}
