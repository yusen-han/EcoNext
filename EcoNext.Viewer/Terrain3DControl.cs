using System.Diagnostics;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using EcoNext.Meshing;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D.Compilers;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;

namespace EcoNext.Viewer;

/// <summary>
/// 透视投影 3D 地形视图：用 Marching Cubes 等值面网格（区块原生精度 + halo 无缝拼接）经 Direct3D 11
/// 硬件管线（深度缓冲 + 顶点着色 + 距离雾）渲染。双面绘制与线框模式便于洞穴内部调试；
/// 左键拖动平移相机目标点，右键拖动旋转视角（方位/俯仰），滚轮缩放距离。
/// </summary>
public sealed unsafe class Terrain3DControl : Control
{
    private const float FovY = 50f * MathF.PI / 180f;
    private const float VerticalExaggeration = 1.35f;
    private const double MinDistance = 5;
    private const double MaxDistance = 400000;
    /// <summary>3D 网格最大区块半径（1 区块 = 64 m，总覆盖 = (2×半径+1) 区块）。</summary>
    public const int MaxMeshRadiusChunks = 32;
    private const string TerrainShaderSource = """
        cbuffer Constants : register(b0)
        {
            row_major float4x4 WorldViewProj;
            float4 CameraPos;
            float4 Fog;
            float4 FogColor;
        };
        struct VSInput
        {
            float3 Position : POSITION;
            float4 Color : COLOR;
        };
        struct PSInput
        {
            float4 Position : SV_POSITION;
            float4 Color : COLOR;
            float3 WorldPos : TEXCOORD0;
        };
        PSInput VSMain(VSInput input)
        {
            PSInput output;
            output.Position = mul(float4(input.Position, 1.0), WorldViewProj);
            output.Color = input.Color;
            output.WorldPos = input.Position;
            return output;
        }
        float4 PSMain(PSInput input) : SV_Target
        {
            float distanceToCamera = length(input.WorldPos - CameraPos.xyz);
            float fog = saturate((distanceToCamera - Fog.x) / max(Fog.y, 1.0)) * 0.82;
            float3 color = lerp(input.Color.rgb, FogColor.rgb, fog);
            return float4(color, 1.0);
        }
        """;

    private static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(-0.55f, -0.45f, 0.70f));

    private TerrainWorld? _world;
    private TerrainScene? _scene;
    private CancellationTokenSource? _sceneCts;
    private int _loadGeneration;
    private (int ChunkX, int ChunkY, int Radius)? _pendingKey;

    // 相机状态：目标点（世界米）、球面方位角/俯仰角、到目标点距离。
    private double _targetX;
    private double _targetY;
    private double _targetZ;
    private double _yaw = -0.55;
    private double _pitch = 0.62;
    private double _distance = 10000;
    private bool _wireframe;
    private int _meshRadiusChunks;

    private Point _lastMouse;
    private bool _panning;
    private bool _orbiting;
    private System.Windows.Forms.Timer? _idleTimer;

    // Direct3D 11 设备与管线资源。
    private ID3D11Device* _device;
    private ID3D11DeviceContext* _context;
    private IDXGISwapChain* _swapChain;
    private ID3D11RenderTargetView* _backBufferRtv;
    private ID3D11Texture2D* _depthTexture;
    private ID3D11DepthStencilView* _depthDsv;
    private ID3D11VertexShader* _vertexShader;
    private ID3D11PixelShader* _pixelShader;
    private ID3D11InputLayout* _inputLayout;
    private ID3D11Buffer* _constantBuffer;
    private ID3D11Buffer* _vertexBuffer;
    private ID3D11Buffer* _indexBuffer;
    private ID3D11RasterizerState* _solidRasterizer;
    private ID3D11RasterizerState* _wireframeRasterizer;
    private ID3D11DepthStencilState* _depthState;
    private TerrainScene? _gpuScene;
    private int _indexCount;
    private int _swapWidth;
    private int _swapHeight;

    public Terrain3DControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.Opaque, true);
        TabStop = true;
        BackColor = Color.FromArgb(16, 18, 22);
    }

    public event Action<string>? StatusChanged;

    /// <summary>切换线框绘制，便于调试洞穴内部与等值面拓扑。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Wireframe
    {
        get => _wireframe;
        set
        {
            if (_wireframe == value) return;
            _wireframe = value;
            Invalidate();
            UpdateStatus();
        }
    }

    /// <summary>3D 网格半径（区块数）：0 表示按体素精度与网格预算自动选择，1..32 为固定半径。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int MeshRadiusChunks
    {
        get => _meshRadiusChunks;
        set
        {
            var clamped = Math.Clamp(value, 0, MaxMeshRadiusChunks);
            if (_meshRadiusChunks == clamped) return;
            _meshRadiusChunks = clamped;
            _pendingKey = null;
            _sceneCts?.Cancel();
            EnsureScene();
            Invalidate();
            UpdateStatus();
        }
    }

    /// <summary>切换 2D/3D 或重新生成世界后调用，将 3D 视图绑定到指定世界并以给定采样坐标为中心。</summary>
    public void BindWorld(TerrainWorld? world, double centerSampleX, double centerSampleY)
    {
        _sceneCts?.Cancel();
        _pendingKey = null;
        _loadGeneration++;
        _scene = null;
        _world = world;
        if (world is null)
        {
            Invalidate();
            return;
        }

        _targetX = centerSampleX * world.Definition.VoxelSizeMeters;
        _targetY = centerSampleY * world.Definition.VoxelSizeMeters;
        _targetZ = 0;
        var coverage = (2 * ResolveMeshRadius(world) + 1) * WorldDefinition.ChunkPhysicalSizeMeters;
        _distance = Math.Clamp(Math.Max(1200, coverage * 0.9), 1200, MaxDistance);
        _yaw = -0.55;
        _pitch = 0.62;
        EnsureScene();
        UpdateStatus();
        Invalidate();
    }

    public void ResetView()
    {
        if (_world is null) return;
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

    /// <summary>将当前 3D 视图以完整分辨率离屏渲染到位图（用于导出 PNG）。</summary>
    public Bitmap RenderToBitmap()
    {
        var width = Math.Max(1, ClientSize.Width);
        var height = Math.Max(1, ClientSize.Height);
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        if (_world is null || _scene is null)
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(BackColor);
            DrawMessage(graphics, _world is null ? "正在生成地形…" : "正在生成 3D 网格…", width, height);
            return bitmap;
        }

        if (!EnsureDevice())
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(BackColor);
            DrawMessage(graphics, "Direct3D 11 初始化失败", width, height);
            return bitmap;
        }

        RenderOffscreen(_scene, bitmap, width, height);
        return bitmap;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sceneCts?.Cancel();
            _idleTimer?.Dispose();
            ReleaseSwapChain();
            ReleaseGpuScene();
            ReleaseShadersAndStates();
            if (_context != null)
            {
                _context->ClearState();
                _context->Flush();
                _context->Release();
                _context = null;
            }

            if (_device != null)
            {
                _device->Release();
                _device = null;
            }
        }

        base.Dispose(disposing);
    }

    // ---------------------------------------------------------------- 场景构建

    private static int ChooseMeshRadius(TerrainWorld world)
    {
        var samples = world.Definition.SamplesPerChunk;
        var cells = (double)samples * samples * samples;
        var budgetChunks = 700_000.0 / Math.Max(1.0, cells * 2.5);
        var side = (int)Math.Sqrt(Math.Max(1.0, budgetChunks));
        // 自动模式限制在 8 区块半径（覆盖约 1.1 km），更大范围由用户通过 MeshRadiusChunks 显式指定。
        return Math.Clamp((side - 1) / 2, 0, 8);
    }

    private int ResolveMeshRadius(TerrainWorld world) =>
        _meshRadiusChunks > 0 ? Math.Min(_meshRadiusChunks, MaxMeshRadiusChunks) : ChooseMeshRadius(world);

    private void EnsureScene()
    {
        var world = _world;
        if (world is null) return;
        var chunkMeters = WorldDefinition.ChunkPhysicalSizeMeters;
        var centerChunkX = (int)Math.Floor(_targetX / chunkMeters);
        var centerChunkY = (int)Math.Floor(_targetY / chunkMeters);
        var radius = ResolveMeshRadius(world);
        var coverage = (2 * radius + 1) * chunkMeters;

        if (_scene is { } existing)
        {
            // 目标点仍在当前网格窗口内部安全区域时无需重建。
            var margin = coverage * 0.22;
            if (_targetX >= existing.WorldX0 + margin && _targetX <= existing.WorldX1 - margin &&
                _targetY >= existing.WorldY0 + margin && _targetY <= existing.WorldY1 - margin &&
                existing.Radius == radius)
                return;
        }

        var key = (ChunkX: centerChunkX, ChunkY: centerChunkY, Radius: radius);
        if (_pendingKey == key) return;
        _pendingKey = key;
        _sceneCts?.Cancel();
        var cts = new CancellationTokenSource();
        _sceneCts = cts;
        var token = cts.Token;
        var generation = ++_loadGeneration;
        _ = Task.Run(() => BuildScene(world, centerChunkX, centerChunkY, radius, key, token, generation), CancellationToken.None);
    }

    private void BuildScene(TerrainWorld world, int centerChunkX, int centerChunkY, int radius,
        (int ChunkX, int ChunkY, int Radius) key, CancellationToken token, int generation)
    {
        try
        {
            var definition = world.Definition;
            var settings = definition.Settings;
            var samples = definition.SamplesPerChunk;
            var chunkMeters = WorldDefinition.ChunkPhysicalSizeMeters;

            // 逐区块列按地表高程定位需要生成的垂直区块范围，避免无意义的深层/高空区块。
            var columnCoordinates = new List<ChunkCoordinate>();
            for (var dy = -radius; dy <= radius; dy++)
            for (var dx = -radius; dx <= radius; dx++)
            {
                token.ThrowIfCancellationRequested();
                var chunkX = centerChunkX + dx;
                var chunkY = centerChunkY + dy;
                var baseSampleX = (long)chunkX * samples;
                var baseSampleY = (long)chunkY * samples;
                var minElevation = double.MaxValue;
                var maxElevation = double.MinValue;
                for (var sy = 0; sy <= 1; sy++)
                for (var sx = 0; sx <= 1; sx++)
                {
                    var sample = world.Sampler.Sample(baseSampleX + sx * (samples - 1),
                        baseSampleY + sy * (samples - 1));
                    var surface = sample.WaterDepthMeters > 0.01
                        ? Math.Max(sample.ElevationMeters, sample.WaterSurfaceElevationMeters)
                        : sample.ElevationMeters;
                    if (surface < minElevation) minElevation = surface;
                    if (surface > maxElevation) maxElevation = surface;
                }

                var zMin = (int)Math.Floor((minElevation - settings.MinimumElevationMeters) / chunkMeters) - 1;
                var zMax = (int)Math.Floor((maxElevation - settings.MinimumElevationMeters) / chunkMeters) + 1;
                zMin = Math.Clamp(zMin, 0, definition.VerticalChunkCount - 1);
                zMax = Math.Clamp(zMax, 0, definition.VerticalChunkCount - 1);
                for (var z = zMin; z <= zMax; z++) columnCoordinates.Add(new ChunkCoordinate(chunkX, chunkY, z));
            }

            var meshes = new TerrainMesh[columnCoordinates.Count];
            Parallel.For(0, columnCoordinates.Count, new ParallelOptions
            {
                CancellationToken = token,
                MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, System.Environment.ProcessorCount))
            }, index =>
            {
                meshes[index] = world.GenerateMeshAsync(columnCoordinates[index], token).GetAwaiter().GetResult();
            });
            token.ThrowIfCancellationRequested();

            var vertexTotal = 0;
            var indexTotal = 0;
            foreach (var mesh in meshes)
            {
                vertexTotal += mesh.VertexCount;
                indexTotal += mesh.Indices.Length;
            }

            var positions = new Vector3[vertexTotal];
            var colors = new int[vertexTotal];
            var indices = new int[indexTotal];
            var vertexOffset = 0;
            var indexOffset = 0;
            var minHeight = float.MaxValue;
            var maxHeight = float.MinValue;
            for (var m = 0; m < meshes.Length; m++)
            {
                var mesh = meshes[m];
                if (mesh.IsEmpty) continue;
                var vertices = mesh.Vertices.Span;
                for (var i = 0; i < vertices.Length; i++)
                {
                    var vertex = vertices[i];
                    var x = (float)vertex.Position.X;
                    var y = (float)vertex.Position.Y;
                    var z = (float)vertex.Position.Z;
                    positions[vertexOffset + i] = new Vector3(x, y, z);
                    if (z < minHeight) minHeight = z;
                    if (z > maxHeight) maxHeight = z;
                    var material = TerrainTileBuilder.MaterialColor(vertex.MaterialId);
                    var nx = (float)vertex.NormalX;
                    var ny = (float)vertex.NormalY;
                    var nz = (float)vertex.NormalZ;
                    var lambert = MathF.Max(0f, nx * LightDirection.X + ny * LightDirection.Y + nz * LightDirection.Z);
                    var brightness = Math.Clamp(0.34f + 0.86f * lambert, 0.30f, 1.22f);
                    colors[vertexOffset + i] = Pack(
                        (int)Math.Clamp(material.R * brightness, 0, 255),
                        (int)Math.Clamp(material.G * brightness, 0, 255),
                        (int)Math.Clamp(material.B * brightness, 0, 255));
                }

                var sourceIndices = mesh.Indices.Span;
                for (var i = 0; i < sourceIndices.Length; i++) indices[indexOffset + i] = sourceIndices[i] + vertexOffset;
                vertexOffset += vertices.Length;
                indexOffset += sourceIndices.Length;
            }

            if (vertexTotal == 0)
            {
                minHeight = 0;
                maxHeight = 0;
            }

            var scene = new TerrainScene
            {
                Radius = radius,
                ChunkCount = columnCoordinates.Count,
                WorldX0 = (centerChunkX - radius) * chunkMeters,
                WorldY0 = (centerChunkY - radius) * chunkMeters,
                WorldX1 = (centerChunkX + radius + 1) * chunkMeters,
                WorldY1 = (centerChunkY + radius + 1) * chunkMeters,
                Positions = positions,
                Colors = colors,
                Indices = indices,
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
            System.Diagnostics.Debug.WriteLine($"3D mesh scene failed: {exception}");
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
        var world = _world;
        if (world is null) return 0;
        var hv = world.Definition.VoxelSizeMeters;
        return (float)world.Sampler.Sample(worldX / hv, worldY / hv).ElevationMeters;
    }

    // ---------------------------------------------------------------- 渲染

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        ReleaseSwapChain();
        base.OnHandleDestroyed(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var width = Math.Max(1, ClientSize.Width);
        var height = Math.Max(1, ClientSize.Height);
        if (_world is null || _scene is null)
        {
            // 场景构建期间仍保持交换链清屏，避免残留旧画面。
            if (EnsureDevice() && EnsureSwapChain(width, height))
            {
                var clear = stackalloc float[4] { 16f / 255f, 18f / 255f, 22f / 255f, 1f };
                _context->ClearRenderTargetView(_backBufferRtv, clear);
                _swapChain->Present(0, 0);
            }

            return;
        }

        if (!EnsureDevice() || !EnsureSwapChain(width, height)) return;
        RenderSceneToTarget(_backBufferRtv, _depthDsv, width, height);
        var present = _swapChain->Present(0, 0);
        if (present is unchecked((int)0x887A0005) or unchecked((int)0x887A0006))
        {
            // DXGI_ERROR_DEVICE_REMOVED / RESET：丢弃设备并尝试重建。
            ReleaseSwapChain();
            ReleaseGpuScene();
            ReleaseShadersAndStates();
            if (_context != null)
            {
                _context->Release();
                _context = null;
            }

            if (_device != null)
            {
                _device->Release();
                _device = null;
            }

            Invalidate();
        }
    }

    private void DrawMessage(Graphics g, string text, int width, int height)
    {
        using var brush = new SolidBrush(Color.FromArgb(200, 210, 220));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, Font, brush, new RectangleF(0, 0, Math.Max(1, width), Math.Max(1, height)), format);
    }

    private bool EnsureDevice()
    {
        if (_device != null) return true;
        try
        {
#pragma warning disable CS0618
            var api = Silk.NET.Direct3D11.D3D11.GetApi();
#pragma warning restore CS0618
            ID3D11Device* device = null;
            ID3D11DeviceContext* context = null;
            var levels = stackalloc D3DFeatureLevel[1];
            levels[0] = D3DFeatureLevel.Level110;
            var obtained = D3DFeatureLevel.Level110;
            var hr = api.CreateDevice(null, D3DDriverType.Hardware, IntPtr.Zero, 0, levels, 1, 7,
                &device, &obtained, &context);
            if (hr < 0 || device == null || context == null)
            {
                if (device != null) device->Release();
                if (context != null) context->Release();
                device = null;
                context = null;
                hr = api.CreateDevice(null, D3DDriverType.Warp, IntPtr.Zero, 0, levels, 1, 7,
                    &device, &obtained, &context);
            }

            if (hr < 0 || device == null || context == null)
            {
                if (device != null) device->Release();
                if (context != null) context->Release();
                return false;
            }

            _device = device;
            _context = context;
            if (!CreatePipelineResources())
            {
                ReleaseShadersAndStates();
                _context->Release();
                _context = null;
                _device->Release();
                _device = null;
                return false;
            }

            return true;
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"D3D11 device initialization failed: {exception}");
            return false;
        }
    }

    private bool CreatePipelineResources()
    {
        var vsBlob = CompileShader("VSMain", "vs_5_0");
        if (vsBlob == null) return false;
        var psBlob = CompileShader("PSMain", "ps_5_0");
        if (psBlob == null)
        {
            vsBlob->Release();
            return false;
        }

        try
        {
            ID3D11VertexShader* vertexShader = null;
            ID3D11PixelShader* pixelShader = null;
            var hr = _device->CreateVertexShader(vsBlob->GetBufferPointer(), vsBlob->GetBufferSize(),
                null, &vertexShader);
            if (hr < 0 || vertexShader == null) return false;
            _vertexShader = vertexShader;
            hr = _device->CreatePixelShader(psBlob->GetBufferPointer(), psBlob->GetBufferSize(),
                null, &pixelShader);
            if (hr < 0 || pixelShader == null) return false;
            _pixelShader = pixelShader;

            var posBytes = Encoding.ASCII.GetBytes("POSITION\0");
            var colorBytes = Encoding.ASCII.GetBytes("COLOR\0");
            fixed (byte* pos = posBytes)
            fixed (byte* color = colorBytes)
            {
                var elements = stackalloc InputElementDesc[2];
                elements[0] = new InputElementDesc
                {
                    SemanticName = pos,
                    SemanticIndex = 0,
                    Format = Format.FormatR32G32B32Float,
                    InputSlot = 0,
                    AlignedByteOffset = 0
                };
                elements[1] = new InputElementDesc
                {
                    SemanticName = color,
                    SemanticIndex = 0,
                    Format = Format.FormatR8G8B8A8Unorm,
                    InputSlot = 0,
                    AlignedByteOffset = 12
                };
                ID3D11InputLayout* inputLayout = null;
                hr = _device->CreateInputLayout(elements, 2, vsBlob->GetBufferPointer(),
                    vsBlob->GetBufferSize(), &inputLayout);
                if (hr < 0 || inputLayout == null) return false;
                _inputLayout = inputLayout;
            }

            var constantDesc = new BufferDesc
            {
                ByteWidth = (uint)((sizeof(Constants) + 15) / 16 * 16),
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.ConstantBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
                MiscFlags = 0,
                StructureByteStride = 0
            };
            ID3D11Buffer* constantBuffer = null;
            if (_device->CreateBuffer(&constantDesc, null, &constantBuffer) < 0 || constantBuffer == null)
                return false;
            _constantBuffer = constantBuffer;

            var solidDesc = new RasterizerDesc
            {
                FillMode = FillMode.Solid,
                CullMode = CullMode.None,
                FrontCounterClockwise = false,
                DepthBias = 0,
                DepthBiasClamp = 0f,
                SlopeScaledDepthBias = 0f,
                DepthClipEnable = true,
                ScissorEnable = false,
                MultisampleEnable = false,
                AntialiasedLineEnable = false
            };
            ID3D11RasterizerState* solidState = null;
            if (_device->CreateRasterizerState(&solidDesc, &solidState) < 0 || solidState == null)
                return false;
            _solidRasterizer = solidState;
            var wireDesc = solidDesc;
            wireDesc.FillMode = FillMode.Wireframe;
            ID3D11RasterizerState* wireState = null;
            if (_device->CreateRasterizerState(&wireDesc, &wireState) < 0 || wireState == null)
                return false;
            _wireframeRasterizer = wireState;

            var depthDesc = new DepthStencilDesc
            {
                DepthEnable = true,
                DepthWriteMask = DepthWriteMask.All,
                DepthFunc = ComparisonFunc.Less,
                StencilEnable = false
            };
            ID3D11DepthStencilState* depthState = null;
            if (_device->CreateDepthStencilState(&depthDesc, &depthState) < 0 || depthState == null)
                return false;
            _depthState = depthState;
            return true;
        }
        finally
        {
            vsBlob->Release();
            psBlob->Release();
        }
    }

    private static ID3D10Blob* CompileShader(string entryPoint, string profile)
    {
        try
        {
            var compiler = D3DCompiler.GetApi();
            var source = Encoding.UTF8.GetBytes(TerrainShaderSource);
            var entry = Encoding.ASCII.GetBytes(entryPoint + "\0");
            var target = Encoding.ASCII.GetBytes(profile + "\0");
            fixed (byte* pSource = source)
            fixed (byte* pEntry = entry)
            fixed (byte* pTarget = target)
            {
                ID3D10Blob* code = null;
                ID3D10Blob* errors = null;
                var hr = compiler.Compile(pSource, (nuint)source.Length, (byte*)null, (D3DShaderMacro*)null, null,
                    pEntry, pTarget, 0, 0, &code, &errors);
                if (errors != null)
                {
                    if (hr < 0)
                    {
                        var message = Marshal.PtrToStringAnsi(
                            (IntPtr)errors->GetBufferPointer(), (int)errors->GetBufferSize());
                        Debug.WriteLine($"Shader compile failed ({entryPoint}): {message}");
                    }

                    errors->Release();
                }

                if (hr < 0 || code == null)
                {
                    if (code != null) code->Release();
                    return null;
                }

                return code;
            }
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Shader compiler unavailable: {exception}");
            return null;
        }
    }

    private bool EnsureSwapChain(int width, int height)
    {
        if (_device == null || _context == null) return false;
        if (_swapChain == null)
        {
            if (!IsHandleCreated) return false;
            IDXGIDevice* dxgiDevice = null;
            var deviceGuid = IDXGIDevice.Guid;
            var hr = _device->QueryInterface(&deviceGuid, (void**)&dxgiDevice);
            if (hr < 0 || dxgiDevice == null) return false;
            IDXGIAdapter* adapter = null;
            hr = dxgiDevice->GetAdapter(&adapter);
            dxgiDevice->Release();
            if (hr < 0 || adapter == null) return false;
            IDXGIFactory* factory = null;
            var factoryGuid = IDXGIFactory.Guid;
            hr = adapter->GetParent(&factoryGuid, (void**)&factory);
            adapter->Release();
            if (hr < 0 || factory == null) return false;

            var desc = new SwapChainDesc
            {
                BufferDesc = new ModeDesc(
                    (uint)width, (uint)height, new Rational(60, 1), Format.FormatB8G8R8A8Unorm, null, null),
                SampleDesc = new SampleDesc(1, 0),
                BufferUsage = 0x20,
                BufferCount = 2,
                OutputWindow = Handle,
                Windowed = true,
                SwapEffect = SwapEffect.Discard,
                Flags = 0
            };
            IDXGISwapChain* swapChain = null;
            hr = factory->CreateSwapChain((IUnknown*)_device, &desc, &swapChain);
            factory->Release();
            if (hr < 0 || swapChain == null) return false;
            _swapChain = swapChain;
            _swapWidth = 0;
            _swapHeight = 0;
        }

        if (_backBufferRtv != null && _swapWidth == width && _swapHeight == height) return true;

        ReleaseSizeResources();
        if (_swapWidth != 0 && _swapHeight != 0)
        {
            var hr = _swapChain->ResizeBuffers(0, (uint)width, (uint)height, Format.FormatUnknown, 0);
            if (hr < 0) return false;
        }

        ID3D11Texture2D* backBuffer = null;
        var bufferGuid = ID3D11Texture2D.Guid;
        if (_swapChain->GetBuffer(0, &bufferGuid, (void**)&backBuffer) < 0 || backBuffer == null)
            return false;
        ID3D11RenderTargetView* backBufferRtv = null;
        var rtvHr = _device->CreateRenderTargetView((ID3D11Resource*)backBuffer, null, &backBufferRtv);
        backBuffer->Release();
        if (rtvHr < 0 || backBufferRtv == null) return false;
        _backBufferRtv = backBufferRtv;
        if (!CreateDepthResources(width, height, out var depthTexture, out var depthDsv))
        {
            ReleaseSizeResources();
            return false;
        }

        _depthTexture = depthTexture;
        _depthDsv = depthDsv;
        _swapWidth = width;
        _swapHeight = height;
        return true;
    }

    private bool CreateDepthResources(int width, int height,
        out ID3D11Texture2D* texture, out ID3D11DepthStencilView* view)
    {
        texture = null;
        view = null;
        var desc = new Texture2DDesc
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.FormatD24UnormS8Uint,
            SampleDesc = new SampleDesc(1, 0),
            Usage = Usage.Default,
            BindFlags = (uint)BindFlag.DepthStencil,
            CPUAccessFlags = 0,
            MiscFlags = 0
        };
        var createdTexture = (ID3D11Texture2D*)null;
        if (_device->CreateTexture2D(&desc, null, &createdTexture) < 0 || createdTexture == null) return false;
        texture = createdTexture;
        ID3D11DepthStencilView* createdView = null;
        if (_device->CreateDepthStencilView((ID3D11Resource*)texture, null, &createdView) < 0 || createdView == null)
        {
            texture->Release();
            texture = null;
            return false;
        }

        view = createdView;
        return true;
    }

    private void ReleaseSizeResources()
    {
        if (_context != null) _context->OMSetRenderTargets(0, null, null);
        if (_backBufferRtv != null)
        {
            _backBufferRtv->Release();
            _backBufferRtv = null;
        }

        if (_depthDsv != null)
        {
            _depthDsv->Release();
            _depthDsv = null;
        }

        if (_depthTexture != null)
        {
            _depthTexture->Release();
            _depthTexture = null;
        }
    }

    private void ReleaseSwapChain()
    {
        ReleaseSizeResources();
        if (_swapChain != null)
        {
            _swapChain->Release();
            _swapChain = null;
        }

        _swapWidth = 0;
        _swapHeight = 0;
    }

    private void ReleaseGpuScene()
    {
        if (_vertexBuffer != null)
        {
            _vertexBuffer->Release();
            _vertexBuffer = null;
        }

        if (_indexBuffer != null)
        {
            _indexBuffer->Release();
            _indexBuffer = null;
        }

        _gpuScene = null;
        _indexCount = 0;
    }

    private void ReleaseShadersAndStates()
    {
        if (_inputLayout != null) { _inputLayout->Release(); _inputLayout = null; }
        if (_vertexShader != null) { _vertexShader->Release(); _vertexShader = null; }
        if (_pixelShader != null) { _pixelShader->Release(); _pixelShader = null; }
        if (_constantBuffer != null) { _constantBuffer->Release(); _constantBuffer = null; }
        if (_solidRasterizer != null) { _solidRasterizer->Release(); _solidRasterizer = null; }
        if (_wireframeRasterizer != null) { _wireframeRasterizer->Release(); _wireframeRasterizer = null; }
        if (_depthState != null) { _depthState->Release(); _depthState = null; }
    }

    private bool EnsureGpuScene(TerrainScene scene)
    {
        if (_gpuScene == scene && _vertexBuffer != null) return true;
        ReleaseGpuScene();
        var vertexCount = scene.Positions.Length;
        var indices = scene.Indices;
        if (vertexCount == 0 || indices.Length == 0)
        {
            _gpuScene = scene;
            return true;
        }

        var vertices = new GpuVertex[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var color = scene.Colors[i];
            vertices[i] = new GpuVertex
            {
                Position = scene.Positions[i],
                Color = 0xFF000000u
                        | ((uint)(color & 0xFF) << 16)
                        | (uint)(color & 0xFF00)
                        | (uint)((color >> 16) & 0xFF)
            };
        }

        fixed (GpuVertex* vertexPtr = vertices)
        {
            var desc = new BufferDesc
            {
                ByteWidth = (uint)(vertices.Length * sizeof(GpuVertex)),
                Usage = Usage.Immutable,
                BindFlags = (uint)BindFlag.VertexBuffer,
                CPUAccessFlags = 0,
                MiscFlags = 0,
                StructureByteStride = 0
            };
            var data = new SubresourceData { PSysMem = vertexPtr };
            ID3D11Buffer* vertexBuffer = null;
            if (_device->CreateBuffer(&desc, &data, &vertexBuffer) < 0 || vertexBuffer == null)
                return false;
            _vertexBuffer = vertexBuffer;
        }

        fixed (int* indexPtr = indices)
        {
            var desc = new BufferDesc
            {
                ByteWidth = (uint)(indices.Length * sizeof(int)),
                Usage = Usage.Immutable,
                BindFlags = (uint)BindFlag.IndexBuffer,
                CPUAccessFlags = 0,
                MiscFlags = 0,
                StructureByteStride = 0
            };
            var data = new SubresourceData { PSysMem = indexPtr };
            ID3D11Buffer* indexBuffer = null;
            if (_device->CreateBuffer(&desc, &data, &indexBuffer) < 0 || indexBuffer == null)
            {
                ReleaseGpuScene();
                return false;
            }
            _indexBuffer = indexBuffer;
        }

        _gpuScene = scene;
        _indexCount = indices.Length;
        return true;
    }

    private void RenderSceneToTarget(ID3D11RenderTargetView* rtv, ID3D11DepthStencilView* dsv,
        int width, int height)
    {
        var scene = _scene;
        if (scene == null || _device == null || _context == null || rtv == null || dsv == null) return;
        if (!EnsureGpuScene(scene)) return;

        var cp = (float)Math.Cos(_pitch);
        var sp = (float)Math.Sin(_pitch);
        var cy = (float)Math.Cos(_yaw);
        var sy = (float)Math.Sin(_yaw);
        var eye = new Vector3(
            (float)(_targetX + _distance * cp * cy),
            (float)(_targetY + _distance * cp * sy),
            (float)(_targetZ + _distance * sp));
        var target = new Vector3((float)_targetX, (float)_targetY, (float)_targetZ);
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitZ);
        var aspect = width / (float)Math.Max(1, height);
        var near = MathF.Max(0.5f, (float)_distance * 0.01f);
        var far = MathF.Max(2000f, (float)_distance * 8f + (float)scene.CoverageMeters);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(FovY, aspect, near, far);
        var worldViewProjection = Matrix4x4.CreateScale(1f, 1f, VerticalExaggeration) * view * projection;
        var fogNear = (float)_distance * 0.55f;
        var fogFar = (float)_distance * 2.6f;
        var constants = new Constants
        {
            WorldViewProj = worldViewProjection,
            CameraPosition = new Vector4(eye, 1f),
            Fog = new Vector4(fogNear, MathF.Max(1f, fogFar - fogNear), 0f, 0f),
            FogColor = new Vector4(212f / 255f, 228f / 255f, 240f / 255f, 1f)
        };
        var mapped = default(MappedSubresource);
        if (_context->Map((ID3D11Resource*)_constantBuffer, 0,
                Silk.NET.Direct3D11.Map.WriteDiscard, 0, &mapped) >= 0)
        {
            *(Constants*)mapped.PData = constants;
            _context->Unmap((ID3D11Resource*)_constantBuffer, 0);
        }

        var viewport = new Viewport(0f, 0f, width, height, 0f, 1f);
        _context->RSSetViewports(1, &viewport);
        var renderTarget = rtv;
        _context->OMSetRenderTargets(1, &renderTarget, dsv);
        var clearColor = stackalloc float[4] { 0.64f, 0.75f, 0.89f, 1f };
        _context->ClearRenderTargetView(rtv, clearColor);
        _context->ClearDepthStencilView(dsv, (uint)ClearFlag.Depth, 1f, 0);

        if (_indexCount == 0) return;
        _context->IASetInputLayout(_inputLayout);
        _context->IASetPrimitiveTopology(D3DPrimitiveTopology.D3D11PrimitiveTopologyTrianglelist);
        var vertexBuffer = _vertexBuffer;
        var stride = (uint)sizeof(GpuVertex);
        var offset = 0u;
        _context->IASetVertexBuffers(0, 1, &vertexBuffer, &stride, &offset);
        _context->IASetIndexBuffer(_indexBuffer, Format.FormatR32Uint, 0);
        _context->VSSetShader(_vertexShader, null, 0);
        _context->PSSetShader(_pixelShader, null, 0);
        var constantBuffer = _constantBuffer;
        _context->VSSetConstantBuffers(0, 1, &constantBuffer);
        _context->PSSetConstantBuffers(0, 1, &constantBuffer);
        _context->RSSetState(_wireframe ? _wireframeRasterizer : _solidRasterizer);
        _context->OMSetDepthStencilState(_depthState, 0);
        _context->DrawIndexed((uint)_indexCount, 0, 0);
    }

    private void RenderOffscreen(TerrainScene scene, Bitmap bitmap, int width, int height)
    {
        ID3D11Texture2D* offscreen = null;
        ID3D11RenderTargetView* rtv = null;
        ID3D11Texture2D* depth = null;
        ID3D11DepthStencilView* dsv = null;
        ID3D11Texture2D* staging = null;
        try
        {
            var colorDesc = new Texture2DDesc
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.FormatB8G8R8A8Unorm,
                SampleDesc = new SampleDesc(1, 0),
                Usage = Usage.Default,
                BindFlags = (uint)BindFlag.RenderTarget,
                CPUAccessFlags = 0,
                MiscFlags = 0
            };
            if (_device->CreateTexture2D(&colorDesc, null, &offscreen) < 0 || offscreen == null) return;
            if (_device->CreateRenderTargetView((ID3D11Resource*)offscreen, null, &rtv) < 0 || rtv == null)
                return;
            if (!CreateDepthResources(width, height, out depth, out dsv)) return;

            RenderSceneToTarget(rtv, dsv, width, height);
            _context->Flush();

            var stagingDesc = colorDesc;
            stagingDesc.Usage = Usage.Staging;
            stagingDesc.BindFlags = 0;
            stagingDesc.CPUAccessFlags = (uint)CpuAccessFlag.Read;
            if (_device->CreateTexture2D(&stagingDesc, null, &staging) < 0 || staging == null) return;
            _context->CopyResource((ID3D11Resource*)staging, (ID3D11Resource*)offscreen);

            var mapped = default(MappedSubresource);
            if (_context->Map((ID3D11Resource*)staging, 0,
                    Silk.NET.Direct3D11.Map.Read, 0, &mapped) < 0)
                return;
            try
            {
                var data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try
                {
                    var rowBytes = width * 4;
                    for (var y = 0; y < height; y++)
                    {
                        var source = (byte*)mapped.PData + (long)y * mapped.RowPitch;
                        var destination = (byte*)data.Scan0 + (long)y * data.Stride;
                        System.Buffer.MemoryCopy(source, destination, rowBytes, rowBytes);
                    }
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }
            }
            finally
            {
                _context->Unmap((ID3D11Resource*)staging, 0);
            }
        }
        finally
        {
            if (_context != null) _context->OMSetRenderTargets(0, null, null);
            if (staging != null) staging->Release();
            if (dsv != null) dsv->Release();
            if (depth != null) depth->Release();
            if (rtv != null) rtv->Release();
            if (offscreen != null) offscreen->Release();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Constants
    {
        public Matrix4x4 WorldViewProj;
        public Vector4 CameraPosition;
        public Vector4 Fog;
        public Vector4 FogColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GpuVertex
    {
        public Vector3 Position;
        public uint Color;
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
        _idleTimer ??= new System.Windows.Forms.Timer { Interval = 220 };
        _idleTimer.Stop();
        _idleTimer.Tick -= OnIdleTick;
        _idleTimer.Tick += OnIdleTick;
        _idleTimer.Start();
    }

    private void OnIdleTick(object? sender, EventArgs e)
    {
        _idleTimer?.Stop();
        EnsureScene();
        Invalidate();
        UpdateStatus();
    }

    private void EndInteraction()
    {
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
        var parts = new List<string>
        {
            "3D 透视 · Direct3D 11",
            $"中心 ({_targetX / 1000:0.00}, {_targetY / 1000:0.00}) km",
            $"方位 {(_yaw * 180 / Math.PI % 360 + 360) % 360:0}° · 俯仰 {_pitch * 180 / Math.PI:0}° · 距离 {_distance / 1000:0.00} km"
        };
        if (_scene is { } scene)
        {
            parts.Add($"Marching Cubes · {scene.ChunkCount} 区块 · 覆盖 {scene.CoverageMeters / 1000.0:0.00} km · {scene.Positions.Length} 顶点 · {scene.Indices.Length / 3} 三角形");
            parts.Add($"高程 {scene.MinHeight:0}~{scene.MaxHeight:0} m");
        }
        else
        {
            parts.Add("加载中…");
        }

        parts.Add("左键平移 · 右键旋转 · 滚轮缩放 · Home 重置" + (_wireframe ? " · 线框" : ""));
        StatusChanged?.Invoke(string.Join("  |  ", parts));
    }

    private sealed class TerrainScene
    {
        public int Radius;
        public int ChunkCount;
        public double WorldX0, WorldY0, WorldX1, WorldY1;
        public Vector3[] Positions = [];
        public int[] Colors = [];
        public int[] Indices = [];
        public float MinHeight, MaxHeight;

        public double CoverageMeters => WorldX1 - WorldX0;
    }
}
