using System.Collections.Concurrent;
using EcoNext.Environment;

namespace EcoNext.Ecology;

/// <summary>
/// 面向 <see cref="TerrainWorld"/> 的植被查询会话：按模拟区缓存生态位模拟结果，按世界坐标或生态单元坐标返回植被组成。
/// 模拟网格采用世界固定物理模拟间距（默认 16 m），与体素精度解耦；缓存键包含模拟区坐标与物种/参数指纹。
/// </summary>
public sealed class VegetationWorld : IDisposable
{
    private readonly TerrainWorld _world;
    private readonly NicheSimulator _simulator;
    private readonly ConcurrentDictionary<RegionCoordinate, Lazy<VegetationGrid>> _grids = new();
    private readonly CancellationTokenSource _disposeCancellation = new();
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

    /// <summary>清除已缓存的植被网格（不改变物种列表与配置）。</summary>
    public void ClearCache()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _grids.Clear();
    }

    /// <summary>取消未完成的模拟并释放缓存。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _disposeCancellation.Cancel();
        _disposeCancellation.Dispose();
        _grids.Clear();
    }
}
