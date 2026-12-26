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
    // 地表材料/高程瓦片的超采样倍数：每个体素列渲染为 4×4 像素，边缘更细腻、晕渲连续。
    private const int SuperSample = 4;

    public static Task<TerrainTile> BuildAsync(TerrainWorld world, MapLayer layer, int chunkX, int chunkY,
        double sectionTopMeters, double densityMinZ, double densityMaxZ, CancellationToken cancellationToken)
    {
        if (layer == MapLayer.SurfaceMaterial)
            return BuildMaterialAsync(world, chunkX, chunkY, sectionTopMeters, cancellationToken);
        if (layer == MapLayer.UndergroundDensity)
            return BuildDensityAsync(world, chunkX, chunkY, densityMinZ, densityMaxZ, cancellationToken);
        if (layer is MapLayer.OutputSamples or MapLayer.CompressionError)
            return BuildCompressionAsync(world, layer, chunkX, chunkY, sectionTopMeters, cancellationToken);
        return Task.Run(() => BuildScalar(world, layer, chunkX, chunkY, cancellationToken), cancellationToken);
    }

    private static async Task<TerrainTile> BuildMaterialAsync(TerrainWorld world, int chunkX, int chunkY,
        double sectionTopMeters, CancellationToken cancellationToken)
    {
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = definition.SamplesPerChunk;
        var zCount = definition.VerticalChunkCount;

        // 预热该列所属模拟区（区域求解在独立线程完成），避免多个垂直区块并发构建时在区域锁上排队并占用区块并发额度。
        await Task.Run(() => world.Sampler.Sample((long)chunkX * size, (long)chunkY * size), cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var length = size * size;
        // 按区域地表/水面/冰面高程为每列估算需要扫描的垂直区块范围：
        // 高于地表（含细节幅度与冰/水）的区块必为空气，低于地表以下一个区块的体素不会成为最上方非空气体素。
        var columnSamples = new RegionSample[length];
        Parallel.For(0, size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var globalY = (long)chunkY * size + y;
            for (var x = 0; x < size; x++)
            {
                var globalX = (long)chunkX * size + x;
                columnSamples[x + y * size] = world.Sampler.Sample(globalX, globalY);
            }
        });
        var chunkPhysical = WorldDefinition.ChunkPhysicalSizeMeters;
        var minElevation = settings.MinimumElevationMeters;
        var columnTopChunk = new int[length];
        var columnBottomChunk = new int[length];
        var minChunkZ = zCount - 1;
        var maxChunkZ = 0;
        for (var column = 0; column < length; column++)
        {
            var sample = columnSamples[column];
            var surfaceTop = Math.Max(sample.ElevationMeters + Math.Max(0, sample.GlacierIceThicknessMeters),
                sample.WaterDepthMeters > 0.01 ? sample.WaterSurfaceElevationMeters : sample.ElevationMeters);
            // 细节噪声幅度上限约 7 m、风蚀磨蚀量级数米，留 16 m 余量覆盖细节、岸线水位与浮点边界，避免为余量多生成整块空/深区块。
            var scanTop = Math.Min(sectionTopMeters, surfaceTop + 16.0);
            var scanBottom = Math.Min(sample.ElevationMeters, scanTop) - 16.0;
            var zHi = Math.Clamp((int)Math.Floor((scanTop - minElevation) / chunkPhysical), 0, zCount - 1);
            var zLo = Math.Clamp((int)Math.Floor((scanBottom - minElevation) / chunkPhysical), 0, zCount - 1);
            if (zLo > zHi) zLo = zHi;
            columnTopChunk[column] = zHi;
            columnBottomChunk[column] = zLo;
            if (zLo < minChunkZ) minChunkZ = zLo;
            if (zHi > maxChunkZ) maxChunkZ = zHi;
        }

        var chunks = new VoxelChunk?[zCount];
        var rangeCount = maxChunkZ - minChunkZ + 1;
        var chunkTasks = new Task<VoxelChunk>[rangeCount];
        for (var i = 0; i < rangeCount; i++)
            chunkTasks[i] = world.GenerateChunkAsync(new ChunkCoordinate(chunkX, chunkY, minChunkZ + i), cancellationToken);
        var builtChunks = await Task.WhenAll(chunkTasks).ConfigureAwait(false);
        for (var i = 0; i < rangeCount; i++) chunks[minChunkZ + i] = builtChunks[i];
        cancellationToken.ThrowIfCancellationRequested();

        var firstChunk = chunks[minChunkZ]!;
        var palette = firstChunk.Palette;
        var fluid = BuildFlags(palette, material => material.IsFluid);

        var groundZ = new float[length];
        Array.Fill(groundZ, float.NaN);
        var waterVoxels = new float[length];
        var topIds = new ushort[length];
        var groundTopIds = new ushort[length];
        var landColors = new int[length];

        // 自顶向下扫描每个采样列：最上方非空气体素决定外观，其下连续流体体素决定水深。
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var column = x + y * size;
            var topFound = false;
            var groundFound = false;
            ushort topId = 0;
            ushort groundId = 0;
            var fluidCount = 0;
            var groundIndex = 0;

            for (var zc = columnTopChunk[column]; zc >= columnBottomChunk[column] && !groundFound; zc--)
            {
                var chunk = chunks[zc];
                if (chunk is null) continue;
                var materials = chunk.StorageMaterialIds.Span;
                var storageSize = chunk.StorageSize;
                var halo = chunk.HaloSize;
                var chunkBaseZ = (long)chunk.Coordinate.Z * size;
                for (var z = size - 1; z >= 0; z--)
                {
                    // 从截面高度向下扫描：忽略截面以上的体素。
                    var worldZ = minElevation + (chunkBaseZ + z) * definition.VoxelSizeMeters;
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
                    groundId = id;
                    groundIndex = zc * size + z;
                    break;
                }
            }

            groundTopIds[column] = groundId;
            // 地表水以连续的水深/水面场为准（而非体素流体计数）：粗精度世界水深不足一个体素时，
            // 体素列里可能没有水层格心，直接用连续场着色可避免湖泊/河流呈现点阵或斜线斑。
            var surfaceSample = columnSamples[column];
            if (surfaceSample.WaterDepthMeters > 0.03)
            {
                topIds[column] = surfaceSample.ElevationMeters > settings.SeaLevelMeters
                    ? VoxelMaterials.FreshWater
                    : VoxelMaterials.SaltWater;
                waterVoxels[column] = (float)(surfaceSample.WaterDepthMeters / definition.VoxelSizeMeters);
                groundZ[column] = (float)((surfaceSample.ElevationMeters - minElevation) / definition.VoxelSizeMeters);
                continue;
            }

            if (!topFound) continue;
            topIds[column] = topId;
            if (groundFound)
            {
                groundZ[column] = groundIndex;
                waterVoxels[column] = fluidCount;
            }
        }

        // 连续高程场（含外圈 1 像素）用于跨瓦片一致的坡面光照，避免瓦片边缘法线回退产生网格接缝。
        var shadeStride = size + 4;
        var shadeHeights = new float[shadeStride * shadeStride];
        for (var sy = 0; sy < shadeStride; sy++)
        for (var sx = 0; sx < shadeStride; sx++)
        {
            var gx = (long)chunkX * size + sx - 2;
            var gy = (long)chunkY * size + sy - 2;
            shadeHeights[sx + sy * shadeStride] =
                (float)world.Sampler.Sample(gx, gy).ElevationMeters;
        }

        var horizontalSpacing = (float)definition.VoxelSizeMeters;

        // 陆地表色：材料色叠加由气候（气温/降水/坡度）与噪声驱动的自然植被着色（仅预览视觉层，不改变体素材料与生态场），
        // 采用连续解析场，避免区域级生态模拟的边界效应在预览图中形成直线色带。
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var column = x + y * size;
            var groundId = groundTopIds[column] != 0 ? groundTopIds[column] : topIds[column];
            if (groundId == 0 || fluid[groundId]) groundId = VoxelMaterials.Soil;
            var materialColor = MaterialColor(groundId);
            var sample = columnSamples[column];
            var worldX = definition.GetWorldX((long)chunkX * size + x);
            var worldY = definition.GetWorldY((long)chunkY * size + y);
            var temperature = sample.TemperatureCelsius;
            var precipitation = sample.PrecipitationMillimetersPerYear;
            var tempFactor = Smooth01((temperature + 4) / 12.0);
            var moistureFactor = Smooth01((precipitation - 120) / 380.0);
            var slopeFactor = 1.0 - Smooth01((sample.Slope - 0.7) / 0.9);
            var noise = TerrainNoise.Fbm2(worldX / 900, worldY / 900, 907, 3) * 0.18;
            var cover = Math.Clamp(tempFactor * moistureFactor * slopeFactor + noise * moistureFactor, 0.0, 1.0);
            var tree = Smooth01((precipitation - 450) / 500.0) * tempFactor;
            var vegR = 126 + (52 - 126) * tree;
            var vegG = 148 + (84 - 148) * tree;
            var vegB = 88 + (50 - 88) * tree;
            // 裸露冲积/洪积/三角洲沉积区与砂砾滩涂减少植被绿染，保留沙/砾/冲积物/洪积物本色分带。
            var bareSediment = sample.ProluviumFraction * 0.9 + Smooth01((sample.SedimentDepositFraction - 0.42) / 0.35) * 0.6;
            var bareMaterial = groundId == VoxelMaterials.Gravel || groundId == VoxelMaterials.Proluvium ? 0.8
                : groundId == VoxelMaterials.Sand && sample.ChannelDischargeMetersPerSecond > 0.05 ? 0.55 : 0.0;
            var blend = cover * 0.86 * (1.0 - Math.Clamp(Math.Max(bareSediment, bareMaterial), 0, 0.9));
            var r = (byte)Math.Clamp(materialColor.R + (vegR - materialColor.R) * blend, 0, 255);
            var g = (byte)Math.Clamp(materialColor.G + (vegG - materialColor.G) * blend, 0, 255);
            var b = (byte)Math.Clamp(materialColor.B + (vegB - materialColor.B) * blend, 0, 255);
            landColors[column] = r << 16 | g << 8 | b;
        }

        // 超采样渲染：每列记录地表颜色（陆地）或水体深度，逐子像素做平滑高程晕渲与水色渐变。
        var columnColor = new int[length];
        for (var column = 0; column < length; column++)
        {
            var topId = topIds[column];
            if (topId == VoxelMaterials.Air)
            {
                columnColor[column] = -1;
                continue;
            }

            if (fluid[topId])
            {
                var fresh = topId == VoxelMaterials.FreshWater;
                var shallow = fresh ? (r: 104, g: 160, b: 198) : (r: 78, g: 130, b: 174);
                var deep = fresh ? (r: 28, g: 76, b: 136) : (r: 16, g: 48, b: 100);
                var t = Math.Clamp(waterVoxels[column] * (float)definition.VoxelSizeMeters / (fresh ? 10f : 40f), 0f, 1f);
                columnColor[column] = Pack(
                    (byte)(shallow.r + (deep.r - shallow.r) * t),
                    (byte)(shallow.g + (deep.g - shallow.g) * t),
                    (byte)(shallow.b + (deep.b - shallow.b) * t),
                    1f) | unchecked((int)0xFF000000);
            }
            else
            {
                var color = MaterialColor(topId);
                columnColor[column] = color.R << 16 | color.G << 8 | color.B;
            }
        }

        var pixelSize = size * SuperSample;
        var pixels = new int[pixelSize * pixelSize];
        var groundElevation = new float[length];
        var waterDepth = new float[length];
        var surfaceDepthMeters = new float[length];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var column = x + y * size;
            var hasGround = !float.IsNaN(groundZ[column]);
            groundElevation[column] = hasGround
                ? (float)(settings.MinimumElevationMeters + groundZ[column] * definition.VoxelSizeMeters)
                : float.NaN;
            waterDepth[column] = waterVoxels[column] * (float)definition.VoxelSizeMeters;
            surfaceDepthMeters[column] = (float)columnSamples[column].WaterDepthMeters;
        }

        static int BilerpLandColor(int[] colors, int i00, int i10, int i01, int i11, float tx, float ty, int fallback)
        {
            var c00 = colors[i00] != 0 ? colors[i00] : fallback;
            var c10 = colors[i10] != 0 ? colors[i10] : fallback;
            var c01 = colors[i01] != 0 ? colors[i01] : fallback;
            var c11 = colors[i11] != 0 ? colors[i11] : fallback;
            var r = (c00 >> 16 & 0xFF) * (1 - tx) + (c10 >> 16 & 0xFF) * tx;
            var g = (c00 >> 8 & 0xFF) * (1 - tx) + (c10 >> 8 & 0xFF) * tx;
            var b = (c00 & 0xFF) * (1 - tx) + (c10 & 0xFF) * tx;
            var r2 = (c01 >> 16 & 0xFF) * (1 - tx) + (c11 >> 16 & 0xFF) * tx;
            var g2 = (c01 >> 8 & 0xFF) * (1 - tx) + (c11 >> 8 & 0xFF) * tx;
            var b2 = (c01 & 0xFF) * (1 - tx) + (c11 & 0xFF) * tx;
            return (int)(r * (1 - ty) + r2 * ty) << 16 | (int)(g * (1 - ty) + g2 * ty) << 8 | (int)(b * (1 - ty) + b2 * ty);
        }

        float SampleHeight(float sx, float sy)
        {
            var fx = sx + 2f;
            var fy = sy + 2f;
            var x0 = (int)MathF.Floor(fx);
            var y0 = (int)MathF.Floor(fy);
            var tx = fx - x0;
            var ty = fy - y0;
            if (x0 < 0) { x0 = 0; tx = 0f; }
            else if (x0 > shadeStride - 2) { x0 = shadeStride - 2; tx = 1f; }
            if (y0 < 0) { y0 = 0; ty = 0f; }
            else if (y0 > shadeStride - 2) { y0 = shadeStride - 2; ty = 1f; }
            var h00 = shadeHeights[x0 + y0 * shadeStride];
            var h10 = shadeHeights[x0 + 1 + y0 * shadeStride];
            var h01 = shadeHeights[x0 + (y0 + 1) * shadeStride];
            var h11 = shadeHeights[x0 + 1 + (y0 + 1) * shadeStride];
            return (h00 + (h10 - h00) * tx) * (1f - ty) + (h01 + (h11 - h01) * tx) * ty;
        }

        for (var py = 0; py < pixelSize; py++)
        for (var px = 0; px < pixelSize; px++)
        {
            var sx = (px + 0.5f) / SuperSample;
            var sy = (py + 0.5f) / SuperSample;
            var cx = Math.Min(size - 1, (int)sx);
            var cy = Math.Min(size - 1, (int)sy);
            var color = columnColor[cx + cy * size];
            if (color == -1)
            {
                pixels[px + py * pixelSize] = 0;
                continue;
            }

            // 水体按连续水深（米）场做亚像素双线性插值，并以平滑覆盖率与陆地色混合：无任何硬水深阈值，细河连续不断。
            var fx = sx - 0.5f;
            var fy = sy - 0.5f;
            var wx0 = (int)MathF.Floor(fx);
            var wy0 = (int)MathF.Floor(fy);
            var wtx = (float)(fx - wx0);
            var wty = (float)(fy - wy0);
            if (wx0 < 0) { wx0 = 0; wtx = 0f; }
            else if (wx0 > size - 2) { wx0 = size - 2; wtx = 1f; }
            if (wy0 < 0) { wy0 = 0; wty = 0f; }
            else if (wy0 > size - 2) { wy0 = size - 2; wty = 1f; }
            var wx1 = wx0 + 1;
            var wy1 = wy0 + 1;
            var i00 = wx0 + wy0 * size;
            var i10 = wx1 + wy0 * size;
            var i01 = wx0 + wy1 * size;
            var i11 = wx1 + wy1 * size;
            float BilerpFloats(float[] arr) =>
                (arr[i00] * (1 - wtx) + arr[i10] * wtx) * (1 - wty) + (arr[i01] * (1 - wtx) + arr[i11] * wtx) * wty;
            var dMeters = BilerpFloats(surfaceDepthMeters);
            if (dMeters > 0.0005f)
            {
                var coverage = Smooth01(dMeters / 0.07f);
                var fresh = columnSamples[cx + cy * size].ElevationMeters > settings.SeaLevelMeters;
                var shallow = fresh ? (r: 96, g: 160, b: 204) : (r: 70, g: 124, b: 174);
                var deep = fresh ? (r: 26, g: 78, b: 140) : (r: 20, g: 52, b: 110);
                var t = Math.Clamp(dMeters / (fresh ? 10f : 40f), 0f, 1f);
                var landColor = BilerpLandColor(landColors, i00, i10, i01, i11, wtx, wty, color);
                var wr = landColor >> 16 & 0xFF;
                var wg = landColor >> 8 & 0xFF;
                var wb = landColor & 0xFF;
                var tr = shallow.r + (deep.r - shallow.r) * t;
                var tg = shallow.g + (deep.g - shallow.g) * t;
                var tb = shallow.b + (deep.b - shallow.b) * t;
                pixels[px + py * pixelSize] = Pack(
                    (byte)(wr + (tr - wr) * coverage),
                    (byte)(wg + (tg - wg) * coverage),
                    (byte)(wb + (tb - wb) * coverage), 1f) | unchecked((int)0xFF000000);
                continue;
            }

            // 陆地：以地面材料色（叠加植被着色）并叠加连续高程晕渲。
            var tinted = landColors[cx + cy * size];
            if (tinted != 0) color = tinted;

            var hL = SampleHeight(sx - 0.5f, sy);
            var hR = SampleHeight(sx + 0.5f, sy);
            var hD = SampleHeight(sx, sy - 0.5f);
            var hU = SampleHeight(sx, sy + 0.5f);
            var nx = -(hR - hL) / horizontalSpacing;
            var ny = -(hU - hD) / horizontalSpacing;
            var inverseLength = 1f / MathF.Sqrt(nx * nx + ny * ny + 1f);
            var lambert = (nx * LightX + ny * LightY + LightZ) * inverseLength;
            var brightness = Math.Clamp(0.30f + lambert * 0.95f, 0.30f, 1.35f);
            pixels[px + py * pixelSize] = Pack((byte)(color >> 16), (byte)(color >> 8), (byte)color, brightness);
        }

        var bitmap = CreateBitmap(pixelSize, pixelSize, pixels);
        return new TerrainTile(chunkX, chunkY, size, MapLayer.SurfaceMaterial, bitmap, [], groundElevation,
            waterDepth, topIds);
    }

    private static async Task<TerrainTile> BuildDensityAsync(TerrainWorld world, int chunkX, int chunkY,
        double densityMinZ, double densityMaxZ, CancellationToken cancellationToken)
    {
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = definition.SamplesPerChunk;
        var zCount = definition.VerticalChunkCount;
        await Task.Run(() => world.Sampler.Sample((long)chunkX * size, (long)chunkY * size), cancellationToken)
            .ConfigureAwait(false);
        var low = Math.Min(densityMinZ, densityMaxZ);
        var high = Math.Max(densityMinZ, densityMaxZ);
        var minElevation = settings.MinimumElevationMeters;
        var vertical = definition.VoxelSizeMeters;
        var totalZ = zCount * size;
        var zStart = Math.Clamp((int)Math.Ceiling((low - minElevation) / vertical), 0, totalZ);
        var zEnd = Math.Clamp((int)Math.Ceiling((high - minElevation) / vertical), 0, totalZ);
        var totalVoxels = Math.Max(1, zEnd - zStart);
        // 仅生成统计区间覆盖的垂直区块（算法不变，跳过与统计区间无关的区块）。
        var firstChunk = Math.Clamp(zStart / size, 0, zCount - 1);
        var lastChunk = Math.Clamp((Math.Max(zStart, zEnd - 1)) / size, 0, zCount - 1);
        if (lastChunk < firstChunk) lastChunk = firstChunk;
        var rangeCount = lastChunk - firstChunk + 1;
        var chunkTasks = new Task<VoxelChunk>[rangeCount];
        for (var i = 0; i < rangeCount; i++)
            chunkTasks[i] = world.GenerateChunkAsync(new ChunkCoordinate(chunkX, chunkY, firstChunk + i), cancellationToken);
        var builtChunks = await Task.WhenAll(chunkTasks).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var palette = builtChunks[0].Palette;
        var nonSolid = new bool[palette.Materials.Max(m => m.Id) + 1];
        foreach (var material in palette.Materials) nonSolid[material.Id] = material.IsAir || material.IsFluid;

        var length = size * size;
        var values = new float[length];
        for (var i = 0; i < rangeCount; i++)
        {
            var zc = firstChunk + i;
            var chunk = builtChunks[i];
            var baseZ = (long)zc * size;
            if (chunk.Representation.Kind == ChunkRepresentationKind.Full)
            {
                // 直接读取完整存储（含 1 格 halo），避免为统计层额外复制一份核心体素数组。
                var storage = chunk.Representation.MaterialIds.Span;
                var stride = size + 2;
                var plane = stride * stride;
                for (var lz = 0; lz < size; lz++)
                {
                    var globalZ = baseZ + lz;
                    if (globalZ < zStart || globalZ >= zEnd) continue;
                    var zOffset = (lz + 1) * plane;
                    for (var y = 0; y < size; y++)
                    {
                        var rowOffset = zOffset + (y + 1) * stride + 1;
                        var valueRow = y * size;
                        for (var x = 0; x < size; x++)
                        {
                            var id = storage[rowOffset + x];
                            if (id < nonSolid.Length && !nonSolid[id]) values[valueRow + x] += 1f;
                        }
                    }
                }
            }
            else
            {
                for (var lz = 0; lz < size; lz++)
                {
                    var globalZ = baseZ + lz;
                    if (globalZ < zStart || globalZ >= zEnd) continue;
                    for (var y = 0; y < size; y++)
                    for (var x = 0; x < size; x++)
                    {
                        var id = chunk.GetMaterialId(x, y, lz);
                        if (id < nonSolid.Length && !nonSolid[id]) values[x + y * size] += 1f;
                    }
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

    private static async Task<TerrainTile> BuildCompressionAsync(TerrainWorld world, MapLayer layer,
        int chunkX, int chunkY, double sectionTopMeters, CancellationToken cancellationToken)
    {
        var definition = world.Definition;
        var size = definition.SamplesPerChunk;
        var z = Math.Clamp((int)Math.Floor((sectionTopMeters - definition.Settings.MinimumElevationMeters) /
            WorldDefinition.ChunkPhysicalSizeMeters), 0, definition.VerticalChunkCount - 1);
        var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(chunkX, chunkY, z), cancellationToken)
            .ConfigureAwait(false);
        var values = new float[size * size];
        var value = layer == MapLayer.OutputSamples
            ? chunk.OutputSampleCountPerAxis
            : (float)chunk.Representation.MaxDensityErrorMeters;
        Array.Fill(values, value);
        var pixels = new int[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var color = MapLayers.Colorize(layer, values[i]);
            pixels[i] = Pack(color.R, color.G, color.B, 1f);
        }
        var bitmap = CreateBitmap(size, size, pixels);
        return new TerrainTile(chunkX, chunkY, size, layer, bitmap, values);
    }

    private static TerrainTile BuildScalar(TerrainWorld world, MapLayer layer, int chunkX, int chunkY,
        CancellationToken cancellationToken)
    {
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = definition.SamplesPerChunk;
        var length = size * size;
        var horizontalSpacing = (float)definition.VoxelSizeMeters;
        var values = new float[length];
        // 高程图层的光照使用含外圈 1 像素的连续高程场，跨瓦片边缘一致，避免网格接缝。
        var elevationStride = size + 4;
        float[]? elevationHeights = null;
        if (layer == MapLayer.Elevation)
        {
            elevationHeights = new float[elevationStride * elevationStride];
            for (var sy = 0; sy < elevationStride; sy++)
            for (var sx = 0; sx < elevationStride; sx++)
            {
                var gx = (long)chunkX * size + sx - 2;
                var gy = (long)chunkY * size + sy - 2;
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
                if (MapLayers.IsEnvironmentLayer(layer))
                {
                    var environment = world.SampleEnvironment(worldX, worldY);
                    value = layer switch
                    {
                        MapLayer.NearSurfaceTemperature => (float)environment.NearSurfaceTemperatureCelsius,
                        MapLayer.GrowingDegreeDays => (float)environment.GrowingDegreeDays,
                        MapLayer.SolarIllumination => (float)environment.SolarIllumination,
                        MapLayer.WindExposure => (float)environment.WindExposure,
                        MapLayer.SoilMoisture => (float)environment.SoilMoisture,
                        MapLayer.SoilPh => (float)environment.SoilPh,
                        MapLayer.SoilTexture => (float)environment.ClayFraction,
                        MapLayer.SoilSalinity => (float)environment.SoilSalinityDecisiemensPerMeter,
                        _ => float.NaN
                    };
                    values[column] = value;
                    continue;
                }

                if (MapLayers.IsVegetationLayer(layer))
                {
                    var vegetation = world.SampleVegetation(worldX, worldY);
                    value = layer switch
                    {
                        MapLayer.VegetationCoverage => (float)vegetation.TotalCoverage,
                        MapLayer.VegetationLeafAreaIndex => (float)vegetation.LeafAreaIndex,
                        MapLayer.VegetationDominantSpecies => vegetation.DominantSpeciesIndex,
                        MapLayer.VegetationSpeciesRichness => vegetation.SpeciesRichness,
                        MapLayer.VegetationTreeFraction => (float)vegetation.TreeShare,
                        _ => float.NaN
                    };
                    values[column] = value;
                    continue;
                }

                switch (layer)
                {
                    case MapLayer.Elevation:
                    {
                        value = elevationHeights![(x + 2) + (y + 2) * elevationStride];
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

        if (layer == MapLayer.Elevation && elevationHeights is not null)
        {
            // 高程图层超采样：逐子像素用双线性高程求法线，晕渲连续、无色块感。
            var pixelSize = size * SuperSample;
            var hiPixels = new int[pixelSize * pixelSize];
            float HeightAt(float sx, float sy)
            {
                var fx = sx + 2f;
                var fy = sy + 2f;
                var x0 = (int)MathF.Floor(fx);
                var y0 = (int)MathF.Floor(fy);
                var tx = fx - x0;
                var ty = fy - y0;
                if (x0 < 0) { x0 = 0; tx = 0f; }
                else if (x0 > elevationStride - 2) { x0 = elevationStride - 2; tx = 1f; }
                if (y0 < 0) { y0 = 0; ty = 0f; }
                else if (y0 > elevationStride - 2) { y0 = elevationStride - 2; ty = 1f; }
                var h00 = elevationHeights[x0 + y0 * elevationStride];
                var h10 = elevationHeights[x0 + 1 + y0 * elevationStride];
                var h01 = elevationHeights[x0 + (y0 + 1) * elevationStride];
                var h11 = elevationHeights[x0 + 1 + (y0 + 1) * elevationStride];
                return (h00 + (h10 - h00) * tx) * (1f - ty) + (h01 + (h11 - h01) * tx) * ty;
            }

            for (var py = 0; py < pixelSize; py++)
            for (var px = 0; px < pixelSize; px++)
            {
                var sx = (px + 0.5f) / SuperSample;
                var sy = (py + 0.5f) / SuperSample;
                var cx = Math.Min(size - 1, (int)sx);
                var cy = Math.Min(size - 1, (int)sy);
                var color = MapLayers.Colorize(layer, values[cx + cy * size]);
                var nx = -(HeightAt(sx + 0.5f, sy) - HeightAt(sx - 0.5f, sy)) / horizontalSpacing;
                var ny = -(HeightAt(sx, sy + 0.5f) - HeightAt(sx, sy - 0.5f)) / horizontalSpacing;
                var inverseLength = 1f / MathF.Sqrt(nx * nx + ny * ny + 1f);
                var lambert = (nx * LightX + ny * LightY + LightZ) * inverseLength;
                var brightness = Math.Clamp(0.30f + lambert * 0.95f, 0.30f, 1.35f);
                hiPixels[px + py * pixelSize] = Pack(color.R, color.G, color.B, brightness);
            }

            var hiBitmap = CreateBitmap(pixelSize, pixelSize, hiPixels);
            return new TerrainTile(chunkX, chunkY, size, layer, hiBitmap, values);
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
            pixels[column] = Pack(color.R, color.G, color.B, 1f);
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

    private static double Smooth01(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return t * t * (3 - 2 * t);
    }

    internal static Color MaterialColor(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => Color.FromArgb(152, 143, 136),
        VoxelMaterials.Basalt => Color.FromArgb(104, 100, 108),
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
        VoxelMaterials.RockSalt => Color.FromArgb(226, 214, 210),
        VoxelMaterials.Gypsum => Color.FromArgb(212, 202, 178),
        VoxelMaterials.OrganicMudstone => Color.FromArgb(86, 78, 70),
        VoxelMaterials.Alluvium => Color.FromArgb(186, 168, 132),
        VoxelMaterials.Proluvium => Color.FromArgb(168, 148, 118),
        VoxelMaterials.Calcite => Color.FromArgb(222, 218, 208),
        _ => Color.FromArgb(255, 0, 255)
    };
}
