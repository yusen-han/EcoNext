namespace EcoNext.Query;

/// <summary>世界坐标轴对齐包围盒（米）。</summary>
public readonly record struct WorldBounds(
    double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)
{
    /// <summary>获取 X 方向跨度（米）。</summary>
    public double SizeX => MaxX - MinX;
    /// <summary>获取 Y 方向跨度（米）。</summary>
    public double SizeY => MaxY - MinY;
    /// <summary>获取 Z 方向跨度（米）。</summary>
    public double SizeZ => MaxZ - MinZ;

    /// <summary>判断点是否位于包围盒内（含边界）。</summary>
    public bool Contains(double x, double y, double z) =>
        x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;

    /// <summary>判断点是否位于包围盒内（含边界）。</summary>
    public bool Contains(in WorldPosition position) =>
        Contains(position.X, position.Y, position.Z);

    /// <summary>以中心与各轴尺寸构造包围盒。</summary>
    public static WorldBounds FromCenter(WorldPosition center, double sizeX, double sizeY, double sizeZ) =>
        new(center.X - sizeX * 0.5, center.Y - sizeY * 0.5, center.Z - sizeZ * 0.5,
            center.X + sizeX * 0.5, center.Y + sizeY * 0.5, center.Z + sizeZ * 0.5);
}

/// <summary>体素范围检索的过滤条件；未设置的条件不过滤。</summary>
public sealed record VoxelQueryFilter
{
    /// <summary>允许的材料 ID 集合；为 null 时匹配任意材料。</summary>
    public IReadOnlyCollection<ushort>? MaterialIds { get; init; }
    /// <summary>体素中心最低世界高程（米）。</summary>
    public double? MinimumElevationMeters { get; init; }
    /// <summary>体素中心最高世界高程（米）。</summary>
    public double? MaximumElevationMeters { get; init; }
    /// <summary>有符号密度下限（正值为实体）。</summary>
    public double? MinimumDensity { get; init; }
    /// <summary>有符号密度上限。</summary>
    public double? MaximumDensity { get; init; }
    /// <summary>最多返回的匹配数；为 null 时返回全部。</summary>
    public int? Limit { get; init; }
}

/// <summary>体素范围检索命中的样本。</summary>
public readonly record struct VoxelQueryMatch(
    ChunkCoordinate Chunk, WorldPosition Position, VoxelCell Cell);

/// <summary>射线与体素实体表面的命中结果。</summary>
public readonly record struct RaycastHit(
    WorldPosition Position, WorldPosition Normal, ushort MaterialId, double DistanceMeters, ChunkCoordinate Chunk);

/// <summary>作用于 <see cref="TerrainWorld"/> 的体素查询扩展：列查询、射线步进与范围检索。</summary>
public static class TerrainQueries
{
    /// <summary>生成并读取指定世界水平位置最近体素列的完整垂直剖面。</summary>
    public static async Task<VoxelColumn> QueryColumnAsync(this TerrainWorld world, double worldX, double worldY,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!double.IsFinite(worldX) || !double.IsFinite(worldY))
            throw new ArgumentException("Column coordinates must be finite.", nameof(worldX));
        var definition = world.Definition;
        var samples = definition.SamplesPerChunk;
        var spacing = definition.VoxelSizeMeters;
        var globalX = (long)Math.Round(worldX / spacing, MidpointRounding.AwayFromZero);
        var globalY = (long)Math.Round(worldY / spacing, MidpointRounding.AwayFromZero);
        var chunkX = FloorDiv(globalX, samples);
        var chunkY = FloorDiv(globalY, samples);
        var localX = (int)(globalX - chunkX * samples);
        var localY = (int)(globalY - chunkY * samples);
        var verticalCount = definition.VerticalChunkCount;
        var total = verticalCount * samples;
        var size = samples + 2;
        var densities = new double[total];
        var materials = new ushort[total];
        for (var chunkZ = 0; chunkZ < verticalCount; chunkZ++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var coordinate = new ChunkCoordinate(checked((int)chunkX), checked((int)chunkY), chunkZ);
            var chunk = await world.GenerateChunkAsync(coordinate, cancellationToken).ConfigureAwait(false);
            var densitySpan = chunk.StorageDensities.Span;
            var materialSpan = chunk.StorageMaterialIds.Span;
            for (var localZ = 0; localZ < samples; localZ++)
            {
                var index = (localX + 1) + size * ((localY + 1) + size * (localZ + 1));
                var destination = chunkZ * samples + localZ;
                densities[destination] = densitySpan[index];
                materials[destination] = materialSpan[index];
            }
        }

        return new VoxelColumn(globalX * spacing, globalY * spacing, spacing,
            definition.Settings.MinimumElevationMeters, densities, materials);
    }

    /// <summary>
    /// 沿射线以半体素步进采样有符号密度场，检测进入实体的首个表面并用二分细化；
    /// 命中点法线取密度场梯度反方向；起点已在实体内时返回距离 0 的命中。
    /// </summary>
    public static async Task<RaycastHit?> RaycastAsync(this TerrainWorld world, WorldPosition origin,
        WorldPosition direction, double maxDistanceMeters = 1024, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!double.IsFinite(origin.X) || !double.IsFinite(origin.Y) || !double.IsFinite(origin.Z))
            throw new ArgumentException("Ray origin must be finite.", nameof(origin));
        if (!double.IsFinite(maxDistanceMeters) || maxDistanceMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxDistanceMeters), "Maximum distance must be positive.");
        var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (!double.IsFinite(length) || length <= 1e-12)
            throw new ArgumentException("Ray direction must be finite and non-zero.", nameof(direction));
        var dirX = direction.X / length;
        var dirY = direction.Y / length;
        var dirZ = direction.Z / length;

        var definition = world.Definition;
        var settings = definition.Settings;
        var samples = definition.SamplesPerChunk;
        var size = samples + 2;
        var spacing = definition.VoxelSizeMeters;
        var verticalCount = definition.VerticalChunkCount;
        var minZ = settings.MinimumElevationMeters;
        var maxSampleZ = (long)verticalCount * samples;
        var chunks = new Dictionary<ChunkCoordinate, VoxelChunk>();

        async ValueTask<VoxelChunk> GetChunkAsync(long chunkX, long chunkY, int chunkZ)
        {
            var coordinate = new ChunkCoordinate(checked((int)chunkX), checked((int)chunkY), chunkZ);
            if (chunks.TryGetValue(coordinate, out var cached)) return cached;
            var chunk = await world.GenerateChunkAsync(coordinate, cancellationToken).ConfigureAwait(false);
            chunks[coordinate] = chunk;
            return chunk;
        }

        async ValueTask<double> SampleDensityAsync(double sampleX, double sampleY, double sampleZ)
        {
            if (sampleZ < -1) return 1;
            if (sampleZ > maxSampleZ) return -1;
            var chunkZ = (int)Math.Floor(sampleZ / samples);
            if (chunkZ < 0) chunkZ = 0;
            else if (chunkZ >= verticalCount) chunkZ = verticalCount - 1;
            var chunkX = FloorDiv((long)Math.Floor(sampleX), samples);
            var chunkY = FloorDiv((long)Math.Floor(sampleY), samples);
            var chunk = await GetChunkAsync(chunkX, chunkY, chunkZ).ConfigureAwait(false);
            return Trilinear(chunk.StorageDensities.Span, size,
                sampleX - (double)chunkX * samples,
                sampleY - (double)chunkY * samples,
                sampleZ - (double)chunkZ * samples, samples);
        }

        async ValueTask<RaycastHit> BuildHitAsync(double distance)
        {
            var px = origin.X + dirX * distance;
            var py = origin.Y + dirY * distance;
            var pz = origin.Z + dirZ * distance;
            var sampleX = px / spacing;
            var sampleY = py / spacing;
            var sampleZ = (pz - minZ) / spacing;
            var chunkZ = Math.Clamp((int)Math.Floor(sampleZ / samples), 0, verticalCount - 1);
            var chunkX = FloorDiv((long)Math.Floor(sampleX), samples);
            var chunkY = FloorDiv((long)Math.Floor(sampleY), samples);
            var chunk = await GetChunkAsync(chunkX, chunkY, chunkZ).ConfigureAwait(false);
            var localX = sampleX - (double)chunkX * samples;
            var localY = sampleY - (double)chunkY * samples;
            var localZ = sampleZ - (double)chunkZ * samples;
            var densities = chunk.StorageDensities.Span;
            var materials = chunk.StorageMaterialIds.Span;

            // 命中点所在单元 8 个角点中密度最大的实体角点决定表面材料。
            var i0 = Math.Clamp((int)Math.Floor(localX), -1, samples - 1);
            var j0 = Math.Clamp((int)Math.Floor(localY), -1, samples - 1);
            var k0 = Math.Clamp((int)Math.Floor(localZ), -1, samples - 1);
            var bestDensity = double.NegativeInfinity;
            ushort bestMaterial = VoxelMaterials.Air;
            for (var dz = 0; dz <= 1; dz++)
            for (var dy = 0; dy <= 1; dy++)
            for (var dx = 0; dx <= 1; dx++)
            {
                var index = StorageIndex(i0 + dx, j0 + dy, k0 + dz, size);
                if (densities[index] <= bestDensity) continue;
                bestDensity = densities[index];
                bestMaterial = materials[index];
            }

            const double delta = 0.25;
            var gx = Trilinear(densities, size, localX + delta, localY, localZ, samples) -
                     Trilinear(densities, size, localX - delta, localY, localZ, samples);
            var gy = Trilinear(densities, size, localX, localY + delta, localZ, samples) -
                     Trilinear(densities, size, localX, localY - delta, localZ, samples);
            var gz = Trilinear(densities, size, localX, localY, localZ + delta, samples) -
                     Trilinear(densities, size, localX, localY, localZ - delta, samples);
            var gradientLength = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            double nx, ny, nz;
            if (gradientLength > 1e-12)
            {
                nx = -gx / gradientLength;
                ny = -gy / gradientLength;
                nz = -gz / gradientLength;
            }
            else
            {
                nx = -dirX;
                ny = -dirY;
                nz = -dirZ;
            }

            return new RaycastHit(new WorldPosition(px, py, pz), new WorldPosition(nx, ny, nz),
                bestMaterial, distance, chunk.Coordinate);
        }

        var initial = await SampleDensityAsync(origin.X / spacing, origin.Y / spacing,
            (origin.Z - minZ) / spacing).ConfigureAwait(false);
        if (initial > 0) return await BuildHitAsync(0).ConfigureAwait(false);

        var step = spacing * 0.5;
        var previousDensity = initial;
        var t = 0.0;
        while (t < maxDistanceMeters)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nextT = Math.Min(t + step, maxDistanceMeters);
            var nextSampleX = (origin.X + dirX * nextT) / spacing;
            var nextSampleY = (origin.Y + dirY * nextT) / spacing;
            var nextSampleZ = (origin.Z + dirZ * nextT - minZ) / spacing;
            var nextDensity = await SampleDensityAsync(nextSampleX, nextSampleY, nextSampleZ).ConfigureAwait(false);
            if (previousDensity <= 0 && nextDensity > 0)
            {
                var low = t;
                var high = nextT;
                for (var i = 0; i < 32; i++)
                {
                    var middle = (low + high) * 0.5;
                    var middleDensity = await SampleDensityAsync(
                        (origin.X + dirX * middle) / spacing,
                        (origin.Y + dirY * middle) / spacing,
                        (origin.Z + dirZ * middle - minZ) / spacing).ConfigureAwait(false);
                    if (middleDensity > 0) high = middle;
                    else low = middle;
                }
                return await BuildHitAsync((low + high) * 0.5).ConfigureAwait(false);
            }
            previousDensity = nextDensity;
            t = nextT;
            if (t >= maxDistanceMeters) break;
        }
        return null;
    }

    /// <summary>检索与包围盒相交的区块内满足材料、高程、密度条件与数量上限的体素样本。</summary>
    public static async Task<IReadOnlyList<VoxelQueryMatch>> SearchVoxelsAsync(this TerrainWorld world,
        WorldBounds bounds, VoxelQueryFilter? filter = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!(bounds.MinX <= bounds.MaxX) || !(bounds.MinY <= bounds.MaxY) || !(bounds.MinZ <= bounds.MaxZ))
            throw new ArgumentException("World bounds must be ordered.", nameof(bounds));
        filter ??= new VoxelQueryFilter();
        if (filter.Limit is <= 0)
            throw new ArgumentOutOfRangeException(nameof(filter), "Limit must be positive.");
        var definition = world.Definition;
        var settings = definition.Settings;
        var samples = definition.SamplesPerChunk;
        var size = samples + 2;
        var spacing = definition.VoxelSizeMeters;
        var physical = WorldDefinition.ChunkPhysicalSizeMeters;
        var minZ = settings.MinimumElevationMeters;
        var verticalCount = definition.VerticalChunkCount;
        var chunkX0 = (long)Math.Floor(bounds.MinX / physical);
        var chunkX1 = (long)Math.Floor(bounds.MaxX / physical);
        var chunkY0 = (long)Math.Floor(bounds.MinY / physical);
        var chunkY1 = (long)Math.Floor(bounds.MaxY / physical);
        var chunkZ0 = Math.Clamp((int)Math.Floor((bounds.MinZ - minZ) / physical), 0, verticalCount - 1);
        var chunkZ1 = Math.Clamp((int)Math.Floor((bounds.MaxZ - minZ) / physical), 0, verticalCount - 1);
        HashSet<ushort>? materials = filter.MaterialIds is null ? null : new HashSet<ushort>(filter.MaterialIds);
        var results = new List<VoxelQueryMatch>();
        for (var chunkZ = chunkZ0; chunkZ <= chunkZ1; chunkZ++)
        for (var chunkY = chunkY0; chunkY <= chunkY1; chunkY++)
        for (var chunkX = chunkX0; chunkX <= chunkX1; chunkX++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var coordinate = new ChunkCoordinate(checked((int)chunkX), checked((int)chunkY), chunkZ);
            var chunk = await world.GenerateChunkAsync(coordinate, cancellationToken).ConfigureAwait(false);
            var densities = chunk.StorageDensities.Span;
            var materialIds = chunk.StorageMaterialIds.Span;
            var origin = chunk.Origin;
            for (var localZ = 0; localZ < samples; localZ++)
            {
                var z = origin.Z + localZ * spacing;
                if (z < bounds.MinZ || z > bounds.MaxZ) continue;
                if (filter.MinimumElevationMeters.HasValue && z < filter.MinimumElevationMeters.Value) continue;
                if (filter.MaximumElevationMeters.HasValue && z > filter.MaximumElevationMeters.Value) continue;
                for (var localY = 0; localY < samples; localY++)
                {
                    var y = origin.Y + localY * spacing;
                    if (y < bounds.MinY || y > bounds.MaxY) continue;
                    for (var localX = 0; localX < samples; localX++)
                    {
                        var x = origin.X + localX * spacing;
                        if (x < bounds.MinX || x > bounds.MaxX) continue;
                        var index = StorageIndex(localX, localY, localZ, size);
                        var density = densities[index];
                        var materialId = materialIds[index];
                        if (materials is not null && !materials.Contains(materialId)) continue;
                        if (filter.MinimumDensity.HasValue && density < filter.MinimumDensity.Value) continue;
                        if (filter.MaximumDensity.HasValue && density > filter.MaximumDensity.Value) continue;
                        results.Add(new VoxelQueryMatch(coordinate, new WorldPosition(x, y, z),
                            new VoxelCell(density, materialId)));
                        if (filter.Limit.HasValue && results.Count >= filter.Limit.Value) return results;
                    }
                }
            }
        }
        return results;
    }

    private static int StorageIndex(int x, int y, int z, int size) =>
        x + 1 + size * (y + 1 + size * (z + 1));

    private static double Trilinear(ReadOnlySpan<double> data, int size,
        double x, double y, double z, int samples)
    {
        var cx = Math.Clamp(x, -1, samples);
        var cy = Math.Clamp(y, -1, samples);
        var cz = Math.Clamp(z, -1, samples);
        var i0 = (int)Math.Floor(cx);
        if (i0 >= samples) i0 = samples - 1;
        var j0 = (int)Math.Floor(cy);
        if (j0 >= samples) j0 = samples - 1;
        var k0 = (int)Math.Floor(cz);
        if (k0 >= samples) k0 = samples - 1;
        var fx = cx - i0;
        var fy = cy - j0;
        var fz = cz - k0;
        var i1 = i0 + 1;
        var j1 = j0 + 1;
        var k1 = k0 + 1;
        var c000 = data[StorageIndex(i0, j0, k0, size)];
        var c100 = data[StorageIndex(i1, j0, k0, size)];
        var c010 = data[StorageIndex(i0, j1, k0, size)];
        var c110 = data[StorageIndex(i1, j1, k0, size)];
        var c001 = data[StorageIndex(i0, j0, k1, size)];
        var c101 = data[StorageIndex(i1, j0, k1, size)];
        var c011 = data[StorageIndex(i0, j1, k1, size)];
        var c111 = data[StorageIndex(i1, j1, k1, size)];
        var c00 = c000 + (c100 - c000) * fx;
        var c10 = c010 + (c110 - c010) * fx;
        var c01 = c001 + (c101 - c001) * fx;
        var c11 = c011 + (c111 - c011) * fx;
        var c0 = c00 + (c10 - c00) * fy;
        var c1 = c01 + (c11 - c01) * fy;
        return c0 + (c1 - c0) * fz;
    }

    private static long FloorDiv(long value, long divisor)
    {
        var quotient = value / divisor;
        if ((value ^ divisor) < 0 && value % divisor != 0) quotient--;
        return quotient;
    }
}
