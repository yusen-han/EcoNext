using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Direct2D;
using Silk.NET.DXGI;
using Silk.NET.Maths;

namespace EcoNext.Viewer;

internal enum D2DStroke
{
    Solid,
    Dot,
    Dash
}

/// <summary>
/// Direct2D 渲染表面：屏幕绘制使用 HWND RenderTarget，PNG 导出使用内存 DC RenderTarget。
/// 封装 COM 资源生命周期、文字布局（DirectWrite）、位图上传缓存与绘图状态。
/// </summary>
internal sealed unsafe class D2DSurface : IDisposable
{
    private static readonly object InitLock = new();
    private static bool _initialized;
    private static ID2D1Factory* _factory;
    private static Silk.NET.DirectWrite.IDWriteFactory* _writeFactory;
    private static ID2D1StrokeStyle* _dotStyle;
    private static ID2D1StrokeStyle* _dashStyle;
    private static readonly Dictionary<(float Size, bool Bold), nint> TextFormats = new();

    private ID2D1RenderTarget* _target;
    private ID2D1HwndRenderTarget* _hwnd;
    private ID2D1DCRenderTarget* _dc;
    private ID2D1SolidColorBrush* _brush;
    private readonly Dictionary<Bitmap, nint> _bitmaps = new();
    private bool _disposed;

    private D2DSurface(ID2D1RenderTarget* target)
    {
        _target = target;
    }

    /// <summary>创建绑定到窗口句柄的 Direct2D 硬件渲染目标。</summary>
    public static D2DSurface? TryCreateHwnd(IntPtr hwnd, int width, int height)
    {
        if (hwnd == IntPtr.Zero) return null;
        EnsureInitialized();
        if (_factory == null) return null;
        var props = new RenderTargetProperties(
            RenderTargetType.Default,
            new Silk.NET.Direct2D.PixelFormat(Format.FormatB8G8R8A8Unorm, Silk.NET.Direct2D.AlphaMode.Ignore),
            96f, 96f, RenderTargetUsage.None, FeatureLevel.LevelDefault);
        var hwndProps = new HwndRenderTargetProperties(
            hwnd,
            new Vector2D<uint>((uint)Math.Max(1, width), (uint)Math.Max(1, height)),
            PresentOptions.None);
        ID2D1HwndRenderTarget* target = null;
        var hr = _factory->CreateHwndRenderTarget(&props, &hwndProps, &target);
        if (hr < 0 || target == null) return null;
        return new D2DSurface((ID2D1RenderTarget*)target) { _hwnd = target };
    }

    /// <summary>创建绑定到 GDI 设备上下文的内存渲染目标（用于离屏渲染与 PNG 导出）。</summary>
    public static D2DSurface? TryCreateDc(IntPtr hdc, int width, int height)
    {
        if (hdc == IntPtr.Zero) return null;
        EnsureInitialized();
        if (_factory == null) return null;
        var props = new RenderTargetProperties(
            RenderTargetType.Default,
            new Silk.NET.Direct2D.PixelFormat(Format.FormatB8G8R8A8Unorm, Silk.NET.Direct2D.AlphaMode.Ignore),
            96f, 96f, RenderTargetUsage.None, FeatureLevel.LevelDefault);
        ID2D1DCRenderTarget* target = null;
        var hr = _factory->CreateDCRenderTarget(&props, &target);
        if (hr < 0 || target == null) return null;
        var rect = new Box2D<int>(0, 0, Math.Max(1, width), Math.Max(1, height));
        hr = target->BindDC(hdc, &rect);
        if (hr < 0)
        {
            target->Release();
            return null;
        }

        return new D2DSurface((ID2D1RenderTarget*)target) { _dc = target };
    }

    private static void EnsureInitialized()
    {
        if (_initialized) return;
        lock (InitLock)
        {
            if (_initialized) return;
            try
            {
                var api = D2D.GetApi();
                var factoryGuid = ID2D1Factory.Guid;
                ID2D1Factory* factory = null;
                var hr = api.D2D1CreateFactory(
                    Silk.NET.Direct2D.FactoryType.SingleThreaded, &factoryGuid, null, (void**)&factory);
                if (hr < 0 || factory == null)
                {
                    _initialized = true;
                    return;
                }

                _factory = factory;

                var writeApi = Silk.NET.DirectWrite.DWrite.GetApi();
                var writeGuid = Silk.NET.DirectWrite.IDWriteFactory.Guid;
                IUnknown* writeUnknown = null;
                hr = writeApi.DWriteCreateFactory(
                    Silk.NET.DirectWrite.FactoryType.Shared, &writeGuid, &writeUnknown);
                if (hr >= 0 && writeUnknown != null)
                    _writeFactory = (Silk.NET.DirectWrite.IDWriteFactory*)writeUnknown;

                var dotProps = new StrokeStyleProperties(
                    null, null, null, null, null, Silk.NET.Direct2D.DashStyle.Dot, null);
                ID2D1StrokeStyle* dot = null;
                if (factory->CreateStrokeStyle(&dotProps, null, 0, &dot) >= 0) _dotStyle = dot;
                var dashProps = new StrokeStyleProperties(
                    null, null, null, null, null, Silk.NET.Direct2D.DashStyle.Dash, null);
                ID2D1StrokeStyle* dash = null;
                if (factory->CreateStrokeStyle(&dashProps, null, 0, &dash) >= 0) _dashStyle = dash;
            }
            catch
            {
                // Direct2D 不可用时由调用方回退。
            }
            finally
            {
                _initialized = true;
            }
        }
    }

    public void Resize(int width, int height)
    {
        if (_disposed || _hwnd == null) return;
        var size = new Vector2D<uint>((uint)Math.Max(1, width), (uint)Math.Max(1, height));
        _hwnd->Resize(&size);
    }

    public void BeginDraw()
    {
        if (_disposed || _target == null) return;
        _target->BeginDraw();
        _target->SetAntialiasMode(Silk.NET.Direct2D.AntialiasMode.PerPrimitive);
        _target->SetTextAntialiasMode(Silk.NET.Direct2D.TextAntialiasMode.Grayscale);
    }

    /// <summary>结束绘制并提交；返回 false 表示渲染目标失效需要重建。</summary>
    public bool EndDraw()
    {
        if (_disposed || _target == null) return false;
        var hr = _target->EndDraw(null, null);
        if (hr >= 0) return true;
        // 0x8899000C = D2DERR_RECREATE_TARGET
        return false;
    }

    public void Clear(Color color)
    {
        if (_disposed || _target == null) return;
        var value = ToColor(color);
        _target->Clear(&value);
    }

    public void FillRectangle(float x, float y, float width, float height, Color color)
    {
        if (_disposed || _target == null || width <= 0 || height <= 0) return;
        SetBrushColor(color);
        if (_brush == null) return;
        var box = new Box2D<float>(x, y, x + width, y + height);
        _target->FillRectangle(&box, (ID2D1Brush*)_brush);
    }

    public void FillVerticalGradient(float x, float y, float width, float height, Color top, Color bottom)
    {
        if (_disposed || _target == null || width <= 0 || height <= 0) return;
        GradientStop* stops = stackalloc GradientStop[2];
        stops[0].Position = 0f;
        stops[0].Color = ToColor(top);
        stops[1].Position = 1f;
        stops[1].Color = ToColor(bottom);
        ID2D1GradientStopCollection* collection = null;
        if (_target->CreateGradientStopCollection(
                stops, 2, Gamma.Gamma22, ExtendMode.Clamp, &collection) < 0 || collection == null)
            return;
        var props = new LinearGradientBrushProperties(
            new Vector2D<float>(x, y), new Vector2D<float>(x, y + height));
        ID2D1LinearGradientBrush* brush = null;
        if (_target->CreateLinearGradientBrush(&props, null, collection, &brush) >= 0 && brush != null)
        {
            var box = new Box2D<float>(x, y, x + width, y + height);
            _target->FillRectangle(&box, (ID2D1Brush*)brush);
            brush->Release();
        }

        collection->Release();
    }

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float width,
        D2DStroke stroke = D2DStroke.Solid)
    {
        if (_disposed || _target == null) return;
        SetBrushColor(color);
        if (_brush == null) return;
        _target->DrawLine(
            new Vector2D<float>(x1, y1), new Vector2D<float>(x2, y2),
            (ID2D1Brush*)_brush, width, GetStrokeStyle(stroke));
    }

    public void DrawRectangle(float x, float y, float width, float height, Color color, float strokeWidth,
        D2DStroke stroke = D2DStroke.Solid)
    {
        if (_disposed || _target == null) return;
        SetBrushColor(color);
        if (_brush == null) return;
        var box = new Box2D<float>(x, y, x + width, y + height);
        _target->DrawRectangle(&box, (ID2D1Brush*)_brush, strokeWidth, GetStrokeStyle(stroke));
    }

    public void DrawBitmap(Bitmap bitmap, float x, float y, float width, float height, bool nearestNeighbor = true)
    {
        if (_disposed || _target == null || width <= 0 || height <= 0) return;
        var d2dBitmap = GetBitmap(bitmap);
        if (d2dBitmap == null) return;
        var dest = new Box2D<float>(x, y, x + width, y + height);
        var interpolation = nearestNeighbor
            ? Silk.NET.Direct2D.BitmapInterpolationMode.NearestNeighbor
            : Silk.NET.Direct2D.BitmapInterpolationMode.Linear;
        _target->DrawBitmap(
            (ID2D1Bitmap*)d2dBitmap, &dest, 1f, interpolation, null);
    }

    public void DrawText(string text, float x, float y, Color color, float fontSize = 12f, bool bold = false)
    {
        if (_disposed || _target == null || string.IsNullOrEmpty(text)) return;
        var format = GetTextFormat(fontSize, bold);
        if (format == null) return;
        SetBrushColor(color);
        if (_brush == null) return;
        fixed (char* chars = text)
        {
            Silk.NET.DirectWrite.IDWriteTextLayout* layout = null;
            if (_writeFactory->CreateTextLayout(
                    chars, (uint)text.Length, format, 100000f, 100000f, &layout) < 0 || layout == null)
                return;
            _target->DrawTextLayout(
                new Vector2D<float>(x, y), (Silk.NET.Direct2D.IDWriteTextLayout*)layout, (ID2D1Brush*)_brush,
                Silk.NET.Direct2D.DrawTextOptions.None);
            layout->Release();
        }
    }

    public SizeF MeasureText(string text, float fontSize = 12f, bool bold = false)
    {
        if (string.IsNullOrEmpty(text)) return SizeF.Empty;
        var format = GetTextFormat(fontSize, bold);
        if (format == null) return SizeF.Empty;
        fixed (char* chars = text)
        {
            Silk.NET.DirectWrite.IDWriteTextLayout* layout = null;
            if (_writeFactory->CreateTextLayout(
                    chars, (uint)text.Length, format, 100000f, 100000f, &layout) < 0 || layout == null)
                return SizeF.Empty;
            var metrics = default(Silk.NET.DirectWrite.TextMetrics);
            layout->GetMetrics(&metrics);
            layout->Release();
            return new SizeF(metrics.Width, metrics.Height);
        }
    }

    public void ReleaseBitmap(Bitmap bitmap)
    {
        if (!_bitmaps.Remove(bitmap, out var pointer)) return;
        ((ID2D1Bitmap*)pointer)->Release();
    }

    public void ClearBitmapCache()
    {
        foreach (var pointer in _bitmaps.Values)
            ((ID2D1Bitmap*)pointer)->Release();
        _bitmaps.Clear();
    }

    private void SetBrushColor(Color color)
    {
        var value = ToColor(color);
        if (_brush != null)
        {
            _brush->SetColor(&value);
            return;
        }

        ID2D1SolidColorBrush* brush = null;
        if (_target->CreateSolidColorBrush(&value, null, &brush) >= 0)
            _brush = brush;
    }

    private ID2D1Bitmap* GetBitmap(Bitmap bitmap)
    {
        if (_bitmaps.TryGetValue(bitmap, out var existing)) return (ID2D1Bitmap*)existing;
        if (bitmap.Width <= 0 || bitmap.Height <= 0) return null;
        var width = bitmap.Width;
        var height = bitmap.Height;
        var rect = new System.Drawing.Rectangle(0, 0, width, height);
        var rowBytes = width * 4;
        var buffer = new byte[rowBytes * height];
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, bitmap.PixelFormat);
        ID2D1Bitmap* created = null;
        try
        {
            var stride = data.Stride;
            var basePtr = (byte*)data.Scan0;
            for (var y = 0; y < height; y++)
                Marshal.Copy((IntPtr)(basePtr + (long)y * stride), buffer, y * rowBytes, rowBytes);

            // GDI+ 32bppRgb 的 alpha 字节为 0，上传前统一置为不透明，避免 Direct2D 按预乘 alpha 丢弃像素。
            for (var i = 3; i < buffer.Length; i += 4) buffer[i] = 255;
            fixed (byte* pixels = buffer)
            {
                var props = new BitmapProperties(
                    new Silk.NET.Direct2D.PixelFormat(Format.FormatB8G8R8A8Unorm,
                        Silk.NET.Direct2D.AlphaMode.Premultiplied), 96f, 96f);
                var size = new Vector2D<uint>((uint)width, (uint)height);
                if (_target->CreateBitmap(size, pixels, (uint)rowBytes, &props, &created) < 0)
                    created = null;
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        if (created == null) return null;
        _bitmaps[bitmap] = (nint)created;
        return created;
    }

    private static Silk.NET.DirectWrite.IDWriteTextFormat* GetTextFormat(float fontSize, bool bold)
    {
        if (_writeFactory == null) return null;
        var key = (fontSize, bold);
        if (TextFormats.TryGetValue(key, out var pointer))
            return (Silk.NET.DirectWrite.IDWriteTextFormat*)pointer;
        fixed (char* family = "Microsoft YaHei UI")
        fixed (char* locale = "zh-cn")
        {
            Silk.NET.DirectWrite.IDWriteTextFormat* format = null;
            var weight = bold ? Silk.NET.DirectWrite.FontWeight.Bold : Silk.NET.DirectWrite.FontWeight.Normal;
            var hr = _writeFactory->CreateTextFormat(
                family, null, weight,
                Silk.NET.DirectWrite.FontStyle.Normal, Silk.NET.DirectWrite.FontStretch.Normal,
                fontSize, locale, &format);
            if (hr < 0 || format == null) return null;
            format->SetWordWrapping(Silk.NET.DirectWrite.WordWrapping.NoWrap);
            TextFormats[key] = (nint)format;
            return format;
        }
    }

    private static ID2D1StrokeStyle* GetStrokeStyle(D2DStroke stroke) => stroke switch
    {
        D2DStroke.Dot => _dotStyle,
        D2DStroke.Dash => _dashStyle,
        _ => null
    };

    private static D3Dcolorvalue ToColor(Color color) => new(
        color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearBitmapCache();
        if (_brush != null)
        {
            _brush->Release();
            _brush = null;
        }

        if (_hwnd != null)
        {
            _hwnd->Release();
            _hwnd = null;
        }

        if (_dc != null)
        {
            _dc->Release();
            _dc = null;
        }

        _target = null;
    }
}
