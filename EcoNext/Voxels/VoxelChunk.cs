namespace EcoNext;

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

    public ChunkCoordinate Coordinate { get; }
    public string WorldFingerprint { get; }
    public int CoreSize { get; }
    public int HaloSize { get; }
    public int StorageSize { get; }
    public WorldPosition Origin { get; }
    public double HorizontalVoxelSizeMeters { get; }
    public double VerticalVoxelSizeMeters { get; }
    public MaterialPalette Palette { get; }
    public ReadOnlyMemory<float> StorageDensities => _densities;
    public ReadOnlyMemory<ushort> StorageMaterialIds => _materialIds;
    public VoxelVolume Core => _core.Value;

    public VoxelCell GetCell(int x, int y, int z)
    {
        var index = GetStorageIndex(x, y, z);
        return new VoxelCell(_densities[index], _materialIds[index]);
    }

    public float GetDensity(int x, int y, int z) => _densities[GetStorageIndex(x, y, z)];
    public ushort GetMaterialId(int x, int y, int z) => _materialIds[GetStorageIndex(x, y, z)];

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
