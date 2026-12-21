namespace EcoNext;

/// <summary>不可变的三维体素区块，保存压缩表示并提供原始精度核心与 halo 视图。</summary>
public sealed class VoxelChunk
{
    private readonly Lazy<(double[] Densities, ushort[] MaterialIds)> _fullStorage;
    private readonly Lazy<VoxelVolume> _core;

    internal VoxelChunk(ChunkCoordinate coordinate, string worldFingerprint, int coreSize,
        ChunkRepresentation representation, WorldPosition origin, MaterialPalette palette)
    {
        Coordinate = coordinate;
        WorldFingerprint = worldFingerprint;
        CoreSize = coreSize;
        Representation = representation;
        Origin = origin;
        Palette = palette;
        _fullStorage = new Lazy<(double[], ushort[])>(representation.GetFullStorage,
            LazyThreadSafetyMode.ExecutionAndPublication);
        _core = new Lazy<VoxelVolume>(ExtractCore, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>获取区块坐标。</summary>
    public ChunkCoordinate Coordinate { get; }
    /// <summary>获取生成该区块的世界配置与管线指纹。</summary>
    public string WorldFingerprint { get; }
    /// <summary>获取原始精度核心区每轴体素数 N。</summary>
    public int CoreSize { get; }
    /// <summary>获取原始精度下每侧 halo 体素数，恒为 1。</summary>
    public int HaloSize => 1;
    /// <summary>获取原始精度完整视图的每轴体素数 N + 2。</summary>
    public int StorageSize => CoreSize + 2;
    /// <summary>获取核心体素 (0,0,0) 中心的世界坐标。</summary>
    public WorldPosition Origin { get; }
    /// <summary>获取原始水平体素尺寸（米）。</summary>
    public double HorizontalVoxelSizeMeters => Representation.SourceVoxelSizeMeters;
    /// <summary>获取原始垂直体素尺寸（米）。</summary>
    public double VerticalVoxelSizeMeters => Representation.SourceVoxelSizeMeters;
    /// <summary>获取压缩核心的有效体素尺寸（米）。</summary>
    public double EffectiveVoxelSizeMeters => Representation.EffectiveVoxelSizeMeters;
    /// <summary>获取区块材料调色板。</summary>
    public MaterialPalette Palette { get; }
    /// <summary>获取实际持久化于缓存中的压缩表示。</summary>
    public ChunkRepresentation Representation { get; }
    /// <summary>获取压缩输出每轴采样数 M。</summary>
    public int OutputSampleCountPerAxis => Representation.SampleCountPerAxis;
    /// <summary>获取包含输出采样数和内容指纹的完整缓存标识。</summary>
    public string CacheFingerprint => $"{WorldFingerprint}:{Coordinate}:{OutputSampleCountPerAxis}:{Representation.ContentFingerprint}";
    /// <summary>获取压缩表示的估算字节数。</summary>
    public long CompressedSizeInBytes => Representation.CompressedSizeInBytes;
    /// <summary>获取惰性上采样的完整密度存储。</summary>
    public ReadOnlyMemory<double> StorageDensities => _fullStorage.Value.Densities;
    /// <summary>获取惰性上采样的完整材料 ID 存储。</summary>
    public ReadOnlyMemory<ushort> StorageMaterialIds => _fullStorage.Value.MaterialIds;
    /// <summary>获取仅含原始精度核心区且惰性提取的体素视图。</summary>
    public VoxelVolume Core => _core.Value;

    /// <summary>读取原始精度核心或 halo 中的体素；各轴允许 -1 至 CoreSize。</summary>
    public VoxelCell GetCell(int x, int y, int z) => Representation.SampleSource(x, y, z);

    /// <summary>读取原始精度核心或 halo 中体素的密度。</summary>
    public double GetDensity(int x, int y, int z) => Representation.SampleSource(x, y, z).Density;
    /// <summary>读取原始精度核心或 halo 中体素的材料 ID。</summary>
    public ushort GetMaterialId(int x, int y, int z) => Representation.SampleSource(x, y, z).MaterialId;

    /// <summary>取得原始精度核心相对坐标对应体素中心的世界坐标。</summary>
    public WorldPosition GetSamplePosition(int x, int y, int z) => new(
        Origin.X + x * HorizontalVoxelSizeMeters,
        Origin.Y + y * HorizontalVoxelSizeMeters,
        Origin.Z + z * VerticalVoxelSizeMeters);

    private VoxelVolume ExtractCore()
    {
        var length = checked(CoreSize * CoreSize * CoreSize);
        var densities = new double[length];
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
