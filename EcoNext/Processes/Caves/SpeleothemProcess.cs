using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace EcoNext.Processes;

/// <summary>
/// 洞穴次生沉积体素过程：仅在既有岩溶洞穴空腔中运行（不生成洞穴本身）。
/// 由当前列及邻列的岩溶后固体剖面确定洞顶/洞底，按裂隙网络与上覆水头给出滴率，由土壤 CO₂ 与洞穴脱气给出过饱和度，
/// 以质量守恒计算石钟乳向下、石笋向上生长与相遇形成的石柱，并写入次生方解石材料。
/// 关闭 <see cref="WorldSettings.SpeleothemEnabled"/> 时无任何残留形态。
/// </summary>
public sealed class SpeleothemProcess : IVoxelScaleProcess, IVoxelSampleProcess
{
    private static readonly VoxelDensityProcess Density = new();
    private static readonly VoxelMaterialProcess Material = new();
    private static readonly KarstChemicalWeatheringProcess Karst = new();
    private static readonly ConditionalWeakTable<VoxelColumnData, ColumnStore> Stores = new();

    /// <inheritdoc/>
    public string Id => "terrain.voxel.speleothem";
    /// <inheritdoc/>
    public int Version => 2;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.karst"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.speleothem"];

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
        if (!settings.SpeleothemEnabled || settings.CaveStrength <= 0 || settings.GeologicalTimeYears <= 0)
            return previous;
        // 只作用于洞穴空腔（岩溶溶蚀产生的空气或充水空腔，分别对应渗流带与潜流带沉积）。
        if (previous.Density > 0) return previous;
        if (previous.MaterialId != VoxelMaterials.Air && previous.MaterialId != VoxelMaterials.FreshWater)
            return previous;
        var region = context.Region;
        var position = context.Position;
        if (position.Z > region.ElevationMeters - 2) return previous;
        if (position.Z <= context.World.Definition.Settings.MinimumElevationMeters + 1) return previous;

        var definition = context.World.Definition;
        var voxel = definition.VoxelSizeMeters;
        var maxScan = Math.Max(6, (int)Math.Ceiling(64.0 / voxel));
        var store = Stores.GetValue(context.Column, _ => new ColumnStore());
        var x = context.X;
        var y = context.Y;

        // 1. 向上/向下寻找洞顶与洞底固体边界。
        var ceilingZ = int.MinValue;
        for (var dz = 1; dz <= maxScan; dz++)
        {
            if (!IsSolid(context, store, x, y, context.Z + dz, cancellationToken)) continue;
            ceilingZ = context.Z + dz;
            break;
        }

        if (ceilingZ == int.MinValue) return previous;
        var floorZ = int.MinValue;
        for (var dz = 1; dz <= maxScan; dz++)
        {
            if (!IsSolid(context, store, x, y, context.Z - dz, cancellationToken)) continue;
            floorZ = context.Z - dz;
            break;
        }

        if (floorZ == int.MinValue) floorZ = ceilingZ - maxScan * 2;
        var ceilingSurface = definition.GetWorldZ(context.Coordinate, ceilingZ) - 0.5 * voxel;
        var floorSurface = definition.GetWorldZ(context.Coordinate, floorZ) + 0.5 * voxel;
        var caveHeight = ceilingSurface - floorSurface;
        if (caveHeight <= 0.05) return previous;

        // 2. 裂隙补给与滴水速率：裂隙开度来自与岩溶一致的三维裂隙场，上覆水头取区域地表到洞顶高度。
        var ceilingWorld = definition.GetWorldZ(context.Coordinate, ceilingZ);
        var seed = settings.Seed;
        var fracture = Noise.Fbm3(position.X / 220, position.Y / 220, ceilingWorld / 140, seed + 151, 3) * 0.5 + 0.5;
        var aperture = 0.0003 + 0.002 * fracture;
        var head = Math.Max(1, region.ElevationMeters - ceilingSurface);
        var drip = SpeleothemPhysics.DripRateLitersPerYear(region.PrecipitationMillimetersPerYear,
            context.Column.RechargeFactor, aperture, head);

        // 洞顶形态汇聚：相邻列洞顶更低（凹处）时滴水汇聚增强，凸处减弱（滴水点竞争与分布）。
        var neighborCeiling = 0.0;
        var neighborCount = 0;
        int[] dx = [1, -1, 0, 0];
        int[] dy = [0, 0, 1, -1];
        for (var d = 0; d < 4; d++)
        {
            for (var dz = 1; dz <= maxScan; dz++)
            {
                if (!IsSolid(context, store, x + dx[d], y + dy[d], context.Z + dz, cancellationToken)) continue;
                neighborCeiling += definition.GetWorldZ(context.Coordinate, context.Z + dz);
                neighborCount++;
                break;
            }
        }

        if (neighborCount > 0)
        {
            var average = neighborCeiling / neighborCount;
            var convergence = Math.Clamp(0.5 + (average - ceilingWorld) / Math.Max(0.05, voxel) * 0.25, 0.25, 1.5);
            drip *= convergence;
        }

        if (drip <= 0) return previous;

        // 3. 水化学与沉积速率：土壤 CO₂ 平衡钙浓度 → 洞穴脱气过饱和 → 质量守恒沉积速率。
        var temperature = region.TemperatureCelsius;
        var calcium = SpeleothemPhysics.DripCalciumMolPerLiter(temperature, context.Column.Moisture);
        var supersaturation = SpeleothemPhysics.SupersaturationMolPerLiter(temperature, calcium);
        if (supersaturation <= 0) return previous;
        var rate = SpeleothemPhysics.DepositionRateMetersPerYear(drip, supersaturation);
        var effectiveYears = settings.GeologicalTimeYears * settings.CaveStrength * 0.02;
        var stalactiteLength = SpeleothemPhysics.GrowthLengthMeters(rate, effectiveYears);
        if (stalactiteLength <= 0) return previous;
        var stalagmiteHeight = stalactiteLength * SpeleothemPhysics.StalagmiteShare;
        var cellZ = position.Z;

        // 4. 石柱（贯通）或石钟乳/石笋的几何占据判断。
        if (stalactiteLength + stalagmiteHeight >= caveHeight)
        {
            var radius = SpeleothemPhysics.ColumnRadiusMeters(drip, supersaturation, effectiveYears, caveHeight);
            if (radius > 0.1 * voxel && cellZ >= floorSurface && cellZ <= ceilingSurface)
                return new VoxelCell(1.0, VoxelMaterials.Calcite);
            return previous;
        }

        var depthFromCeiling = ceilingSurface - cellZ;
        if (depthFromCeiling >= 0 && depthFromCeiling <= stalactiteLength)
            return new VoxelCell(1.0, VoxelMaterials.Calcite);
        var heightAboveFloor = cellZ - floorSurface;
        if (heightAboveFloor >= 0 && heightAboveFloor <= stalagmiteHeight)
            return new VoxelCell(1.0, VoxelMaterials.Calcite);
        return previous;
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
        var solid = karst.Density > 0;
        column[globalZ] = solid;
        return solid;
    }

    private sealed class ColumnStore
    {
        public ConcurrentDictionary<(long X, long Y), ConcurrentDictionary<long, bool>> Solid { get; } = new();
    }
}
