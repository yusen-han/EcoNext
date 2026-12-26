namespace EcoNext.Processes;

/// <summary>
/// 区域尺度地表水文（L1 读取）：全局填洼、汇流、湖泊与河槽刻蚀由 L0 粗层瓦片统一求解；
/// 区域网格只把 L0 的水位/水深/流量同步到 <see cref="RegionGrid"/>，供河曲、土壤与环境等下游过程使用。
/// 对外采样（<see cref="RegionSampler"/>）直接读取 L0 场并按局部地形细化水面，不在此处重复求解。
/// </summary>
internal static class PhysicalSurfaceHydrology
{


    public static void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var definition = context.World.Definition;
        var settings = definition.Settings;
        var size = grid.Size;
        var seaLevel = (double)settings.SeaLevelMeters;
        var spacing = (double)definition.SimulationVoxelSizeMeters;
        var cellArea = spacing * spacing;
        var coarseArea = settings.CoarseCellSizeMeters * settings.CoarseCellSizeMeters;
        var minimumWaterDepth = 0.05;
        var precipVolume = 0.0;
        var evapVolume = 0.0;
        var infiltrationVolume = 0.0;

        Parallel.For(0, size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var x = 0; x < size; x++)
            {
                var worldX = grid.GlobalSampleX(x) * spacing;
                var coarse = context.World.SampleCoarseHydrology(worldX, worldY);
                var index = x + y * size;
                var elevation = grid.Elevation[index];
                double depth;
                if (elevation < seaLevel)
                {
                    depth = seaLevel - elevation;
                }
                else if (coarse.LakeFraction > 0.01)
                {
                    depth = Math.Max(0.0, coarse.WaterSurfaceElevationMeters - elevation);
                }
                else
                {
                    depth = Math.Max(0.0, coarse.WaterSurfaceElevationMeters - elevation);
                }
                if (depth < minimumWaterDepth) depth = 0.0;
                grid.ChannelDepth[index] = coarse.LakeFraction <= 0.01 && coarse.ChannelDischargeMetersPerSecond > 1e-4
                    ? depth : 0.0;
                grid.WaterDepth[index] = depth;
                grid.WaterSurface[index] = elevation + depth;
                grid.Flow[index] = elevation > seaLevel && coarse.LakeFraction <= 0.01
                    ? Math.Max(0.0, coarse.Flow) * coarseArea / cellArea
                    : 0.0;
            }
        });

        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (!grid.IsCore(x, y)) continue;
            var index = x + y * size;
            if (grid.Elevation[index] <= seaLevel) continue;
            var precip = Math.Max(0.0, grid.Precipitation[index]) * 0.001;
            var evap = Math.Min(Math.Max(0.0, grid.Evaporation[index]) * 0.001, precip);
            var infiltration = Math.Min(precip - evap, Math.Max(0.0, grid.Infiltration[index]));
            precipVolume += precip * cellArea;
            evapVolume += evap * cellArea;
            infiltrationVolume += infiltration * cellArea;
        }

        context.Grid.HydrologyPrecipitationCubicMetersPerYear = precipVolume;
        context.Grid.HydrologyMeltCubicMetersPerYear = 0;
        context.Grid.HydrologyBoundaryInflowCubicMetersPerYear = 0;
        context.Grid.HydrologyEvaporationCubicMetersPerYear = evapVolume;
        context.Grid.HydrologyInfiltrationCubicMetersPerYear = infiltrationVolume;
        context.Grid.HydrologyStorageChangeCubicMetersPerYear = 0;
        context.Grid.HydrologyOutflowCubicMetersPerYear = Math.Max(0.0, precipVolume - evapVolume - infiltrationVolume);
    }
}
