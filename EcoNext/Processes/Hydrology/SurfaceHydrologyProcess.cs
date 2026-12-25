namespace EcoNext.Processes;

/// <summary>
/// 区域尺度地表水文（L1 细化）：以 L0 粗层瓦片的全局流量、湖面与侵蚀后高程为唯一来源，
/// 在区域网格上按局部坡度刻蚀物理宽深河槽并按地形与湖面求交生成湖岸；
/// 不再在区域内独立做填洼、汇流与湖泊识别，也不与 L0 做结果混合，见 <see cref="WorldTileSolver"/>。
/// </summary>
public sealed class SurfaceHydrologyProcess : ISurfaceHydrologyModel
{
    /// <inheritdoc/>
    public string Id => "terrain.hydrology.surface";
    /// <inheritdoc/>
    public int Version => 18;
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
        UnimplementedScope = "Channel geometry and lake shorelines are refined locally from the global L0 flow/lake field; " +
                             "full shallow-water overbank flood routing remains simplified to channel + lake storage."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken) =>
        PhysicalSurfaceHydrology.Execute(context, cancellationToken);
}
