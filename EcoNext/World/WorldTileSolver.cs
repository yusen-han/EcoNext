namespace EcoNext;

/// <summary>
/// 惰性分层瓦片求解器（Phase 2 框架 + 解析基线瓦片）。
/// 每个瓦片是 (seed, level, tileX, tileY) 的纯函数，不读取同层邻居、不依赖缓存状态；
/// 瓦片缓存仅存于内存并按字节预算 LRU 淘汰，淘汰后重算结果逐位一致。
/// 当前 <see cref="SampleBaseline"/> 给出 L0 解析基线（宏观高程及其梯度的双线性插值），
/// 供后续 Phase 3 在 L0 上叠加非局部水文/侵蚀求解后替换。
/// </summary>
internal sealed class WorldTileSolver : IDisposable
{
    private readonly WorldScaleContext _context;
    private readonly TileCache<TileKey, BaselineTile> _cache;
    private readonly int _cellsPerTile;
    private readonly double _cellSize;

    public WorldTileSolver(WorldScaleContext context)
    {
        _context = context;
        var settings = context.Definition.Settings;
        _cellSize = settings.CoarseCellSizeMeters;
        _cellsPerTile = (int)Math.Round(settings.CoarseTileSizeMeters / settings.CoarseCellSizeMeters);
        _cache = new TileCache<TileKey, BaselineTile>(settings.TileCacheBudgetBytes);
    }

    /// <summary>当前缓存项数量（诊断用）。</summary>
    public int CachedTileCount => _cache.Count;

    /// <summary>当前缓存占用估算字节数（诊断用）。</summary>
    public long CachedBytes => _cache.Bytes;

    /// <summary>
    /// 采样指定世界坐标的 L0 解析基线（宏观高程、梯度）：按粗格双线性插值，跨格/跨瓦片共享边界节点，
    /// 因而值在任意瓦片边界连续且与查询顺序、缓存命中无关。
    /// </summary>
    public MacroGradient SampleBaseline(double worldX, double worldY)
    {
        if (!double.IsFinite(worldX) || !double.IsFinite(worldY))
            throw new ArgumentOutOfRangeException(nameof(worldX), "World coordinates must be finite.");
        var cellX = (long)Math.Floor(worldX / _cellSize);
        var cellY = (long)Math.Floor(worldY / _cellSize);
        var tileX = checked((int)GridMath.FloorDiv(cellX, _cellsPerTile));
        var tileY = checked((int)GridMath.FloorDiv(cellY, _cellsPerTile));
        var localCellX = (int)(cellX - (long)tileX * _cellsPerTile);
        var localCellY = (int)(cellY - (long)tileY * _cellsPerTile);
        var u = worldX / _cellSize - cellX;
        var v = worldY / _cellSize - cellY;

        var key = new TileKey(0, tileX, tileY);
        var tile = _cache.GetOrAdd(key, SolveBaselineTile, static t => t.SizeBytes);
        var stride = _cellsPerTile + 1;
        var index = localCellX + localCellY * stride;
        var n00 = tile.Nodes[index];
        var n10 = tile.Nodes[index + 1];
        var n01 = tile.Nodes[index + stride];
        var n11 = tile.Nodes[index + stride + 1];

        var elevation = Noise.Lerp(Noise.Lerp(n00.Elevation, n10.Elevation, u),
            Noise.Lerp(n01.Elevation, n11.Elevation, u), v);
        var gradX = Noise.Lerp(Noise.Lerp(n00.GradX, n10.GradX, u),
            Noise.Lerp(n01.GradX, n11.GradX, u), v);
        var gradY = Noise.Lerp(Noise.Lerp(n00.GradY, n10.GradY, u),
            Noise.Lerp(n01.GradY, n11.GradY, u), v);
        return new MacroGradient(elevation, gradX, gradY);
    }

    /// <summary>清空内存中的瓦片缓存；之后重算得到逐位一致的结果。</summary>
    public void Clear() => _cache.Clear();

    public void Dispose() => _cache.Clear();

    private BaselineTile SolveBaselineTile(TileKey key)
    {
        var stride = _cellsPerTile + 1;
        var nodes = new BaselineNode[stride * stride];
        var originX = (double)key.TileX * _cellsPerTile * _cellSize;
        var originY = (double)key.TileY * _cellsPerTile * _cellSize;
        for (var y = 0; y < stride; y++)
        {
            var worldY = originY + y * _cellSize;
            for (var x = 0; x < stride; x++)
            {
                var worldX = originX + x * _cellSize;
                var gradient = _context.SampleMacroGradient(worldX, worldY);
                nodes[x + y * stride] = new BaselineNode(gradient.Elevation, gradient.GradX, gradient.GradY);
            }
        }
        return new BaselineTile(nodes);
    }

    private readonly record struct BaselineNode(double Elevation, double GradX, double GradY);

    private sealed class BaselineTile
    {
        public BaselineTile(BaselineNode[] nodes)
        {
            Nodes = nodes;
            SizeBytes = (long)nodes.Length * 24 + 128;
        }

        public BaselineNode[] Nodes { get; }
        public long SizeBytes { get; }
    }
}
