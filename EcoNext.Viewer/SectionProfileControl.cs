using EcoNext.Ecology;

namespace EcoNext.Viewer;

/// <summary>
/// 垂直剖面视图：沿地图中心的纬线截取一条东西向剖面，使用 Direct2D 绘制基岩/地层、土壤层、
/// 地下水位、地表水体、植被冠层与根系分布，鼠标悬停显示列属性。
/// </summary>
public sealed class SectionProfileControl : Control
{
    private const int LeftMargin = 62;
    private const int RightMargin = 12;
    private const int TopMargin = 24;
    private const int BottomMargin = 10;
    private const int MaxColumns = 360;

    private TerrainMapControl? _map;
    private Point? _mouse;
    private D2DSurface? _surface;
    private int _surfaceWidth;
    private int _surfaceHeight;

    public SectionProfileControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = Color.FromArgb(18, 21, 26);
    }

    public event Action<string>? HoverInfoChanged;

    public void Bind(TerrainMapControl? map)
    {
        _map = map;
        Invalidate();
    }

    private readonly record struct Column(
        double SampleX, double WorldX,
        RegionSample Terrain, VegetationSample Vegetation);

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _surface?.Dispose();
        _surface = null;
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _surface?.Dispose();
            _surface = null;
        }

        base.Dispose(disposing);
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

    /// <summary>将当前剖面视图渲染到与控件等大的位图。</summary>
    public Bitmap RenderToBitmap()
    {
        var width = Math.Max(1, ClientSize.Width);
        var height = Math.Max(1, ClientSize.Height);
        var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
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

    private void PaintSurface(D2DSurface surface, int width, int height)
    {
        surface.Clear(BackColor);
        var map = _map;
        var world = map?.World;
        if (map is null || world is null)
        {
            const string idle = "无剖面数据";
            var size = surface.MeasureText(idle, 12f);
            surface.DrawText(idle, (width - size.Width) * 0.5f, (height - size.Height) * 0.5f,
                Color.FromArgb(170, 180, 192), 12f);
            return;
        }

        var plotLeft = LeftMargin;
        var plotRight = Math.Max(plotLeft + 1, width - RightMargin);
        var plotTop = TopMargin;
        var plotBottom = Math.Max(plotTop + 1, height - BottomMargin);
        var plotWidth = plotRight - plotLeft;
        var plotHeight = plotBottom - plotTop;
        if (plotWidth < 8 || plotHeight < 8) return;

        var voxel = world.Definition.VoxelSizeMeters;
        var centerWorldX = map.CenterSampleX * voxel;
        var centerWorldY = map.CenterSampleY * voxel;
        // 剖面沿 X 轴居中截取，水平窗宽不超过一个模拟区（避免缩远时一次性求解过多区域）。
        var visibleSpan = plotWidth / Math.Max(1e-6, map.PixelsPerSample) * voxel;
        var span = Math.Min(visibleSpan, world.Definition.Settings.RegionSizeMeters);
        var windowLeft = centerWorldX - span * 0.5;
        var stride = Math.Max(1, (int)Math.Ceiling(plotWidth / (double)MaxColumns));
        var columnCount = (plotWidth + stride - 1) / stride;
        var columns = new Column[columnCount];
        var centerY = map.CenterSampleY;
        var sampleY = Math.Round(centerY);

        double minY = double.MaxValue, maxY = double.MinValue;
        for (var c = 0; c < columnCount; c++)
        {
            var pixelX = plotLeft + c * stride + stride * 0.5;
            var worldX = windowLeft + (pixelX - plotLeft) / plotWidth * span;
            var sampleX = worldX / voxel;
            var terrain = world.Sampler.Sample(sampleX, sampleY);
            var worldYPosition = sampleY * voxel;
            var vegetation = world.Vegetation is null
                ? VegetationSample.Empty
                : world.SampleVegetation(worldX, worldYPosition);
            columns[c] = new Column(sampleX, worldX, terrain, vegetation);

            var columnSurface = terrain.ElevationMeters;
            if (terrain.WaterDepthMeters > 0.01) columnSurface = Math.Max(columnSurface, terrain.WaterSurfaceElevationMeters);
            minY = Math.Min(minY, Math.Min(columnSurface, terrain.WaterTableElevationMeters));
            maxY = Math.Max(maxY, columnSurface);
        }

        var verticalSpan = maxY - minY;
        if (!(verticalSpan > 1e-3)) verticalSpan = 1;
        var padding = verticalSpan * 0.10;
        minY -= padding;
        maxY += padding;
        verticalSpan = maxY - minY;

        float ToY(double elevation) => (float)(plotTop + (maxY - elevation) / verticalSpan * plotHeight);

        // 天空/背景。
        surface.FillVerticalGradient(plotLeft, plotTop, plotWidth, plotHeight,
            Color.FromArgb(52, 68, 92), Color.FromArgb(24, 30, 40));

        // 每列绘制基岩、土壤、地下水、根系与地表水。
        var stripWidth = Math.Min(stride, plotRight - (plotLeft + 0 * stride)) + 0;
        for (var c = 0; c < columnCount; c++)
        {
            var column = columns[c];
            var terrain = column.Terrain;
            var x = plotLeft + c * stride;
            var columnWidth = Math.Min(stride, plotRight - x);
            if (columnWidth <= 0) break;
            stripWidth = columnWidth;

            var columnSurface = terrain.ElevationMeters;
            var surfaceY = ToY(columnSurface);
            var bottomY = plotBottom;

            // 基岩：按深度变暗并按地层坐标叠加层理亮度。
            var material = TerrainTileBuilder.MaterialColor(terrain.BedrockMaterialId);
            var strata = Math.Sin(terrain.StratigraphicCoordinate * 11.0) * 14.0 +
                         Math.Sin(terrain.StratigraphicCoordinate * 3.7 + 1.3) * 10.0;
            var hardness = 0.72 + 0.28 * Math.Clamp(terrain.RockHardness, 0.0, 1.0);
            var baseR = (int)Math.Clamp((material.R * 0.55 + 46) * hardness + strata, 24, 210);
            var baseG = (int)Math.Clamp((material.G * 0.55 + 42) * hardness + strata, 22, 200);
            var baseB = (int)Math.Clamp((material.B * 0.55 + 46) * hardness + strata, 26, 205);
            if (surfaceY < bottomY)
                surface.FillRectangle(x, surfaceY, columnWidth, bottomY - surfaceY, Color.FromArgb(baseR, baseG, baseB));

            // 土壤层。
            var soilDepth = Math.Max(0.0, terrain.SoilDepthMeters);
            if (soilDepth > 0.01)
            {
                var soilBottom = ToY(columnSurface - soilDepth);
                if (soilBottom > surfaceY)
                {
                    var mid = surfaceY + (float)((soilBottom - surfaceY) * 0.45);
                    surface.FillRectangle(x, surfaceY, columnWidth, Math.Max(1f, mid - surfaceY),
                        Color.FromArgb(128, 92, 58));
                    surface.FillRectangle(x, mid, columnWidth, Math.Max(0f, soilBottom - mid),
                        Color.FromArgb(96, 68, 44));
                }
            }

            // 地下水饱和带。
            var waterTableY = ToY(terrain.WaterTableElevationMeters);
            if (waterTableY < bottomY)
                surface.FillRectangle(x, waterTableY, columnWidth, bottomY - waterTableY,
                    Color.FromArgb(76, 70, 140, 210));

            // 根系：深入土壤的细根与地表冠层标记。
            var vegetation = column.Vegetation;
            if (vegetation.TotalCoverage > 0.01 && vegetation.CanopyHeightMeters > 0.01)
            {
                var rootDepth = Math.Clamp(0.15 + vegetation.CanopyHeightMeters * 0.35, 0.15, Math.Max(0.2, soilDepth));
                if (rootDepth > 0.01)
                {
                    var rootBottom = ToY(columnSurface - rootDepth);
                    if (rootBottom > surfaceY)
                        surface.DrawLine(x + columnWidth * 0.5f, surfaceY, x + columnWidth * 0.5f, rootBottom,
                            Color.FromArgb(230, 58, 34, 18), 1f);
                }

                var canopyPixels = Math.Clamp((float)(vegetation.CanopyHeightMeters / verticalSpan * plotHeight * 8.0), 1.5f, 8f);
                var green = (int)Math.Clamp(90 + vegetation.TotalCoverage * 90, 90, 190);
                surface.FillRectangle(x, surfaceY - canopyPixels, columnWidth, canopyPixels,
                    Color.FromArgb(230, 40, green, 52));
            }

            // 地表水体。
            if (terrain.WaterDepthMeters > 0.01)
            {
                var waterY = ToY(terrain.WaterSurfaceElevationMeters);
                if (surfaceY > waterY)
                    surface.FillRectangle(x, waterY, columnWidth, surfaceY - waterY,
                        Color.FromArgb(215, 46, 118, 178));
            }

            surface.DrawLine(x, surfaceY, x + columnWidth, surfaceY, Color.FromArgb(235, 26, 22, 20), 1f);
        }

        // 地下水位线。
        {
            var previous = PointF.Empty;
            var waterTableColor = Color.FromArgb(235, 110, 196, 255);
            for (var c = 0; c < columnCount; c++)
            {
                var x = plotLeft + c * stride + stripWidth * 0.5f;
                var point = new PointF(x, ToY(columns[c].Terrain.WaterTableElevationMeters));
                if (c > 0)
                    surface.DrawLine(previous.X, previous.Y, point.X, point.Y,
                        waterTableColor, 1.6f, D2DStroke.Dash);
                previous = point;
            }
        }

        // 坐标轴：高程刻度。
        var axisColor = Color.FromArgb(120, 150, 165, 180);
        var tickTextColor = Color.FromArgb(205, 214, 224);
        surface.DrawRectangle(plotLeft, plotTop, plotWidth, plotHeight, axisColor, 1f);
        var niceStep = NiceStep(verticalSpan / 4.0);
        var firstTick = Math.Ceiling(minY / niceStep) * niceStep;
        for (var value = firstTick; value <= maxY + 1e-6; value += niceStep)
        {
            var y = ToY(value);
            if (y < plotTop + 8 || y > plotBottom - 4) continue;
            surface.DrawLine(plotLeft - 4, y, plotLeft, y, axisColor, 1f);
            var label = $"{value:0} m";
            var size = surface.MeasureText(label, 10.5f);
            surface.DrawText(label, plotLeft - 6 - size.Width, y - size.Height * 0.5f, tickTextColor, 10.5f);
        }

        // 标题。
        var worldY = centerY * voxel;
        surface.DrawText(
            $"垂直剖面（沿 X 轴 · Y = {worldY / 1000.0:0.00} km · 水平 {span / 1000.0:0.00} km · 纵向 {verticalSpan:0.#} m）",
            plotLeft, 2f, Color.FromArgb(232, 236, 244), 12f, true);

        // 图例。
        DrawLegend(surface, plotRight);

        // 鼠标悬停列信息。
        if (_mouse is { } mouse && mouse.X >= plotLeft && mouse.X < plotRight &&
            mouse.Y >= plotTop && mouse.Y <= plotBottom)
        {
            var index = Math.Clamp((mouse.X - plotLeft) / stride, 0, columnCount - 1);
            var x = plotLeft + index * stride + stripWidth * 0.5f;
            surface.DrawLine(x, plotTop, x, plotBottom, Color.FromArgb(230, 255, 255, 255), 1f, D2DStroke.Dot);
            var column = columns[index];
            var terrain = column.Terrain;
            var vegetation = column.Vegetation;
            var text = $"X={column.WorldX / 1000.0:0.000} km  高程 {terrain.ElevationMeters:0.0} m  " +
                       $"土壤 {terrain.SoilDepthMeters:0.00} m  地下水位 -{Math.Max(0.0, terrain.WaterTableDepthMeters):0.0} m  " +
                       $"含水量 {terrain.SoilMoisture:0.00}";
            if (vegetation.TotalCoverage > 0.005)
                text += $"  植被覆盖 {vegetation.TotalCoverage * 100:0}%  冠层 {vegetation.CanopyHeightMeters:0.0} m  优势种 {vegetation.DominantSpeciesName ?? "—"}";
            var infoSize = surface.MeasureText(text, 10.5f);
            var infoTop = plotBottom - infoSize.Height - 4;
            surface.FillRectangle(plotLeft + 4, infoTop, infoSize.Width + 8, infoSize.Height,
                Color.FromArgb(225, 14, 17, 22));
            surface.DrawText(text, plotLeft + 8, infoTop, tickTextColor, 10.5f);
        }
    }

    private static void DrawLegend(D2DSurface surface, int right)
    {
        (string Label, Color Color)[] entries =
        [
            ("基岩", Color.FromArgb(120, 112, 104)),
            ("土壤", Color.FromArgb(128, 92, 58)),
            ("根系", Color.FromArgb(58, 34, 18)),
            ("地下水", Color.FromArgb(110, 196, 255)),
            ("地表水", Color.FromArgb(46, 118, 178))
        ];
        var textColor = Color.FromArgb(215, 224, 232);
        var swatchPen = Color.FromArgb(160, 180, 190, 200);
        var x = right - 4;
        for (var i = entries.Length - 1; i >= 0; i--)
        {
            var (label, color) = entries[i];
            var textWidth = surface.MeasureText(label, 10.5f).Width;
            x -= (int)textWidth;
            surface.DrawText(label, x, 3f, textColor, 10.5f);
            x -= 14;
            surface.FillRectangle(x, 6, 10, 10, color);
            surface.DrawRectangle(x, 6, 10, 10, swatchPen, 1f);
            x -= 10;
        }
    }

    private static double NiceStep(double raw)
    {
        if (!(raw > 0)) return 1;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var normalized = raw / magnitude;
        var nice = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10;
        return nice * magnitude;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouse = e.Location;
        UpdateHoverInfo(e.Location);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mouse = null;
        HoverInfoChanged?.Invoke(string.Empty);
        Invalidate();
    }

    private void UpdateHoverInfo(Point location)
    {
        var map = _map;
        var world = map?.World;
        if (map is null || world is null) return;
        var plotLeft = LeftMargin;
        var plotRight = Math.Max(plotLeft + 1, ClientSize.Width - RightMargin);
        if (location.X < plotLeft || location.X >= plotRight || location.Y < TopMargin ||
            location.Y > ClientSize.Height - BottomMargin) return;
        var plotWidth = Math.Max(1, plotRight - plotLeft);
        var voxel = world.Definition.VoxelSizeMeters;
        var visibleSpan = plotWidth / Math.Max(1e-6, map.PixelsPerSample) * voxel;
        var span = Math.Min(visibleSpan, world.Definition.Settings.RegionSizeMeters);
        var centerWorldX = map.CenterSampleX * voxel;
        var worldX = centerWorldX - span * 0.5 + (location.X - plotLeft) / (double)plotWidth * span;
        var sampleX = worldX / voxel;
        var sampleY = Math.Round(map.CenterSampleY);
        var terrain = world.Sampler.Sample(sampleX, sampleY);
        var vegetation = world.Vegetation is null
            ? VegetationSample.Empty
            : world.SampleVegetation(sampleX * voxel, sampleY * voxel);
        var info = $"剖面列 X={worldX / 1000.0:0.000} km · 高程 {terrain.ElevationMeters:0.0} m · " +
                   $"土壤 {terrain.SoilDepthMeters:0.00} m · 地下水位 -{Math.Max(0.0, terrain.WaterTableDepthMeters):0.0} m · " +
                   $"含水量 {terrain.SoilMoisture:0.00}";
        if (vegetation.TotalCoverage > 0.005)
            info += $" · 植被覆盖 {vegetation.TotalCoverage * 100:0}% · 冠层 {vegetation.CanopyHeightMeters:0.0} m · 优势种 {vegetation.DominantSpeciesName ?? "—"}";
        HoverInfoChanged?.Invoke(info);
    }
}
