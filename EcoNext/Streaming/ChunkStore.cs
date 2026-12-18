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

/// <summary>按压缩表示字节数限制容量的线程安全 LRU 内存区块存储。</summary>
public sealed class MemoryChunkStore : IChunkStore
{
    private readonly object _sync = new();
    private readonly Dictionary<(string World, ChunkCoordinate Coordinate), LinkedListNode<Entry>> _entries = new();
    private readonly LinkedList<Entry> _leastRecentlyUsed = new();
    private long _currentSizeInBytes;

    /// <summary>创建指定压缩字节容量上限的内存存储；零表示不保存区块。</summary>
    public MemoryChunkStore(long maxSizeInBytes = 1_000_000_000)
    {
        if (maxSizeInBytes < 0) throw new ArgumentOutOfRangeException(nameof(maxSizeInBytes));
        MaxSizeInBytes = maxSizeInBytes;
    }

    /// <summary>获取压缩数据容量上限。</summary>
    public long MaxSizeInBytes { get; }
    /// <summary>获取当前缓存区块数。</summary>
    public int Count { get { lock (_sync) return _entries.Count; } }
    /// <summary>获取当前压缩数据估算字节数。</summary>
    public long CurrentSizeInBytes { get { lock (_sync) return _currentSizeInBytes; } }

    /// <inheritdoc/>
    public bool TryGet(string worldFingerprint, ChunkCoordinate coordinate, out VoxelChunk? chunk)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue((worldFingerprint, coordinate), out var node))
            {
                chunk = null;
                return false;
            }
            _leastRecentlyUsed.Remove(node);
            _leastRecentlyUsed.AddFirst(node);
            chunk = node.Value.Chunk;
            return true;
        }
    }

    /// <inheritdoc/>
    public void Store(string worldFingerprint, VoxelChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var key = (worldFingerprint, chunk.Coordinate);
        lock (_sync)
        {
            RemoveLocked(key);
            var entry = new Entry(key, chunk, chunk.CompressedSizeInBytes);
            var node = _leastRecentlyUsed.AddFirst(entry);
            _entries.Add(key, node);
            _currentSizeInBytes += entry.Size;
            while (_currentSizeInBytes > MaxSizeInBytes && _leastRecentlyUsed.Last is { } last)
                RemoveLocked(last.Value.Key);
        }
    }

    /// <inheritdoc/>
    public bool Remove(string worldFingerprint, ChunkCoordinate coordinate)
    {
        lock (_sync) return RemoveLocked((worldFingerprint, coordinate));
    }

    /// <inheritdoc/>
    public void Clear(string worldFingerprint)
    {
        lock (_sync)
        {
            var keys = _entries.Keys.Where(key => key.World == worldFingerprint).ToArray();
            foreach (var key in keys) RemoveLocked(key);
        }
    }

    private bool RemoveLocked((string World, ChunkCoordinate Coordinate) key)
    {
        if (!_entries.Remove(key, out var node)) return false;
        _leastRecentlyUsed.Remove(node);
        _currentSizeInBytes -= node.Value.Size;
        return true;
    }

    private sealed record Entry((string World, ChunkCoordinate Coordinate) Key, VoxelChunk Chunk, long Size);
}
