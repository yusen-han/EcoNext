namespace EcoNext;

/// <summary>不可变的三维体素区块，包含核心数据和一格完整 halo。</summary>
public sealed class VoxelChunk
{
    private readonly float[] _densities;
    private readonly ushort[] _materialIds;
    private readonly Lazy<VoxelVolume> _core;

    internal VoxelChunk(ChunkCoordinate coordinate, string worldFingerprint, int coreSize, int haloSize,
        float[] densities, ushort[] materialIds, WorldPosition origin, double horizontalVoxelSize,
        double verticalVoxelSize, MaterialPalette palette)
    {
        Coordinate = coordinate;
        WorldFingerprint = worldFingerprint;
        CoreSize = coreSize;
        HaloSize = haloSize;
        StorageSize = checked(coreSize + 2 * haloSize);
        _densities = densities;
        _materialIds = materialIds;
        Origin = origin;
        HorizontalVoxelSizeMeters = horizontalVoxelSize;
        VerticalVoxelSizeMeters = verticalVoxelSize;
        Palette = palette;
        _core = new Lazy<VoxelVolume>(ExtractCore, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>获取区块坐标。</summary>
    public ChunkCoordinate Coordinate { get; }
    /// <summary>获取生成该区块的世界配置与管线指纹。</summary>
    public string WorldFingerprint { get; }
    /// <summary>获取核心区每轴体素数。</summary>
    public int CoreSize { get; }
    /// <summary>获取每侧 halo 体素数。</summary>
    public int HaloSize { get; }
    /// <summary>获取包含 halo 的存储区每轴体素数。</summary>
    public int StorageSize { get; }
    /// <summary>获取核心体素 (0,0,0) 中心的世界坐标。</summary>
    public WorldPosition Origin { get; }
    /// <summary>获取水平体素尺寸（米）。</summary>
    public double HorizontalVoxelSizeMeters { get; }
    /// <summary>获取垂直体素尺寸（米）。</summary>
    public double VerticalVoxelSizeMeters { get; }
    /// <summary>获取区块材料调色板。</summary>
    public MaterialPalette Palette { get; }
    /// <summary>获取包含 halo 的连续密度存储。</summary>
    public ReadOnlyMemory<float> StorageDensities => _densities;
    /// <summary>获取包含 halo 的连续材料 ID 存储。</summary>
    public ReadOnlyMemory<ushort> StorageMaterialIds => _materialIds;
    /// <summary>获取仅含核心区且惰性提取的体素视图。</summary>
    public VoxelVolume Core => _core.Value;

    /// <summary>读取核心或 halo 中的体素；各轴允许 -1 至 CoreSize。</summary>
    public VoxelCell GetCell(int x, int y, int z)
    {
        var index = GetStorageIndex(x, y, z);
        return new VoxelCell(_densities[index], _materialIds[index]);
    }

    /// <summary>读取核心或 halo 中体素的密度。</summary>
    public float GetDensity(int x, int y, int z) => _densities[GetStorageIndex(x, y, z)];
    /// <summary>读取核心或 halo 中体素的材料 ID。</summary>
    public ushort GetMaterialId(int x, int y, int z) => _materialIds[GetStorageIndex(x, y, z)];

    /// <summary>取得核心相对坐标对应体素中心的世界坐标。</summary>
    public WorldPosition GetSamplePosition(int x, int y, int z) => new(
        Origin.X + x * HorizontalVoxelSizeMeters,
        Origin.Y + y * HorizontalVoxelSizeMeters,
        Origin.Z + z * VerticalVoxelSizeMeters);

    private int GetStorageIndex(int x, int y, int z)
    {
        if (x < -HaloSize || x >= CoreSize + HaloSize) throw new ArgumentOutOfRangeException(nameof(x));
        if (y < -HaloSize || y >= CoreSize + HaloSize) throw new ArgumentOutOfRangeException(nameof(y));
        if (z < -HaloSize || z >= CoreSize + HaloSize) throw new ArgumentOutOfRangeException(nameof(z));
        var storageX = x + HaloSize;
        var storageY = y + HaloSize;
        var storageZ = z + HaloSize;
        return storageX + StorageSize * (storageY + StorageSize * storageZ);
    }

    private VoxelVolume ExtractCore()
    {
        var length = checked(CoreSize * CoreSize * CoreSize);
        var densities = new float[length];
        var materials = new ushort[length];
        for (var z = 0; z < CoreSize; z++)
        for (var y = 0; y < CoreSize; y++)
        for (var x = 0; x < CoreSize; x++)
        {
            var index = x + CoreSize * (y + CoreSize * z);
            var cell = GetCell(x, y, z);
            densities[index] = cell.Density;
            materials[index] = cell.MaterialId;
        }
        return new VoxelVolume(densities, materials, CoreSize, CoreSize, CoreSize, Origin,
            HorizontalVoxelSizeMeters, VerticalVoxelSizeMeters, Palette);
    }
}
