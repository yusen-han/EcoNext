namespace EcoNext.Processes;

/// <summary>
/// 土壤雏形过程：为 v0.7 环境场提供理化来源——土壤水分桶模型（降水扣除蒸散发后按持水容量归一化）、
/// 化学风化强度（温湿 Arrhenius 型增长、随硬度降低）、有机质稳态平衡（生产力输入与温度依赖分解速率之比）、
/// 盐分（岩石风化盐基输入与蒸发浓缩—降水淋洗平衡，近岸叠加海盐沉降）。
/// 全部为连续场，不使用土壤类型标签；关闭 <see cref="WorldSettings.SoilGenesisEnabled"/> 时输出保持零值。
/// </summary>
public sealed class SoilProcess : IRegionScaleProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.soil.genesis";
    /// <inheritdoc/>
    public int Version => 3;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.geology.isostasy"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.soil"];

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        if (!settings.SoilGenesisEnabled) return;
        var grid = context.Grid;
        var definition = context.World.Definition;
        var spacing = definition.SimulationVoxelSizeMeters;
        var seaLevel = settings.SeaLevelMeters;
        for (var y = 0; y < grid.Size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var x = 0; x < grid.Size; x++)
            {
                var index = grid.Index(x, y);
                var elevation = grid.Elevation[index];
                if (elevation <= seaLevel)
                {
                    grid.SoilMoisture[index] = 0;
                    grid.SoilOrganicMatter[index] = 0;
                    grid.SoilSalinity[index] = 0;
                    grid.WeatheringIndex[index] = 0;
                    continue;
                }

                var temperature = grid.Temperature[index];
                var precipitation = Math.Max(0, grid.Precipitation[index]) * 0.001;
                var evaporation = Math.Max(0, grid.Evaporation[index]) * 0.001;
                var hardness = Math.Clamp(grid.Hardness[index], 0, 1);
                var grain = grid.SedimentGrainSize[index];
                var marineInfluence = Noise.SmoothStep(60, 0, Math.Abs(elevation - seaLevel));

                var soilMoisture = SoilPhysics.SoilMoisture(precipitation, evaporation, grain);
                var weathering = SoilPhysics.WeatheringIndex(precipitation, evaporation, temperature, hardness);
                var organicMatter = SoilPhysics.OrganicMatterKgPerSquareMeter(precipitation, evaporation, temperature,
                    soilMoisture);
                var salinity = SoilPhysics.SalinityDecisiemensPerMeter(precipitation, evaporation, weathering,
                    marineInfluence);

                grid.SoilMoisture[index] = (double)soilMoisture;
                grid.SoilOrganicMatter[index] = (double)organicMatter;
                grid.SoilSalinity[index] = (double)salinity;
                grid.WeatheringIndex[index] = (double)weathering;
            }
        }
    }
}
