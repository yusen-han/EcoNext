namespace EcoNext;

public readonly record struct BoundaryFlux(
    double WaterFlow,
    double SedimentFlow,
    double WaterSurfaceElevationMeters,
    double DirectionX,
    double DirectionY);

public sealed record RegionBoundaryState(
    RegionCoordinate Coordinate,
    BoundaryFlux West,
    BoundaryFlux East,
    BoundaryFlux South,
    BoundaryFlux North);

public interface IWorldStateStore
{
    bool TryGetRegionBoundaries(string worldFingerprint, RegionCoordinate coordinate, out RegionBoundaryState? state);
    void StoreRegionBoundaries(string worldFingerprint, RegionBoundaryState state);
}

public sealed class MemoryWorldStateStore : IWorldStateStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string World, RegionCoordinate Coordinate), RegionBoundaryState> _states = new();

    public bool TryGetRegionBoundaries(string worldFingerprint, RegionCoordinate coordinate, out RegionBoundaryState? state) =>
        _states.TryGetValue((worldFingerprint, coordinate), out state);

    public void StoreRegionBoundaries(string worldFingerprint, RegionBoundaryState state) =>
        _states[(worldFingerprint, state.Coordinate)] = state;
}
