namespace EcoNext.Processes;

/// <summary>依据区域地表高程、坡度和三维细节场构建有符号体素密度。</summary>
public sealed class VoxelDensityProcess : IVoxelScaleProcess, IVoxelSampleProcess
{
    internal const double DetailAmplitudeMeters = 6.72;
    private const double DetailAttenuationMeters = 24;
    private const double DetailHorizontalScaleMeters = 43.2;
    private const double DetailVerticalScaleMeters = 56;

    /// <inheritdoc/>
    public string Id => "terrain.voxel.density";
    /// <inheritdoc/>
    public int Version => 6;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.hydrology.surface"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.density"];

    /// <inheritdoc/>
    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        for (var y = -1; y <= context.CoreSize; y++)
        for (var x = -1; x <= context.CoreSize; x++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var column = new VoxelColumnData(context.World, context.RegionSampler, context.Coordinate, x, y);
            for (var z = -1; z <= context.CoreSize; z++)
            {
                var sampleContext = new VoxelSampleContext(context.World, context.RegionSampler, context.Palette,
                    context.Coordinate, x, y, z, default, column);
                var cell = Sample(sampleContext, cancellationToken);
                context.SetDensity(x + 1, y + 1, z + 1, cell.Density);
            }
        }
    }

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public VoxelCell Sample(VoxelSampleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        var column = context.Column;
        var surfaceElevation = column.DensitySurfaceElevation;
        var position = context.Position;
        var baseDensity = surfaceElevation - position.Z;
        var attenuation = Math.Exp(-Math.Abs(baseDensity) / DetailAttenuationMeters);
        var detail = Noise.Fbm3(position.X / DetailHorizontalScaleMeters,
            position.Y / DetailHorizontalScaleMeters,
            position.Z / DetailVerticalScaleMeters, settings.Seed + 131, 3);
        var density = baseDensity + detail * column.DensityAmplitude * attenuation;
        if (position.Z > settings.MaximumElevationMeters) density = Math.Min(density, -1);
        if (position.Z < settings.MinimumElevationMeters) density = Math.Max(density, 1);
        return new VoxelCell((double)density, VoxelMaterials.Air);
    }
}
