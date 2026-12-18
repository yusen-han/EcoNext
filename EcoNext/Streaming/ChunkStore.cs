using System.Collections.Concurrent;

namespace EcoNext;

/// <summary>区块结果的存储契约，由调用端实现持久化。</summary>
public interface IChunkStore
{
    /// <summary>尝试按世界指纹和坐标读取区块。</summary>
    bool TryGet(string worldFingerprint, ChunkCoordinate coordinate, out VoxelChunk? chunk);
    /// <summary>保存区块。</summary>
    void Store(string worldFingerprint, VoxelChunk chunk);
    /// <summary>移除指定区块，返回是否存在并移除成功。</summary>
    bool Remove(string worldFingerprint, ChunkCoordinate coordinate);
    /// <summary>清除指定世界指纹对应的全部区块。</summary>
    void Clear(string worldFingerprint);
}

/// <summary>基于并发字典的内存区块存储。</summary>
public sealed class MemoryChunkStore : IChunkStore
{
    private readonly ConcurrentDictionary<(string World, ChunkCoordinate Coordinate), VoxelChunk> _chunks = new();

    /// <inheritdoc/>
    public bool TryGet(string worldFingerprint, ChunkCoordinate coordinate, out VoxelChunk? chunk) =>
        _chunks.TryGetValue((worldFingerprint, coordinate), out chunk);
    /// <inheritdoc/>
    public void Store(string worldFingerprint, VoxelChunk chunk) => _chunks[(worldFingerprint, chunk.Coordinate)] = chunk;
    /// <inheritdoc/>
    public bool Remove(string worldFingerprint, ChunkCoordinate coordinate) => _chunks.TryRemove((worldFingerprint, coordinate), out _);
    /// <inheritdoc/>
    public void Clear(string worldFingerprint)
    {
        foreach (var key in _chunks.Keys.Where(key => key.World == worldFingerprint)) _chunks.TryRemove(key, out _);
    }
}
