namespace EcoNext;

/// <summary>以米为单位的世界三维坐标。</summary>
/// <param name="X">东西向坐标，向东为正。</param>
/// <param name="Y">南北向坐标，向北为正。</param>
/// <param name="Z">垂直坐标，向上为正。</param>
public readonly record struct WorldPosition(double X, double Y, double Z);

/// <summary>区块在世界中的整数坐标；水平坐标可为负数。</summary>
/// <param name="X">东西向区块索引。</param>
/// <param name="Y">南北向区块索引。</param>
/// <param name="Z">垂直区块索引，从零开始。</param>
public readonly record struct ChunkCoordinate(int X, int Y, int Z)
{
    /// <summary>返回便于诊断的坐标文本。</summary>
    public override string ToString() => $"({X}, {Y}, {Z})";
}

/// <summary>固定模拟区在世界中的整数坐标。</summary>
/// <param name="X">东西向模拟区索引。</param>
/// <param name="Y">南北向模拟区索引。</param>
public readonly record struct RegionCoordinate(int X, int Y)
{
    /// <summary>返回便于诊断的坐标文本。</summary>
    public override string ToString() => $"({X}, {Y})";
}
