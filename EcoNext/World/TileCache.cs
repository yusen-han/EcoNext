namespace EcoNext;

/// <summary>
/// 仅内存的线程安全 LRU 瓦片缓存：按字节预算淘汰最久未使用项；淘汰只丢弃结果，可重算且逐位一致。
/// 不读写磁盘；预算为 0 时完全绕过缓存。
/// </summary>
internal sealed class TileCache<TKey, TValue> where TKey : notnull
{
    private readonly object _gate = new();
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map = new();
    private readonly LinkedList<Entry> _lru = new();
    private readonly long _maxBytes;
    private long _bytes;

    public TileCache(long maxBytes) => _maxBytes = Math.Max(0, maxBytes);

    /// <summary>当前缓存项数量（诊断用）。</summary>
    public int Count
    {
        get
        {
            lock (_gate) return _map.Count;
        }
    }

    /// <summary>当前缓存占用字节数（按估算大小累计）。</summary>
    public long Bytes
    {
        get
        {
            lock (_gate) return _bytes;
        }
    }

    /// <summary>获取缓存项；未命中时调用 <paramref name="factory"/> 计算并插入，超出预算时淘汰最久未使用项。</summary>
    public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory, Func<TValue, long> sizeOf)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(sizeOf);
        if (_maxBytes <= 0) return factory(key);

        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return existing.Value.Value;
            }
        }

        // 计算在锁外进行：允许并发重复求解（纯函数结果逐位一致），避免长求解阻塞其他瓦片查询。
        var value = factory(key);
        var size = Math.Max(0, sizeOf(value));

        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return existing.Value.Value;
            }

            // 单项超过预算时不缓存，避免一次大瓦片清空整个缓存；调用方仍得到正确结果。
            if (size > _maxBytes) return value;

            var node = new LinkedListNode<Entry>(new Entry(key, value, size));
            _lru.AddFirst(node);
            _map[key] = node;
            _bytes += size;
            while (_bytes > _maxBytes && _lru.Last is { } last)
            {
                _lru.RemoveLast();
                _map.Remove(last.Value.Key);
                _bytes -= last.Value.SizeBytes;
            }
            return value;
        }
    }

    /// <summary>清空全部缓存项。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _lru.Clear();
            _bytes = 0;
        }
    }

    private readonly record struct Entry(TKey Key, TValue Value, long SizeBytes);
}
