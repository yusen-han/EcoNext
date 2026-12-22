using System.Collections.Concurrent;
using EcoNext.Environment;

namespace EcoNext.Ecology;

/// <summary>植被范围检索命中的生态单元。</summary>
public readonly record struct VegetationQueryMatch(
    long CellX, long CellY, double WorldX, double WorldY, VegetationSample Sample);

/// <summary>环境场→植被→环境场闭环耦合后的植被网格结果。</summary>
public readonly record struct CoupledVegetationGrid(
    VegetationGrid Grid, int Rounds, bool Converged, double RelativeChange);

/// <summary>闭环耦合后单单元的植被汇总、反馈量与收敛信息。</summary>
public readonly record struct CoupledVegetationSample(
    VegetationSample Sample, VegetationFeedback Feedback, int Rounds, bool Converged);

/// <summary>
/// 面向 <see cref="TerrainWorld"/> 的植被查询会话：按模拟区缓存生态位模拟结果，按世界坐标或生态单元坐标返回植被组成。
/// 模拟网格采用世界固定物理模拟间距（默认 16 m），与体素精度解耦；缓存键包含模拟区坐标与物种/参数指纹。
/// </summary>
public sealed class VegetationWorld : IDisposable
{
    private readonly TerrainWorld _world;
    private readonly NicheSimulator _simulator;
    private readonly ConcurrentDictionary<RegionCoordinate, Lazy<VegetationGrid>> _grids = new();
    private readonly ConcurrentDictionary<CoupledKey, Lazy<CoupledVegetationGrid>> _coupledGrids = new();
    private readonly CancellationTokenSource _disposeCancellation = new();
    private readonly record struct CoupledKey(
        RegionCoordinate Coordinate, string SettingsFingerprint, int MaxRounds, double Tolerance);
    private volatile bool _disposed;

    /// <summary>为指定世界创建植被查询会话。</summary>
    public VegetationWorld(TerrainWorld world, IReadOnlyList<PlantSpecies> species, EcologySettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        _world = world;
        _simulator = new NicheSimulator(species, settings);
    }

    /// <summary>获取物种列表。</summary>
    public IReadOnlyList<PlantSpecies> Species => _simulator.Species;
    /// <summary>获取生态配置。</summary>
    public EcologySettings Settings => _simulator.Settings;
    /// <summary>获取模型版本与物种/参数指纹。</summary>
    public string SpeciesFingerprint => _simulator.SpeciesFingerprint;
    /// <summary>获取生态模拟单元边长（米，等于世界物理模拟间距）。</summary>
    public double CellSizeMeters => _world.Definition.SimulationVoxelSizeMeters;

    /// <summary>按世界坐标查询所在生态模拟单元的植被汇总。</summary>
    public VegetationSample Sample(double worldX, double worldY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var cellSize = CellSizeMeters;
        var cellX = (long)Math.Floor(worldX / cellSize);
        var cellY = (long)Math.Floor(worldY / cellSize);
        var grid = GetRegionGrid(cellX, cellY);
        return grid.GetCell(cellX, cellY);
    }

    /// <summary>按生态单元坐标（<see cref="TerrainWorld.EcoCells"/>）查询其中心处的植被汇总。</summary>
    public VegetationSample SampleCell(long cellX, long cellY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var worldX = _world.EcoCells.CellCenterWorldX(cellX);
        var worldY = _world.EcoCells.CellCenterWorldY(cellY);
        return Sample(worldX, worldY);
    }

    /// <summary>读取包含指定生态模拟单元的模拟区植被网格（按需计算并缓存）。</summary>
    public VegetationGrid GetRegionGrid(long cellX, long cellY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var regionSize = _world.Definition.RegionSize;
        var coordinate = GridMath.GetRegionCoordinate(cellX, cellY, regionSize);
        var lazy = _grids.GetOrAdd(coordinate, key => new Lazy<VegetationGrid>(
            () => BuildGrid(key), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return lazy.Value;
        }
        catch
        {
            _grids.TryRemove(new KeyValuePair<RegionCoordinate, Lazy<VegetationGrid>>(coordinate, lazy));
            throw;
        }
    }

    private VegetationGrid BuildGrid(RegionCoordinate coordinate)
    {
        var definition = _world.Definition;
        var size = definition.RegionSize;
        var cellSize = definition.SimulationVoxelSizeMeters;
        var originCellX = (long)coordinate.X * size;
        var originCellY = (long)coordinate.Y * size;
        return _simulator.Simulate(originCellX, originCellY, size, size, cellSize,
            (cellX, cellY) => _world.SampleEnvironment((cellX + 0.5) * cellSize, (cellY + 0.5) * cellSize),
            _disposeCancellation.Token);
    }

    /// <summary>按世界坐标读取未耦合植被的反馈量（反照率、蒸腾、截留、粗糙度、固土、凋落物与可燃物）。</summary>
    public VegetationFeedback GetFeedback(double worldX, double worldY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var cellSize = CellSizeMeters;
        var cellX = (long)Math.Floor(worldX / cellSize);
        var cellY = (long)Math.Floor(worldY / cellSize);
        return GetRegionGrid(cellX, cellY).GetFeedback(cellX, cellY);
    }

    /// <summary>
    /// 读取闭环耦合的植被网格：按“环境场→植被→反馈调整环境场”迭代模拟，首轮为未耦合基准；
    /// 当相邻两轮平均生物量相对变化不超过 <paramref name="tolerance"/> 或达到 <paramref name="maxRounds"/> 时停止。
    /// </summary>
    public CoupledVegetationGrid GetCoupledGrid(long cellX, long cellY, VegetationFeedbackSettings settings,
        int maxRounds = 3, double tolerance = 0.01)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);
        if (maxRounds < 1) throw new ArgumentOutOfRangeException(nameof(maxRounds));
        if (!double.IsFinite(tolerance) || tolerance < 0) throw new ArgumentOutOfRangeException(nameof(tolerance));
        settings.Validate();
        var coordinate = GridMath.GetRegionCoordinate(cellX, cellY, _world.Definition.RegionSize);
        var key = new CoupledKey(coordinate, settings.Fingerprint(), maxRounds, tolerance);
        var lazy = _coupledGrids.GetOrAdd(key, _ => new Lazy<CoupledVegetationGrid>(
            () => BuildCoupledGrid(coordinate, settings, maxRounds, tolerance), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return lazy.Value;
        }
        catch
        {
            _coupledGrids.TryRemove(new KeyValuePair<CoupledKey, Lazy<CoupledVegetationGrid>>(key, lazy));
            throw;
        }
    }

    /// <summary>按世界坐标读取闭环耦合后的植被汇总与反馈量。</summary>
    public CoupledVegetationSample SampleCoupled(double worldX, double worldY, VegetationFeedbackSettings settings,
        int maxRounds = 3, double tolerance = 0.01)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var cellSize = CellSizeMeters;
        var cellX = (long)Math.Floor(worldX / cellSize);
        var cellY = (long)Math.Floor(worldY / cellSize);
        var result = GetCoupledGrid(cellX, cellY, settings, maxRounds, tolerance);
        return new CoupledVegetationSample(result.Grid.GetCell(cellX, cellY), result.Grid.GetFeedback(cellX, cellY),
            result.Rounds, result.Converged);
    }

    private CoupledVegetationGrid BuildCoupledGrid(RegionCoordinate coordinate, VegetationFeedbackSettings settings,
        int maxRounds, double tolerance)
    {
        var definition = _world.Definition;
        var size = definition.RegionSize;
        var cellSize = definition.SimulationVoxelSizeMeters;
        var originCellX = (long)coordinate.X * size;
        var originCellY = (long)coordinate.Y * size;
        VegetationGrid? previous = null;
        var rounds = 0;
        var converged = false;
        var relativeChange = 0.0;
        for (var round = 0; round < maxRounds; round++)
        {
            var source = previous;
            var grid = _simulator.Simulate(originCellX, originCellY, size, size, cellSize, (cellX, cellY) =>
            {
                var environment = _world.SampleEnvironment((cellX + 0.5) * cellSize, (cellY + 0.5) * cellSize);
                if (source is not null && source.Contains(cellX, cellY))
                    environment = VegetationFeedbackCoupler.Apply(environment, source.GetFeedback(cellX, cellY), settings);
                return environment;
            }, _disposeCancellation.Token);
            rounds = round + 1;
            if (previous is not null)
            {
                var before = previous.TotalBiomassKgPerSquareMeter;
                var after = grid.TotalBiomassKgPerSquareMeter;
                relativeChange = Math.Abs(after - before) / Math.Max(Math.Max(before, after), 1e-9);
                converged = relativeChange <= tolerance;
            }

            previous = grid;
            if (converged) break;
        }

        return new CoupledVegetationGrid(previous!, rounds, converged, relativeChange);
    }

    /// <summary>检索与指定世界矩形相交的生态单元中满足条件的植被汇总（按包含范围选取单元）。</summary>
    public IReadOnlyList<VegetationQueryMatch> QueryRange(double minimumWorldX, double minimumWorldY,
        double maximumWorldX, double maximumWorldY, Func<VegetationSample, bool> predicate)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(predicate);
        if (!double.IsFinite(minimumWorldX) || !double.IsFinite(minimumWorldY) ||
            !double.IsFinite(maximumWorldX) || !double.IsFinite(maximumWorldY) ||
            maximumWorldX < minimumWorldX || maximumWorldY < minimumWorldY)
            throw new ArgumentException("Query range must be finite and ordered.");
        var cellSize = CellSizeMeters;
        var cellX0 = (long)Math.Floor(minimumWorldX / cellSize);
        var cellX1 = (long)Math.Floor(maximumWorldX / cellSize);
        var cellY0 = (long)Math.Floor(minimumWorldY / cellSize);
        var cellY1 = (long)Math.Floor(maximumWorldY / cellSize);
        var regionSize = _world.Definition.RegionSize;
        var regionX0 = GridMath.GetRegionCoordinate(cellX0, cellY0, regionSize).X;
        var regionX1 = GridMath.GetRegionCoordinate(cellX1, cellY1, regionSize).X;
        var regionY0 = GridMath.GetRegionCoordinate(cellX0, cellY0, regionSize).Y;
        var regionY1 = GridMath.GetRegionCoordinate(cellX1, cellY1, regionSize).Y;
        var results = new List<VegetationQueryMatch>();
        for (var regionX = regionX0; regionX <= regionX1; regionX++)
        for (var regionY = regionY0; regionY <= regionY1; regionY++)
        {
            var grid = GetRegionGrid((long)regionX * regionSize, (long)regionY * regionSize);
            var startX = Math.Max(cellX0, (long)regionX * regionSize);
            var endX = Math.Min(cellX1, (long)regionX * regionSize + regionSize - 1);
            var startY = Math.Max(cellY0, (long)regionY * regionSize);
            var endY = Math.Min(cellY1, (long)regionY * regionSize + regionSize - 1);
            for (var cellY = startY; cellY <= endY; cellY++)
            for (var cellX = startX; cellX <= endX; cellX++)
            {
                var sample = grid.GetCell(cellX, cellY);
                if (!predicate(sample)) continue;
                results.Add(new VegetationQueryMatch(cellX, cellY,
                    (cellX + 0.5) * cellSize, (cellY + 0.5) * cellSize, sample));
            }
        }
        return results;
    }

    /// <summary>清除已缓存的植被网格（不改变物种列表与配置）。</summary>
    public void ClearCache()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _grids.Clear();
        _coupledGrids.Clear();
    }

    /// <summary>取消未完成的模拟并释放缓存。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _disposeCancellation.Cancel();
        _disposeCancellation.Dispose();
        _grids.Clear();
        _coupledGrids.Clear();
    }
}
