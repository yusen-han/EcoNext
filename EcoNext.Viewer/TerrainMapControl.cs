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
    private const int MaxPendingRequests = 12;
    private const int MaxOverviewCells = 80000;
    private const int VectorSpacing = 56;

    private readonly ConcurrentDictionary<(int X, int Y), TerrainTile> _tiles = new();
    private ConcurrentDictionary<(int X, int Y), byte> _pending = new();
    private ConcurrentDictionary<(int X, int Y), byte> _failed = new();

    private TerrainWorld? _world;
    private CancellationTokenSource? _session;
    private CancellationTokenSource? _layerSession;
    private SemaphoreSlim? _gate;
    private int _chunkSize = 64;
    private int _defaultCenter = 64;

    private MapLayer _layer = MapLayer.SurfaceMaterial;
    private OverviewImage? _overview;
    private (MapLayer Layer, int X0, int Y0, int Cols, int Rows)? _overviewKey;
    private CancellationTokenSource? _overviewCts;

    // 视口中心对应的全局采样坐标，以及每个采样占用的屏幕像素数。
    private double _centerX = 64;
    private double _centerY = 64;
    private double _scale = 6;
    private double _sectionHeightMeters = 4096;
    private double _densityMinZ = -200;
    private double _densityMaxZ = 100;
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

    /// <summary>当前世界实际使用的统一体素尺寸（米）。</summary>
    public double VoxelSizeMeters { get; private set; } = 16;

    /// <summary>当前世界实例，供 3D 视图共享使用。</summary>
    internal TerrainWorld? World => _world;

    internal double CenterSampleX => _centerX;
    internal double CenterSampleY => _centerY;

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

    public void LoadWorld(int seed, double voxelSizeMeters = 16)
    {
        Seed = seed;
        _session?.Cancel();
        _layerSession?.Cancel();
        _overviewCts?.Cancel();
        var oldTiles = _tiles.Values.ToArray();
        _tiles.Clear();
        _pending = new ConcurrentDictionary<(int X, int Y), byte>();
        _failed = new ConcurrentDictionary<(int X, int Y), byte>();
        foreach (var tile in oldTiles) tile.Dispose();
        _overview?.Dispose();
        _overview = null;
        _overviewKey = null;
        _world?.Dispose();

        var settings = new WorldSettings { Seed = seed, VoxelSizeMeters = voxelSizeMeters };
        _world = TerrainWorld.Create(settings);
        VoxelSizeMeters = _world.Definition.VoxelSizeMeters;
        _chunkSize = _world.Definition.SamplesPerChunk;
        _defaultCenter = (int)Math.Round(_world.Definition.RegionPhysicalSizeMeters * 0.5 / VoxelSizeMeters);
        _gate = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount / 2));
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
            _world?.Dispose();
            foreach (var tile in _tiles.Values) tile.Dispose();
            _tiles.Clear();
            _overview?.Dispose();
            _overview = null;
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
        _pending = new ConcurrentDictionary<(int X, int Y), byte>();
        _failed = new ConcurrentDictionary<(int X, int Y), byte>();
        foreach (var tile in oldTiles) tile.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var world = _world;
        var layerSession = _layerSession;
        if (world is null || layerSession is null) return;
        var cancellationToken = layerSession.Token;

        var size = _chunkSize;
        var (left, top) = ScreenToSample(0, 0);
        var (right, bottom) = ScreenToSample(Width, Height);
        var tileX0 = (int)Math.Floor(left / size);
        var tileX1 = (int)Math.Floor(right / size);
        var tileY0 = (int)Math.Floor(top / size);
        var tileY1 = (int)Math.Floor(bottom / size);

        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        if (_scale < (0.5 * ReferenceVoxelSizeMeters / VoxelSizeMeters))
            PaintOverview(g, world, cancellationToken, tileX0, tileX1, tileY0, tileY1);
        else
            PaintTiles(g, world, cancellationToken, tileX0, tileX1, tileY0, tileY1);

        if (MapLayers.IsVector(_layer)) DrawVectors(g, world);
    }

    private void PaintTiles(Graphics g, TerrainWorld world, CancellationToken cancellationToken,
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
                g.DrawImage(tile.Bitmap, new Rectangle(destLeft, destTop, destRight - destLeft, destBottom - destTop),
                    0, 0, tile.Bitmap.Width, tile.Bitmap.Height, GraphicsUnit.Pixel);
            }
            else if (!_pending.ContainsKey((tx, ty)) && !_failed.ContainsKey((tx, ty)))
            {
                missing.Add((tx, ty));
            }
        }

        if (missing.Count == 0) return;
        var budget = MaxPendingRequests - _pending.Count;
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

    private void PaintOverview(Graphics g, TerrainWorld world, CancellationToken cancellationToken,
        int tileX0, int tileX1, int tileY0, int tileY1)
    {
        var size = _chunkSize;
        var layer = _layer;
        var cols = tileX1 - tileX0 + 1;
        var rows = tileY1 - tileY0 + 1;

        if (_overview is { } existing && existing.Layer == layer)
        {
            var origin = SampleToScreen(existing.CellX0 * (double)size, existing.CellY0 * (double)size);
            var destLeft = (int)Math.Round(origin.X);
            var destTop = (int)Math.Round(origin.Y);
            var destRight = (int)Math.Round(origin.X + existing.Cols * size * _scale);
            var destBottom = (int)Math.Round(origin.Y + existing.Rows * size * _scale);
            g.DrawImage(existing.Bitmap, new Rectangle(destLeft, destTop, destRight - destLeft, destBottom - destTop),
                0, 0, existing.Cols, existing.Rows, GraphicsUnit.Pixel);
            if (tileX0 >= existing.CellX0 && tileY0 >= existing.CellY0 &&
                tileX1 < existing.CellX0 + existing.Cols && tileY1 < existing.CellY0 + existing.Rows)
                return;
        }

        var pad = 2;
        var x0 = tileX0 - pad;
        var y0 = tileY0 - pad;
        var requestCols = cols + pad * 2;
        var requestRows = rows + pad * 2;
        if (requestCols * requestRows > MaxOverviewCells) return;
        var key = (layer, x0, y0, requestCols, requestRows);
        if (_overviewKey == key) return;
        _overviewKey = key;
        _overviewCts?.Cancel();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _overviewCts = cts;
        var token = cts.Token;
        _ = Task.Run(() => RenderOverview(world, layer, x0, y0, requestCols, requestRows, size, token), CancellationToken.None);
    }

    private void RenderOverview(TerrainWorld world, MapLayer layer, int cellX0, int cellY0, int cols, int rows,
        int cellSize, CancellationToken token)
    {
        try
        {
            var definition = world.Definition;
            var pixels = new int[cols * rows];
            for (var j = 0; j < rows; j++)
            {
                token.ThrowIfCancellationRequested();
                var worldY = definition.GetWorldY((long)(cellY0 + j) * cellSize + cellSize / 2);
                for (var i = 0; i < cols; i++)
                {
                    var worldX = definition.GetWorldX((long)(cellX0 + i) * cellSize + cellSize / 2);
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

                    _overview?.Dispose();
                    _overview = new OverviewImage(layer, cellX0, cellY0, cols, rows, bitmap);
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

    private void RequestTile(TerrainWorld world, MapLayer layer, CancellationToken cancellationToken,
        int chunkX, int chunkY)
    {
        var tiles = _tiles;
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
                    tile = await TerrainTileBuilder.BuildAsync(world, layer, chunkX, chunkY,
                        _sectionHeightMeters, _densityMinZ, _densityMaxZ, cancellationToken)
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

                tiles[(chunkX, chunkY)] = tile;
                pending.TryRemove((chunkX, chunkY), out _);
                if (cancellationToken.IsCancellationRequested)
                {
                    if (tiles.TryRemove(new KeyValuePair<(int X, int Y), TerrainTile>((chunkX, chunkY), tile)))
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
                Debug.WriteLine($"Tile ({chunkX}, {chunkY}) failed: {exception}");
                if (IsHandleCreated)
                    BeginInvoke(() =>
                    {
                        if (!cancellationToken.IsCancellationRequested) UpdateStatus();
                    });
            }
        }, CancellationToken.None);
    }

    private void DrawVectors(Graphics g, TerrainWorld world)
    {
        var layer = _layer;
        var scaleRef = layer == MapLayer.Wind ? 12.0 : 0.8;
        using var pen = new Pen(Color.FromArgb(215, 255, 255, 255), 1.6f) { EndCap = LineCap.Round };
        for (var screenY = VectorSpacing / 2; screenY < Height; screenY += VectorSpacing)
        for (var screenX = VectorSpacing / 2; screenX < Width; screenX += VectorSpacing)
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
            g.DrawLine(pen, x1, y1, x2, y2);
            var head = 5.0;
            var ux = dx / length;
            var uy = dy / length;
            g.DrawLine(pen, (float)x2, (float)y2, (float)(x2 - ux * head - uy * head * 0.6), (float)(y2 - uy * head + ux * head * 0.6));
            g.DrawLine(pen, (float)x2, (float)y2, (float)(x2 - ux * head + uy * head * 0.6), (float)(y2 - uy * head - ux * head * 0.6));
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
        public OverviewImage(MapLayer layer, int cellX0, int cellY0, int cols, int rows, Bitmap bitmap)
        {
            Layer = layer;
            CellX0 = cellX0;
            CellY0 = cellY0;
            Cols = cols;
            Rows = rows;
            Bitmap = bitmap;
        }

        public MapLayer Layer { get; }
        public int CellX0 { get; }
        public int CellY0 { get; }
        public int Cols { get; }
        public int Rows { get; }
        public Bitmap Bitmap { get; }
        public void Dispose() => Bitmap.Dispose();
    }
}
