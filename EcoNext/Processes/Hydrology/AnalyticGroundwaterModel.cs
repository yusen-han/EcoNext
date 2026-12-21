using System.Numerics;

namespace EcoNext.Processes;

/// <summary>
/// 解析式地下水模型：用于世界尺度点查询（岩溶、外部调试），与区域地下水过程采用一致的补给—阻尼关系。
/// </summary>
public sealed class AnalyticGroundwaterModel : IGroundwaterModel
{
    /// <inheritdoc/>
    public string Id => "terrain.groundwater.analytic";
    /// <inheritdoc/>
    public int Version => 2;
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["field.groundwater"];

    /// <inheritdoc/>
    public GroundwaterSample Sample(GroundwaterSampleContext context)
    {
        var settings = context.Definition.Settings;
        var seaLevel = settings.SeaLevelMeters;
        var surface = context.SurfaceElevationMeters;
        var p = context.Position;
        var permeability = Noise.Clamp01(0.2 + context.RockSolubility * 0.55);
        var humidity = Noise.Clamp01(context.PrecipitationMillimetersPerYear / 1100.0);
        var depthToWater = 4 + 160 * Math.Pow(1 - humidity, 1.6) * (1 - 0.55 * permeability);
        var waterTable = surface <= seaLevel ? seaLevel : Math.Max(seaLevel, surface - depthToWater);
        var depth = Math.Max(0.5, surface - waterTable);
        var saturation = surface <= seaLevel
            ? 1
            : Math.Exp(-Math.Max(0, p.Z - waterTable) / Math.Max(20, depth * 0.5));
        // 实际流向与比流量由区域地下水过程写入网格；解析点查询返回零向量。
        return new GroundwaterSample(waterTable, saturation, Vector2.Zero);
    }
}
