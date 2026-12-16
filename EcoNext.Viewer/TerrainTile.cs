using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace EcoNext.Viewer;

/// <summary>俯视正交投影下的一块地形瓦片，对应一个区块列（同一 X/Y 的全部 Z 区块）或同范围的标量场。</summary>
public sealed class TerrainTile : IDisposable
{
    public TerrainTile(int chunkX, int chunkY, int size, MapLayer layer, Bitmap bitmap, float[] values,
        float[]? groundElevationMeters = null, float[]? waterDepthMeters = null, ushort[]? topMaterialIds = null)
    {
        ChunkX = chunkX;
        ChunkY = chunkY;
        Size = size;
        Layer = layer;
        Bitmap = bitmap;
        Values = values;
        GroundElevationMeters = groundElevationMeters;
        WaterDepthMeters = waterDepthMeters;
        TopMaterialIds = topMaterialIds;
    }

    public int ChunkX { get; }
    public int ChunkY { get; }
    public int Size { get; }
    public MapLayer Layer { get; }
    public Bitmap Bitmap { get; }
    /// <summary>标量图层的逐采样值（材料图层中为 0）。</summary>
    public float[] Values { get; }
    /// <summary>每个采样列最高实体体素的顶面高程（米）；无实体时为 NaN（仅材料图层）。</summary>
    public float[]? GroundElevationMeters { get; }
    /// <summary>每个采样列地表水深度（米），0 表示无地表水（仅材料图层）。</summary>
    public float[]? WaterDepthMeters { get; }
    /// <summary>每个采样列最上方非空气体素的材料 ID，0 表示整列为空气（仅材料图层）。</summary>
    public ushort[]? TopMaterialIds { get; }

    public void Dispose() => Bitmap.Dispose();
}

public static class TerrainTileBuilder
{
    // 指向光源（西北上方）的单位向量。
    private const float LightX = -0.519f;
    private const float LightY = -0.519f;
    private const float LightZ = 0.679f;

    public static Task<TerrainTile> BuildAsync(TerrainWorld world, MapLayer layer, int chunkX, int chunkY,
        double sectionTopMeters, double densityMinZ, double densityMaxZ, CancellationToken cancellationToken)
    {
        if (layer == MapLayer.SurfaceMaterial)
            return BuildMaterialAsync(world, chunkX, chunkY, sectionTopMeters, cancellationToken);
        if (layer == MapLayer.UndergroundDensity)
            return BuildDensityAsync(world, chunkX, chunkY, densityMinZ, densityMaxZ, cancellationToken);
        return Task.Run(() => BuildScalar(world, layer, chunkX, chunkY, cancellationToken), cancellationToken);
    }

    private static async Task<TerrainTile> BuildMaterialAsync(TerrainWorld world, int chunkX, int chunkY,
        double sectionTopMeters, CancellationToken cancellationToken)
    {
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = settings.ChunkSize;
        var zCount = definition.VerticalChunkCount;

        var chunks = new VoxelChunk[zCount];
        for (var z = 0; z < zCount; z++)
            chunks[z] = await world.GenerateChunkAsync(new ChunkCoordinate(chunkX, chunkY, z), cancellationToken)
                .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var palette = chunks[0].Palette;
        var fluid = BuildFlags(palette, material => material.IsFluid);

        var length = size * size;
        var groundZ = new float[length];
        Array.Fill(groundZ, float.NaN);
        var waterVoxels = new float[length];
        var topIds = new ushort[length];

        // 自顶向下扫描每个采样列：最上方非空气体素决定外观，其下连续流体体素决定水深。
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var topFound = false;
            var groundFound = false;
            ushort topId = 0;
            var fluidCount = 0;
            var groundIndex = 0;

            for (var zc = zCount - 1; zc >= 0 && !groundFound; zc--)
            {
                var chunk = chunks[zc];
                var materials = chunk.StorageMaterialIds.Span;
                var storageSize = chunk.StorageSize;
                var halo = chunk.HaloSize;
                var chunkBaseZ = (long)chunks[zc].Coordinate.Z * size;
                for (var z = size - 1; z >= 0; z--)
                {
                    // 从截面高度向下扫描：忽略截面以上的体素。
                    var worldZ = settings.MinimumElevationMeters + (chunkBaseZ + z) * settings.VerticalVoxelSizeMeters;
                    if (worldZ > sectionTopMeters + 1e-6) continue;
                    var index = x + halo + storageSize * (y + halo + storageSize * (z + halo));
                    var id = materials[index];
                    if (id == VoxelMaterials.Air) continue;
                    if (!topFound)
                    {
                        topFound = true;
                        topId = id;
                    }

                    if (id < fluid.Length && fluid[id])
                    {
                        fluidCount++;
                        continue;
                    }

                    groundFound = true;
                    groundIndex = zc * size + z;
                    break;
                }
            }

            var column = x + y * size;
            if (!topFound) continue;
            topIds[column] = topId;
            if (groundFound)
            {
                groundZ[column] = groundIndex;
                waterVoxels[column] = fluidCount;
            }
        }

        // 连续高程场（含外圈 1 像素）用于跨瓦片一致的坡面光照，避免瓦片边缘法线回退产生网格接缝。
        var shadeStride = size + 2;
        var shadeHeights = new float[shadeStride * shadeStride];
        for (var sy = 0; sy < shadeStride; sy++)
        for (var sx = 0; sx < shadeStride; sx++)
        {
            var gx = (long)chunkX * size + sx - 1;
            var gy = (long)chunkY * size + sy - 1;
            shadeHeights[sx + sy * shadeStride] =
                (float)(world.Sampler.Sample(gx, gy).ElevationMeters / settings.VerticalVoxelSizeMeters);
        }

        var pixels = new int[length];
        var groundElevation = new float[length];
        var waterDepth = new float[length];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var column = x + y * size;
            var topId = topIds[column];
            var hasGround = !float.IsNaN(groundZ[column]);
            groundElevation[column] = hasGround
                ? (float)(settings.MinimumElevationMeters + groundZ[column] * settings.VerticalVoxelSizeMeters)
                : float.NaN;
            waterDepth[column] = waterVoxels[column] * (float)settings.VerticalVoxelSizeMeters;

            if (topId == VoxelMaterials.Air)
            {
                pixels[column] = 0;
                continue;
            }

            if (fluid[topId])
            {
                pixels[column] = ShadeWater(topId, waterVoxels[column]);
                continue;
            }

            var center = (x + 1) + (y + 1) * shadeStride;
            var left = shadeHeights[center - 1];
            var right = shadeHeights[center + 1];
            var down = shadeHeights[center - shadeStride];
            var up = shadeHeights[center + shadeStride];
            var nx = -(right - left) * 0.5f;
            var ny = -(up - down) * 0.5f;
            var inverseLength = 1f / MathF.Sqrt(nx * nx + ny * ny + 1f);
            var lambert = (nx * LightX + ny * LightY + LightZ) * inverseLength;
            var brightness = Math.Clamp(0.30f + lambert * 0.95f, 0.30f, 1.35f);

            var color = MaterialColor(topId);
            pixels[column] = Pack(color.R, color.G, color.B, brightness);
        }

        var bitmap = CreateBitmap(size, size, pixels);
        return new TerrainTile(chunkX, chunkY, size, MapLayer.SurfaceMaterial, bitmap, [], groundElevation,
            waterDepth, topIds);
    }

    private static async Task<TerrainTile> BuildDensityAsync(TerrainWorld world, int chunkX, int chunkY,
        double densityMinZ, double densityMaxZ, CancellationToken cancellationToken)
    {
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = settings.ChunkSize;
        var zCount = definition.VerticalChunkCount;
        var chunks = new VoxelChunk[zCount];
        for (var z = 0; z < zCount; z++)
            chunks[z] = await world.GenerateChunkAsync(new ChunkCoordinate(chunkX, chunkY, z), cancellationToken)
                .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var low = Math.Min(densityMinZ, densityMaxZ);
        var high = Math.Max(densityMinZ, densityMaxZ);
        var minElevation = settings.MinimumElevationMeters;
        var vertical = settings.VerticalVoxelSizeMeters;
        var totalZ = zCount * size;
        var zStart = Math.Clamp((int)Math.Ceiling((low - minElevation) / vertical), 0, totalZ);
        var zEnd = Math.Clamp((int)Math.Ceiling((high - minElevation) / vertical), 0, totalZ);
        var totalVoxels = Math.Max(1, zEnd - zStart);

        var palette = chunks[0].Palette;
        var nonSolid = new bool[palette.Materials.Max(m => m.Id) + 1];
        foreach (var material in palette.Materials) nonSolid[material.Id] = material.IsAir || material.IsFluid;

        var length = size * size;
        var values = new float[length];
        for (var zc = 0; zc < zCount; zc++)
        {
            var core = chunks[zc].Core.MaterialIds.Span;
            var baseZ = (long)zc * size;
            for (var lz = 0; lz < size; lz++)
            {
                var globalZ = baseZ + lz;
                if (globalZ < zStart || globalZ >= zEnd) continue;
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var id = core[x + size * (y + size * lz)];
                    if (id < nonSolid.Length && !nonSolid[id]) values[x + y * size] += 1f;
                }
            }
        }

        var pixels = new int[length];
        for (var i = 0; i < length; i++)
        {
            values[i] /= totalVoxels;
            var color = MapLayers.Colorize(MapLayer.UndergroundDensity, values[i]);
            pixels[i] = Pack(color.R, color.G, color.B, 1f);
        }

        var bitmap = CreateBitmap(size, size, pixels);
        return new TerrainTile(chunkX, chunkY, size, MapLayer.UndergroundDensity, bitmap, values);
    }

    private static TerrainTile BuildScalar(TerrainWorld world, MapLayer layer, int chunkX, int chunkY,
        CancellationToken cancellationToken)
    {
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = settings.ChunkSize;
        var length = size * size;
        var values = new float[length];
        // 高程图层的光照使用含外圈 1 像素的连续高程场，跨瓦片边缘一致，避免网格接缝。
        var elevationStride = size + 2;
        float[]? elevationHeights = null;
        if (layer == MapLayer.Elevation)
        {
            elevationHeights = new float[elevationStride * elevationStride];
            for (var sy = 0; sy < elevationStride; sy++)
            for (var sx = 0; sx < elevationStride; sx++)
            {
                var gx = (long)chunkX * size + sx - 1;
                var gy = (long)chunkY * size + sy - 1;
                elevationHeights[sx + sy * elevationStride] = (float)world.Sampler.Sample(gx, gy).ElevationMeters;
            }
        }

        for (var y = 0; y < size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var globalY = (long)chunkY * size + y;
            var worldY = definition.GetWorldY(globalY);
            for (var x = 0; x < size; x++)
            {
                var globalX = (long)chunkX * size + x;
                var worldX = definition.GetWorldX(globalX);
                var column = x + y * size;
                float value;
                switch (layer)
                {
                    case MapLayer.Elevation:
                    {
                        value = elevationHeights![(x + 1) + (y + 1) * elevationStride];
                        break;
                    }
                    case MapLayer.WaterDepth:
                        value = (float)world.Sampler.Sample(globalX, globalY).WaterDepthMeters;
                        break;
                    case MapLayer.Flow:
                        value = (float)world.Sampler.Sample(globalX, globalY).Flow;
                        break;
                    case MapLayer.Precipitation:
                        value = (float)world.Sampler.Sample(globalX, globalY).PrecipitationMillimetersPerYear;
                        break;
                    case MapLayer.Temperature:
                        value = (float)world.Sampler.Sample(globalX, globalY).TemperatureCelsius;
                        break;
                    case MapLayer.Tectonics:
                        value = (float)world.SampleTectonics(worldX, worldY).BoundaryDistanceMeters;
                        break;
                    case MapLayer.Volcanism:
                        value = (float)world.SampleTectonics(worldX, worldY).VolcanicActivity;
                        break;
                    case MapLayer.Evaporation:
                        value = (float)world.SampleClimate(worldX, worldY).EvaporationMillimetersPerYear;
                        break;
                    case MapLayer.OceanCurrent:
                    {
                        var current = world.SampleOceanCurrent(worldX, worldY);
                        value = current is { } c ? c.CurrentMetersPerSecond.Length() : float.NaN;
                        break;
                    }
                    default:
                    {
                        var elevation = world.SampleMacroTerrain(worldX, worldY).InitialElevationMeters;
                        var air = world.SampleAtmosphere(worldX, worldY, elevation);
                        if (air is not { } a)
                        {
                            value = float.NaN;
                            break;
                        }

                        value = layer switch
                        {
                            MapLayer.Pressure => (float)a.PressurePascals,
                            MapLayer.Humidity => (float)a.RelativeHumidity,
                            MapLayer.Wind => a.WindMetersPerSecond.Length(),
                            _ => float.NaN
                        };
                        break;
                    }
                }

                values[column] = value;
            }
        }

        var pixels = new int[length];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var column = x + y * size;
            var color = layer == MapLayer.Tectonics
                ? MapLayers.ColorizeTectonic(world.SampleTectonics(
                    definition.GetWorldX((long)chunkX * size + x), definition.GetWorldY((long)chunkY * size + y)))
                : MapLayers.Colorize(layer, values[column]);
            var brightness = 1f;
            if (elevationHeights is not null)
            {
                var centerIndex = (x + 1) + (y + 1) * elevationStride;
                var left = elevationHeights[centerIndex - 1];
                var right = elevationHeights[centerIndex + 1];
                var down = elevationHeights[centerIndex - elevationStride];
                var up = elevationHeights[centerIndex + elevationStride];
                var nx = -(right - left) * 0.5f;
                var ny = -(up - down) * 0.5f;
                var inverseLength = 1f / MathF.Sqrt(nx * nx + ny * ny + 1f);
                var lambert = (nx * LightX + ny * LightY + LightZ) * inverseLength;
                brightness = Math.Clamp(0.30f + lambert * 0.95f, 0.30f, 1.35f);
            }

            pixels[column] = Pack(color.R, color.G, color.B, brightness);
        }

        var bitmap = CreateBitmap(size, size, pixels);
        return new TerrainTile(chunkX, chunkY, size, layer, bitmap, values);
    }

    private static Bitmap CreateBitmap(int width, int height, int[] pixels)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly,
            PixelFormat.Format32bppRgb);
        try
        {
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    private static bool[] BuildFlags(MaterialPalette palette, Func<VoxelMaterialDefinition, bool> predicate)
    {
        var maxId = 0;
        foreach (var material in palette.Materials) maxId = Math.Max(maxId, material.Id);
        var flags = new bool[maxId + 1];
        foreach (var material in palette.Materials) flags[material.Id] = predicate(material);
        return flags;
    }

    private static float HeightAt(float[] heights, int x, int y, int size, float fallback)
    {
        if ((uint)x >= (uint)size || (uint)y >= (uint)size) return fallback;
        var value = heights[x + y * size];
        return float.IsNaN(value) ? fallback : value;
    }

    private static int ShadeWater(ushort materialId, float depthVoxels)
    {
        var fresh = materialId == VoxelMaterials.FreshWater;
        var shallow = fresh ? (r: 104, g: 160, b: 198) : (r: 78, g: 130, b: 174);
        var deep = fresh ? (r: 28, g: 76, b: 136) : (r: 16, g: 48, b: 100);
        var t = Math.Clamp(depthVoxels / 10f, 0f, 1f);
        return Pack(
            (byte)(shallow.r + (deep.r - shallow.r) * t),
            (byte)(shallow.g + (deep.g - shallow.g) * t),
            (byte)(shallow.b + (deep.b - shallow.b) * t),
            1f);
    }

    private static int Pack(byte r, byte g, byte b, float brightness)
    {
        var rr = (int)Math.Clamp(r * brightness, 0f, 255f);
        var gg = (int)Math.Clamp(g * brightness, 0f, 255f);
        var bb = (int)Math.Clamp(b * brightness, 0f, 255f);
        return rr << 16 | gg << 8 | bb;
    }

    private static Color MaterialColor(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => Color.FromArgb(152, 143, 136),
        VoxelMaterials.Basalt => Color.FromArgb(84, 84, 94),
        VoxelMaterials.Sandstone => Color.FromArgb(203, 172, 118),
        VoxelMaterials.Limestone => Color.FromArgb(196, 190, 170),
        VoxelMaterials.Shale => Color.FromArgb(112, 116, 122),
        VoxelMaterials.Soil => Color.FromArgb(116, 84, 58),
        VoxelMaterials.Sand => Color.FromArgb(224, 205, 152),
        VoxelMaterials.Gravel => Color.FromArgb(156, 146, 132),
        VoxelMaterials.Snow => Color.FromArgb(244, 248, 255),
        VoxelMaterials.Ice => Color.FromArgb(198, 228, 244),
        VoxelMaterials.FreshWater => Color.FromArgb(58, 110, 168),
        VoxelMaterials.SaltWater => Color.FromArgb(32, 74, 132),
        VoxelMaterials.Clay => Color.FromArgb(172, 116, 96),
        VoxelMaterials.GrassSod => Color.FromArgb(98, 142, 74),
        VoxelMaterials.Andesite => Color.FromArgb(142, 108, 98),
        VoxelMaterials.Tuff => Color.FromArgb(182, 164, 136),
        VoxelMaterials.Marble => Color.FromArgb(222, 214, 206),
        VoxelMaterials.Gneiss => Color.FromArgb(124, 114, 132),
        _ => Color.FromArgb(255, 0, 255)
    };
}
