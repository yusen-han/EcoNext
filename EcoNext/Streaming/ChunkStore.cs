using System.Collections.Concurrent;

namespace EcoNext;

public interface IChunkStore
{
    bool TryGet(string worldFingerprint, ChunkCoordinate coordinate, out VoxelChunk? chunk);
    void Store(string worldFingerprint, VoxelChunk chunk);
    bool Remove(string worldFingerprint, ChunkCoordinate coordinate);
    void Clear(string worldFingerprint);
}

public sealed class MemoryChunkStore : IChunkStore
{
    private readonly ConcurrentDictionary<(string World, ChunkCoordinate Coordinate), VoxelChunk> _chunks = new();

    public bool TryGet(string worldFingerprint, ChunkCoordinate coordinate, out VoxelChunk? chunk) =>
        _chunks.TryGetValue((worldFingerprint, coordinate), out chunk);
    public void Store(string worldFingerprint, VoxelChunk chunk) => _chunks[(worldFingerprint, chunk.Coordinate)] = chunk;
    public bool Remove(string worldFingerprint, ChunkCoordinate coordinate) => _chunks.TryRemove((worldFingerprint, coordinate), out _);
    public void Clear(string worldFingerprint)
    {
        foreach (var key in _chunks.Keys.Where(key => key.World == worldFingerprint)) _chunks.TryRemove(key, out _);
    }
}
