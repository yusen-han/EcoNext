namespace EcoNext;

public readonly record struct WorldPosition(double X, double Y, double Z);

public readonly record struct ChunkCoordinate(int X, int Y, int Z)
{
    public override string ToString() => $"({X}, {Y}, {Z})";
}

public readonly record struct RegionCoordinate(int X, int Y)
{
    public override string ToString() => $"({X}, {Y})";
}
