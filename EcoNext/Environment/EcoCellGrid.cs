namespace EcoNext.Environment;

/// <summary>
/// 生态单元网格：与体素精度解耦的查询网格（默认 4 m，可配置 ≥1 m）。
/// 每个生态单元覆盖世界坐标中 [cell·size, (cell+1)·size) 的方形区域，以单元中心的环境因子作为该单元取值。
/// </summary>
public sealed class EcoCellGrid
{
    /// <summary>创建指定单元边长的生态单元网格。</summary>
    public EcoCellGrid(double cellSizeMeters)
    {
        if (!double.IsFinite(cellSizeMeters) || cellSizeMeters < 1 || cellSizeMeters > 4096)
            throw new ArgumentOutOfRangeException(nameof(cellSizeMeters));
        CellSizeMeters = cellSizeMeters;
    }

    /// <summary>获取生态单元边长（米）。</summary>
    public double CellSizeMeters { get; }

    /// <summary>将世界 X 坐标换算为生态单元 X 索引（向下取整，支持负坐标）。</summary>
    public long WorldToCellX(double worldX) => (long)Math.Floor(worldX / CellSizeMeters);

    /// <summary>将世界 Y 坐标换算为生态单元 Y 索引（向下取整，支持负坐标）。</summary>
    public long WorldToCellY(double worldY) => (long)Math.Floor(worldY / CellSizeMeters);

    /// <summary>获取生态单元中心的世界 X 坐标。</summary>
    public double CellCenterWorldX(long cellX) => (cellX + 0.5) * CellSizeMeters;

    /// <summary>获取生态单元中心的世界 Y 坐标。</summary>
    public double CellCenterWorldY(long cellY) => (cellY + 0.5) * CellSizeMeters;

    /// <summary>采样指定生态单元中心处的环境因子向量。</summary>
    public EnvironmentSample SampleCell(TerrainWorld world, long cellX, long cellY)
    {
        ArgumentNullException.ThrowIfNull(world);
        return world.SampleEnvironment(CellCenterWorldX(cellX), CellCenterWorldY(cellY));
    }
}
