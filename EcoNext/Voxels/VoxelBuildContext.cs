namespace EcoNext;

/// <summary>体素级过程读写单个区块及世界采样服务的构建上下文。</summary>
public sealed class VoxelBuildContext
{
    private readonly double[] _densities;
    private readonly ushort[] _materialIds;

    internal VoxelBuildContext(TerrainWorld world, ChunkCoordinate coordinate)
    {
        World = world.WorldContext;
        RegionSampler = world.Sampler;
        Coordinate = coordinate;
        var settings = World.Definition.Settings;
        CoreSize = settings.ChunkSize;
        HaloSize = 1;
        StorageSize = checked(CoreSize + 2 * HaloSize);
        var length = checked(StorageSize * StorageSize * StorageSize);
        _densities = new double[length];
        _materialIds = new ushort[length];
        Palette = world.Pipeline.MaterialPalette;
    }

    /// <summary>获取当前世界上下文。</summary>
    public WorldScaleContext World { get; }
    /// <summary>获取区域场采样器。</summary>
    public RegionSampler RegionSampler { get; }
    /// <summary>获取区块材料调色板。</summary>
    public MaterialPalette Palette { get; }
    /// <summary>获取正在构建的区块坐标。</summary>
    public ChunkCoordinate Coordinate { get; }
    /// <summary>获取核心区每轴体素数。</summary>
    public int CoreSize { get; }
    /// <summary>获取每侧 halo 体素数。</summary>
    public int HaloSize { get; }
    /// <summary>获取包含 halo 的存储区每轴体素数。</summary>
    public int StorageSize { get; }
    /// <summary>获取可写密度存储，布局为 X 最快、Y 其次、Z 最后。</summary>
    public Span<double> Densities => _densities;
    /// <summary>获取可写材料 ID 存储。</summary>
    public Span<ushort> MaterialIds => _materialIds;

    /// <summary>取得含 halo 存储坐标的连续数组索引。</summary>
    public int StorageIndex(int x, int y, int z)
    {
        if ((uint)x >= (uint)StorageSize) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)StorageSize) throw new ArgumentOutOfRangeException(nameof(y));
        if ((uint)z >= (uint)StorageSize) throw new ArgumentOutOfRangeException(nameof(z));
        return x + StorageSize * (y + StorageSize * z);
    }

    /// <summary>将存储 X 坐标换算为全局水平采样坐标。</summary>
    public long GlobalSampleX(int storageX) => World.Definition.GetGlobalSampleX(Coordinate, storageX - HaloSize);
    /// <summary>将存储 Y 坐标换算为全局水平采样坐标。</summary>
    public long GlobalSampleY(int storageY) => World.Definition.GetGlobalSampleY(Coordinate, storageY - HaloSize);
    /// <summary>将存储 Z 坐标换算为世界高程（米）。</summary>
    public double WorldZ(int storageZ) => World.Definition.GetWorldZ(Coordinate, storageZ - HaloSize);

    /// <summary>取得含 halo 存储坐标对应体素中心的世界坐标。</summary>
    public WorldPosition GetSamplePosition(int storageX, int storageY, int storageZ) => new(
        World.Definition.GetWorldX(GlobalSampleX(storageX)),
        World.Definition.GetWorldY(GlobalSampleY(storageY)),
        WorldZ(storageZ));

    /// <summary>读取含 halo 存储坐标处的密度。</summary>
    public double GetDensity(int x, int y, int z) => _densities[StorageIndex(x, y, z)];
    /// <summary>读取含 halo 存储坐标处的材料 ID。</summary>
    public ushort GetMaterialId(int x, int y, int z) => _materialIds[StorageIndex(x, y, z)];
    /// <summary>写入含 halo 存储坐标处的密度。</summary>
    public void SetDensity(int x, int y, int z, double value) => _densities[StorageIndex(x, y, z)] = value;
    /// <summary>验证并写入含 halo 存储坐标处的材料 ID。</summary>
    public void SetMaterialId(int x, int y, int z, ushort value)
    {
        if (!Palette.Contains(value)) throw new ArgumentOutOfRangeException(nameof(value), $"Unknown material ID {value}.");
        _materialIds[StorageIndex(x, y, z)] = value;
    }

    internal VoxelChunk BuildChunk(CancellationToken cancellationToken)
    {
        var origin = GetSamplePosition(HaloSize, HaloSize, HaloSize);
        var settings = World.Definition.Settings;
        var representation = ChunkRepresentation.CompressOwned(_densities, _materialIds, CoreSize,
            settings.ChunkCompressionEnabled, settings.CompressionDensityToleranceMeters, cancellationToken);
        return new VoxelChunk(Coordinate, World.Definition.ConfigurationFingerprint, CoreSize, representation, origin, Palette);
    }
}
