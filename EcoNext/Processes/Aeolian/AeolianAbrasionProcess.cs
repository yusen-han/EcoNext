using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace EcoNext.Processes;

/// <summary>
/// 风蚀磨蚀体素过程：在干旱多风区的近地面（跃移层厚度量级）沿迎风面侧向磨蚀岩石。
/// 磨蚀深度由高度衰减的跃移通量、材料硬度（上覆硬层保护）与断层节理缺陷共同决定；
/// 仅对迎风暴露且距暴露面不超过磨蚀深度的实体体素生效，关闭时无残留形态。
/// </summary>
public sealed class AeolianAbrasionProcess : IVoxelScaleProcess, IVoxelSampleProcess
{
    private static readonly VoxelDensityProcess Density = new();
    private static readonly VoxelMaterialProcess Material = new();
    private static readonly KarstChemicalWeatheringProcess Karst = new();
    private static readonly SpeleothemProcess Speleothem = new();
    private static readonly ConditionalWeakTable<VoxelColumnData, ColumnStore> Stores = new();
    private const int MaxInwardCells = 8;

    /// <inheritdoc/>
    public string Id => "terrain.voxel.abrasion";
    /// <inheritdoc/>
    public int Version => 2;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.karst"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.abrasion"];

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
                    context.Coordinate, x, y, z, new VoxelCell(context.GetDensity(x + 1, y + 1, z + 1),
                        context.GetMaterialId(x + 1, y + 1, z + 1)), column);
                var cell = Sample(sampleContext, cancellationToken);
                context.SetDensity(x + 1, y + 1, z + 1, cell.Density);
                context.SetMaterialId(x + 1, y + 1, z + 1, cell.MaterialId);
            }
        }
    }

    /// <inheritdoc/>
    public VoxelCell Sample(VoxelSampleContext context, CancellationToken cancellationToken)
    {
        var previous = context.PreviousCell;
        var settings = context.World.Definition.Settings;
        if (!settings.AbrasionEnabled || !settings.PhysicalSurfaceProcessesEnabled ||
            settings.GeologicalTimeYears <= 0 || previous.Density <= 0)
            return previous;

        var region = context.Region;
        var position = context.Position;
        var height = position.Z - region.ElevationMeters;
        if (height < -1.0 || height > 3.0) return previous;
        // 仅干旱区（蒸发显著大于降水）发生风蚀磨蚀。
        var precipitation = Math.Max(0, region.PrecipitationMillimetersPerYear);
        var evaporation = Math.Max(0, region.EvaporationMillimetersPerYear);
        var moisture = precipitation / Math.Max(1, precipitation + evaporation);
        if (moisture > 0.45) return previous;

        var store = Stores.GetValue(context.Column, _ => new ColumnStore());
        var wind = EnsureColumn(store, context, cancellationToken);
        if (wind.SaltationFlux <= 0) return previous;

        var voxel = context.World.Definition.VoxelSizeMeters;
        var stepX = wind.StepX;
        var stepY = wind.StepY;
        // 迎风暴露检查：上风相邻列同高度为空气才形成磨蚀面。
        if (IsSolid(context, store, context.X - stepX, context.Y - stepY, context.Z, cancellationToken)) return previous;

        // 沿风向向下游的暴露深度：距迎风面越深越难被磨蚀。
        var inward = 0;
        for (var k = 1; k <= MaxInwardCells; k++)
        {
            if (!IsSolid(context, store, context.X - k * stepX, context.Y - k * stepY, context.Z, cancellationToken))
                break;
            inward++;
        }

        var depthFromFace = (inward + 0.5) * voxel;
        var flux = AbrasionPhysics.FluxAtHeight(wind.SaltationFlux, Math.Max(0, height));
        var hardness = context.Palette.Get(previous.MaterialId).Hardness;
        var defect = Math.Clamp(region.FractureDensity, 0, 1);
        var rate = AbrasionPhysics.AbrasionRateMetersPerYear(flux, hardness, defect);
        var erosion = rate * settings.GeologicalTimeYears * 0.01;
        if (erosion < 0.02 * voxel || depthFromFace > erosion) return previous;
        return new VoxelCell(-1.0, VoxelMaterials.Air);
    }

    private static WindInfo EnsureColumn(ColumnStore store, VoxelSampleContext context, CancellationToken cancellationToken)
    {
        if (store.Wind is { } cached) return cached;
        var world = context.World;
        var definition = world.Definition;
        var position = context.Position;
        var region = context.Region;
        var windSpeed = 4.0;
        var windX = (double)definition.Settings.PrevailingWind.X;
        var windY = (double)definition.Settings.PrevailingWind.Y;
        var length = Math.Max(1e-6, Math.Sqrt(windX * windX + windY * windY));
        windX /= length;
        windY /= length;
        if (world.Atmosphere is not null)
        {
            var air = world.SampleAtmosphere(position.X, position.Y, region.ElevationMeters);
            if (air is { } atmosphere)
            {
                windSpeed = Math.Max(1.0, atmosphere.WindMetersPerSecond.Length());
                var wind = atmosphere.WindMetersPerSecond;
                if (wind.LengthSquared() > 1e-6)
                {
                    var wl = Math.Sqrt(wind.X * wind.X + wind.Y * wind.Y);
                    windX = wind.X / wl;
                    windY = wind.Y / wl;
                }
            }
        }

        var roughness = 0.03;
        var frictionVelocity = EnergyBalancePhysics.FrictionVelocity(windSpeed, roughness);
        var diameter = Math.Clamp(region.SedimentGrainSizeMeters, 5e-5, 6e-4);
        var airDensity = AeolianPhysics.AirDensitySeaLevel *
                         (double)Math.Exp(-Math.Max(0, region.ElevationMeters - definition.Settings.SeaLevelMeters) / 8400.0);
        var threshold = AeolianPhysics.ThresholdFrictionVelocity(diameter, airDensity);
        var flux = AeolianPhysics.SaltationFluxKgPerMeterSecond(frictionVelocity, threshold, airDensity);
        var stepX = Math.Abs(windX) > 0.35 ? Math.Sign(windX) : 0;
        var stepY = Math.Abs(windY) > 0.35 ? Math.Sign(windY) : 0;
        if (stepX == 0 && stepY == 0) stepX = windX >= 0 ? 1 : -1;
        var info = new WindInfo(flux, stepX, stepY);
        store.Wind = info;
        return info;
    }

    private static bool IsSolid(VoxelSampleContext context, ColumnStore store, int x, int y, int z,
        CancellationToken cancellationToken)
    {
        var definition = context.World.Definition;
        var coordinate = context.Coordinate;
        var globalX = definition.GetGlobalSampleX(coordinate, x);
        var globalY = definition.GetGlobalSampleY(coordinate, y);
        var globalZ = (long)coordinate.Z * definition.SamplesPerChunk + z;
        var column = store.Solid.GetOrAdd((globalX, globalY), _ => new ConcurrentDictionary<long, bool>());

        if (column.TryGetValue(globalZ, out var cached)) return cached;
        var world = context.World;
        var sampler = context.RegionSampler;
        var palette = context.Palette;
        var voxelColumn = x == context.X && y == context.Y
            ? context.Column
            : new VoxelColumnData(world, sampler, coordinate, x, y);
        var densityContext = new VoxelSampleContext(world, sampler, palette, coordinate, x, y, z, default, voxelColumn);
        var density = Density.Sample(densityContext, cancellationToken);
        var materialContext = new VoxelSampleContext(world, sampler, palette, coordinate, x, y, z, density, voxelColumn);
        var material = Material.Sample(materialContext, cancellationToken);
        var karstContext = new VoxelSampleContext(world, sampler, palette, coordinate, x, y, z, material, voxelColumn);
        var karst = Karst.Sample(karstContext, cancellationToken);
        var speleothemContext = new VoxelSampleContext(world, sampler, palette, coordinate, x, y, z, karst, voxelColumn);
        var final = Speleothem.Sample(speleothemContext, cancellationToken);
        var solid = final.Density > 0;
        column[globalZ] = solid;
        return solid;
    }

    private sealed record WindInfo(double SaltationFlux, int StepX, int StepY);

    private sealed class ColumnStore
    {
        public ConcurrentDictionary<(long X, long Y), ConcurrentDictionary<long, bool>> Solid { get; } = new();
        public WindInfo? Wind { get; set; }
    }
}
