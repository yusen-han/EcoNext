using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Drawing.Imaging;
using EcoNext;
using EcoNext.Viewer;

namespace EcoNext.Headless;

/// <summary>
/// 无窗口截图工具：直接调用查看器的瓦片/概览渲染逻辑输出 PNG，可在后台命令行运行。
/// 用法：EcoNext.Headless output.png [--layer Elevation] [--seed 5] [--centerX 64] [--centerY 64]
///       [--scale 1.26] [--width 1306] [--height 800] [--section 4096] [--densityMin -200] [--densityMax 100]
///       [--time 1000000] [--voxelSize 16]
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Contains("--bench", StringComparer.OrdinalIgnoreCase)) return TerrainBenchmark.Run(args);
        if (args.Length == 0)
        {
            Console.WriteLine("用法: EcoNext.Headless <output.png> [--layer 名称] [--seed 5] [--centerX 64] [--centerY 64] [--scale 1.26] [--width 1306] [--height 800] [--section 4096] [--densityMin -200] [--densityMax 100] [--time 1000000] [--voxelSize 16]");
            Console.WriteLine("性能基准: EcoNext.Headless --bench [--seed 5] [--time 1000000] [--voxelSize 16]");
            return 1;
        }

        var output = args[0];
        var layer = MapLayer.SurfaceMaterial;
        var seed = 5;
        var centerX = 64.0;
        var centerY = 64.0;
        var scale = 6.0;
        var scaleExplicit = false;
        var voxelSize = 16.0;
        var width = 1306;
        var height = 800;
        var section = 4096.0;
        var densityMin = -200.0;
        var densityMax = 100.0;
        var timeYears = 1_000_000.0;
        for (var i = 1; i < args.Length; i++)
        {
            if (i + 1 >= args.Length) break;
            var value = args[i + 1];
            switch (args[i])
            {
                case "--layer": layer = Enum.Parse<MapLayer>(value, true); i++; break;
                case "--seed": seed = int.Parse(value); i++; break;
                case "--centerX": centerX = double.Parse(value); i++; break;
                case "--centerY": centerY = double.Parse(value); i++; break;
                case "--scale": scale = double.Parse(value, CultureInfo.InvariantCulture); scaleExplicit = true; i++; break;
                case "--voxelSize": voxelSize = double.Parse(value, CultureInfo.InvariantCulture); i++; break;
                case "--width": width = int.Parse(value); i++; break;
                case "--height": height = int.Parse(value); i++; break;
                case "--section": section = double.Parse(value); i++; break;
                case "--densityMin": densityMin = double.Parse(value); i++; break;
                case "--densityMax": densityMax = double.Parse(value); i++; break;
                case "--time": timeYears = double.Parse(value); i++; break;
            }
        }

        var settings = new WorldSettings { Seed = seed, GeologicalTimeYears = timeYears, VoxelSizeMeters = voxelSize };
        using var world = TerrainWorld.Create(settings);
        world.SetVegetation(EcoNext.Ecology.ExampleSpeciesPool.Create());
        if (!scaleExplicit) scale = 6 * 16 / world.Definition.VoxelSizeMeters;
        var overviewThreshold = 0.5 * 16 / world.Definition.VoxelSizeMeters;
        using var bitmap = scale < overviewThreshold
            ? RenderOverview(world, layer, centerX, centerY, scale, width, height, densityMin, densityMax)
            : RenderTiles(world, layer, centerX, centerY, scale, width, height, section, densityMin, densityMax).GetAwaiter().GetResult();

        var directory = Path.GetDirectoryName(Path.GetFullPath(output));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        bitmap.Save(output, ImageFormat.Png);
        Console.WriteLine($"已保存 {output} ({width}x{height}, layer={layer}, scale={scale:0.###}, seed={seed}, voxel={world.Definition.VoxelSizeMeters:0.####} m)");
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
