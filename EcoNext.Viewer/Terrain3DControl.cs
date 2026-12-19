using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EcoNext.Viewer;

/// <summary>
/// 透视投影 3D 地形视图：软件光栅化高度场（z-buffer + Gouraud 着色 + 距离雾）。
/// 左键拖动平移相机目标点，右键拖动旋转视角（方位/俯仰），滚轮缩放距离。
/// </summary>
public sealed class Terrain3DControl : Control
{
    private const int GridPoints = 257;
    private const float FovY = 50f * MathF.PI / 180f;
    private const float NearPlane = 0.5f;
    private const float VerticalExaggeration = 1.35f;
    private const int EdgeFadeCells = 10;
    private const double MinDistance = 150;
    private const double MaxDistance = 400000;

    private static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(-0.55f, -0.45f, 0.70f));

    private TerrainWorld? _world;
    private TerrainScene? _scene;
    private CancellationTokenSource? _sceneCts;
    private int _loadGeneration;
    private (int Step, long OriginX, long OriginY)? _pendingKey;

    // 相机状态：目标点（世界米）、球面方位角/俯仰角、到目标点距离。
    private double _targetX;
    private double _targetY;
    private double _targetZ;
    private double _yaw = -0.55;
    private double _pitch = 0.62;
    private double _distance = 10000;

    private Point _lastMouse;
    private bool _panning;
    private bool _orbiting;
    private System.Windows.Forms.Timer? _idleTimer;
    private bool _interacting;

    private Bitmap? _frame;
    private int[]? _pixels;
    private float[]? _vx, _vy, _vz;
    private Tri[]? _tris;
    private int _triCount;

    public Terrain3DControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Color.FromArgb(16, 18, 22);
    }

    public event Action<string>? StatusChanged;

    /// <summary>切换 2D/3D 或重新生成世界后调用，将 3D 视图绑定到指定世界并以给定采样坐标为中心。</summary>
    public void BindWorld(TerrainWorld? world, double centerSampleX, double centerSampleY)
    {
        _sceneCts?.Cancel();
        _pendingKey = null;
        _scene = null;
        _world = world;
        if (world is null)
        {
            Invalidate();
            return;
        }

        var settings = world.Definition.Settings;
        _targetX = centerSampleX * world.Definition.VoxelSizeMeters;
        _targetY = centerSampleY * world.Definition.VoxelSizeMeters;
        _targetZ = 0;
        _distance = 10000;
        _yaw = -0.55;
        _pitch = 0.62;
        EnsureScene();
        UpdateStatus();
        Invalidate();
    }

    public void ResetView()
    {
        if (_world is null) return;
        var settings = _world.Definition.Settings;
        if (_scene is { } s)
        {
            _targetX = (s.WorldX0 + s.WorldX1) * 0.5;
            _targetY = (s.WorldY0 + s.WorldY1) * 0.5;
        }

        _yaw = -0.55;
        _pitch = 0.62;
        _distance = Math.Max(2000, (_scene?.CoverageMeters ?? 8000) * 1.2);
        _targetZ = SceneHeightAt(_targetX, _targetY);
        EnsureScene();
        Invalidate();
        UpdateStatus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sceneCts?.Cancel();
            _idleTimer?.Dispose();
            _frame?.Dispose();
            _frame = null;
        }

        base.Dispose(disposing);
    }

    // ---------------------------------------------------------------- 场景构建

    private void EnsureScene()
    {
        var world = _world;
        if (world is null) return;
        var settings = world.Definition.Settings;
        var hv = world.Definition.VoxelSizeMeters;

        // 网格间距随视距自适应：保证当前视野总被覆盖。
        var desiredCoverage = _distance * 1.5;
        var step = 1;
        while ((GridPoints - 1) * (double)step * hv < desiredCoverage && step < 64) step <<= 1;
        var coverage = (GridPoints - 1) * (double)step * hv;
        var centerSampleX = _targetX / hv;
        var centerSampleY = _targetY / hv;
        var originX = (long)Math.Round(centerSampleX - (GridPoints - 1) * step * 0.5);
        var originY = (long)Math.Round(centerSampleY - (GridPoints - 1) * step * 0.5);

        if (_scene is { } existing && existing.Step == step)
        {
            // 目标点仍在当前场景内部安全区域时无需重建。
            var margin = coverage * 0.28;
            if (_targetX >= existing.WorldX0 + margin && _targetX <= existing.WorldX1 - margin &&
                _targetY >= existing.WorldY0 + margin && _targetY <= existing.WorldY1 - margin)
                return;
        }

        var key = (Step: step, OriginX: originX, OriginY: originY);
        if (_pendingKey == key) return;
        _pendingKey = key;
        _sceneCts?.Cancel();
        var cts = new CancellationTokenSource();
        _sceneCts = cts;
        var token = cts.Token;
        var generation = ++_loadGeneration;
        _ = Task.Run(() => BuildScene(world, originX, originY, step, key, token, generation), CancellationToken.None);
    }

    private void BuildScene(TerrainWorld world, long originX, long originY, int step,
        (int Step, long OriginX, long OriginY) key, CancellationToken token, int generation)
    {
        try
        {
            var settings = world.Definition.Settings;
            var hv = world.Definition.VoxelSizeMeters;
            var cellMeters = step * hv;
            var n = GridPoints;
            var count = n * n;
            var heights = new float[count];
            var water = new float[count];
            var baseColors = new int[count];
            var temperatures = new float[count];
            var precipitations = new float[count];

            Parallel.For(0, n, new ParallelOptions { CancellationToken = token },
                j =>
                {
                    var gy = originY + (long)j * step;
                    for (var i = 0; i < n; i++)
                    {
                        var sample = world.Sampler.Sample(originX + (long)i * step, gy);
                        var index = i + j * n;
                        var depth = sample.WaterDepthMeters > 0.01 ? sample.WaterDepthMeters : 0;
                        water[index] = (float)depth;
                        heights[index] = (float)(depth > 0 ? sample.WaterSurfaceElevationMeters : sample.ElevationMeters);
                        temperatures[index] = (float)sample.TemperatureCelsius;
                        precipitations[index] = (float)sample.PrecipitationMillimetersPerYear;
                    }
                });

            token.ThrowIfCancellationRequested();
            for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                var index = i + j * n;
                var depth = water[index];
                if (depth > 0)
                {
                    // 浅水偏青绿，深水偏深蓝。
                    var t = Math.Clamp(depth / 260f, 0f, 1f);
                    baseColors[index] = Pack(
                        (int)(96 + (14 - 96) * t),
                        (int)(158 + (52 - 158) * t),
                        (int)(192 + (104 - 192) * t));
                    continue;
                }

                var elevation = heights[index];
                var color = MapLayers.Colorize(MapLayer.Elevation, elevation);
                float r = color.R, g = color.G, b = color.B;

                // 气候修正：高寒积雪、干旱沙化。
                var temperature = temperatures[index];
                if (temperature < 0f)
                {
                    var t = Math.Clamp(-temperature / 7f, 0f, 1f) * 0.9f;
                    r += (244 - r) * t;
                    g += (248 - g) * t;
                    b += (255 - b) * t;
                }

                if (elevation > 3f)
                {
                    var aridity = Math.Clamp((260f - precipitations[index]) / 260f, 0f, 1f) * 0.55f;
                    r += (212 - r) * aridity;
                    g += (190 - g) * aridity;
                    b += (138 - b) * aridity;
                }

                baseColors[index] = Pack((int)r, (int)g, (int)b);
            }

            // 逐顶点光照：由高度场差分得到法线，叠加方向光与半球环境光。
            token.ThrowIfCancellationRequested();
            var litColors = new int[count];
            var cellExag = (float)cellMeters;
            for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                var index = i + j * n;
                var color = baseColors[index];
                float brightness;
                if (water[index] > 0)
                {
                    brightness = 0.92f;
                }
                else
                {
                    var left = heights[i > 0 ? index - 1 : index];
                    var right = heights[i < n - 1 ? index + 1 : index];
                    var down = heights[j > 0 ? index - n : index];
                    var up = heights[j < n - 1 ? index + n : index];
                    var dzdx = (right - left) * VerticalExaggeration / (2f * cellExag);
                    var dzdy = (up - down) * VerticalExaggeration / (2f * cellExag);
                    var nx = -dzdx;
                    var ny = -dzdy;
                    var invLength = 1f / MathF.Sqrt(nx * nx + ny * ny + 1f);
                    var lambert = (nx * LightDirection.X + ny * LightDirection.Y + LightDirection.Z) * invLength;
                    brightness = Math.Clamp(0.34f + 0.86f * MathF.Max(0f, lambert), 0.30f, 1.22f);
                }

                var lr = Math.Clamp(((color >> 16) & 255) * brightness, 0, 255);
                var lg = Math.Clamp(((color >> 8) & 255) * brightness, 0, 255);
                var lb = Math.Clamp((color & 255) * brightness, 0, 255);

                // 网格边缘渐隐入天际色，避免高度场边界出现生硬的切边。
                var edgeDistance = Math.Min(Math.Min(i, j), Math.Min(n - 1 - i, n - 1 - j));
                if (edgeDistance < EdgeFadeCells)
                {
                    var fade = (1f - edgeDistance / (float)EdgeFadeCells) * 0.92f;
                    lr += (206 - lr) * fade;
                    lg += (222 - lg) * fade;
                    lb += (240 - lb) * fade;
                }

                litColors[index] = Pack((int)lr, (int)lg, (int)lb);
            }

            token.ThrowIfCancellationRequested();
            var minHeight = float.MaxValue;
            var maxHeight = float.MinValue;
            foreach (var h in heights)
            {
                if (h < minHeight) minHeight = h;
                if (h > maxHeight) maxHeight = h;
            }

            var scene = new TerrainScene
            {
                Step = step,
                N = n,
                CellMeters = cellMeters,
                WorldX0 = originX * hv,
                WorldY0 = originY * hv,
                WorldX1 = (originX + (long)(n - 1) * step) * hv,
                WorldY1 = (originY + (long)(n - 1) * step) * hv,
                Height = heights,
                Colors = litColors,
                MinHeight = minHeight,
                MaxHeight = maxHeight
            };

            if (IsHandleCreated)
                BeginInvoke(() =>
                {
                    if (_pendingKey == key) _pendingKey = null;
                    if (token.IsCancellationRequested || generation != _loadGeneration)
                    {
                        UpdateStatus();
                        return;
                    }

                    _scene = scene;
                    _targetZ = SceneHeightAt(_targetX, _targetY);
                    Invalidate();
                    UpdateStatus();
                });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine($"3D scene failed: {exception}");
            if (IsHandleCreated && generation == _loadGeneration)
                BeginInvoke(() =>
                {
                    if (_pendingKey == key) _pendingKey = null;
                    UpdateStatus();
                });
        }
    }

    private static int Pack(int r, int g, int b) => (r & 255) << 16 | (g & 255) << 8 | (b & 255);

    private float SceneHeightAt(double worldX, double worldY)
    {
        if (_scene is not { } s) return 0;
        var fx = (float)((worldX - s.WorldX0) / s.CellMeters);
        var fy = (float)((worldY - s.WorldY0) / s.CellMeters);
        var i = Math.Clamp((int)MathF.Floor(fx), 0, s.N - 2);
        var j = Math.Clamp((int)MathF.Floor(fy), 0, s.N - 2);
        var tx = Math.Clamp(fx - i, 0f, 1f);
        var ty = Math.Clamp(fy - j, 0f, 1f);
        var h = s.Height;
        var n = s.N;
        var h00 = h[i + j * n];
        var h10 = h[i + 1 + j * n];
        var h01 = h[i + (j + 1) * n];
        var h11 = h[i + 1 + (j + 1) * n];
        return (h00 + (h10 - h00) * tx) + ((h01 + (h11 - h01) * tx) - (h00 + (h10 - h00) * tx)) * ty;
    }

    // ---------------------------------------------------------------- 渲染

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var scene = _scene;
        if (_world is null)
        {
            DrawMessage(g, "正在生成地形…");
            return;
        }

        if (scene is null)
        {
            DrawMessage(g, "正在生成 3D 地形…");
            return;
        }

        var width = ClientSize.Width;
        var height = ClientSize.Height;
        if (width <= 0 || height <= 0) return;

        var scale = _interacting ? 2 : 1;
        if ((long)width * height > 1_600_000) scale = Math.Max(scale, 2);
        var rw = Math.Max(1, width / scale);
        var rh = Math.Max(1, height / scale);

        var pixels = RenderScene(scene, rw, rh);

        if (_frame is null || _frame.Width != rw || _frame.Height != rh)
        {
            _frame?.Dispose();
            _frame = new Bitmap(rw, rh, PixelFormat.Format32bppRgb);
        }

        var data = _frame.LockBits(new Rectangle(0, 0, rw, rh), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            _frame.UnlockBits(data);
        }

        if (scale == 1)
        {
            g.DrawImageUnscaled(_frame, 0, 0);
        }
        else
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(_frame, new Rectangle(0, 0, width, height));
        }
    }

    private void DrawMessage(Graphics g, string text)
    {
        using var brush = new SolidBrush(Color.FromArgb(200, 210, 220));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, Font, brush, new RectangleF(0, 0, Width, Height), format);
    }

    private int[] RenderScene(TerrainScene scene, int width, int height)
    {
        var n = scene.N;
        var count = n * n;
        _vx ??= new float[count];
        _vy ??= new float[count];
        _vz ??= new float[count];
        var vx = _vx;
        var vy = _vy;
        var vz = _vz;
        if (vx.Length < count)
        {
            vx = _vx = new float[count];
            vy = _vy = new float[count];
            vz = _vz = new float[count];
        }

        var tris = _tris;
        if (tris is null || tris.Length < 4 * (n - 1) * (n - 1))
            tris = _tris = new Tri[4 * (n - 1) * (n - 1)];
        _triCount = 0;

        // 相机基向量。
        var cp = (float)Math.Cos(_pitch);
        var sp = (float)Math.Sin(_pitch);
        var cy = (float)Math.Cos(_yaw);
        var sy = (float)Math.Sin(_yaw);
        var eyeX = (float)(_targetX + _distance * cp * cy);
        var eyeY = (float)(_targetY + _distance * cp * sy);
        var eyeZ = (float)(_targetZ + _distance * sp);
        var fx = -cp * cy;
        var fy = -cp * sy;
        var fz = -sp;
        var horizontal = MathF.Sqrt(fx * fx + fy * fy);
        float rx, ry, rz = 0;
        if (horizontal > 1e-5f)
        {
            rx = fy / horizontal;
            ry = -fx / horizontal;
        }
        else
        {
            rx = 1;
            ry = 0;
        }

        var ux = ry * fz - rz * fy;
        var uy = rz * fx - rx * fz;
        var uz = rx * fy - ry * fx;

        var cell = (float)scene.CellMeters;
        var x0 = (float)scene.WorldX0;
        var y0 = (float)scene.WorldY0;
        var heights = scene.Height;
        var colors = scene.Colors;
        for (var j = 0; j < n; j++)
        {
            var wy = y0 + j * cell;
            for (var i = 0; i < n; i++)
            {
                var index = i + j * n;
                var wx = x0 + i * cell;
                var wz = heights[index] * VerticalExaggeration;
                var dx = wx - eyeX;
                var dy = wy - eyeY;
                var dz = wz - eyeZ;
                vx[index] = dx * rx + dy * ry + dz * rz;
                vy[index] = dx * ux + dy * uy + dz * uz;
                vz[index] = dx * fx + dy * fy + dz * fz;
            }
        }

        var k = height * 0.5f / MathF.Tan(FovY * 0.5f);
        var cx = width * 0.5f;
        var cyPix = height * 0.5f;
        var fogNear = (float)_distance * 0.55f;
        var fogFar = (float)_distance * 2.6f;
        var invFog = 1f / MathF.Max(1f, fogFar - fogNear);

        var rState = new RasterState
        {
            Width = width,
            Height = height,
            CenterX = cx,
            CenterY = cyPix,
            K = k,
            FogNear = fogNear,
            InvFogRange = invFog,
            Scene = scene,
            Vx = vx,
            Vy = vy,
            Vz = vz
        };

        for (var j = 0; j < n - 1; j++)
        for (var i = 0; i < n - 1; i++)
        {
            var a = i + j * n;
            var b = a + 1;
            var c = a + n;
            var d = c + 1;
            EmitTriangle(ref rState, a, b, c);
            EmitTriangle(ref rState, b, d, c);
        }

        var triCount = _triCount;
        var pixels = _pixels is { } existing && existing.Length == width * height
            ? existing
            : _pixels = new int[width * height];

        // 按水平条带并行光栅化，每条带独占自己的 z-buffer。
        var bandCount = Math.Clamp(System.Environment.ProcessorCount * 2, 1, Math.Max(1, height / 4));
        var bandRows = (height + bandCount - 1) / bandCount;
        var triArray = tris;
        Parallel.For(0, bandCount, band =>
        {
            var yStart = band * bandRows;
            var yEnd = Math.Min(height, yStart + bandRows);
            if (yStart >= yEnd) return;
            var rows = yEnd - yStart;
            var depth = System.Buffers.ArrayPool<float>.Shared.Rent(width * rows);
            var bandPixels = System.Buffers.ArrayPool<int>.Shared.Rent(width * rows);
            try
            {
                Array.Fill(depth, 0f, 0, width * rows);
                // 天空渐变背景。
                for (var y = yStart; y < yEnd; y++)
                {
                    var t = y / (float)Math.Max(1, height - 1);
                    var sr = (int)(104 + (208 - 104) * t);
                    var sg = (int)(146 + (224 - 146) * t);
                    var sb = (int)(204 + (242 - 204) * t);
                    var sky = (sr << 16) | (sg << 8) | sb;
                    var rowOffset = (y - yStart) * width;
                    Array.Fill(bandPixels, sky, rowOffset, width);
                }

                for (var t = 0; t < triCount; t++)
                {
                    ref readonly var tri = ref triArray[t];
                    if (tri.MaxY < yStart || tri.MinY >= yEnd) continue;
                    RasterizeTriangle(in tri, bandPixels, depth, width, yStart, yEnd, fogNear, invFog);
                }

                Array.Copy(bandPixels, 0, pixels, yStart * width, width * rows);
            }
            finally
            {
                System.Buffers.ArrayPool<float>.Shared.Return(depth);
                System.Buffers.ArrayPool<int>.Shared.Return(bandPixels);
            }
        });

        return pixels;
    }

    private struct RasterState
    {
        public int Width, Height;
        public float CenterX, CenterY, K;
        public float FogNear, InvFogRange;
        public TerrainScene Scene;
        public float[] Vx, Vy, Vz;
    }

    private struct ClipVertex
    {
        public float X, Y, Z, R, G, B;
    }

    private void EmitTriangle(ref RasterState state, int ia, int ib, int ic)
    {
        var vz = state.Vz;
        var z0 = vz[ia];
        var z1 = vz[ib];
        var z2 = vz[ic];
        if (z0 < NearPlane && z1 < NearPlane && z2 < NearPlane) return;

        if (z0 >= NearPlane && z1 >= NearPlane && z2 >= NearPlane)
        {
            EmitProjected(ref state, MakeVertex(state, ia, z0), MakeVertex(state, ib, z1), MakeVertex(state, ic, z2));
            return;
        }

        // 近平面裁剪（Sutherland–Hodgman），最多产生 4 个顶点。
        Span<ClipVertex> poly = stackalloc ClipVertex[4];
        Span<ClipVertex> output = stackalloc ClipVertex[4];
        poly[0] = MakeVertex(state, ia, z0);
        poly[1] = MakeVertex(state, ib, z1);
        poly[2] = MakeVertex(state, ic, z2);
        var polyCount = 3;
        var outCount = 0;
        for (var i = 0; i < polyCount; i++)
        {
            var current = poly[i];
            var next = poly[(i + 1) % polyCount];
            var currentInside = current.Z >= NearPlane;
            var nextInside = next.Z >= NearPlane;
            if (currentInside) output[outCount++] = current;
            if (currentInside != nextInside)
            {
                var t = (NearPlane - current.Z) / (next.Z - current.Z);
                output[outCount++] = new ClipVertex
                {
                    X = current.X + (next.X - current.X) * t,
                    Y = current.Y + (next.Y - current.Y) * t,
                    Z = NearPlane,
                    R = current.R + (next.R - current.R) * t,
                    G = current.G + (next.G - current.G) * t,
                    B = current.B + (next.B - current.B) * t
                };
            }
        }

        for (var i = 1; i + 1 < outCount; i++)
            EmitProjected(ref state, output[0], output[i], output[i + 1]);
    }

    private static ClipVertex MakeVertex(in RasterState state, int index, float viewZ)
    {
        var color = state.Scene.Colors[index];
        return new ClipVertex
        {
            X = state.Vx[index],
            Y = state.Vy[index],
            Z = viewZ,
            R = (color >> 16) & 255,
            G = (color >> 8) & 255,
            B = color & 255
        };
    }

    private void EmitProjected(ref RasterState state, ClipVertex a, ClipVertex b, ClipVertex c)
    {
        var invA = 1f / a.Z;
        var invB = 1f / b.Z;
        var invC = 1f / c.Z;
        var ax = state.CenterX + state.K * a.X * invA;
        var ay = state.CenterY - state.K * a.Y * invA;
        var bx = state.CenterX + state.K * b.X * invB;
        var by = state.CenterY - state.K * b.Y * invB;
        var cx = state.CenterX + state.K * c.X * invC;
        var cy = state.CenterY - state.K * c.Y * invC;

        var area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
        if (MathF.Abs(area) < 1e-6f) return;
        if (area < 0f)
        {
            (bx, cx) = (cx, bx);
            (by, cy) = (cy, by);
            (invB, invC) = (invC, invB);
            (b, c) = (c, b);
            area = -area;
        }

        var minX = (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx)));
        var maxX = (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx)));
        var minY = (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy)));
        var maxY = (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy)));
        if (maxX < 0 || minX >= state.Width || maxY < 0 || minY >= state.Height) return;
        minX = Math.Max(minX, 0);
        maxX = Math.Min(maxX, state.Width - 1);
        minY = Math.Max(minY, 0);
        maxY = Math.Min(maxY, state.Height - 1);

        var tris = _tris!;
        if (_triCount >= tris.Length) return;
        ref var tri = ref tris[_triCount++];
        tri.X0 = ax; tri.Y0 = ay; tri.W0 = invA; tri.R0 = a.R; tri.G0 = a.G; tri.B0 = a.B;
        tri.X1 = bx; tri.Y1 = by; tri.W1 = invB; tri.R1 = b.R; tri.G1 = b.G; tri.B1 = b.B;
        tri.X2 = cx; tri.Y2 = cy; tri.W2 = invC; tri.R2 = c.R; tri.G2 = c.G; tri.B2 = c.B;
        tri.InvArea = 1f / area;
        tri.MinX = minX; tri.MaxX = maxX; tri.MinY = minY; tri.MaxY = maxY;
    }

    private static void RasterizeTriangle(in Tri tri, int[] pixels, float[] depth, int width, int bandY0, int bandY1,
        float fogNear, float invFogRange)
    {
        var yStart = Math.Max(tri.MinY, bandY0);
        var yEnd = Math.Min(tri.MaxY + 1, bandY1);
        var xStart = tri.MinX;
        var xEnd = tri.MaxX + 1;
        var invArea = tri.InvArea;
        for (var y = yStart; y < yEnd; y++)
        {
            var py = y + 0.5f;
            var row = (y - bandY0) * width;
            var dy0 = py - tri.Y0;
            for (var x = xStart; x < xEnd; x++)
            {
                var px = x + 0.5f;
                var b1 = ((px - tri.X0) * (tri.Y2 - tri.Y0) - dy0 * (tri.X2 - tri.X0)) * invArea;
                if (b1 < -1e-4f) continue;
                var b2 = ((tri.X1 - tri.X0) * dy0 - (tri.Y1 - tri.Y0) * (px - tri.X0)) * invArea;
                if (b2 < -1e-4f) continue;
                var b0 = 1f - b1 - b2;
                if (b0 < -1e-4f) continue;

                var invW = b0 * tri.W0 + b1 * tri.W1 + b2 * tri.W2;
                var index = row + x;
                if (invW <= depth[index]) continue;
                depth[index] = invW;

                var r = b0 * tri.R0 + b1 * tri.R1 + b2 * tri.R2;
                var g = b0 * tri.G0 + b1 * tri.G1 + b2 * tri.G2;
                var bl = b0 * tri.B0 + b1 * tri.B1 + b2 * tri.B2;

                // 距离雾：远处融入天际色。
                var z = 1f / invW;
                var fog = (z - fogNear) * invFogRange;
                if (fog > 0f)
                {
                    if (fog > 1f) fog = 1f;
                    fog *= 0.82f;
                    r += (212 - r) * fog;
                    g += (228 - g) * fog;
                    bl += (240 - bl) * fog;
                }

                pixels[index] = ((int)r << 16) | ((int)g << 8) | (int)bl;
            }
        }
    }

    // ---------------------------------------------------------------- 交互

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _lastMouse = e.Location;
        if (e.Button == MouseButtons.Left)
        {
            _panning = true;
            Cursor = Cursors.SizeAll;
        }
        else if (e.Button == MouseButtons.Right)
        {
            _orbiting = true;
            Cursor = Cursors.Hand;
        }
        else
        {
            return;
        }

        BeginInteraction();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_panning && !_orbiting) return;
        var dx = e.X - _lastMouse.X;
        var dy = e.Y - _lastMouse.Y;
        _lastMouse = e.Location;

        if (_orbiting)
        {
            _yaw += dx * 0.008;
            _pitch = Math.Clamp(_pitch - dy * 0.006, 0.10, 1.42);
        }
        else if (_panning)
        {
            var h = Math.Max(1, ClientSize.Height);
            var worldPerPixel = 2.0 * _distance * Math.Tan(FovY * 0.5) / h;
            var cy = Math.Cos(_yaw);
            var sy = Math.Sin(_yaw);
            // 相机水平朝向与右方向在地面上的投影。
            var fgx = -cy;
            var fgy = -sy;
            var rgx = -sy;
            var rgy = cy;
            _targetX += (-rgx * dx + fgx * dy) * worldPerPixel;
            _targetY += (-rgy * dx + fgy * dy) * worldPerPixel;
            _targetZ = SceneHeightAt(_targetX, _targetY);
            EnsureScene();
        }

        Invalidate();
        UpdateStatus();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if ((e.Button == MouseButtons.Left && _panning) || (e.Button == MouseButtons.Right && _orbiting))
        {
            _panning = false;
            _orbiting = false;
            Cursor = Cursors.Default;
            EndInteraction();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta == 0) return;
        _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.86 : 1.16), MinDistance, MaxDistance);
        EnsureScene();
        BeginInteraction();
        Invalidate();
        UpdateStatus();
    }

    private void BeginInteraction()
    {
        _interacting = true;
        _idleTimer ??= new System.Windows.Forms.Timer { Interval = 220 };
        _idleTimer.Stop();
        _idleTimer.Tick -= OnIdleTick;
        _idleTimer.Tick += OnIdleTick;
        _idleTimer.Start();
    }

    private void OnIdleTick(object? sender, EventArgs e)
    {
        _idleTimer?.Stop();
        _interacting = false;
        EnsureScene();
        Invalidate();
        UpdateStatus();
    }

    private void EndInteraction()
    {
        _interacting = false;
        EnsureScene();
        Invalidate();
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
            case Keys.Home:
                ResetView();
                e.Handled = true;
                break;
            case Keys.Add:
            case Keys.Oemplus:
                _distance = Math.Clamp(_distance * 0.86, MinDistance, MaxDistance);
                EnsureScene();
                Invalidate();
                UpdateStatus();
                e.Handled = true;
                break;
            case Keys.Subtract:
            case Keys.OemMinus:
                _distance = Math.Clamp(_distance * 1.16, MinDistance, MaxDistance);
                EnsureScene();
                Invalidate();
                UpdateStatus();
                e.Handled = true;
                break;
        }
    }

    private void UpdateStatus()
    {
        var world = _world;
        if (world is null) return;
        var settings = world.Definition.Settings;
        var parts = new List<string>
        {
            "3D 透视",
            $"中心 ({_targetX / 1000:0.00}, {_targetY / 1000:0.00}) km",
            $"方位 {(_yaw * 180 / Math.PI % 360 + 360) % 360:0}° · 俯仰 {_pitch * 180 / Math.PI:0}° · 距离 {_distance / 1000:0.00} km"
        };
        if (_scene is { } scene)
        {
            parts.Add($"网格间距 {scene.CellMeters:0} m（{(scene.N - 1) * scene.Step} 体素宽）");
            parts.Add($"高程 {scene.MinHeight:0}~{scene.MaxHeight:0} m");
        }
        else
        {
            parts.Add("加载中…");
        }

        parts.Add("左键拖动平移 · 右键拖动旋转视角 · 滚轮缩放 · Home 重置");
        StatusChanged?.Invoke(string.Join("  |  ", parts));
    }

    private struct Tri
    {
        public float X0, Y0, W0, R0, G0, B0;
        public float X1, Y1, W1, R1, G1, B1;
        public float X2, Y2, W2, R2, G2, B2;
        public float InvArea;
        public int MinX, MaxX, MinY, MaxY;
    }

    private sealed class TerrainScene
    {
        public int Step;
        public int N;
        public double CellMeters;
        public double WorldX0, WorldY0, WorldX1, WorldY1;
        public float[] Height = [];
        public int[] Colors = [];
        public float MinHeight, MaxHeight;

        public double CoverageMeters => WorldX1 - WorldX0;
    }
}
