namespace IntegratedModManager.Core.Online;

/// <summary>
/// Bounded, thread-safe least-recently-used cache for decoded online images so scrolling and
/// character rail updates reuse warm bitmaps instead of re-reading and decoding from disk.
/// </summary>
public sealed class OnlineImageMemoryCache<TImage> where TImage : class
{
    private readonly object _sync = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, TImage Value, long SizeBytes)>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, TImage Value, long SizeBytes)> _order = new();
    private long _totalBytes;

    public OnlineImageMemoryCache(int capacity = 200, long maxBytes = long.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1L);
        Capacity = capacity;
        MaxBytes = maxBytes;
    }

    public int Capacity { get; }

    public long MaxBytes { get; }

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public long TotalBytes
    {
        get
        {
            lock (_sync)
            {
                return _totalBytes;
            }
        }
    }

    public bool TryGet(string? key, out TImage? value)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            value = null;
            return false;
        }

        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out LinkedListNode<(string Key, TImage Value, long SizeBytes)>? node))
            {
                value = null;
                return false;
            }

            if (!ReferenceEquals(node, _order.First))
            {
                _order.Remove(node);
                _order.AddFirst(node);
            }

            value = node.Value.Value;
            return true;
        }
    }

    public void Set(string key, TImage value, long sizeBytes = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        long normalizedSize = Math.Max(0L, sizeBytes);

        lock (_sync)
        {
            if (normalizedSize > MaxBytes)
            {
                if (_entries.Remove(key, out LinkedListNode<(string Key, TImage Value, long SizeBytes)>? oversizedExisting))
                {
                    _totalBytes = Math.Max(0L, _totalBytes - oversizedExisting.Value.SizeBytes);
                    _order.Remove(oversizedExisting);
                }

                return;
            }

            if (_entries.TryGetValue(key, out LinkedListNode<(string Key, TImage Value, long SizeBytes)>? existing))
            {
                _totalBytes = Math.Max(0L, _totalBytes - existing.Value.SizeBytes) + normalizedSize;
                existing.Value = (existing.Value.Key, value, normalizedSize);
                if (!ReferenceEquals(existing, _order.First))
                {
                    _order.Remove(existing);
                    _order.AddFirst(existing);
                }
            }
            else
            {
                var node = new LinkedListNode<(string Key, TImage Value, long SizeBytes)>((key, value, normalizedSize));
                _order.AddFirst(node);
                _entries[key] = node;
                _totalBytes += normalizedSize;
            }

            while ((_entries.Count > Capacity || _totalBytes > MaxBytes) && _order.Last is { } oldest)
            {
                _order.RemoveLast();
                _entries.Remove(oldest.Value.Key);
                _totalBytes = Math.Max(0L, _totalBytes - oldest.Value.SizeBytes);
            }
        }
    }

    public bool Remove(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        lock (_sync)
        {
            if (!_entries.Remove(key, out LinkedListNode<(string Key, TImage Value, long SizeBytes)>? node))
            {
                return false;
            }

            _totalBytes = Math.Max(0L, _totalBytes - node.Value.SizeBytes);
            _order.Remove(node);
            return true;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            _order.Clear();
            _totalBytes = 0;
        }
    }
}
