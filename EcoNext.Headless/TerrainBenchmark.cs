using System.Diagnostics;
using System.Globalization;
using EcoNext;

namespace EcoNext.Headless;

internal static class TerrainBenchmark
{
    private static readonly double[] Resolutions = [16, 4, 1, 0.5, 0.25];

    public static int Run(HeadlessOptions options)
    {
        var seed = options.Seed;
        var time = options.TimeYears;
        Console.WriteLine($"EcoNext 精度基准：seed={seed}，地质时间={time:0} 年，区块=64 m");
        Console.WriteLine("精度(m)\tN\t生成(s)\t压缩(s)\t解压(s)\tM/类型\t压缩比\t最大误差(m)\t峰值内存(MB)\t流式区块/s");
        foreach (var resolution in Resolutions)
            RunResolution(seed, time, resolution).GetAwaiter().GetResult();
        return 0;
    }

    private static async Task RunResolution(int seed, double time, double resolution)
    {
        var settings = new WorldSettings
        {
            Seed = seed,
            GeologicalTimeYears = time,
            VoxelSizeMeters = resolution,
            ChunkCompressionEnabled = false,
            MaxCacheSizeBytes = 0
        };
        using var world = TerrainWorld.Create(settings);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var peakBefore = Process.GetCurrentProcess().PeakWorkingSet64;
        var generationWatch = Stopwatch.StartNew();
        // 选择距区域边界足够远的内陆区块（8,8），使生成耗时反映单个区域的首次求解，
        // 不被区域边界带跨区淡入触发的相邻区域求解干扰；首次采样触发的区域求解计入生成耗时。
        const int chunkX = 8;
        const int chunkY = 8;
        var surface = world.Sampler.Sample((chunkX + 0.5) * WorldDefinition.ChunkPhysicalSizeMeters / resolution,
            (chunkY + 0.5) * WorldDefinition.ChunkPhysicalSizeMeters / resolution).ElevationMeters;
        var z = Math.Clamp((int)Math.Floor((surface - settings.MinimumElevationMeters) /
            WorldDefinition.ChunkPhysicalSizeMeters), 0, world.Definition.VerticalChunkCount - 1);
        var coordinate = new ChunkCoordinate(chunkX, chunkY, z);
        var chunk = await world.GenerateChunkAsync(coordinate).ConfigureAwait(false);
        generationWatch.Stop();
        var peakAfterGeneration = Process.GetCurrentProcess().PeakWorkingSet64;

        var compressionWatch = Stopwatch.StartNew();
        var representation = ChunkCompression.Compress(chunk.StorageDensities.Span, chunk.StorageMaterialIds.Span,
            chunk.CoreSize, settings.CompressionDensityToleranceMeters);
        compressionWatch.Stop();
        var peakAfterCompression = Process.GetCurrentProcess().PeakWorkingSet64;

        var decompressionWatch = Stopwatch.StartNew();
        double checksum = 0;
        for (var vz = 0; vz < chunk.CoreSize; vz++)
        for (var vy = 0; vy < chunk.CoreSize; vy++)
        for (var vx = 0; vx < chunk.CoreSize; vx++)
        {
            var cell = representation.SampleSource(vx, vy, vz);
            checksum += cell.Density + cell.MaterialId;
        }
        decompressionWatch.Stop();
        GC.KeepAlive(checksum);

        var distribution = new Dictionary<int, int> { [representation.SampleCountPerAxis] = 1 };
        var streamWatch = Stopwatch.StartNew();
        var streamedChunks = 0;
        var streamedSamples = 0L;
        await foreach (var streamed in world.StreamChunksAsync([
                           new ChunkCoordinate(chunkX, chunkY, Math.Max(0, z - 1)),
                           new ChunkCoordinate(chunkX, chunkY, Math.Min(world.Definition.VerticalChunkCount - 1, z + 1))
                       ]).ConfigureAwait(false))
        {
            streamedChunks++;
            streamedSamples += (long)streamed.CoreSize * streamed.CoreSize * streamed.CoreSize;
            var streamedRepresentation = ChunkCompression.Compress(streamed.StorageDensities.Span,
                streamed.StorageMaterialIds.Span, streamed.CoreSize, settings.CompressionDensityToleranceMeters);
            distribution[streamedRepresentation.SampleCountPerAxis] =
                distribution.GetValueOrDefault(streamedRepresentation.SampleCountPerAxis) + 1;
        }
        streamWatch.Stop();
        var distributionText = string.Join(", ", distribution.OrderBy(pair => pair.Key)
            .Select(pair => $"M{pair.Key}={pair.Value * 100.0 / distribution.Values.Sum():0.#}%"));
        var peak = Math.Max(peakBefore, Math.Max(peakAfterGeneration, peakAfterCompression)) / (1024.0 * 1024.0);
        Console.WriteLine(FormattableString.Invariant(
            $"{resolution:0.####}\t{chunk.CoreSize}\t{generationWatch.Elapsed.TotalSeconds:0.###}\t{compressionWatch.Elapsed.TotalSeconds:0.###}\t{decompressionWatch.Elapsed.TotalSeconds:0.###}\t{representation.SampleCountPerAxis}/{representation.Kind}\t{representation.CompressionRatio:0.##}:1\t{representation.MaxDensityErrorMeters:0.####}\t{peak:0.#}\t{streamedChunks / Math.Max(1e-9, streamWatch.Elapsed.TotalSeconds):0.###}"));
        Console.WriteLine($"  输出分布：{distributionText}；流式 {streamedSamples:N0} 采样，{streamWatch.Elapsed.TotalSeconds:0.###} s");
    }
}
