namespace EcoNext;

public sealed class VoxelBuildContext
{
    private readonly float[] _densities;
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
        _densities = new float[length];
        _materialIds = new ushort[length];
        Palette = world.Pipeline.MaterialPalette;
    }

    public WorldScaleContext World { get; }
    public RegionSampler RegionSampler { get; }
    public MaterialPalette Palette { get; }
    public ChunkCoordinate Coordinate { get; }
    public int CoreSize { get; }
    public int HaloSize { get; }
    public int StorageSize { get; }
    public Span<float> Densities => _densities;
    public Span<ushort> MaterialIds => _materialIds;

    public int StorageIndex(int x, int y, int z)
    {
        if ((uint)x >= (uint)StorageSize) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)StorageSize) throw new ArgumentOutOfRangeException(nameof(y));
        if ((uint)z >= (uint)StorageSize) throw new ArgumentOutOfRangeException(nameof(z));
        return x + StorageSize * (y + StorageSize * z);
    }

    public long GlobalSampleX(int storageX) => World.Definition.GetGlobalSampleX(Coordinate, storageX - HaloSize);
    public long GlobalSampleY(int storageY) => World.Definition.GetGlobalSampleY(Coordinate, storageY - HaloSize);
    public double WorldZ(int storageZ) => World.Definition.GetWorldZ(Coordinate, storageZ - HaloSize);

    public WorldPosition GetSamplePosition(int storageX, int storageY, int storageZ) => new(
        World.Definition.GetWorldX(GlobalSampleX(storageX)),
        World.Definition.GetWorldY(GlobalSampleY(storageY)),
        WorldZ(storageZ));

    public float GetDensity(int x, int y, int z) => _densities[StorageIndex(x, y, z)];
    public ushort GetMaterialId(int x, int y, int z) => _materialIds[StorageIndex(x, y, z)];
    public void SetDensity(int x, int y, int z, float value) => _densities[StorageIndex(x, y, z)] = value;
    public void SetMaterialId(int x, int y, int z, ushort value)
    {
        if (!Palette.Contains(value)) throw new ArgumentOutOfRangeException(nameof(value), $"Unknown material ID {value}.");
        _materialIds[StorageIndex(x, y, z)] = value;
    }

    internal VoxelChunk BuildChunk()
    {
        var origin = GetSamplePosition(HaloSize, HaloSize, HaloSize);
        return new VoxelChunk(Coordinate, World.Definition.ConfigurationFingerprint, CoreSize, HaloSize,
            _densities, _materialIds, origin, World.Definition.Settings.HorizontalVoxelSizeMeters,
            World.Definition.Settings.VerticalVoxelSizeMeters, Palette);
    }
}
