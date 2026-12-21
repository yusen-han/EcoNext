namespace EcoNext.Query;

/// <summary>沿世界垂直列按体素精度排列的密度与材料样本；整列覆盖世界垂直范围。</summary>
public sealed class VoxelColumn
{
    private readonly double[] _densities;
    private readonly ushort[] _materials;
    private readonly int _surfaceIndex;

    internal VoxelColumn(double worldX, double worldY, double voxelSizeMeters, double originZ,
        double[] densities, ushort[] materials)
    {
        WorldX = worldX;
        WorldY = worldY;
        VoxelSizeMeters = voxelSizeMeters;
        OriginZ = originZ;
        _densities = densities;
        _materials = materials;
        _surfaceIndex = -1;
        for (var i = densities.Length - 1; i >= 0; i--)
        {
            if (densities[i] <= 0) continue;
            _surfaceIndex = i;
            break;
        }
    }

    /// <summary>获取查询列最近体素中心的世界 X 坐标。</summary>
    public double WorldX { get; }
    /// <summary>获取查询列最近体素中心的世界 Y 坐标。</summary>
    public double WorldY { get; }
    /// <summary>获取原始体素间距（米）。</summary>
    public double VoxelSizeMeters { get; }
    /// <summary>获取索引 0 对应的世界 Z 坐标（世界最低高程）。</summary>
    public double OriginZ { get; }
    /// <summary>获取整列样本数（垂直区块数 × 每区块采样数）。</summary>
    public int Count => _densities.Length;
    /// <summary>获取按索引排列的密度只读视图。</summary>
    public ReadOnlyMemory<double> Densities => _densities;
    /// <summary>获取按索引排列的材料 ID 只读视图。</summary>
    public ReadOnlyMemory<ushort> MaterialIds => _materials;
    /// <summary>获取最上方密度大于 0 的实体样本索引；全列无实体时为 -1。</summary>
    public int SurfaceIndex => _surfaceIndex;
    /// <summary>获取最上方实体样本的世界高程；全列无实体时为 null。</summary>
    public double? SurfaceElevationMeters =>
        _surfaceIndex >= 0 ? GetElevationMeters(_surfaceIndex) : null;

    /// <summary>按列索引读取高程（米）。</summary>
    public double GetElevationMeters(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return OriginZ + index * VoxelSizeMeters;
    }

    /// <summary>按列索引读取密度与材料。</summary>
    public VoxelCell GetCell(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return new VoxelCell(_densities[index], _materials[index]);
    }

    /// <summary>按列索引读取有符号密度（正值为实体）。</summary>
    public double GetDensity(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return _densities[index];
    }

    /// <summary>按列索引读取材料 ID。</summary>
    public ushort GetMaterialId(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return _materials[index];
    }
}
