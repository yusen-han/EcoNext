using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EcoNext.Viewer;

/// <summary>俯视正交投影地图控件：滚轮缩放、左键拖动平移，区块/标量瓦片按需异步生成，低倍缩放时使用宏观概览。</summary>
public sealed class TerrainMapControl : Control
{
    private const double ReferenceVoxelSizeMeters = 16.0;
    private const int MaxOverviewCells = 80000;
    private const int VectorSpacing = 56;

    private readonly ConcurrentDictionary<(int X, int Y), TerrainTile> _tiles = new();
    private ConcurrentDictionary<(int X, int Y), CancellationTokenSource> _pending = new();
    private ConcurrentDictionary<(int X, int Y), byte> _failed = new();
    private int _maxPendingRequests = 24;
    private int _tileGateCount = 4;
    private int _invalidateScheduled;
    private readonly HashSet<(int X, int Y)> _warmedRegions = new();
    private readonly object _warmLock = new();

    private TerrainWorld? _world;
    private CancellationTokenSource? _session;
    private CancellationTokenSource? _layerSession;
    private SemaphoreSlim? _gate;
    private int _chunkSize = 64;
    private int _defaultCenter = 64;

    private MapLayer _layer = MapLayer.SurfaceMaterial;
    private OverviewImage? _overview;
    private (MapLayer Layer, int X0, int Y0, int Cols, int Rows, int Step)? _overviewKey;
    private CancellationTokenSource? _overviewCts;

    // 视口中心对应的全局采样坐标，以及每个采样占用的屏幕像素数。
    private double _centerX = 64;
    private double _centerY = 64;
    private double _scale = 6;
    private double _sectionHeightMeters = 4096;
    private double _densityMinZ = -200;
    private double _densityMaxZ = 100;
    private bool _showChunkBoundaries;
    private Point _dragOrigin;
    private bool _dragging;
    private Point? _mousePosition;
    private D2DSurface? _surface;
    private int _surfaceWidth;
    private int _surfaceHeight;

    public TerrainMapControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.Opaque, true);
        TabStop = true;
        BackColor = Color.FromArgb(16, 18, 22);
    }

    public event Action<string>? StatusChanged;

    /// <summary>视口中心、缩放或世界实例发生变化时触发（供剖面视图等联动刷新）。</summary>
    public event Action? ViewportChanged;

    public int Seed { get; private set; }

    /// <summary>当前世界实际使用的统一体素尺寸（米）。</summary>
    public double VoxelSizeMeters { get; private set; } = 16;

    /// <summary>当前世界实例，供 3D 视图共享使用。</summary>
    internal TerrainWorld? World => _world;

    internal double CenterSampleX => _centerX;
    internal double CenterSampleY => _centerY;
    internal double PixelsPerSample => _scale;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public MapLayer Layer
    {
        get => _layer;
        set
        {
            if (_layer == value) return;
            _layer = value;
            ResetLayerState();
            Invalidate();
            UpdateStatus();
        }
    }

    /// <summary>地表材料图层的截面高度（米）：从该高度向下扫描显示最上层非空气体素。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double SectionHeightMeters
    {
        get => _sectionHeightMeters;
        set
        {
            value = Math.Clamp(value, -2048, 4096);
            if (Math.Abs(_sectionHeightMeters - value) < 1e-6) return;
            _sectionHeightMeters = value;
            ResetLayerState();
            Invalidate();
            UpdateStatus();
        }
    }

    /// <summary>地下密度图层的统计高度区间下限（米）。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double DensityMinZ
    {
        get => _densityMinZ;
        set
        {
            value = Math.Clamp(value, -2048, 4096);
            if (Math.Abs(_densityMinZ - value) < 1e-6) return;
            _densityMinZ = value;
            ResetLayerState();
            Invalidate();
            UpdateStatus();
        }
    }

    /// <summary>地下密度图层的统计高度区间上限（米）。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double DensityMaxZ
    {
        get => _densityMaxZ;
        set
        {
            value = Math.Clamp(value, -2048, 4096);
            if (Math.Abs(_densityMaxZ - value) < 1e-6) return;
            _densityMaxZ = value;
            ResetLayerState();
            Invalidate();
            UpdateStatus();
        }
    }

    /// <summary>是否在地图上叠加区块网格、当前区块核心边界与其 1 体素 halo 范围。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowChunkBoundaries
    {
        get => _showChunkBoundaries;
        set
        {
            if (_showChunkBoundaries == value) return;
            _showChunkBoundaries = value;
            Invalidate();
        }
    }

    public void LoadWorld(int seed, double voxelSizeMeters = 16, double geologicalTimeYears = 1_000_000,
        IReadOnlyList<EcoNext.Ecology.PlantSpecies>? species = null)
    {
        Seed = seed;
        _session?.Cancel();
        _layerSession?.Cancel();
        _overviewCts?.Cancel();
        var oldTiles = _tiles.Values.ToArray();
        _tiles.Clear();
        CancelAllPending();
        _pending = new ConcurrentDictionary<(int X, int Y), CancellationTokenSource>();
        _failed = new ConcurrentDictionary<(int X, int Y), byte>();
        _surface?.ClearBitmapCache();
        foreach (var tile in oldTiles) tile.Dispose();
        _overview?.Dispose();
        _overview = null;
        _overviewKey = null;
        _world?.Dispose();
        lock (_warmLock) _warmedRegions.Clear();

        // 按精度估算单区块构建内存，决定区块并行度：粗精度区块很小，可多区块并行用满 CPU 核数；
        // 细精度单区块构建内部已按列用满 CPU，多区块并发只会造成超订阅与内存倍增，故串行并限制区块缓存容量。
        var chunkSamples = (int)Math.Round(WorldDefinition.ChunkPhysicalSizeMeters / voxelSizeMeters);
        var perChunkBytes = Math.Pow(chunkSamples + 2, 3) * 10.0;
        var fineChunk = chunkSamples >= 64;
        var chunkConcurrency = fineChunk
            ? 1
            : Math.Clamp(Math.Max(2, System.Environment.ProcessorCount), 1,
                Math.Max(2, (int)(512.0 * 1024 * 1024 / Math.Max(1.0, perChunkBytes))));
        _tileGateCount = fineChunk ? 1 : Math.Max(4, Math.Min(System.Environment.ProcessorCount, chunkConcurrency));
        _maxPendingRequests = Math.Max(64, System.Environment.ProcessorCount * 4);
        var cacheBytes = chunkSamples >= 256
            ? (long)(2 * perChunkBytes)
            : chunkSamples >= 128 ? (long)(6 * perChunkBytes) : 1_000_000_000L;
        var settings = new WorldSettings
        {
            Seed = seed,
            VoxelSizeMeters = voxelSizeMeters,
            GeologicalTimeYears = geologicalTimeYears,
            MaxConcurrentChunks = chunkConcurrency,
            MaxCacheSizeBytes = cacheBytes
        };
        _world = TerrainWorld.Create(settings);
        _world.SetVegetation(species ?? EcoNext.Ecology.ExampleSpeciesPool.Create());
        VoxelSizeMeters = _world.Definition.VoxelSizeMeters;
        _chunkSize = _world.Definition.SamplesPerChunk;
        _defaultCenter = (int)Math.Round(_world.Definition.RegionPhysicalSizeMeters * 0.5 / VoxelSizeMeters);
        _gate = new SemaphoreSlim(_tileGateCount, _tileGateCount);
        _session = new CancellationTokenSource();
        _layerSession = CancellationTokenSource.CreateLinkedTokenSource(_session.Token);

        ResetView();
        UpdateStatus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session?.Cancel();
            _layerSession?.Cancel();
            _overviewCts?.Cancel();
            CancelAllPending();
            _world?.Dispose();
            _surface?.ClearBitmapCache();
            foreach (var tile in _tiles.Values) tile.Dispose();
            _tiles.Clear();
            _overview?.Dispose();
            _overview = null;
            _surface?.Dispose();
            _surface = null;
        }

        base.Dispose(disposing);
    }

    public void ResetView()
    {
        _centerX = _defaultCenter;
        _centerY = _defaultCenter;
        _scale = 6 * ReferenceVoxelSizeMeters / VoxelSizeMeters;
        Invalidate();
        UpdateStatus();
    }

    public void ZoomBy(double factor) => ZoomAt(new Point(Width / 2, Height / 2), factor);

    public void PanBySamples(double deltaX, double deltaY)
    {
        _centerX += deltaX;
        _centerY += deltaY;
        Invalidate();
        UpdateStatus();
    }

    private void ResetLayerState()
    {
        _layerSession?.Cancel();
        _overviewCts?.Cancel();
        _overview?.Dispose();
        _overview = null;
        _overviewKey = null;
        _layerSession = _session is null ? null : CancellationTokenSource.CreateLinkedTokenSource(_session.Token);
        var oldTiles = _tiles.Values.ToArray();
        _tiles.Clear();
        CancelAllPending();
        _pending = new ConcurrentDictionary<(int X, int Y), CancellationTokenSource>();
        _failed = new ConcurrentDictionary<(int X, int Y), byte>();
        _surface?.ClearBitmapCache();
        foreach (var tile in oldTiles) tile.Dispose();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _surface?.Dispose();
        _surface = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!EnsureSurface(out var width, out var height)) return;
        var surface = _surface!;
        surface.BeginDraw();
        PaintSurface(surface, width, height);
        if (!surface.EndDraw())
        {
            surface.Dispose();
            _surface = null;
            Invalidate();
        }
    }

    private bool EnsureSurface(out int width, out int height)
    {
        width = Math.Max(1, ClientSize.Width);
        height = Math.Max(1, ClientSize.Height);
        if (!IsHandleCreated) return false;
        if (_surface is null)
        {
            _surface = D2DSurface.TryCreateHwnd(Handle, width, height);
            if (_surface is null) return false;
            _surfaceWidth = width;
            _surfaceHeight = height;
            return true;
        }

        if (_surfaceWidth != width || _surfaceHeight != height)
        {
            _surface.Resize(width, height);
            _surfaceWidth = width;
            _surfaceHeight = height;
        }

        return true;
    }

    /// <summary>将当前视图渲染到与控件等大的位图（用于导出 PNG）。</summary>
    public Bitmap RenderToBitmap()
    {
        var width = Math.Max(1, ClientSize.Width);
        var height = Math.Max(1, ClientSize.Height);
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(bitmap);
        var hdc = graphics.GetHdc();
        try
        {
            using var surface = D2DSurface.TryCreateDc(hdc, width, height);
            if (surface is null)
            {
                graphics.ReleaseHdc(hdc);
                hdc = IntPtr.Zero;
                graphics.Clear(BackColor);
                return bitmap;
            }

            surface.BeginDraw();
            PaintSurface(surface, width, height);
            surface.EndDraw();
        }
        finally
        {
            if (hdc != IntPtr.Zero) graphics.ReleaseHdc(hdc);
        }

        return bitmap;
    }

    private void PaintSurface(D2DSurface surface, int width, int height)
    {
        surface.Clear(BackColor);
        var world = _world;
        var layerSession = _layerSession;
        if (world is null || layerSession is null) return;
        var cancellationToken = layerSession.Token;

        var size = _chunkSize;
        var (left, top) = ScreenToSample(0, 0);
        var (right, bottom) = ScreenToSample(width, height);
        var tileX0 = (int)Math.Floor(left / size);
        var tileX1 = (int)Math.Floor(right / size);
        var tileY0 = (int)Math.Floor(top / size);
        var tileY1 = (int)Math.Floor(bottom / size);

        if (_scale < (0.5 * ReferenceVoxelSizeMeters / VoxelSizeMeters))
            PaintOverview(surface, world, cancellationToken, tileX0, tileX1, tileY0, tileY1);
        else
        {
            WarmRegions(world, tileX0, tileX1, tileY0, tileY1);
            PaintTiles(surface, world, cancellationToken, tileX0, tileX1, tileY0, tileY1);
        }

        if (MapLayers.IsVector(_layer)) DrawVectors(surface, world, width, height);
        if (_showChunkBoundaries) DrawChunkBoundaries(surface, width, height);
    }

    private void DrawChunkBoundaries(D2DSurface surface, int width, int height)
    {
        var size = _chunkSize;
        var spacing = size * _scale;
        if (spacing < 5) return;
        var (left, top) = ScreenToSample(0, 0);
        var (right, bottom) = ScreenToSample(width, height);
        var tileX0 = (int)Math.Floor(left / size) - 1;
        var tileX1 = (int)Math.Floor(right / size) + 1;
        var tileY0 = (int)Math.Floor(top / size) - 1;
        var tileY1 = (int)Math.Floor(bottom / size) + 1;
        var gridColor = Color.FromArgb(110, 235, 240, 250);
        for (var tx = tileX0; tx <= tileX1; tx++)
        {
            var x = SampleToScreen(tx * (double)size, 0).X;
            surface.DrawLine(x, 0, x, height, gridColor, 1f, D2DStroke.Dot);
        }

        for (var ty = tileY0; ty <= tileY1; ty++)
        {
            var y = SampleToScreen(0, ty * (double)size).Y;
            surface.DrawLine(0, y, width, y, gridColor, 1f, D2DStroke.Dot);
        }

        int selectedX, selectedY;
        if (_mousePosition is { } mouse)
        {
            var (sampleX, sampleY) = ScreenToSample(mouse.X, mouse.Y);
            selectedX = (int)Math.Floor(sampleX / size);
            selectedY = (int)Math.Floor(sampleY / size);
        }
        else
        {
            selectedX = (int)Math.Floor(_centerX / size);
            selectedY = (int)Math.Floor(_centerY / size);
        }

        // 单区块核心范围与四周 1 体素 halo 范围。
        var coreLeft = SampleToScreen(selectedX * (double)size, 0);
        var coreRight = SampleToScreen((selectedX + 1) * (double)size, 0);
        var coreTop = SampleToScreen(0, selectedY * (double)size);
        var coreBottom = SampleToScreen(0, (selectedY + 1) * (double)size);
        var haloLeft = SampleToScreen(selectedX * (double)size - 1, 0);
        var haloRight = SampleToScreen((selectedX + 1) * (double)size + 1, 0);
        var haloTop = SampleToScreen(0, selectedY * (double)size - 1);
        var haloBottom = SampleToScreen(0, (selectedY + 1) * (double)size + 1);
        surface.DrawRectangle(haloLeft.X, haloTop.Y, haloRight.X - haloLeft.X, haloBottom.Y - haloTop.Y,
            Color.FromArgb(220, 255, 196, 64), 2f, D2DStroke.Dash);
        surface.DrawRectangle(coreLeft.X, coreTop.Y, coreRight.X - coreLeft.X, coreBottom.Y - coreTop.Y,
            Color.FromArgb(235, 120, 230, 255), 2f);
        var label = $"区块 ({selectedX}, {selectedY}) · 核心 {size}³ · halo 1 体素";
        var textX = Math.Clamp(coreLeft.X + 4, 4, Math.Max(4, width - 260));
        var textY = Math.Clamp(coreTop.Y + 4, 4, Math.Max(4, height - 20));
        surface.DrawText(label, textX, textY, Color.FromArgb(240, 245, 250, 255), 12f, true);
    }


    /// <summary>并行预热视口及其外扩一圈所覆盖的模拟区：区域求解是单线程且耗时较长，提前并行构建可显著降低瓦片等待与后续平移卡顿。</summary>
    private void WarmRegions(TerrainWorld world, int tileX0, int tileX1, int tileY0, int tileY1)
    {
        var session = _session?.Token ?? CancellationToken.None;
        if (session.IsCancellationRequested) return;
        var size = _chunkSize;
        var regionSamples = world.Definition.RegionSize;
        if (regionSamples <= 0) return;
        var rx0 = (int)Math.Floor(tileX0 * (double)size / regionSamples) - 1;
        var rx1 = (int)Math.Floor((tileX1 + 1) * (double)size / regionSamples) + 1;
        var ry0 = (int)Math.Floor(tileY0 * (double)size / regionSamples) - 1;
        var ry1 = (int)Math.Floor((tileY1 + 1) * (double)size / regionSamples) + 1;
        var maxRegions = Math.Max(9, System.Environment.ProcessorCount);
        var launched = 0;
        lock (_warmLock)
        {
            for (var ry = ry0; ry <= ry1 && launched < maxRegions; ry++)
            for (var rx = rx0; rx <= rx1 && launched < maxRegions; rx++)
            {
                if (!_warmedRegions.Add((rx, ry))) continue;
                var globalX = (long)rx * regionSamples;
                var globalY = (long)ry * regionSamples;
                launched++;
                _ = Task.Run(() =>
                {
                    try
                    {
                        world.Sampler.Sample(globalX, globalY);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception exception)
                    {
                        Debug.WriteLine($"Region warm-up ({rx}, {ry}) failed: {exception}");
                    }
                }, session);
            }
        }
    }

    private void PaintTiles(D2DSurface surface, TerrainWorld world, CancellationToken cancellationToken,
        int tileX0, int tileX1, int tileY0, int tileY1)
    {
        var size = _chunkSize;
        var layer = _layer;
        var missing = new List<(int X, int Y)>();
        for (var ty = tileY0; ty <= tileY1; ty++)
        for (var tx = tileX0; tx <= tileX1; tx++)
        {
            if (_tiles.TryGetValue((tx, ty), out var tile))
            {
                var origin = SampleToScreen(tx * (double)size, ty * (double)size);
                var destLeft = (int)Math.Round(origin.X);
                var destTop = (int)Math.Round(origin.Y);
                // 精确按整数像素对齐瓦片边界，避免相邻瓦片重叠 1 像素产生竖直接缝。
                var destRight = (int)Math.Round(origin.X + size * _scale);
                var destBottom = (int)Math.Round(origin.Y + size * _scale);
                surface.DrawBitmap(tile.Bitmap, destLeft, destTop, destRight - destLeft, destBottom - destTop);
            }
            else if (!_pending.ContainsKey((tx, ty)) && !_failed.ContainsKey((tx, ty)))
            {
                missing.Add((tx, ty));
            }
        }

        // 取消已离开视口（含 1 块边缘余量）的过期请求，释放并发额度给当前视口。
        var keep = new HashSet<(int X, int Y)>();
        for (var ty = tileY0 - 1; ty <= tileY1 + 1; ty++)
        for (var tx = tileX0 - 1; tx <= tileX1 + 1; tx++)
            keep.Add((tx, ty));
        foreach (var entry in _pending)
        {
            if (keep.Contains(entry.Key)) continue;
            if (!_pending.TryRemove(entry.Key, out var stale)) continue;
            try { stale.Cancel(); } catch (ObjectDisposedException) { }
        }

        if (missing.Count == 0) return;
        var budget = _maxPendingRequests - _pending.Count;
        if (budget <= 0) return;

        var (left, top) = ScreenToSample(0, 0);
        var (right, bottom) = ScreenToSample(Width, Height);
        var viewCenterTileX = (left + right) * 0.5 / size;
        var viewCenterTileY = (top + bottom) * 0.5 / size;
        missing.Sort((a, b) =>
        {
            var da = (a.X + 0.5 - viewCenterTileX) * (a.X + 0.5 - viewCenterTileX) +
                     (a.Y + 0.5 - viewCenterTileY) * (a.Y + 0.5 - viewCenterTileY);
            var db = (b.X + 0.5 - viewCenterTileX) * (b.X + 0.5 - viewCenterTileX) +
                     (b.Y + 0.5 - viewCenterTileY) * (b.Y + 0.5 - viewCenterTileY);
            return da.CompareTo(db);
        });
        for (var i = 0; i < missing.Count && i < budget; i++)
            RequestTile(world, layer, cancellationToken, missing[i].X, missing[i].Y);
    }

    private void PaintOverview(D2DSurface surface, TerrainWorld world, CancellationToken cancellationToken,
        int tileX0, int tileX1, int tileY0, int tileY1)
    {
        var size = _chunkSize;
        var layer = _layer;
        var visibleCols = tileX1 - tileX0 + 1;
        var visibleRows = tileY1 - tileY0 + 1;

        // 按视口范围自适应选择概览步长（每像素覆盖若干区块列），保证远距离缩放时像素数有界而不是直接放弃渲染。
        var pad = 2;
        var step = 1;
        while (true)
        {
            var candidateCols = (visibleCols + pad * 2 + step - 1) / step + 2;
            var candidateRows = (visibleRows + pad * 2 + step - 1) / step + 2;
            if ((long)candidateCols * candidateRows <= MaxOverviewCells || step >= 1 << 16) break;
            step <<= 1;
        }

        var bx0 = (int)Math.Floor((tileX0 - pad) / (double)step);
        var by0 = (int)Math.Floor((tileY0 - pad) / (double)step);
        var bx1 = (int)Math.Floor((tileX1 + pad) / (double)step);
        var by1 = (int)Math.Floor((tileY1 + pad) / (double)step);
        var requestCols = bx1 - bx0 + 1;
        var requestRows = by1 - by0 + 1;
        var cellX0 = bx0 * step;
        var cellY0 = by0 * step;
        var covers = requestCols > 0 && requestRows > 0 &&
                     (long)requestCols * requestRows <= MaxOverviewCells;

        if (_overview is { } existing && existing.Layer == layer && existing.Step == step)
        {
            var origin = SampleToScreen(existing.CellX0 * (double)size, existing.CellY0 * (double)size);
            var destLeft = (int)Math.Round(origin.X);
            var destTop = (int)Math.Round(origin.Y);
            var destRight = (int)Math.Round(origin.X + existing.Cols * (double)size * existing.Step * _scale);
            var destBottom = (int)Math.Round(origin.Y + existing.Rows * (double)size * existing.Step * _scale);
            surface.DrawBitmap(existing.Bitmap, destLeft, destTop, destRight - destLeft, destBottom - destTop);
            if (tileX0 >= existing.CellX0 && tileY0 >= existing.CellY0 &&
                tileX1 < existing.CellX0 + existing.Cols * existing.Step &&
                tileY1 < existing.CellY0 + existing.Rows * existing.Step)
                return;
        }

        if (!covers) return;
        var key = (layer, cellX0, cellY0, requestCols, requestRows, step);
        if (_overviewKey == key) return;
        _overviewKey = key;
        _overviewCts?.Cancel();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _overviewCts = cts;
        var token = cts.Token;
        _ = Task.Run(() => RenderOverview(world, layer, cellX0, cellY0, requestCols, requestRows, size, step, token),
            CancellationToken.None);
    }

    private void RenderOverview(TerrainWorld world, MapLayer layer, int cellX0, int cellY0, int cols, int rows,
        int cellSize, int step, CancellationToken token)
    {
        try
        {
            var definition = world.Definition;
            var pixels = new int[cols * rows];
            var span = (long)cellSize * step;
            var half = span / 2;
            for (var j = 0; j < rows; j++)
            {
                token.ThrowIfCancellationRequested();
                var worldY = definition.GetWorldY((long)cellY0 * cellSize + (long)j * span + half);
                for (var i = 0; i < cols; i++)
                {
                    var worldX = definition.GetWorldX((long)cellX0 * cellSize + (long)i * span + half);
                    var color = OverviewSampler.SampleColor(world, layer, worldX, worldY, _densityMinZ, _densityMaxZ);
                    pixels[i + j * cols] = color.R << 16 | color.G << 8 | color.B;
                }
            }

            token.ThrowIfCancellationRequested();
            var bitmap = new Bitmap(cols, rows, PixelFormat.Format32bppRgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, cols, rows), ImageLockMode.WriteOnly,
                PixelFormat.Format32bppRgb);
            try
            {
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            if (IsHandleCreated)
                BeginInvoke(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        bitmap.Dispose();
                        return;
                    }

                    if (_overview is { } previous)
                    {
                        _surface?.ReleaseBitmap(previous.Bitmap);
                        previous.Dispose();
                    }
                    _overview = new OverviewImage(layer, cellX0, cellY0, cols, rows, step, bitmap);
                    Invalidate();
                });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Overview failed: {exception}");
        }
    }

    /// <summary>合并短时间内的多次瓦片完成通知，避免每个瓦片都触发整屏重绘与状态栏刷新。</summary>
    private void ScheduleRefresh(CancellationToken token)
    {
        if (!IsHandleCreated) return;
        if (Interlocked.Exchange(ref _invalidateScheduled, 1) != 0) return;
        BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _invalidateScheduled, 0);
            if (token.IsCancellationRequested) return;
            Invalidate();
            UpdateStatus();
        });
    }

    private void CancelAllPending()
    {
        foreach (var entry in _pending)
        {
            if (!_pending.TryRemove(entry.Key, out var cts)) continue;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private void RequestTile(TerrainWorld world, MapLayer layer, CancellationToken cancellationToken,
        int chunkX, int chunkY)
    {
        var tiles = _tiles;
        var pending = _pending;
        var failed = _failed;
        var key = (chunkX, chunkY);
        var tileCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!pending.TryAdd(key, tileCts))
        {
            tileCts.Dispose();
            return;
        }

        var gate = _gate!;
        var token = tileCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await gate.WaitAsync(token).ConfigureAwait(false);
                TerrainTile tile;
                try
                {
                    tile = await TerrainTileBuilder.BuildAsync(world, layer, chunkX, chunkY,
                        _sectionHeightMeters, _densityMinZ, _densityMaxZ, token)
                        .ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }

                if (token.IsCancellationRequested)
                {
                    tile.Dispose();
                    return;
                }

                tiles[key] = tile;
                pending.TryRemove(key, out _);
                if (token.IsCancellationRequested)
                {
                    if (tiles.TryRemove(new KeyValuePair<(int X, int Y), TerrainTile>(key, tile)))
                        tile.Dispose();
                    return;
                }

                ScheduleRefresh(token);
            }
            catch (OperationCanceledException)
            {
                pending.TryRemove(key, out _);
            }
            catch (Exception exception)
            {
                pending.TryRemove(key, out _);
                if (token.IsCancellationRequested) return;
                failed[key] = 0;
                Debug.WriteLine($"Tile ({chunkX}, {chunkY}) failed: {exception}");
                if (IsHandleCreated)
                    BeginInvoke(() =>
                    {
                        if (!token.IsCancellationRequested) UpdateStatus();
                    });
            }
            finally
            {
                tileCts.Dispose();
            }
        }, CancellationToken.None);
    }

    private void DrawVectors(D2DSurface surface, TerrainWorld world, int width, int height)
    {
        var layer = _layer;
        var scaleRef = layer == MapLayer.Wind ? 12.0 : 0.8;
        var color = Color.FromArgb(215, 255, 255, 255);
        for (var screenY = VectorSpacing / 2; screenY < height; screenY += VectorSpacing)
        for (var screenX = VectorSpacing / 2; screenX < width; screenX += VectorSpacing)
        {
            var (sampleX, sampleY) = ScreenToSample(screenX, screenY);
            var worldX = world.Definition.GetWorldX((long)Math.Floor(sampleX));
            var worldY = world.Definition.GetWorldY((long)Math.Floor(sampleY));
            Vector2 vector;
            if (layer == MapLayer.Wind)
            {
                var elevation = world.SampleMacroTerrain(worldX, worldY).InitialElevationMeters;
                var air = world.SampleAtmosphere(worldX, worldY, elevation);
                if (air is not { } a) continue;
                vector = a.WindMetersPerSecond;
            }
            else
            {
                var current = world.SampleOceanCurrent(worldX, worldY);
                if (current is not { } c) continue;
                vector = c.CurrentMetersPerSecond;
            }

            var speed = vector.Length();
            if (speed < 1e-4f) continue;
            var length = (float)(Math.Min(1.0, speed / scaleRef) * 20.0 + 5.0);
            var dx = vector.X / speed * length;
            var dy = vector.Y / speed * length;
            var x1 = screenX - dx * 0.5f;
            var y1 = screenY - dy * 0.5f;
            var x2 = screenX + dx * 0.5f;
            var y2 = screenY + dy * 0.5f;
            surface.DrawLine(x1, y1, x2, y2, color, 1.6f);
            var head = 5.0;
            var ux = dx / length;
            var uy = dy / length;
            surface.DrawLine((float)x2, (float)y2,
                (float)(x2 - ux * head - uy * head * 0.6), (float)(y2 - uy * head + ux * head * 0.6), color, 1.6f);
            surface.DrawLine((float)x2, (float)y2,
                (float)(x2 - ux * head + uy * head * 0.6), (float)(y2 - uy * head - ux * head * 0.6), color, 1.6f);
        }
    }

    private PointF SampleToScreen(double sampleX, double sampleY) => new(
        (float)((sampleX - _centerX) * _scale + Width / 2.0),
        (float)((sampleY - _centerY) * _scale + Height / 2.0));

    private (double X, double Y) ScreenToSample(double screenX, double screenY) => (
        _centerX + (screenX - Width / 2.0) / _scale,
        _centerY + (screenY - Height / 2.0) / _scale);

    private void ZoomAt(Point location, double factor)
    {
        var (beforeX, beforeY) = ScreenToSample(location.X, location.Y);
        var scaleFactor = ReferenceVoxelSizeMeters / VoxelSizeMeters;
        _scale = Math.Clamp(_scale * factor, 0.0625 * scaleFactor, 64.0 * scaleFactor);
        var (afterX, afterY) = ScreenToSample(location.X, location.Y);
        _centerX += beforeX - afterX;
        _centerY += beforeY - afterY;
        Invalidate();
        UpdateStatus();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta == 0) return;
        ZoomAt(e.Location, e.Delta > 0 ? 1.25 : 0.8);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        _dragOrigin = e.Location;
        Cursor = Cursors.SizeAll;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            var dx = e.X - _dragOrigin.X;
            var dy = e.Y - _dragOrigin.Y;
            _centerX -= dx / _scale;
            _centerY -= dy / _scale;
            _dragOrigin = e.Location;
            Invalidate();
        }

        _mousePosition = e.Location;
        UpdateStatus();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = false;
        Cursor = Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mousePosition = null;
        UpdateStatus();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Add:
            case Keys.Oemplus:
                ZoomBy(1.25);
                e.Handled = true;
                break;
            case Keys.Subtract:
            case Keys.OemMinus:
                ZoomBy(0.8);
                e.Handled = true;
                break;
            case Keys.Home:
                ResetView();
                e.Handled = true;
                break;
        }
    }

    private void UpdateStatus()
    {
        ViewportChanged?.Invoke();
        var world = _world;
        if (world is null) return;
        var settings = world.Definition.Settings;
        var size = _chunkSize;
        var layer = _layer;
        var overview = _scale < (0.5 * ReferenceVoxelSizeMeters / VoxelSizeMeters);

        var parts = new List<string> { MapLayers.DisplayName(layer) };
        if (layer == MapLayer.SurfaceMaterial && _sectionHeightMeters < settings.MaximumElevationMeters - 1)
            parts.Add($"截面 {_sectionHeightMeters:0} m");
        if (layer == MapLayer.UndergroundDensity)
            parts.Add($"区间 {_densityMinZ:0}~{_densityMaxZ:0} m");
        if (_mousePosition is { } mouse)
        {
            var (sampleX, sampleY) = ScreenToSample(mouse.X, mouse.Y);
            var globalX = (long)Math.Floor(sampleX);
            var globalY = (long)Math.Floor(sampleY);
            var tileX = (int)Math.Floor(globalX / (double)size);
            var tileY = (int)Math.Floor(globalY / (double)size);
            var localX = (int)(globalX - tileX * (long)size);
            var localY = (int)(globalY - tileY * (long)size);
            parts.Add($"采样 ({globalX}, {globalY})");
            parts.Add($"世界 ({globalX * world.Definition.VoxelSizeMeters / 1000.0:0.00}, {globalY * world.Definition.VoxelSizeMeters / 1000.0:0.00}) km");

            if (overview)
            {
                parts.Add(OverviewSampler.FormatAnalytic(world, layer,
                    globalX * world.Definition.VoxelSizeMeters, globalY * world.Definition.VoxelSizeMeters,
                    _densityMinZ, _densityMaxZ));
            }
            else if (MapLayers.IsVector(layer) || MapLayers.IsAnalyticTile(layer))
            {
                parts.Add(OverviewSampler.FormatAnalytic(world, layer,
                    globalX * world.Definition.VoxelSizeMeters, globalY * world.Definition.VoxelSizeMeters,
                    _densityMinZ, _densityMaxZ));
            }
            else if (_tiles.TryGetValue((tileX, tileY), out var tile))
            {
                var index = localX + localY * size;
                if (layer == MapLayer.SurfaceMaterial)
                {
                    var materialId = tile.TopMaterialIds![index];
                    if (materialId == VoxelMaterials.Air)
                    {
                        parts.Add("无地形");
                    }
                    else
                    {
                        parts.Add($"材料 {MaterialPalette.Default.Get(materialId).Name}");
                        var elevation = tile.GroundElevationMeters![index];
                        parts.Add(float.IsNaN(elevation) ? "高程 —" : $"高程 {elevation:0} m");
                        var depth = tile.WaterDepthMeters![index];
                        if (depth > 0) parts.Add($"水深 {depth:0} m");
                    }
                }
                else
                {
                    parts.Add(MapLayers.FormatValue(layer, tile.Values[index]));
                }
            }
            else if (_failed.ContainsKey((tileX, tileY)))
            {
                parts.Add("生成失败");
            }
            else
            {
                parts.Add("加载中…");
            }
        }
        else
        {
            parts.Add("移动鼠标查看数值 · 滚轮缩放 · 左键拖动平移 · Home 重置视图");
        }

        if (overview)
        {
            parts.Add($"宏观概览（缩放 {_scale:0.###} px/体素，放大到 ≥{(0.5 * ReferenceVoxelSizeMeters / VoxelSizeMeters):0.##} 查看精细数据）");
        }
        else
        {
            parts.Add($"缩放 {_scale:0.##} px/体素");
            parts.Add($"已加载 {_tiles.Count} 块 · 生成中 {_pending.Count}");
            if (!_failed.IsEmpty) parts.Add($"失败 {_failed.Count} 块");
        }

        StatusChanged?.Invoke(string.Join("  |  ", parts));
    }

    private sealed class OverviewImage : IDisposable
    {
        public OverviewImage(MapLayer layer, int cellX0, int cellY0, int cols, int rows, int step, Bitmap bitmap)
        {
            Layer = layer;
            CellX0 = cellX0;
            CellY0 = cellY0;
            Cols = cols;
            Rows = rows;
            Step = step;
            Bitmap = bitmap;
        }

        public MapLayer Layer { get; }
        public int CellX0 { get; }
        public int CellY0 { get; }
        public int Cols { get; }
        public int Rows { get; }
        public int Step { get; }
        public Bitmap Bitmap { get; }
        public void Dispose() => Bitmap.Dispose();
    }
}
