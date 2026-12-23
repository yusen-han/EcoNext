namespace EcoNext;

/// <summary>分层瓦片求解器的纯函数键：层级、瓦片列号与行号（可为负）。</summary>
/// <param name="Level">层级编号（0 为最粗的 L0 层）。</param>
/// <param name="TileX">瓦片列号（世界坐标除以瓦片边长后向下取整）。</param>
/// <param name="TileY">瓦片行号（世界坐标除以瓦片边长后向下取整）。</param>
public readonly record struct TileKey(int Level, int TileX, int TileY);
