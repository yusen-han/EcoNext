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
    public int Version => 15;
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
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken) =>
        PhysicalSurfaceHydrology.Execute(context, cancellationToken);
}
