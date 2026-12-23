using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using EcoNext.Internal;
using EcoNext.Meshing;

namespace EcoNext;

/// <summary>不可变世界配置的生成会话，负责区域求解、区块调度、缓存和异步流式输出。</summary>
public sealed class TerrainWorld : IDisposable
{
    private readonly ConcurrentDictionary<RegionCoordinate, Lazy<TerrainRegionData>> _regions = new();
    private readonly ConcurrentDictionary<ChunkCoordinate, Lazy<Task<VoxelChunk>>> _chunks = new();
    private readonly ConcurrentDictionary<(long X, long Y), VoxelColumnData> _columns = new();
    private readonly SemaphoreSlim _chunkGate;
    private readonly CancellationTokenSource _disposeCancellation = new();
    private const int ColumnCacheLimit = 262144;
    private int _columnCount;
    private readonly CoarseDrainageModel _coarseDrainage = new();
    private readonly WorldTileSolver _tileSolver;
    private readonly IChunkStore _chunkStore;
    private readonly IWorldStateStore _worldStateStore;
    private readonly object _vegetationGate = new();
    private volatile EcoNext.Ecology.VegetationWorld? _vegetation;
    private bool _disposed;

    private TerrainWorld(WorldDefinition definition, TerrainPipeline pipeline,
        IChunkStore chunkStore, IWorldStateStore worldStateStore)
    {
        Definition = definition;
        Pipeline = pipeline;
        _chunkStore = chunkStore;
        _worldStateStore = worldStateStore;
        _chunkGate = new SemaphoreSlim(definition.Settings.MaxConcurrentChunks, definition.Settings.MaxConcurrentChunks);
        WorldContext = new WorldScaleContext(definition, pipeline.MacroTerrain, pipeline.Geology, pipeline.Climate,
            pipeline.Atmosphere, pipeline.OceanCirculation, pipeline.Groundwater, pipeline.Tectonics);
        WorldContext.SetBoundaryProvider(GetRegionBoundaries);
        _tileSolver = new WorldTileSolver(WorldContext);
        Sampler = new RegionSampler(this);
        EcoCells = new EcoNext.Environment.EcoCellGrid(definition.Settings.EcoCellSizeMeters);
        foreach (var process in pipeline.WorldScaleProcesses)
            process.Execute(WorldContext, _disposeCancellation.Token);
    }

    /// <summary>获取当前会话的不可变世界定义。</summary>
    public WorldDefinition Definition { get; }
    /// <summary>获取区域高程、水文、地质和气候场采样器。</summary>
    public RegionSampler Sampler { get; }
    /// <summary>获取与体素精度解耦的生态单元网格。</summary>
    public EcoNext.Environment.EcoCellGrid EcoCells { get; }

    /// <summary>按世界坐标查询统一地表环境因子向量（连续双线性插值）。</summary>
    public EcoNext.Environment.EnvironmentSample SampleEnvironment(double worldX, double worldY)
    {
        var s = Sampler.Sample(worldX / Definition.VoxelSizeMeters, worldY / Definition.VoxelSizeMeters);
        return new EcoNext.Environment.EnvironmentSample(
            worldX, worldY, s.ElevationMeters, s.SoilDepthMeters, s.SandFraction, s.SiltFraction, s.ClayFraction,
            s.BulkDensityKgPerCubicMeter, s.SoilOrganicMatterKgPerSquareMeter, s.TotalNitrogenGramsPerKilogram,
            s.AvailablePhosphorusMilligramsPerKilogram, s.AvailablePotassiumMilligramsPerKilogram, s.SoilPh,
            s.CationExchangeCapacityCmolPerKilogram, s.SoilSalinityDecisiemensPerMeter, s.SoilMoisture,
            s.WiltingPoint, s.FieldCapacity, s.SaturationMoisture, s.WaterTableDepthMeters, s.DrainageIndex,
            s.NearSurfaceTemperatureCelsius, s.GrowingDegreeDays, s.FrostFreeDays, s.MinimumTemperatureCelsius,
            s.SolarIllumination, s.WindSpeedMetersPerSecond, s.WindExposure, s.Slope * 180.0 / Math.PI,
            s.SurfaceStability, s.WeatheringIndex, s.SaltInputRate, s.SaltLeachingRate, s.SaltStorageChangeRate,
            s.PrecipitationMillimetersPerYear, s.WaterDepthMeters, s.GlacierIceThicknessMeters);
    }

    /// <summary>按生态单元索引查询环境因子向量（取单元中心）。</summary>
    public EcoNext.Environment.EnvironmentSample SampleEnvironmentCell(long cellX, long cellY) =>
        EcoCells.SampleCell(this, cellX, cellY);

    /// <summary>获取当前会话的植被查询会话（未设置物种列表时为 null）。</summary>
    public EcoNext.Ecology.VegetationWorld? Vegetation => _vegetation;

    /// <summary>
    /// 设置生态位模拟的物种列表与配置，返回新的植被查询会话；旧会话缓存被释放，物种或参数变化使缓存失效。
    /// </summary>
    public EcoNext.Ecology.VegetationWorld SetVegetation(IReadOnlyList<EcoNext.Ecology.PlantSpecies> species,
        EcoNext.Ecology.EcologySettings? settings = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var vegetation = new EcoNext.Ecology.VegetationWorld(this, species, settings);
        lock (_vegetationGate)
        {
            _vegetation?.Dispose();
            _vegetation = vegetation;
        }

        return vegetation;
    }

    /// <summary>按世界坐标查询植被汇总；未设置物种列表时返回无植被零值。</summary>
    public EcoNext.Ecology.VegetationSample SampleVegetation(double worldX, double worldY) =>
        _vegetation?.Sample(worldX, worldY) ?? EcoNext.Ecology.VegetationSample.Empty;

    /// <summary>按生态单元索引查询植被汇总（取单元中心）；未设置物种列表时返回无植被零值。</summary>
    public EcoNext.Ecology.VegetationSample SampleVegetationCell(long cellX, long cellY) =>
        _vegetation?.SampleCell(cellX, cellY) ?? EcoNext.Ecology.VegetationSample.Empty;

    /// <summary>采样指定世界坐标处的大洋环流（海流、海表温度、盐度）；未配置洋流模型时返回 null。</summary>
    public OceanCurrentSample? SampleOceanCurrent(double worldX, double worldY, double time = 0) =>
        WorldContext.SampleOceanCurrent(worldX, worldY, time);

    /// <summary>采样指定世界坐标处的大气环流（气温、气压、湿度、近地面风）；未配置大气模型时返回 null。</summary>
    public AtmosphereSample? SampleAtmosphere(double worldX, double worldY, double elevation = 0) =>
        WorldContext.SampleAtmosphere(worldX, worldY, elevation);

    /// <summary>采样指定世界坐标处的宏观地形（地壳厚度、抬升、初始高程等）。</summary>
    public MacroTerrainSample SampleMacroTerrain(double worldX, double worldY) =>
        WorldContext.SampleMacro(worldX, worldY);

    /// <summary>采样指定世界坐标处的宏观地形高程及其解析梯度（用于坡向、光照、材质坡度与流向初值）。</summary>
    public MacroGradient SampleMacroWithGradient(double worldX, double worldY) =>
        WorldContext.SampleMacroGradient(worldX, worldY);

    /// <summary>
    /// 采样指定世界坐标处的 L0 粗层解析基线（宏观高程与梯度按粗格双线性插值）。
    /// 瓦片为纯函数并缓存在内存中，任意坐标（含负坐标与远坐标）可按需查询；Phase 3 起由 L0 求解结果叠加。
    /// </summary>
    public MacroGradient SampleCoarseBaseline(double worldX, double worldY) =>
        _tileSolver.SampleBaseline(worldX, worldY);

    /// <summary>采样指定世界坐标处的 L0 粗层水文与高程（填洼、D-∞ 汇流、湖泊与河槽刻蚀后的连续场）。</summary>
    public CoarseHydrologySample SampleCoarseHydrology(double worldX, double worldY) =>
        _tileSolver.SampleHydrology(worldX, worldY);

    /// <summary>读取指定 L0 瓦片（列号、行号）的陆面水量收支，用于守恒校验与诊断。</summary>
    public CoarseTileBalance GetCoarseTileBalance(int tileX, int tileY) =>
        _tileSolver.GetBalance(tileX, tileY);

    /// <summary>当前内存中 L0 瓦片缓存项数量（诊断用）。</summary>
    public int CachedCoarseTileCount => _tileSolver.CachedTileCount;

    /// <summary>当前 L0 瓦片缓存占用估算字节数（诊断用）。</summary>
    public long CachedCoarseTileBytes => _tileSolver.CachedBytes;

    /// <summary>采样指定世界坐标处的板块构造（板块 ID、边界类型、抬升沉降、火山与地震活动）。</summary>
    public TectonicSample SampleTectonics(double worldX, double worldY) =>
        WorldContext.SampleTectonics(worldX, worldY);

    /// <summary>按宏观初始高程采样指定世界坐标处的气候（气温、降水、蒸发、湿度、风等）。</summary>
    public ClimateSample SampleClimate(double worldX, double worldY)
    {
        var macro = WorldContext.SampleMacro(worldX, worldY);
        return WorldContext.SampleClimate(worldX, worldY, macro.InitialElevationMeters, macro);
    }
    internal TerrainPipeline Pipeline { get; }
    internal WorldScaleContext WorldContext { get; }

    /// <summary>验证配置并创建世界会话，可选择自定义管线和存储实现。</summary>
    public static TerrainWorld Create(WorldSettings settings, TerrainPipeline? pipeline = null,
        IChunkStore? chunkStore = null, IWorldStateStore? worldStateStore = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        pipeline ??= TerrainPipeline.CreateDefault();
        var definition = new WorldDefinition(settings, pipeline.Fingerprint);
        return new TerrainWorld(definition, pipeline, chunkStore ?? new MemoryChunkStore(settings.MaxCacheSizeBytes),
            worldStateStore ?? new MemoryWorldStateStore());
    }

    /// <summary>生成或读取一个区块；相同坐标的并发请求共享同一次构建。</summary>
    public async Task<VoxelChunk> GenerateChunkAsync(ChunkCoordinate coordinate,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Definition.ValidateChunkCoordinate(coordinate);
        cancellationToken.ThrowIfCancellationRequested();
        if (_chunkStore.TryGet(Definition.ConfigurationFingerprint, coordinate, out var cached) && cached is not null)
            return cached;

        var lazy = _chunks.GetOrAdd(coordinate, CreateChunkBuild);
        try
        {
            return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            _chunks.TryRemove(new KeyValuePair<ChunkCoordinate, Lazy<Task<VoxelChunk>>>(coordinate, lazy));
            throw;
        }
    }

    /// <summary>生成区块并提取 Marching Cubes 等值面网格；相邻区块的共享格边顶点一致。</summary>
    public async Task<TerrainMesh> GenerateMeshAsync(ChunkCoordinate coordinate,
        CancellationToken cancellationToken = default)
    {
        var chunk = await GenerateChunkAsync(coordinate, cancellationToken).ConfigureAwait(false);
        return MarchingCubesMesher.Build(chunk, cancellationToken);
    }

    /// <summary>导入与当前世界指纹一致的快照区块到区块存储。</summary>
    internal void ImportSnapshotChunk(VoxelChunk chunk)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(chunk);
        if (chunk.WorldFingerprint != Definition.ConfigurationFingerprint)
            throw new InvalidOperationException(
                "Snapshot chunk fingerprint does not match this world configuration and pipeline.");
        _chunkStore.Store(Definition.ConfigurationFingerprint, chunk);
    }

    /// <summary>并行生成去重后的坐标，并按完成顺序流式返回；提前停止会取消生产者。</summary>
    public async IAsyncEnumerable<VoxelChunk> StreamChunksAsync(IEnumerable<ChunkCoordinate> coordinates,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(coordinates);
        var requested = coordinates.Distinct().ToArray();
        foreach (var coordinate in requested) Definition.ValidateChunkCoordinate(coordinate);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCancellation.Token);
        var channel = Channel.CreateUnbounded<VoxelChunk>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        var producer = Produce(requested, channel.Writer, linked.Token);
        try
        {
            while (await channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out var chunk)) yield return chunk;
            }
        }
        finally
        {
            if (!producer.IsCompleted) linked.Cancel();
            try
            {
                await producer.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>清除当前世界的区块、模拟区和区块存储缓存，保留世界定义。</summary>
    public void ClearVolatileCaches()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _chunks.Clear();
        _regions.Clear();
        _columns.Clear();
        Interlocked.Exchange(ref _columnCount, 0);
        _vegetation?.ClearCache();
        _tileSolver.Clear();
        _chunkStore.Clear(Definition.ConfigurationFingerprint);
    }

    private async Task Produce(IEnumerable<ChunkCoordinate> coordinates, ChannelWriter<VoxelChunk> writer,
        CancellationToken cancellationToken)
    {
        try
        {
            var options = new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Definition.Settings.MaxConcurrentChunks
            };
            await Parallel.ForEachAsync(coordinates, options, async (coordinate, token) =>
            {
                var chunk = await GenerateChunkAsync(coordinate, token).ConfigureAwait(false);
                await writer.WriteAsync(chunk, token).ConfigureAwait(false);
            }).ConfigureAwait(false);
            writer.TryComplete();
        }
        catch (Exception exception)
        {
            writer.TryComplete(exception);
        }
    }

    private Lazy<Task<VoxelChunk>> CreateChunkBuild(ChunkCoordinate coordinate)
    {
        Lazy<Task<VoxelChunk>>? lazy = null;
        lazy = new Lazy<Task<VoxelChunk>>(() =>
        {
            var task = BuildAndCache(coordinate);
            _ = task.ContinueWith(_ => _chunks.TryRemove(
                    new KeyValuePair<ChunkCoordinate, Lazy<Task<VoxelChunk>>>(coordinate, lazy!)),
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }, LazyThreadSafetyMode.ExecutionAndPublication);
        return lazy;
    }

    private async Task<VoxelChunk> BuildAndCache(ChunkCoordinate coordinate)
    {
        await _chunkGate.WaitAsync(_disposeCancellation.Token).ConfigureAwait(false);
        try
        {
            var chunk = await Task.Run(() => BuildChunk(coordinate), _disposeCancellation.Token).ConfigureAwait(false);
            _chunkStore.Store(Definition.ConfigurationFingerprint, chunk);
            return chunk;
        }
        finally
        {
            _chunkGate.Release();
        }
    }

    /// <summary>按全局水平采样坐标复用列上下文（区域、宏观、构造、气候采样），避免同一列在多个垂直区块间重复计算。</summary>
    private VoxelColumnData GetColumn(ChunkCoordinate coordinate, int x, int y)
    {
        var globalX = Definition.GetGlobalSampleX(coordinate, x);
        var globalY = Definition.GetGlobalSampleY(coordinate, y);
        var key = (globalX, globalY);
        if (_columns.TryGetValue(key, out var cached)) return cached;
        var column = new VoxelColumnData(WorldContext, Sampler, coordinate, x, y);
        // ConcurrentDictionary.Count 需获取全部桶锁，热路径改用原子计数判断容量上限。
        if (Volatile.Read(ref _columnCount) < ColumnCacheLimit && _columns.TryAdd(key, column))
            Interlocked.Increment(ref _columnCount);
        return column;
    }

    private VoxelChunk BuildChunk(ChunkCoordinate coordinate)
    {
        if (Pipeline.VoxelScaleProcesses.Count > 0 &&
            Pipeline.VoxelScaleProcesses.All(process => process is IVoxelSampleProcess))
            return BuildSampledChunk(coordinate);
        var context = new VoxelBuildContext(this, coordinate);
        foreach (var process in Pipeline.VoxelScaleProcesses)
        {
            _disposeCancellation.Token.ThrowIfCancellationRequested();
            process.Execute(context, _disposeCancellation.Token);
        }
        ValidateChunkData(context);
        return context.BuildChunk(_disposeCancellation.Token);
    }

    private VoxelChunk BuildSampledChunk(ChunkCoordinate coordinate)
    {
        var processes = Pipeline.VoxelScaleProcesses.Cast<IVoxelSampleProcess>().ToArray();
        var settings = Definition.Settings;
        var samples = Definition.SamplesPerChunk;
        var storageSize = samples + 2;
        var length = storageSize * storageSize * storageSize;
        var parallel = length >= 4096;
        var cancellationToken = _disposeCancellation.Token;
        var options = new ParallelOptions { CancellationToken = cancellationToken };
        EnsureChunkRegions(coordinate, samples);

        var densities = new double[length];
        var materials = new ushort[length];
        var palette = Pipeline.MaterialPalette;

        VoxelSampleContext CreateContext()
        {
            var seedColumn = GetColumn(coordinate, -1, -1);
            return new VoxelSampleContext(WorldContext, Sampler, palette, coordinate, -1, -1, -1, default, seedColumn);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        void ProcessColumn(VoxelSampleContext context, int x, int y)
        {
            var column = GetColumn(coordinate, x, y);
            for (var z = -1; z <= samples; z++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                context.Reset(x, y, z, default, column);
                var cell = default(VoxelCell);
                for (var p = 0; p < processes.Length; p++)
                {
                    cell = processes[p].Sample(context, cancellationToken);
                    context.SetPreviousCell(cell);
                }

                if (!double.IsFinite(cell.Density) || !palette.Contains(cell.MaterialId))
                    throw new InvalidOperationException($"Invalid voxel data was generated for chunk {coordinate}.");
                var index = (x + 1) + storageSize * ((y + 1) + storageSize * (z + 1));
                densities[index] = cell.Density;
                materials[index] = cell.MaterialId;
            }
        }

        if (!parallel)
        {
            var context = CreateContext();
            for (var x = -1; x <= samples; x++)
            for (var y = -1; y <= samples; y++)
                ProcessColumn(context, x, y);
        }
        else
        {
            // 以 (x, y) 列任务细粒度并行，并按线程复用采样上下文与列级缓存，避免逐体素/逐列分配。
            try
            {
                Parallel.For(0, storageSize * storageSize, options, CreateContext,
                    (index, state, context) =>
                    {
                        ProcessColumn(context, index / storageSize - 1, index % storageSize - 1);
                        return context;
                    },
                    _ => { });
            }
            catch (AggregateException aggregate)
            {
                var inner = aggregate.Flatten().InnerExceptions;
                if (inner.Count == 1) ExceptionDispatchInfo.Capture(inner[0]).Throw();
                throw;
            }
        }

        var representation = ChunkRepresentation.CompressOwned(densities, materials, samples,
            settings.ChunkCompressionEnabled, settings.CompressionDensityToleranceMeters, cancellationToken);

        var origin = new WorldPosition(
            Definition.GetWorldX(Definition.GetGlobalSampleX(coordinate, 0)),
            Definition.GetWorldY(Definition.GetGlobalSampleY(coordinate, 0)),
            Definition.GetWorldZ(coordinate, 0));
        return new VoxelChunk(coordinate, Definition.ConfigurationFingerprint, Definition.SamplesPerChunk,
            representation, origin, palette);
    }

    private void EnsureChunkRegions(ChunkCoordinate coordinate, int samples)
    {
        var definition = Definition;
        var scale = definition.VoxelSizeMeters / definition.SimulationVoxelSizeMeters;
        var globalX0 = definition.GetGlobalSampleX(coordinate, -1);
        var globalY0 = definition.GetGlobalSampleY(coordinate, -1);
        var globalX1 = definition.GetGlobalSampleX(coordinate, samples);
        var globalY1 = definition.GetGlobalSampleY(coordinate, samples);
        var simulationX0 = (long)Math.Floor(globalX0 * scale);
        var simulationY0 = (long)Math.Floor(globalY0 * scale);
        var simulationX1 = (long)Math.Floor(globalX1 * scale) + 1;
        var simulationY1 = (long)Math.Floor(globalY1 * scale) + 1;
        var regionX0 = (int)GridMath.FloorDiv(simulationX0, definition.RegionSize);
        var regionY0 = (int)GridMath.FloorDiv(simulationY0, definition.RegionSize);
        var regionX1 = (int)GridMath.FloorDiv(simulationX1, definition.RegionSize);
        var regionY1 = (int)GridMath.FloorDiv(simulationY1, definition.RegionSize);
        var regionCount = (regionX1 - regionX0 + 1) * (regionY1 - regionY0 + 1);
        if (regionCount <= 1)
        {
            GetRegion(new RegionCoordinate(regionX0, regionY0));
            return;
        }

        try
        {
            Parallel.For(0, regionCount, new ParallelOptions { CancellationToken = _disposeCancellation.Token },
                slot => GetRegion(new RegionCoordinate(regionX0 + slot % (regionX1 - regionX0 + 1),
                    regionY0 + slot / (regionX1 - regionX0 + 1))));
        }
        catch (AggregateException aggregate)
        {
            var inner = aggregate.Flatten().InnerExceptions;
            if (inner.Count == 1) ExceptionDispatchInfo.Capture(inner[0]).Throw();
            throw;
        }
    }

    private static void ValidateChunkData(VoxelBuildContext context)
    {
        for (var i = 0; i < context.Densities.Length; i++)
        {
            if (!double.IsFinite(context.Densities[i]))
                throw new InvalidOperationException($"A non-finite density was generated for chunk {context.Coordinate}.");
            if (!context.Palette.Contains(context.MaterialIds[i]))
                throw new InvalidOperationException($"An unknown material ID was generated for chunk {context.Coordinate}.");
        }
    }

    internal TerrainRegionData GetRegion(RegionCoordinate coordinate)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // 同步惰性构建：首个调用者在自身线程完成区域求解，其余并发调用者等待 Lazy 锁，
        // 避免 Task.Run + 阻塞等待造成线程池饥饿（不改变区域算法与输出）。
        var lazy = _regions.GetOrAdd(coordinate, key => new Lazy<TerrainRegionData>(
            () => BuildRegion(key), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return lazy.Value;
        }
        catch
        {
            _regions.TryRemove(new KeyValuePair<RegionCoordinate, Lazy<TerrainRegionData>>(coordinate, lazy));
            throw;
        }
    }

    private TerrainRegionData BuildRegion(RegionCoordinate coordinate)
    {
        var grid = new RegionGrid(coordinate, Definition.RegionSize, Definition.RegionHaloSize);
        var context = new RegionScaleContext(WorldContext, coordinate, grid, GetRegionBoundaries(coordinate));
        var rounds = Math.Clamp(Definition.Settings.CoupledIterations, 1, 5);
        var hasParticipants = Pipeline.RegionScaleProcesses.Any(process => process.Capabilities.ParticipatesInCoupling);
        if (!hasParticipants) rounds = 1;
        for (var round = 0; round < rounds; round++)
        {
            context.CouplingRound = round;
            context.CouplingRounds = rounds;
            foreach (var process in Pipeline.RegionScaleProcesses)
            {
                _disposeCancellation.Token.ThrowIfCancellationRequested();
                if (round > 0 && !process.Capabilities.ParticipatesInCoupling) continue;
                process.Execute(context, _disposeCancellation.Token);
            }

            if (round + 1 < rounds) RefreshRegionalClimate(context);
        }

        var result = TerrainRegionData.FromContext(context);
        context.Result = result;
        return result;
    }

    /// <summary>气候↔地形耦合：按当前演化后的地表高程重新采样区域气候场（气温直减、地形抬升降水、蒸发）。</summary>
    private void RefreshRegionalClimate(RegionScaleContext context)
    {
        var grid = context.Grid;
        var definition = Definition;
        var spacing = definition.SimulationVoxelSizeMeters;
        // 气候场在区域尺度上平滑，按 2 格步长采样后双线性插值，兼顾精度与开销。
        const int step = 2;
        var nodes = (grid.Size - 1) / step + 1;
        var nodePrecip = new double[nodes * nodes];
        var nodeTemperature = new double[nodes * nodes];
        var nodeEvaporation = new double[nodes * nodes];
        Parallel.For(0, nodes, new ParallelOptions { CancellationToken = _disposeCancellation.Token }, ny =>
        {
            var y = Math.Min(grid.Size - 1, ny * step);
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var nx = 0; nx < nodes; nx++)
            {
                var x = Math.Min(grid.Size - 1, nx * step);
                var worldX = grid.GlobalSampleX(x) * spacing;
                var index = grid.Index(x, y);
                var macro = WorldContext.SampleMacro(worldX, worldY);
                var climate = WorldContext.SampleClimate(worldX, worldY, grid.Elevation[index], macro);
                var node = nx + ny * nodes;
                nodePrecip[node] = (double)climate.PrecipitationMillimetersPerYear;
                nodeTemperature[node] = (double)climate.TemperatureCelsius;
                nodeEvaporation[node] = (double)climate.EvaporationMillimetersPerYear;
            }
        });

        Parallel.For(0, grid.Size, new ParallelOptions { CancellationToken = _disposeCancellation.Token }, y =>
        {
            var ny = Math.Min(nodes - 2, y / step);
            var y0 = Math.Min(grid.Size - 1, ny * step);
            var y1 = Math.Min(grid.Size - 1, (ny + 1) * step);
            var ty = y1 > y0 ? (y - y0) / (double)(y1 - y0) : 0.0;
            for (var x = 0; x < grid.Size; x++)
            {
                var nx = Math.Min(nodes - 2, x / step);
                var x0 = Math.Min(grid.Size - 1, nx * step);
                var x1 = Math.Min(grid.Size - 1, (nx + 1) * step);
                var tx = x1 > x0 ? (x - x0) / (double)(x1 - x0) : 0.0;
                var a = nx + ny * nodes;
                var b = nx + 1 + ny * nodes;
                var c = nx + (ny + 1) * nodes;
                var d = nx + 1 + (ny + 1) * nodes;
                var index = grid.Index(x, y);
                grid.Precipitation[index] = Bilerp(nodePrecip[a], nodePrecip[b], nodePrecip[c], nodePrecip[d], tx, ty);
                grid.Temperature[index] = Bilerp(nodeTemperature[a], nodeTemperature[b], nodeTemperature[c], nodeTemperature[d], tx, ty);
                grid.Evaporation[index] = Bilerp(nodeEvaporation[a], nodeEvaporation[b], nodeEvaporation[c], nodeEvaporation[d], tx, ty);
            }
        });
    }

    private static double Bilerp(double a, double b, double c, double d, double tx, double ty)
    {
        var top = a + (b - a) * tx;
        var bottom = c + (d - c) * tx;
        return top + (bottom - top) * ty;
    }

    private RegionBoundaryState GetRegionBoundaries(RegionCoordinate coordinate)
    {
        if (_worldStateStore.TryGetRegionBoundaries(Definition.ConfigurationFingerprint, coordinate, out var cached) &&
            cached is not null)
            return cached;
        var computed = _coarseDrainage.Compute(coordinate, WorldContext);
        _worldStateStore.StoreRegionBoundaries(Definition.ConfigurationFingerprint, computed);
        return computed;
    }

    /// <summary>取消会话内的后台构建并释放资源。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _disposeCancellation.Cancel();
        _disposeCancellation.Dispose();
        _chunkGate.Dispose();
        _tileSolver.Dispose();
        lock (_vegetationGate)
        {
            _vegetation?.Dispose();
            _vegetation = null;
        }
    }
}
