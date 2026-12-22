using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using EcoNext;
using EcoNext.Meshing;
using EcoNext.Viewer;

namespace EcoNext.Headless;

/// <summary>
/// 无窗口工具：直接调用查看器的瓦片/概览渲染逻辑输出 PNG，支持多种子批量截图与 Marching Cubes 网格 OBJ 导出。
/// 参数统一由 <see cref="HeadlessOptions"/> 解析。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine(HeadlessOptions.Usage);
            return 1;
        }

        var options = HeadlessOptions.Parse(args, out var error);
        if (error is not null)
        {
            Console.Error.WriteLine(error);
            Console.WriteLine(HeadlessOptions.Usage);
            return 1;
        }

        if (options.Benchmark) return TerrainBenchmark.Run(options);
        if (options.ExportObj is { } objPath)
        {
            if (string.IsNullOrWhiteSpace(objPath))
            {
                Console.Error.WriteLine("--export-obj 需要输出路径");
                return 1;
            }

            return ExportObj(options, objPath);
        }

        if (options.Output is null)
        {
            Console.WriteLine(HeadlessOptions.Usage);
            return 1;
        }

        var seeds = options.Seeds ?? [options.Seed];
        foreach (var seed in seeds)
        {
            var output = FormatOutputPath(options.Output, seed, options.Seeds is not null);
            RenderScreenshot(options, seed, output);
        }

        return 0;
    }

    private static string FormatOutputPath(string template, int seed, bool batch)
    {
        if (template.Contains("{seed}", StringComparison.Ordinal))
            return template.Replace("{seed}", seed.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        if (!batch) return template;
        var directory = Path.GetDirectoryName(template);
        var name = Path.GetFileNameWithoutExtension(template);
        var extension = Path.GetExtension(template);
        if (string.IsNullOrEmpty(extension)) extension = ".png";
        var file = $"{name}-seed{seed}{extension}";
        return string.IsNullOrEmpty(directory) ? file : Path.Combine(directory, file);
    }

    private static void RenderScreenshot(HeadlessOptions options, int seed, string output)
    {
        var settings = new WorldSettings
        {
            Seed = seed,
            GeologicalTimeYears = options.TimeYears,
            VoxelSizeMeters = options.VoxelSize
        };
        using var world = TerrainWorld.Create(settings);
        world.SetVegetation(EcoNext.Ecology.ExampleSpeciesPool.Create());
        var scale = options.ScaleExplicit ? options.Scale : 6 * 16 / world.Definition.VoxelSizeMeters;
        var overviewThreshold = 0.5 * 16 / world.Definition.VoxelSizeMeters;
        using var bitmap = scale < overviewThreshold
            ? RenderOverview(world, options.Layer, options.CenterX, options.CenterY, scale, options.Width,
                options.Height, options.DensityMin, options.DensityMax)
            : RenderTiles(world, options.Layer, options.CenterX, options.CenterY, scale, options.Width,
                options.Height, options.Section, options.DensityMin, options.DensityMax).GetAwaiter().GetResult();

        var directory = Path.GetDirectoryName(Path.GetFullPath(output));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        bitmap.Save(output, ImageFormat.Png);
        Console.WriteLine(
            $"已保存 {output} ({options.Width}x{options.Height}, layer={options.Layer}, scale={scale:0.###}, seed={seed}, voxel={world.Definition.VoxelSizeMeters:0.####} m)");
    }

    private static int ExportObj(HeadlessOptions options, string path)
    {
        var settings = new WorldSettings
        {
            Seed = options.Seed,
            GeologicalTimeYears = options.TimeYears,
            VoxelSizeMeters = options.VoxelSize
        };
        using var world = TerrainWorld.Create(settings);
        var definition = world.Definition;
        var samples = definition.SamplesPerChunk;
        var centerSampleX = (long)Math.Floor((options.ChunkX + 0.5) * samples);
        var centerSampleY = (long)Math.Floor((options.ChunkY + 0.5) * samples);
        var surface = world.Sampler.Sample(centerSampleX, centerSampleY).ElevationMeters;
        var surfaceZ = (int)Math.Floor((surface - settings.MinimumElevationMeters) /
                                       WorldDefinition.ChunkPhysicalSizeMeters);
        var baseZ = options.ChunkZ ?? Math.Clamp(surfaceZ, 0, definition.VerticalChunkCount - 1);
        var radius = options.ObjRadius;
        var coordinates = new List<ChunkCoordinate>();
        for (var dx = -radius; dx <= radius; dx++)
        for (var dy = -radius; dy <= radius; dy++)
        for (var dz = -radius; dz <= radius; dz++)
        {
            var z = baseZ + dz;
            if (z < 0 || z >= definition.VerticalChunkCount) continue;
            coordinates.Add(new ChunkCoordinate(options.ChunkX + dx, options.ChunkY + dy, z));
        }

        var meshes = new TerrainMesh[coordinates.Count];
        Parallel.For(0, coordinates.Count, new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, System.Environment.ProcessorCount / 2)
        }, index =>
        {
            meshes[index] = world.GenerateMeshAsync(coordinates[index], CancellationToken.None).GetAwaiter().GetResult();
        });

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var culture = CultureInfo.InvariantCulture;
        var vertexOffset = 0;
        var totalVertices = 0;
        var totalTriangles = 0;
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine("# EcoNext Marching Cubes OBJ export");
        writer.WriteLine($"# seed={options.Seed} voxel={definition.VoxelSizeMeters.ToString("R", culture)} time={options.TimeYears.ToString("R", culture)}");
        writer.WriteLine($"# chunks={coordinates.Count} origin=({options.ChunkX},{options.ChunkY},{baseZ}) radius={radius} (Z-up world coordinates, meters)");
        for (var chunkIndex = 0; chunkIndex < coordinates.Count; chunkIndex++)
        {
            var coordinate = coordinates[chunkIndex];
            var mesh = meshes[chunkIndex];
            if (mesh.IsEmpty) continue;
            var vertices = mesh.Vertices.Span;
            var indices = mesh.Indices.Span;
            writer.WriteLine($"g chunk_{coordinate.X}_{coordinate.Y}_{coordinate.Z}");
            for (var i = 0; i < vertices.Length; i++)
            {
                var vertex = vertices[i];
                writer.WriteLine(string.Create(culture,
                    $"v {vertex.Position.X:0.####} {vertex.Position.Y:0.####} {vertex.Position.Z:0.####}"));
            }

            for (var i = 0; i < vertices.Length; i++)
            {
                var vertex = vertices[i];
                writer.WriteLine(string.Create(culture,
                    $"vn {vertex.NormalX:0.#####} {vertex.NormalY:0.#####} {vertex.NormalZ:0.#####}"));
            }

            var lastMaterial = -1;
            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                var a = indices[i];
                var b = indices[i + 1];
                var c = indices[i + 2];
                var material = vertices[a].MaterialId;
                if (material != lastMaterial)
                {
                    writer.WriteLine($"usemtl mat_{material}");
                    lastMaterial = material;
                }

                var ai = vertexOffset + a + 1;
                var bi = vertexOffset + b + 1;
                var ci = vertexOffset + c + 1;
                writer.WriteLine($"f {ai}//{ai} {bi}//{bi} {ci}//{ci}");
            }

            vertexOffset += vertices.Length;
            totalVertices += vertices.Length;
            totalTriangles += indices.Length / 3;
        }

        Console.WriteLine(
            $"已导出 {path}（chunks={coordinates.Count}, vertices={totalVertices}, triangles={totalTriangles}, seed={options.Seed}, voxel={definition.VoxelSizeMeters:0.####} m）");
        return 0;
    }

    private static async Task<Bitmap> RenderTiles(TerrainWorld world, MapLayer layer, double centerX, double centerY,
        double scale, int width, int height, double section, double densityMin, double densityMax)
    {
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = definition.SamplesPerChunk;
        var left = centerX - width / 2.0 / scale;
        var top = centerY - height / 2.0 / scale;
        var tx0 = (int)Math.Floor(left / size);
        var tx1 = (int)Math.Floor((left + width / scale) / size);
        var ty0 = (int)Math.Floor(top / size);
        var ty1 = (int)Math.Floor((top + height / scale) / size);

        var keys = new List<(int X, int Y)>();
        for (var ty = ty0; ty <= ty1; ty++)
        for (var tx = tx0; tx <= tx1; tx++)
            keys.Add((tx, ty));

        var tiles = new Dictionary<(int X, int Y), TerrainTile>();
        var gate = new SemaphoreSlim(Math.Max(1, System.Environment.ProcessorCount / 2));
        var tasks = keys.Select(async key =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var tile = await TerrainTileBuilder.BuildAsync(world, layer, key.X, key.Y, section, densityMin, densityMax,
                    CancellationToken.None).ConfigureAwait(false);
                lock (tiles) tiles[key] = tile;
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();
        await Task.WhenAll(tasks).ConfigureAwait(false);

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            foreach (var tile in tiles.Values)
            {
                var originX = (tile.ChunkX * (double)size - left) * scale;
                var originY = (tile.ChunkY * (double)size - top) * scale;
                var destLeft = (int)Math.Round(originX);
                var destTop = (int)Math.Round(originY);
                var destRight = (int)Math.Round(originX + size * scale);
                var destBottom = (int)Math.Round(originY + size * scale);
                g.DrawImage(tile.Bitmap, new Rectangle(destLeft, destTop, destRight - destLeft, destBottom - destTop),
                    0, 0, tile.Bitmap.Width, tile.Bitmap.Height, GraphicsUnit.Pixel);
            }
        }

        foreach (var tile in tiles.Values) tile.Dispose();
        return bitmap;
    }

    private static Bitmap RenderOverview(TerrainWorld world, MapLayer layer, double centerX, double centerY,
        double scale, int width, int height, double densityMin, double densityMax)
    {
        var definition = world.Definition;
        var cellSize = world.Definition.SamplesPerChunk;
        var left = centerX - width / 2.0 / scale;
        var top = centerY - height / 2.0 / scale;
        var cellX0 = (int)Math.Floor(left / cellSize);
        var cellY0 = (int)Math.Floor(top / cellSize);
        var cols = (int)Math.Floor((left + width / scale) / cellSize) - cellX0 + 1;
        var rows = (int)Math.Floor((top + height / scale) / cellSize) - cellY0 + 1;

        using var overview = new Bitmap(cols, rows, PixelFormat.Format32bppRgb);
        var data = overview.LockBits(new Rectangle(0, 0, cols, rows), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new int[cols * rows];
            for (var j = 0; j < rows; j++)
            {
                var worldY = definition.GetWorldY((long)(cellY0 + j) * cellSize + cellSize / 2);
                for (var i = 0; i < cols; i++)
                {
                    var worldX = definition.GetWorldX((long)(cellX0 + i) * cellSize + cellSize / 2);
                    var color = OverviewSampler.SampleColor(world, layer, worldX, worldY, densityMin, densityMax);
                    pixels[i + j * cols] = color.R << 16 | color.G << 8 | color.B;
                }
            }

            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            overview.UnlockBits(data);
        }

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            for (var j = 0; j < rows; j++)
            for (var i = 0; i < cols; i++)
            {
                var originX = ((cellX0 + i) * (double)cellSize - left) * scale;
                var originY = ((cellY0 + j) * (double)cellSize - top) * scale;
                var destLeft = (int)Math.Round(originX);
                var destTop = (int)Math.Round(originY);
                var destRight = (int)Math.Round(originX + cellSize * scale) + 1;
                var destBottom = (int)Math.Round(originY + cellSize * scale) + 1;
                g.DrawImage(overview, new Rectangle(destLeft, destTop, destRight - destLeft, destBottom - destTop),
                    i, j, 1, 1, GraphicsUnit.Pixel);
            }
        }

        return bitmap;
    }
}
