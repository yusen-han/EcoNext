namespace EcoNext.Processes;

/// <summary>
/// 水力侵蚀与泥沙输运：调用物理化河流侵蚀与分级泥沙输运实现（填洼、MFD 汇流、Shields 起动与 Exner 守恒）。
/// </summary>
public sealed class FluvialErosionProcess : IFluvialErosionProcess, ISedimentTransportProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.erosion.fluvial";
    /// <inheritdoc/>
    public int Version => 10;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.region.initialize"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.fluvial_erosion", "region.sediment_transport"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        RequiresNonLocalDrainage = true,
        ParticipatesInCoupling = true,
        UnimplementedScope = "Physical mode resolves two grain classes (suspended/bedload) with Shields mobility; " +
                             "multi-fraction bed sorting and hillslope soil erosion remain simplified."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken) =>
        PhysicalFluvialErosion.Execute(context, cancellationToken);
}
