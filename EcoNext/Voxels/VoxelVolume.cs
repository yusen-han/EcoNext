namespace EcoNext;

/// <summary>一个体素的密度与材料。</summary>
/// <param name="Density">有符号密度；正值为实体，负值为非实体。</param>
/// <param name="MaterialId">材料调色板中的材料 ID。</param>
public readonly record struct VoxelCell(double Density, ushort MaterialId);

/// <summary>按 X 最快、Y 其次、Z 最后布局的只读三维体素数据视图。</summary>
public sealed class VoxelVolume
{
    private readonly double[] _densities;
    private readonly ushort[] _materialIds;

    internal VoxelVolume(double[] densities, ushort[] materialIds, int sizeX, int sizeY, int sizeZ,
        WorldPosition origin, double horizontalVoxelSize, double verticalVoxelSize, MaterialPalette palette)
    {
        _densities = densities;
        _materialIds = materialIds;
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;
        Origin = origin;
        HorizontalVoxelSizeMeters = horizontalVoxelSize;
        VerticalVoxelSizeMeters = verticalVoxelSize;
        Palette = palette;
    }

    /// <summary>获取 X 轴体素数。</summary>
    public int SizeX { get; }
    /// <summary>获取 Y 轴体素数。</summary>
    public int SizeY { get; }
    /// <summary>获取 Z 轴体素数。</summary>
    public int SizeZ { get; }
    /// <summary>获取第一个体素中心的世界坐标。</summary>
    public WorldPosition Origin { get; }
    /// <summary>获取水平体素尺寸（米）。</summary>
    public double HorizontalVoxelSizeMeters { get; }
    /// <summary>获取垂直体素尺寸（米）。</summary>
    public double VerticalVoxelSizeMeters { get; }
    /// <summary>获取体素使用的材料调色板。</summary>
    public MaterialPalette Palette { get; }
    /// <summary>获取连续密度数据。</summary>
    public ReadOnlyMemory<double> Densities => _densities;
    /// <summary>获取与密度一一对应的连续材料 ID 数据。</summary>
    public ReadOnlyMemory<ushort> MaterialIds => _materialIds;

    /// <summary>读取指定核心体素。</summary>
    public VoxelCell GetCell(int x, int y, int z)
    {
        var index = GetIndex(x, y, z);
        return new VoxelCell(_densities[index], _materialIds[index]);
    }

    /// <summary>读取指定核心体素的密度。</summary>
    public double GetDensity(int x, int y, int z) => _densities[GetIndex(x, y, z)];
    /// <summary>读取指定核心体素的材料 ID。</summary>
    public ushort GetMaterialId(int x, int y, int z) => _materialIds[GetIndex(x, y, z)];

    private int GetIndex(int x, int y, int z)
    {
        if ((uint)x >= (uint)SizeX) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)SizeY) throw new ArgumentOutOfRangeException(nameof(y));
        if ((uint)z >= (uint)SizeZ) throw new ArgumentOutOfRangeException(nameof(z));
        return x + SizeX * (y + SizeY * z);
    }
}
