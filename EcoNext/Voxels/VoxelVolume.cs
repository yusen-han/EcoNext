namespace EcoNext;

public readonly record struct VoxelCell(float Density, ushort MaterialId);

public sealed class VoxelVolume
{
    private readonly float[] _densities;
    private readonly ushort[] _materialIds;

    internal VoxelVolume(float[] densities, ushort[] materialIds, int sizeX, int sizeY, int sizeZ,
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

    public int SizeX { get; }
    public int SizeY { get; }
    public int SizeZ { get; }
    public WorldPosition Origin { get; }
    public double HorizontalVoxelSizeMeters { get; }
    public double VerticalVoxelSizeMeters { get; }
    public MaterialPalette Palette { get; }
    public ReadOnlyMemory<float> Densities => _densities;
    public ReadOnlyMemory<ushort> MaterialIds => _materialIds;

    public VoxelCell GetCell(int x, int y, int z)
    {
        var index = GetIndex(x, y, z);
        return new VoxelCell(_densities[index], _materialIds[index]);
    }

    public float GetDensity(int x, int y, int z) => _densities[GetIndex(x, y, z)];
    public ushort GetMaterialId(int x, int y, int z) => _materialIds[GetIndex(x, y, z)];

    private int GetIndex(int x, int y, int z)
    {
        if ((uint)x >= (uint)SizeX) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)SizeY) throw new ArgumentOutOfRangeException(nameof(y));
        if ((uint)z >= (uint)SizeZ) throw new ArgumentOutOfRangeException(nameof(z));
        return x + SizeX * (y + SizeY * z);
    }
}
