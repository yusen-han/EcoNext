namespace EcoNext.Tests;

internal sealed class ConstantVoxelProcess : IVoxelScaleProcess
{
    public const string ProcessId = "test.voxel.constant";

    public string Id => ProcessId;
    public int Version => 1;
    public IReadOnlyList<string> ProvidedFields { get; } = ["test.density", "test.material"];
    public int ExecutionCount { get; private set; }

    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        ExecutionCount++;
        for (var z = 0; z < context.StorageSize; z++)
        for (var y = 0; y < context.StorageSize; y++)
        for (var x = 0; x < context.StorageSize; x++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var gx = context.GlobalSampleX(x);
            var gy = context.GlobalSampleY(y);
            var value = (int)((gx * 31 + gy * 17 + z * 13 + context.Coordinate.Z * 7) % 11) - 5;
            var density = value == 0 ? 0.5f : value;
            var index = context.StorageIndex(x, y, z);
            context.Densities[index] = density;
            context.MaterialIds[index] = density > 0 ? VoxelMaterials.Granite : VoxelMaterials.Air;
        }
    }
}

internal sealed class BlockingVoxelProcess : IVoxelScaleProcess, IDisposable
{
    private readonly ManualResetEventSlim _release = new(false);
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _executionCount;

    public string Id => "test.voxel.blocking";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } = [ConstantVoxelProcess.ProcessId];
    public IReadOnlyList<string> ProvidedFields { get; } = ["test.blocking"];
    public Task Entered => _entered.Task;
    public int ExecutionCount => _executionCount;

    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _executionCount);
        _entered.TrySetResult();
        _release.Wait(cancellationToken);
    }

    public void Release() => _release.Set();
    public void Dispose() => _release.Dispose();
}

internal sealed class NoOpVoxelProcess : IVoxelScaleProcess
{
    public string Id { get; init; } = "test.voxel.noop";
    public int Version { get; init; } = 1;
    public IReadOnlyList<string> Dependencies { get; init; } = [];
    public IReadOnlyList<string> ProvidedFields { get; init; } = [];
    public TerrainProcessCapabilities Capabilities { get; init; } = TerrainProcessCapabilities.Implemented;
    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken) { }
}

internal sealed class UnimplementedChemicalProcess : IChemicalWeatheringProcess
{
    public string Id => "test.voxel.unimplemented_chemical";
    public int Version => 1;
    public TerrainProcessCapabilities Capabilities { get; } = new() { IsImplemented = false };
    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

internal sealed class CallbackRegionProcess : IRegionScaleProcess
{
    private readonly Action<RegionScaleContext> _callback;

    public CallbackRegionProcess(Action<RegionScaleContext> callback, string id = "test.region.callback",
        params string[] dependencies)
    {
        _callback = callback;
        Id = id;
        Dependencies = dependencies;
    }

    public string Id { get; }
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; }
    public IReadOnlyList<string> ProvidedFields { get; } = ["test.region.callback"];
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken) => _callback(context);
}

internal sealed class CaptureWorldProcess : IWorldScaleProcess
{
    public string Id => "test.world.capture";
    public int Version => 1;
    public IReadOnlyList<string> ProvidedFields { get; } = ["test.world.capture"];
    public WorldScaleContext? Context { get; private set; }
    public void Execute(WorldScaleContext context, CancellationToken cancellationToken) => Context = context;
}
