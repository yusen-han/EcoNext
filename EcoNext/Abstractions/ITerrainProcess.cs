namespace EcoNext;

public sealed record TerrainProcessCapabilities
{
    public static TerrainProcessCapabilities Implemented { get; } = new();

    public bool IsImplemented { get; init; } = true;
    public bool SupportsSeasons { get; init; }
    public bool SupportsWeather { get; init; }
    public bool SupportsOceanCoupling { get; init; }
    public bool RequiresNonLocalDrainage { get; init; }
}

public interface ITerrainProcess
{
    string Id { get; }
    int Version { get; }
    IReadOnlyList<string> Dependencies => Array.Empty<string>();
    IReadOnlyList<string> ProvidedFields => Array.Empty<string>();
    TerrainProcessCapabilities Capabilities => TerrainProcessCapabilities.Implemented;
}

public interface IWorldScaleProcess : ITerrainProcess
{
    void Execute(WorldScaleContext context, CancellationToken cancellationToken);
}

public interface IRegionScaleProcess : ITerrainProcess
{
    void Execute(RegionScaleContext context, CancellationToken cancellationToken);
}

public interface IVoxelScaleProcess : ITerrainProcess
{
    void Execute(VoxelBuildContext context, CancellationToken cancellationToken);
}

public sealed record TerrainProcessContract(string Name, Type ContractType, bool IsImplemented);
