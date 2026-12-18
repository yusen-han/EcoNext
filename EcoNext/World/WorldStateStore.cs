namespace EcoNext;

/// <summary>模拟区一条边上的有符号水流、沉积通量和共享水面。</summary>
/// <param name="WaterFlow">水流通量；正值沿指定方向流出。</param>
/// <param name="SedimentFlow">沉积通量；正值沿指定方向流出。</param>
/// <param name="WaterSurfaceElevationMeters">共享水面高程，单位米。</param>
/// <param name="DirectionX">边界外法线的 X 分量。</param>
/// <param name="DirectionY">边界外法线的 Y 分量。</param>
public readonly record struct BoundaryFlux(
    double WaterFlow,
    double SedimentFlow,
    double WaterSurfaceElevationMeters,
    double DirectionX,
    double DirectionY);

/// <summary>一个模拟区四边的共享边界状态。</summary>
/// <param name="Coordinate">模拟区坐标。</param>
/// <param name="West">西边界通量。</param>
/// <param name="East">东边界通量。</param>
/// <param name="South">南边界通量。</param>
/// <param name="North">北边界通量。</param>
public sealed record RegionBoundaryState(
    RegionCoordinate Coordinate,
    BoundaryFlux West,
    BoundaryFlux East,
    BoundaryFlux South,
    BoundaryFlux North);

/// <summary>世界共享状态的存储契约，由调用端实现持久化。</summary>
public interface IWorldStateStore
{
    /// <summary>尝试读取指定世界的模拟区边界状态。</summary>
    bool TryGetRegionBoundaries(string worldFingerprint, RegionCoordinate coordinate, out RegionBoundaryState? state);

    /// <summary>保存指定世界的模拟区边界状态。</summary>
    void StoreRegionBoundaries(string worldFingerprint, RegionBoundaryState state);
}

/// <summary>基于并发字典的内存世界状态存储。</summary>
public sealed class MemoryWorldStateStore : IWorldStateStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string World, RegionCoordinate Coordinate), RegionBoundaryState> _states = new();

    /// <inheritdoc/>
    public bool TryGetRegionBoundaries(string worldFingerprint, RegionCoordinate coordinate, out RegionBoundaryState? state) =>
        _states.TryGetValue((worldFingerprint, coordinate), out state);

    /// <inheritdoc/>
    public void StoreRegionBoundaries(string worldFingerprint, RegionBoundaryState state) =>
        _states[(worldFingerprint, state.Coordinate)] = state;
}
