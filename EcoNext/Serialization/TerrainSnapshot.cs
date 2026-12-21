using System.Runtime.InteropServices;

namespace EcoNext.Serialization;

/// <summary>
/// 版本化世界快照：保存世界配置指纹、种子、过程版本、物种指纹、材料调色板与若干区块的压缩表示（含 halo）。
/// 仅提供字节/Stream 编解码与导入，不负责落盘。
/// </summary>
public sealed class TerrainSnapshot
{
    /// <summary>当前快照二进制格式版本。</summary>
    public const int FormatVersion = 1;
    private const int MaxSamplesPerAxis = 4096;
    private static readonly byte[] Magic = "ECNX"u8.ToArray();

    internal TerrainSnapshot(int seed, string worldFingerprint, string? speciesFingerprint,
        IReadOnlyDictionary<string, int> processVersions, double voxelSizeMeters,
        double simulationVoxelSizeMeters, double minimumElevationMeters, double maximumElevationMeters,
        int samplesPerChunk, int verticalChunkCount, MaterialPalette palette, IReadOnlyList<VoxelChunk> chunks)
    {
        Seed = seed;
        WorldFingerprint = worldFingerprint;
        SpeciesFingerprint = speciesFingerprint;
        ProcessVersions = processVersions;
        VoxelSizeMeters = voxelSizeMeters;
        SimulationVoxelSizeMeters = simulationVoxelSizeMeters;
        MinimumElevationMeters = minimumElevationMeters;
        MaximumElevationMeters = maximumElevationMeters;
        SamplesPerChunk = samplesPerChunk;
        VerticalChunkCount = verticalChunkCount;
        Palette = palette;
        Chunks = chunks;
    }

    /// <summary>获取世界种子。</summary>
    public int Seed { get; }
    /// <summary>获取世界配置与管线指纹（与 <see cref="TerrainWorld.Definition"/> 的配置指纹一致）。</summary>
    public string WorldFingerprint { get; }
    /// <summary>获取捕获时的植被物种列表指纹；未配置植被时为 null。</summary>
    public string? SpeciesFingerprint { get; }
    /// <summary>获取按过程 ID 排序的过程版本表。</summary>
    public IReadOnlyDictionary<string, int> ProcessVersions { get; }
    /// <summary>获取输出体素间距（米）。</summary>
    public double VoxelSizeMeters { get; }
    /// <summary>获取区域模拟间距（米）。</summary>
    public double SimulationVoxelSizeMeters { get; }
    /// <summary>获取世界最低高程（米）。</summary>
    public double MinimumElevationMeters { get; }
    /// <summary>获取世界最高高程（米）。</summary>
    public double MaximumElevationMeters { get; }
    /// <summary>获取原始精度区块每轴采样数 N。</summary>
    public int SamplesPerChunk { get; }
    /// <summary>获取垂直区块数。</summary>
    public int VerticalChunkCount { get; }
    /// <summary>获取捕获时的材料调色板。</summary>
    public MaterialPalette Palette { get; }
    /// <summary>获取按区块坐标排序的区块列表。</summary>
    public IReadOnlyList<VoxelChunk> Chunks { get; }

    /// <summary>将快照写入流（小端序二进制格式）。</summary>
    public void Write(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanWrite) throw new ArgumentException("Stream must be writable.", nameof(stream));
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(FormatVersion);
        writer.Write(Seed);
        writer.Write(WorldFingerprint);
        writer.Write(SpeciesFingerprint is not null);
        if (SpeciesFingerprint is not null) writer.Write(SpeciesFingerprint);
        writer.Write(VoxelSizeMeters);
        writer.Write(SimulationVoxelSizeMeters);
        writer.Write(MinimumElevationMeters);
        writer.Write(MaximumElevationMeters);
        writer.Write(SamplesPerChunk);
        writer.Write(VerticalChunkCount);
        writer.Write(ProcessVersions.Count);
        foreach (var pair in ProcessVersions)
        {
            writer.Write(pair.Key);
            writer.Write(pair.Value);
        }
        writer.Write(Palette.Materials.Count);
        foreach (var material in Palette.Materials)
        {
            writer.Write(material.Id);
            writer.Write(material.Name);
            writer.Write(material.Hardness);
            writer.Write(material.Solubility);
            writer.Write(material.TalusAngleDegrees);
            writer.Write(material.IsFluid);
            writer.Write(material.IsAir);
        }
        writer.Write(Chunks.Count);
        foreach (var chunk in Chunks)
        {
            var coordinate = chunk.Coordinate;
            writer.Write(coordinate.X);
            writer.Write(coordinate.Y);
            writer.Write(coordinate.Z);
            var representation = chunk.Representation;
            writer.Write((byte)representation.Kind);
            writer.Write(representation.SourceSampleCountPerAxis);
            writer.Write(representation.SampleCountPerAxis);
            writer.Write(representation.MaxDensityErrorMeters);
            writer.Write(representation.MaterialMismatchCount);
            writer.Write(representation.ContentFingerprint);
            writer.Write(MemoryMarshal.AsBytes(representation.Densities.Span));
            writer.Write(MemoryMarshal.AsBytes(representation.MaterialIds.Span));
        }
        writer.Flush();
    }

    /// <summary>从流读取并校验快照；格式错误、版本不支持或内容指纹不一致时抛 <see cref="InvalidDataException"/>。</summary>
    public static TerrainSnapshot Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead) throw new ArgumentException("Stream must be readable.", nameof(stream));
        try
        {
            return ReadCore(stream);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("Snapshot stream is truncated.", exception);
        }
    }

    private static TerrainSnapshot ReadCore(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        Span<byte> magic = stackalloc byte[4];
        try
        {
            stream.ReadExactly(magic);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("Snapshot stream is truncated.", exception);
        }
        if (!magic.SequenceEqual(Magic)) throw new InvalidDataException("Snapshot magic header is invalid.");
        var version = reader.ReadInt32();
        if (version != FormatVersion)
            throw new InvalidDataException($"Unsupported snapshot format version {version}.");
        var seed = reader.ReadInt32();
        var worldFingerprint = reader.ReadString();
        if (string.IsNullOrEmpty(worldFingerprint))
            throw new InvalidDataException("Snapshot world fingerprint is missing.");
        var hasSpecies = reader.ReadBoolean();
        var speciesFingerprint = hasSpecies ? reader.ReadString() : null;
        var voxelSize = reader.ReadDouble();
        var simulationVoxelSize = reader.ReadDouble();
        var minimumElevation = reader.ReadDouble();
        var maximumElevation = reader.ReadDouble();
        var samplesPerChunk = reader.ReadInt32();
        var verticalChunkCount = reader.ReadInt32();
        if (!double.IsFinite(voxelSize) || voxelSize <= 0 ||
            !double.IsFinite(simulationVoxelSize) || simulationVoxelSize <= 0 ||
            !double.IsFinite(minimumElevation) || !double.IsFinite(maximumElevation) ||
            maximumElevation <= minimumElevation ||
            samplesPerChunk < 1 || samplesPerChunk > MaxSamplesPerAxis ||
            verticalChunkCount < 1)
            throw new InvalidDataException("Snapshot world metadata is invalid.");

        var versionCount = reader.ReadInt32();
        if (versionCount < 0 || versionCount > 100_000)
            throw new InvalidDataException("Snapshot process version count is invalid.");
        var processVersions = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < versionCount; i++)
        {
            var id = reader.ReadString();
            var processVersion = reader.ReadInt32();
            processVersions[id] = processVersion;
        }

        var materialCount = reader.ReadInt32();
        if (materialCount < 1 || materialCount > 65_536)
            throw new InvalidDataException("Snapshot palette is invalid.");
        var materials = new List<VoxelMaterialDefinition>(materialCount);
        for (var i = 0; i < materialCount; i++)
        {
            var id = reader.ReadUInt16();
            var name = reader.ReadString();
            var hardness = reader.ReadDouble();
            var solubility = reader.ReadDouble();
            var talus = reader.ReadDouble();
            var isFluid = reader.ReadBoolean();
            var isAir = reader.ReadBoolean();
            if (!double.IsFinite(hardness) || !double.IsFinite(solubility) || !double.IsFinite(talus))
                throw new InvalidDataException("Snapshot material properties are invalid.");
            materials.Add(new VoxelMaterialDefinition(id, name, hardness, solubility, talus, isFluid, isAir));
        }
        MaterialPalette palette;
        try
        {
            palette = new MaterialPalette(materials);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("Snapshot palette is invalid.", exception);
        }

        var chunkCount = reader.ReadInt32();
        if (chunkCount < 0 || chunkCount > 100_000_000)
            throw new InvalidDataException("Snapshot chunk count is invalid.");
        var chunks = new List<VoxelChunk>(chunkCount);
        for (var i = 0; i < chunkCount; i++)
        {
            var x = reader.ReadInt32();
            var y = reader.ReadInt32();
            var z = reader.ReadInt32();
            if (z < 0 || z >= verticalChunkCount)
                throw new InvalidDataException("Snapshot chunk coordinate is outside the vertical range.");
            var kind = (ChunkRepresentationKind)reader.ReadByte();
            if (!Enum.IsDefined(kind))
                throw new InvalidDataException("Snapshot chunk representation kind is invalid.");
            var sourceSamples = reader.ReadInt32();
            var outputSamples = reader.ReadInt32();
            if (sourceSamples != samplesPerChunk || outputSamples < 1 || outputSamples > sourceSamples)
                throw new InvalidDataException("Snapshot chunk sample counts are invalid.");
            var maxDensityError = reader.ReadDouble();
            var materialMismatchCount = reader.ReadInt32();
            var fingerprint = reader.ReadString();
            var sampleCount = kind == ChunkRepresentationKind.Constant
                ? 1
                : ChunkRepresentation.CheckedCube(outputSamples + 2);
            var densities = new double[sampleCount];
            var materialIds = new ushort[sampleCount];
            try
            {
                stream.ReadExactly(MemoryMarshal.AsBytes(densities.AsSpan()));
                stream.ReadExactly(MemoryMarshal.AsBytes(materialIds.AsSpan()));
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException("Snapshot chunk data is truncated.", exception);
            }
            ChunkRepresentation representation;
            try
            {
                representation = ChunkRepresentation.CreatePersisted(sourceSamples, outputSamples, kind,
                    densities, materialIds, maxDensityError, materialMismatchCount);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException("Snapshot chunk metadata is invalid.", exception);
            }
            if (!string.Equals(fingerprint, representation.ContentFingerprint, StringComparison.Ordinal))
                throw new InvalidDataException("Snapshot chunk content fingerprint mismatch.");
            foreach (var materialId in representation.LocalMaterialIds.Span)
                if (!palette.Contains(materialId))
                    throw new InvalidDataException($"Snapshot chunk references unknown material {materialId}.");

            var coordinate = new ChunkCoordinate(x, y, z);
            var spacing = representation.SourceVoxelSizeMeters;
            var origin = new WorldPosition(
                coordinate.X * sourceSamples * spacing,
                coordinate.Y * sourceSamples * spacing,
                minimumElevation + coordinate.Z * sourceSamples * spacing);
            chunks.Add(new VoxelChunk(coordinate, worldFingerprint, sourceSamples, representation, origin, palette));
        }

        return new TerrainSnapshot(seed, worldFingerprint, speciesFingerprint,
            new SortedDictionary<string, int>(processVersions, StringComparer.Ordinal),
            voxelSize, simulationVoxelSize, minimumElevation, maximumElevation,
            samplesPerChunk, verticalChunkCount, palette, chunks);
    }

    /// <summary>将快照区块导入与快照指纹一致的世界区块存储；指纹不一致时抛 <see cref="InvalidOperationException"/>。</summary>
    public void ImportInto(TerrainWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!string.Equals(WorldFingerprint, world.Definition.ConfigurationFingerprint, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Snapshot world fingerprint does not match the target world settings and pipeline.");
        foreach (var chunk in Chunks) world.ImportSnapshotChunk(chunk);
    }

    /// <summary>将快照区块按快照指纹写入区块存储。</summary>
    public void ImportInto(IChunkStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        foreach (var chunk in Chunks) store.Store(WorldFingerprint, chunk);
    }
}

/// <summary>世界快照捕获扩展。</summary>
public static class TerrainSnapshotExtensions
{
    /// <summary>生成指定坐标的区块并捕获为版本化快照；结果按区块坐标排序，保证字节输出确定。</summary>
    public static async Task<TerrainSnapshot> CaptureSnapshotAsync(this TerrainWorld world,
        IEnumerable<ChunkCoordinate> coordinates, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(coordinates);
        var ordered = coordinates.Distinct().OrderBy(c => c.X).ThenBy(c => c.Y).ThenBy(c => c.Z).ToArray();
        var chunks = new List<VoxelChunk>(ordered.Length);
        foreach (var coordinate in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            chunks.Add(await world.GenerateChunkAsync(coordinate, cancellationToken).ConfigureAwait(false));
        }

        var definition = world.Definition;
        var settings = definition.Settings;
        var pipeline = world.Pipeline;
        var versions = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void AddProcess(ITerrainProcess process) => versions[process.Id] = process.Version;
        AddProcess(pipeline.MacroTerrain);
        AddProcess(pipeline.Geology);
        AddProcess(pipeline.Climate);
        if (pipeline.Atmosphere is not null) AddProcess(pipeline.Atmosphere);
        if (pipeline.OceanCirculation is not null) AddProcess(pipeline.OceanCirculation);
        if (pipeline.Groundwater is not null) AddProcess(pipeline.Groundwater);
        if (pipeline.Tectonics is ITerrainProcess tectonic) AddProcess(tectonic);
        foreach (var process in pipeline.WorldScaleProcesses) AddProcess(process);
        foreach (var process in pipeline.RegionScaleProcesses) AddProcess(process);
        foreach (var process in pipeline.VoxelScaleProcesses) AddProcess(process);

        return new TerrainSnapshot(settings.Seed, definition.ConfigurationFingerprint,
            world.Vegetation?.SpeciesFingerprint, versions, definition.VoxelSizeMeters,
            definition.SimulationVoxelSizeMeters, settings.MinimumElevationMeters, settings.MaximumElevationMeters,
            definition.SamplesPerChunk, definition.VerticalChunkCount, pipeline.MaterialPalette, chunks);
    }
}
