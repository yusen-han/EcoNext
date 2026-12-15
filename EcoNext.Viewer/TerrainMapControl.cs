using System.Collections.Concurrent;
using System.Drawing.Drawing2D;

namespace EcoNext.Viewer;

/// <summary>俯视正交投影地图控件：滚轮缩放、左键拖动平移，区块按需异步生成。</summary>
public sealed class TerrainMapControl : Control
{
    private const double MinScale = 1.0;
    private const double MaxScale = 64.0;
    private const int MaxPendingRequests = 12;

    private readonly ConcurrentDictionary<(int X, int Y), TerrainTile> _tiles = new();
    private ConcurrentDictionary<(int X, int Y), byte> _pending = new();
    private ConcurrentDictionary<(int X, int Y), byte> _failed = new();

    private TerrainWorld? _world;
    private CancellationTokenSource? _session;
    private SemaphoreSlim? _gate;
    private int _chunkSize = 64;
    private int _defaultCenter = 64;
    private int _verticalChunkCount;

    // 视口中心对应的全局采样坐标，以及每个采样占用的屏幕像素数。
    private double _centerX = 64;
    private double _centerY = 64;
    private double _scale = 6;
    private Point _dragOrigin;
    private bool _dragging;
    private Point? _mousePosition;

    public TerrainMapControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Color.FromArgb(16, 18, 22);
    }

    public event Action<string>? StatusChanged;

    public int Seed { get; private set; }

    public void LoadWorld(int seed)
    {
        Seed = seed;
        _session?.Cancel();
        var oldTiles = _tiles.Values.ToArray();
        _tiles.Clear();
        _pending = new ConcurrentDictionary<(int X, int Y), byte>();
        _failed = new ConcurrentDictionary<(int X, int Y), byte>();
        foreach (var tile in oldTiles) tile.Dispose();
        _world?.Dispose();

        var settings = new WorldSettings { Seed = seed };
        _world = TerrainWorld.Create(settings);
        _chunkSize = settings.ChunkSize;
        _verticalChunkCount = _world.Definition.VerticalChunkCount;
        _defaultCenter = _world.Definition.RegionSize / 2;
        _gate = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount / 2));
        _session = new CancellationTokenSource();

        ResetView();
        UpdateStatus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session?.Cancel();
            _world?.Dispose();
            foreach (var tile in _tiles.Values) tile.Dispose();
            _tiles.Clear();
        }

        base.Dispose(disposing);
    }

    public void ResetView()
    {
        _centerX = _defaultCenter;
        _centerY = _defaultCenter;
        _scale = 6;
        Invalidate();
        UpdateStatus();
    }

    public void ZoomBy(double factor) => ZoomAt(new Point(Width / 2, Height / 2), factor);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var world = _world;
        var session = _session;
        if (world is null || session is null) return;
        var cancellationToken = session.Token;

        var size = _chunkSize;
        var (left, top) = ScreenToSample(0, 0);
        var (right, bottom) = ScreenToSample(Width, Height);
        var tileX0 = (int)Math.Floor(left / size);
        var tileX1 = (int)Math.Floor(right / size);
        var tileY0 = (int)Math.Floor(top / size);
        var tileY1 = (int)Math.Floor(bottom / size);

        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var missing = new List<(int X, int Y)>();
        for (var ty = tileY0; ty <= tileY1; ty++)
        for (var tx = tileX0; tx <= tileX1; tx++)
        {
            if (_tiles.TryGetValue((tx, ty), out var tile))
            {
                var origin = SampleToScreen(tx * (double)size, ty * (double)size);
                var destLeft = (int)Math.Round(origin.X);
                var destTop = (int)Math.Round(origin.Y);
                var destRight = (int)Math.Round(origin.X + size * _scale);
                var destBottom = (int)Math.Round(origin.Y + size * _scale);
                g.DrawImage(tile.Bitmap, new Rectangle(destLeft, destTop, destRight - destLeft, destBottom - destTop),
                    0, 0, size, size, GraphicsUnit.Pixel);
            }
            else if (!_pending.ContainsKey((tx, ty)) && !_failed.ContainsKey((tx, ty)))
            {
                missing.Add((tx, ty));
            }
        }

        if (missing.Count > 0)
        {
            var budget = MaxPendingRequests - _pending.Count;
            if (budget > 0)
            {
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
                    RequestTile(world, cancellationToken, missing[i].X, missing[i].Y);
            }
        }
    }

    private void RequestTile(TerrainWorld world, CancellationToken cancellationToken, int chunkX, int chunkY)
    {
        var pending = _pending;
        var failed = _failed;
        if (!pending.TryAdd((chunkX, chunkY), 0)) return;
        var gate = _gate!;
        _ = Task.Run(async () =>
        {
            try
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                TerrainTile tile;
                try
                {
                    tile = await TerrainTileBuilder.BuildAsync(world, chunkX, chunkY, cancellationToken)
                        .ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    tile.Dispose();
                    return;
                }

                _tiles[(chunkX, chunkY)] = tile;
                pending.TryRemove((chunkX, chunkY), out _);
                if (cancellationToken.IsCancellationRequested)
                {
                    // 生成完成时世界已被替换：丢弃结果，避免旧瓦片留在新会话中。
                    if (_tiles.TryRemove(new KeyValuePair<(int X, int Y), TerrainTile>((chunkX, chunkY), tile)))
                        tile.Dispose();
                    return;
                }

                if (IsHandleCreated)
                    BeginInvoke(() =>
                    {
                        if (cancellationToken.IsCancellationRequested) return;
                        Invalidate();
                        UpdateStatus();
                    });
            }
            catch (Exception exception)
            {
                pending.TryRemove((chunkX, chunkY), out _);
                if (cancellationToken.IsCancellationRequested) return;
                failed[(chunkX, chunkY)] = 0;
                System.Diagnostics.Debug.WriteLine($"Tile ({chunkX}, {chunkY}) failed: {exception}");
                if (IsHandleCreated)
                    BeginInvoke(() =>
                    {
                        if (!cancellationToken.IsCancellationRequested) UpdateStatus();
                    });
            }
        }, CancellationToken.None);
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
        _scale = Math.Clamp(_scale * factor, MinScale, MaxScale);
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
        var world = _world;
        if (world is null) return;
        var settings = world.Definition.Settings;
        var size = _chunkSize;

        var parts = new List<string>();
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
            parts.Add($"世界 ({globalX * settings.HorizontalVoxelSizeMeters / 1000.0:0.00}, {globalY * settings.HorizontalVoxelSizeMeters / 1000.0:0.00}) km");
            parts.Add($"区块 ({tileX}, {tileY}) 局部 ({localX}, {localY})");

            if (_tiles.TryGetValue((tileX, tileY), out var tile))
            {
                var index = localX + localY * size;
                var materialId = tile.TopMaterialIds[index];
                if (materialId == VoxelMaterials.Air)
                {
                    parts.Add("无地形");
                }
                else
                {
                    parts.Add($"材料 {MaterialPalette.Default.Get(materialId).Name}");
                    var elevation = tile.GroundElevationMeters[index];
                    parts.Add(float.IsNaN(elevation) ? "高程 —" : $"高程 {elevation:0} m");
                    var depth = tile.WaterDepthMeters[index];
                    if (depth > 0) parts.Add($"水深 {depth:0} m");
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
            parts.Add("移动鼠标查看地形 · 滚轮缩放 · 左键拖动平移 · Home 重置视图");
        }

        parts.Add($"缩放 {_scale:0.##} px/体素");
        parts.Add($"已加载 {_tiles.Count} 块 · 生成中 {_pending.Count}");
        if (!_failed.IsEmpty) parts.Add($"失败 {_failed.Count} 块");
        StatusChanged?.Invoke(string.Join("  |  ", parts));
    }
}
