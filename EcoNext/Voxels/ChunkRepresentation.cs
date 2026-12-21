using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace EcoNext;

/// <summary>区块输出表示的内容复杂度级别。</summary>
public enum ChunkRepresentationKind
{
    /// <summary>整个区块只有一个相同密度和材料样本。</summary>
    Constant,
    /// <summary>整个区块统一减少每轴采样数。</summary>
    Downsampled,
    /// <summary>保留调用方精度的全部采样。</summary>
    Full
}

/// <summary>一个区块的确定性压缩表示及按需上采样访问。</summary>
public sealed class ChunkRepresentation
{
    private readonly double[] _densities;
    private readonly ushort[] _materialIds;
    private readonly ushort[] _localMaterialIds;

    private ChunkRepresentation(int sourceSamples, int outputSamples, ChunkRepresentationKind kind,
        double[] densities, ushort[] materialIds, double maxDensityError, int materialMismatchCount)
    {
        SourceSampleCountPerAxis = sourceSamples;
        SampleCountPerAxis = outputSamples;
        Kind = kind;
        _densities = densities;
        _materialIds = materialIds;
        MaxDensityErrorMeters = maxDensityError;
        MaterialMismatchCount = materialMismatchCount;
        _localMaterialIds = materialIds.Distinct().OrderBy(id => id).ToArray();
        ContentFingerprint = ComputeFingerprint();
    }

    /// <summary>获取完整生成时每轴采样数 N。</summary>
    public int SourceSampleCountPerAxis { get; }
    /// <summary>获取压缩输出时每轴采样数 M。</summary>
    public int SampleCountPerAxis { get; }
    /// <summary>获取输出表示类型。</summary>
    public ChunkRepresentationKind Kind { get; }
    /// <summary>获取压缩存储每轴样本数；常量块为 1，其余为 M + 2 格 halo。</summary>
    public int StorageSize => Kind == ChunkRepresentationKind.Constant ? 1 : SampleCountPerAxis + 2;
    /// <summary>获取原始生成间距（米）。</summary>
    public double SourceVoxelSizeMeters => WorldDefinition.ChunkPhysicalSizeMeters / SourceSampleCountPerAxis;
    /// <summary>获取压缩核心的有效间距（米）。</summary>
    public double EffectiveVoxelSizeMeters => WorldDefinition.ChunkPhysicalSizeMeters / SampleCountPerAxis;
    /// <summary>获取压缩密度样本；常量块长度为 1。</summary>
    public ReadOnlyMemory<double> Densities => _densities;
    /// <summary>获取压缩材料样本；常量块长度为 1。</summary>
    public ReadOnlyMemory<ushort> MaterialIds => _materialIds;
    /// <summary>获取本表示实际包含的局部材料 ID 集合。</summary>
    public ReadOnlyMemory<ushort> LocalMaterialIds => _localMaterialIds;
    /// <summary>获取压缩表示的内容 SHA-256 指纹。</summary>
    public string ContentFingerprint { get; }
    /// <summary>获取上采样相对完整生成的最大密度绝对误差（米）。</summary>
    public double MaxDensityErrorMeters { get; }
    /// <summary>获取上采样后材料与完整生成不一致的采样数。</summary>
    public int MaterialMismatchCount { get; }
    /// <summary>获取压缩数据及局部材料表的估算字节数。</summary>
    public long CompressedSizeInBytes => (long)_densities.Length * sizeof(double) +
        (long)_materialIds.Length * sizeof(ushort) + (long)_localMaterialIds.Length * sizeof(ushort) + 128;
    /// <summary>获取核心样本数压缩比 N³:M³。</summary>
    public double CompressionRatio => Math.Pow((double)SourceSampleCountPerAxis / SampleCountPerAxis, 3);

    /// <summary>读取压缩核心或 halo 样本；常量块坐标范围为 -1 到 1，其余为 -1 到 M。</summary>
    public VoxelCell GetCell(int x, int y, int z)
    {
        if (Kind == ChunkRepresentationKind.Constant)
        {
            if (x < -1 || x > 1) throw new ArgumentOutOfRangeException(nameof(x));
            if (y < -1 || y > 1) throw new ArgumentOutOfRangeException(nameof(y));
            if (z < -1 || z > 1) throw new ArgumentOutOfRangeException(nameof(z));
            return new VoxelCell(_densities[0], _materialIds[0]);
        }
        if (x < -1 || x > SampleCountPerAxis) throw new ArgumentOutOfRangeException(nameof(x));
        if (y < -1 || y > SampleCountPerAxis) throw new ArgumentOutOfRangeException(nameof(y));
        if (z < -1 || z > SampleCountPerAxis) throw new ArgumentOutOfRangeException(nameof(z));
        var storageSize = SampleCountPerAxis + 2;
        var index = x + 1 + storageSize * (y + 1 + storageSize * (z + 1));
        return new VoxelCell(_densities[index], _materialIds[index]);
    }

    /// <summary>按原始调用方精度读取样本，原始坐标范围为 -1 到 N。</summary>
    public VoxelCell SampleSource(int x, int y, int z)
    {
        if (x < -1 || x > SourceSampleCountPerAxis) throw new ArgumentOutOfRangeException(nameof(x));
        if (y < -1 || y > SourceSampleCountPerAxis) throw new ArgumentOutOfRangeException(nameof(y));
        if (z < -1 || z > SourceSampleCountPerAxis) throw new ArgumentOutOfRangeException(nameof(z));
        return SampleSourceUnchecked(x, y, z);
    }

    internal static ChunkRepresentation CompressOwned(double[] densities, ushort[] materialIds, int samples,
        bool enabled, double tolerance, CancellationToken cancellationToken)
    {
        var length = checked((samples + 2) * (samples + 2) * (samples + 2));
        if (densities.Length != length || materialIds.Length != length)
            throw new ArgumentException("Voxel storage must be a complete (N + 2)^3 array including one halo sample.");
        if (!enabled) return new ChunkRepresentation(samples, samples, ChunkRepresentationKind.Full,
            densities, materialIds, 0, 0);

        var constant = true;
        for (var i = 1; i < length; i++)
        {
            if ((i & 0x3ffff) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (densities[i] != densities[0] || materialIds[i] != materialIds[0])
            {
                constant = false;
                break;
            }
        }
        if (constant)
        {
            return new ChunkRepresentation(samples, 1, ChunkRepresentationKind.Constant,
                [densities[0]], [materialIds[0]], 0, 0);
        }

        var largestFactor = 1;
        while (largestFactor <= samples / 2 && samples % (largestFactor * 2) == 0)
            largestFactor *= 2;
        for (var factor = largestFactor; factor >= 2; factor /= 2)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (samples % factor != 0) continue;
            var outputSamples = samples / factor;
            var candidate = BuildCandidate(densities, materialIds, samples, outputSamples);
            var result = ValidateCandidate(candidate.Densities, candidate.MaterialIds, densities, materialIds,
                samples, outputSamples, tolerance, cancellationToken);
            if (result.HasValue)
            {
                return new ChunkRepresentation(samples, outputSamples, ChunkRepresentationKind.Downsampled,
                    candidate.Densities, candidate.MaterialIds, result.Value.MaxError, 0);
            }
        }

        return new ChunkRepresentation(samples, samples, ChunkRepresentationKind.Full,
            densities, materialIds, 0, 0);
    }

    /// <summary>从持久化数据恢复压缩表示并校验存储尺寸与内容指纹。</summary>
    internal static ChunkRepresentation CreatePersisted(int sourceSamples, int outputSamples,
        ChunkRepresentationKind kind, double[] densities, ushort[] materials,
        double maxDensityError, int materialMismatchCount)
    {
        if (sourceSamples < 1 || sourceSamples > 4096)
            throw new ArgumentOutOfRangeException(nameof(sourceSamples));
        if (outputSamples < 1 || outputSamples > sourceSamples)
            throw new ArgumentOutOfRangeException(nameof(outputSamples));
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        var expected = kind == ChunkRepresentationKind.Constant ? 1 : CheckedCube(outputSamples + 2);
        if (densities.Length != expected || materials.Length != expected)
            throw new InvalidDataException("Serialized chunk sample count does not match its representation.");
        if (!double.IsFinite(maxDensityError) || maxDensityError < 0 || materialMismatchCount < 0)
            throw new InvalidDataException("Serialized chunk metadata is invalid.");
        return new ChunkRepresentation(sourceSamples, outputSamples, kind, densities, materials,
            maxDensityError, materialMismatchCount);
    }

    internal static int CheckedCube(int size)
    {
        var count = (long)size * size * size;
        if (count > int.MaxValue) throw new InvalidDataException("Chunk representation is too large.");
        return (int)count;
    }

    internal static ChunkRepresentation CreateFull(int samples, double[] densities, ushort[] materialIds)
    {
        var length = checked((samples + 2) * (samples + 2) * (samples + 2));
        if (densities.Length != length || materialIds.Length != length)
            throw new ArgumentException("Voxel storage must be a complete (N + 2)^3 array including one halo sample.");
        return new ChunkRepresentation(samples, samples, ChunkRepresentationKind.Full,
            densities, materialIds, 0, 0);
    }

    internal static ChunkRepresentation CompressGenerated(Func<int, int, int, VoxelCell> generator, int samples,
        bool enabled, double tolerance, CancellationToken cancellationToken)
    {
        if (!enabled) return GenerateFull(generator, samples, cancellationToken);
        var first = generator(-1, -1, -1);
        var constant = true;
        for (var x = -1; x <= samples && constant; x++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var y = -1; y <= samples && constant; y++)
            for (var z = -1; z <= samples; z++)
            {
                var cell = generator(x, y, z);
                if (cell.Density == first.Density && cell.MaterialId == first.MaterialId) continue;
                constant = false;
                break;
            }
        }
        if (constant)
            return new ChunkRepresentation(samples, 1, ChunkRepresentationKind.Constant,
                [first.Density], [first.MaterialId], 0, 0);

        var largestFactor = 1;
        while (largestFactor <= samples / 2 && samples % (largestFactor * 2) == 0)
            largestFactor *= 2;
        for (var factor = largestFactor; factor >= 2; factor /= 2)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (samples % factor != 0) continue;
            var outputSamples = samples / factor;
            var candidate = BuildCandidateGenerated(generator, samples, outputSamples);
            var maximumError = ValidateCandidateGenerated(candidate.Densities, candidate.MaterialIds, generator,
                samples, outputSamples, tolerance, cancellationToken);
            if (maximumError.HasValue)
                return new ChunkRepresentation(samples, outputSamples, ChunkRepresentationKind.Downsampled,
                    candidate.Densities, candidate.MaterialIds, maximumError.Value, 0);
        }
        return GenerateFull(generator, samples, cancellationToken);
    }

    private static (double[] Densities, ushort[] MaterialIds) BuildCandidateGenerated(
        Func<int, int, int, VoxelCell> generator, int sourceSamples, int outputSamples)
    {
        var outputSize = outputSamples + 2;
        var factor = sourceSamples / outputSamples;
        var densities = new double[outputSize * outputSize * outputSize];
        var materials = new ushort[densities.Length];
        void BuildColumn(int x)
        {
            var sourceX = x < 0 ? -1 : x == outputSamples ? sourceSamples : x * factor;
            for (var y = -1; y <= outputSamples; y++)
            {
                var sourceY = y < 0 ? -1 : y == outputSamples ? sourceSamples : y * factor;
                for (var z = -1; z <= outputSamples; z++)
                {
                    var sourceZ = z < 0 ? -1 : z == outputSamples ? sourceSamples : z * factor;
                    var cell = generator(sourceX, sourceY, sourceZ);
                    var outputIndex = x + 1 + outputSize * (y + 1 + outputSize * (z + 1));
                    densities[outputIndex] = cell.Density;
                    materials[outputIndex] = cell.MaterialId;
                }
            }
        }

        if (outputSamples < 32)
        {
            for (var x = -1; x <= outputSamples; x++) BuildColumn(x);
        }
        else
        {
            Parallel.For(-1, outputSamples + 1, x => BuildColumn(x));
        }
        return (densities, materials);
    }

    private static double? ValidateCandidateGenerated(double[] candidateDensities, ushort[] candidateMaterials,
        Func<int, int, int, VoxelCell> generator, int sourceSamples, int outputSamples, double tolerance,
        CancellationToken cancellationToken)
    {
        if (sourceSamples < 32)
        {
            var maximumError = 0.0;
            for (var x = -1; x <= sourceSamples; x++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var y = -1; y <= sourceSamples; y++)
                for (var z = -1; z <= sourceSamples; z++)
                {
                    var source = generator(x, y, z);
                    var cell = SampleFromArrays(candidateDensities, candidateMaterials, sourceSamples, outputSamples, x, y, z);
                    var error = Math.Abs(cell.Density - source.Density);
                    if (error > tolerance || cell.MaterialId != source.MaterialId) return null;
                    maximumError = Math.Max(maximumError, error);
                }
            }
            return maximumError;
        }

        var maxErrors = new double[sourceSamples + 2];
        var failed = 0;
        try
        {
            Parallel.For(-1, sourceSamples + 1, new ParallelOptions { CancellationToken = cancellationToken },
                (x, state) =>
                {
                    var localMax = 0.0;
                    for (var y = -1; y <= sourceSamples; y++)
                    for (var z = -1; z <= sourceSamples; z++)
                    {
                        if (Volatile.Read(ref failed) != 0)
                        {
                            state.Stop();
                            return;
                        }
                        var source = generator(x, y, z);
                        var cell = SampleFromArrays(candidateDensities, candidateMaterials, sourceSamples, outputSamples, x, y, z);
                        var error = Math.Abs(cell.Density - source.Density);
                        if (error > tolerance || cell.MaterialId != source.MaterialId)
                        {
                            Interlocked.Exchange(ref failed, 1);
                            state.Stop();
                            return;
                        }
                        localMax = Math.Max(localMax, error);
                    }
                    maxErrors[x + 1] = localMax;
                });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        if (Volatile.Read(ref failed) != 0) return null;
        var maximum = 0.0;
        foreach (var value in maxErrors) maximum = Math.Max(maximum, value);
        return maximum;
    }

    private static ChunkRepresentation GenerateFull(Func<int, int, int, VoxelCell> generator, int samples,
        CancellationToken cancellationToken)
    {
        var size = samples + 2;
        var densities = new double[size * size * size];
        var materials = new ushort[densities.Length];
        if (samples < 32)
        {
            for (var x = -1; x <= samples; x++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var y = -1; y <= samples; y++)
                for (var z = -1; z <= samples; z++)
                {
                    var cell = generator(x, y, z);
                    var index = x + 1 + size * (y + 1 + size * (z + 1));
                    densities[index] = cell.Density;
                    materials[index] = cell.MaterialId;
                }
            }
        }
        else
        {
            Parallel.For(-1, samples + 1, new ParallelOptions { CancellationToken = cancellationToken }, x =>
            {
                for (var y = -1; y <= samples; y++)
                for (var z = -1; z <= samples; z++)
                {
                    var cell = generator(x, y, z);
                    var index = x + 1 + size * (y + 1 + size * (z + 1));
                    densities[index] = cell.Density;
                    materials[index] = cell.MaterialId;
                }
            });
        }
        return new ChunkRepresentation(samples, samples, ChunkRepresentationKind.Full, densities, materials, 0, 0);
    }

    internal (double[] Densities, ushort[] MaterialIds) GetFullStorage()
    {
        if (Kind == ChunkRepresentationKind.Full) return (_densities, _materialIds);
        var size = SourceSampleCountPerAxis + 2;
        var densities = new double[size * size * size];
        var materials = new ushort[densities.Length];
        for (var z = -1; z <= SourceSampleCountPerAxis; z++)
        for (var y = -1; y <= SourceSampleCountPerAxis; y++)
        for (var x = -1; x <= SourceSampleCountPerAxis; x++)
        {
            var cell = SampleSourceUnchecked(x, y, z);
            var index = x + 1 + size * (y + 1 + size * (z + 1));
            densities[index] = cell.Density;
            materials[index] = cell.MaterialId;
        }
        return (densities, materials);
    }

    private VoxelCell SampleSourceUnchecked(int x, int y, int z)
    {
        if (Kind == ChunkRepresentationKind.Constant) return new VoxelCell(_densities[0], _materialIds[0]);
        if (Kind == ChunkRepresentationKind.Full)
        {
            var size = SourceSampleCountPerAxis + 2;
            return new VoxelCell(_densities[x + 1 + size * (y + 1 + size * (z + 1))],
                _materialIds[x + 1 + size * (y + 1 + size * (z + 1))]);
        }
        return SampleFromArrays(_densities, _materialIds, SourceSampleCountPerAxis, SampleCountPerAxis, x, y, z);
    }

    private static (double[] Densities, ushort[] MaterialIds) BuildCandidate(double[] sourceDensities,
        ushort[] sourceMaterials, int sourceSamples, int outputSamples)
    {
        var sourceSize = sourceSamples + 2;
        var outputSize = outputSamples + 2;
        var factor = sourceSamples / outputSamples;
        var densities = new double[outputSize * outputSize * outputSize];
        var materials = new ushort[densities.Length];
        for (var z = -1; z <= outputSamples; z++)
        for (var y = -1; y <= outputSamples; y++)
        for (var x = -1; x <= outputSamples; x++)
        {
            var sourceX = x < 0 ? -1 : x == outputSamples ? sourceSamples : x * factor;
            var sourceY = y < 0 ? -1 : y == outputSamples ? sourceSamples : y * factor;
            var sourceZ = z < 0 ? -1 : z == outputSamples ? sourceSamples : z * factor;
            var sourceIndex = sourceX + 1 + sourceSize * (sourceY + 1 + sourceSize * (sourceZ + 1));
            var outputIndex = x + 1 + outputSize * (y + 1 + outputSize * (z + 1));
            densities[outputIndex] = sourceDensities[sourceIndex];
            materials[outputIndex] = sourceMaterials[sourceIndex];
        }
        return (densities, materials);
    }

    private static (double MaxError, int MaterialMismatches)? ValidateCandidate(double[] candidateDensities,
        ushort[] candidateMaterials, double[] sourceDensities, ushort[] sourceMaterials,
        int sourceSamples, int outputSamples, double tolerance, CancellationToken cancellationToken)
    {
        var sourceSize = sourceSamples + 2;
        var maximumError = 0.0;
        for (var z = -1; z <= sourceSamples; z++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var y = -1; y <= sourceSamples; y++)
            for (var x = -1; x <= sourceSamples; x++)
            {
                var cell = SampleFromArrays(candidateDensities, candidateMaterials, sourceSamples, outputSamples, x, y, z);
                var sourceIndex = x + 1 + sourceSize * (y + 1 + sourceSize * (z + 1));
                var error = Math.Abs(cell.Density - sourceDensities[sourceIndex]);
                if (error > tolerance || cell.MaterialId != sourceMaterials[sourceIndex]) return null;
                maximumError = Math.Max(maximumError, error);
            }
        }
        return (maximumError, 0);
    }

    private static VoxelCell SampleFromArrays(double[] densities, ushort[] materials, int sourceSamples,
        int outputSamples, int x, int y, int z)
    {
        MapAxis(x, sourceSamples, outputSamples, out var x0, out var x1, out var tx);
        MapAxis(y, sourceSamples, outputSamples, out var y0, out var y1, out var ty);
        MapAxis(z, sourceSamples, outputSamples, out var z0, out var z1, out var tz);
        var size = outputSamples + 2;
        var d000 = densities[x0 + size * (y0 + size * z0)];
        var d100 = densities[x1 + size * (y0 + size * z0)];
        var d010 = densities[x0 + size * (y1 + size * z0)];
        var d110 = densities[x1 + size * (y1 + size * z0)];
        var d001 = densities[x0 + size * (y0 + size * z1)];
        var d101 = densities[x1 + size * (y0 + size * z1)];
        var d011 = densities[x0 + size * (y1 + size * z1)];
        var d111 = densities[x1 + size * (y1 + size * z1)];
        var density = (double)Lerp(Lerp(Lerp(d000, d100, tx), Lerp(d010, d110, tx), ty),
            Lerp(Lerp(d001, d101, tx), Lerp(d011, d111, tx), ty), tz);
        var material = materials[(tx < 0.5 ? x0 : x1) + size * ((ty < 0.5 ? y0 : y1) + size * (tz < 0.5 ? z0 : z1))];
        return new VoxelCell(density, material);
    }

    private static void MapAxis(int source, int sourceSamples, int outputSamples,
        out int lower, out int upper, out double fraction)
    {
        if (source < 0)
        {
            lower = 0;
            upper = 0;
            fraction = 0;
            return;
        }
        if (source == sourceSamples)
        {
            lower = outputSamples + 1;
            upper = lower;
            fraction = 0;
            return;
        }
        var position = source * (double)outputSamples / sourceSamples;
        lower = 1 + (int)Math.Floor(position);
        upper = Math.Min(outputSamples + 1, lower + 1);
        fraction = position - Math.Floor(position);
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private string ComputeFingerprint()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{SourceSampleCountPerAxis}:{SampleCountPerAxis}:{Kind}"));
        hash.AppendData(MemoryMarshal.AsBytes(_densities.AsSpan()));
        hash.AppendData(MemoryMarshal.AsBytes(_materialIds.AsSpan()));
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

/// <summary>对完整生成的体素存储执行确定性整块减采样。</summary>
public static class ChunkCompression
{
    /// <summary>压缩包含一格 halo 的 (N + 2)³ 存储，输入保持不变。</summary>
    public static ChunkRepresentation Compress(ReadOnlySpan<double> densities, ReadOnlySpan<ushort> materialIds,
        int sampleCountPerAxis, double densityToleranceMeters = 0.25, CancellationToken cancellationToken = default)
    {
        if (sampleCountPerAxis < 1) throw new ArgumentOutOfRangeException(nameof(sampleCountPerAxis));
        if (!double.IsFinite(densityToleranceMeters) || densityToleranceMeters < 0)
            throw new ArgumentOutOfRangeException(nameof(densityToleranceMeters));
        return ChunkRepresentation.CompressOwned(densities.ToArray(), materialIds.ToArray(), sampleCountPerAxis,
            true, densityToleranceMeters, cancellationToken);
    }
}
