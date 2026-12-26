namespace SpaceDeck.Collector.Polling;

/// <summary>Result of a history query. <see cref="Values"/> is parallel to the requested ids; each inner array is parallel to <see cref="TimestampsUnixMs"/>.</summary>
public sealed record HistorySlice(long[] TimestampsUnixMs, float?[][] Values);

/// <summary>
/// Fixed-size ring buffer of samples for every sensor, sharing one timeline.
/// </summary>
/// <remarks>
/// Thread-safe: the poll thread appends while pipe clients query.
/// Sensors keep their history across catalog changes as long as their id stays the same, also while they are missing
/// for a moment; newly appearing sensors start with empty (NaN) history.
/// </remarks>
public sealed class HistoryStore
{
    private readonly Lock _lock = new();
    private int _capacity;
    private long[] _times;
    private Dictionary<string, float[]> _series = new(StringComparer.Ordinal);
    private float[][] _ordered = [];

    /// <summary>Sensors that went away: their readings stay until the ring has none of them left. The number of samples since.</summary>
    private readonly Dictionary<string, int> _away = new(StringComparer.Ordinal);

    /// <summary>So many are kept at most: ids that change all the time must not fill the memory.</summary>
    private const int MostAway = 256;
    private int _head;
    private int _count;

    public HistoryStore(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
        _capacity = capacity;
        _times = new long[capacity];
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    /// <summary>Sensors with a buffer: those of now, and those that went away while their readings last.</summary>
    internal int BufferCount
    {
        get
        {
            lock (_lock)
            {
                return _series.Count;
            }
        }
    }

    /// <summary>Sets the sensor ids, in the order future <see cref="Append"/> calls will supply values.</summary>
    public void SetSensors(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        lock (_lock)
        {
            var next = new Dictionary<string, float[]>(ids.Count, StringComparer.Ordinal);
            var ordered = new float[ids.Count][];
            for (var i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                if (!next.TryGetValue(id, out var buffer))
                {
                    buffer = _series.TryGetValue(id, out var existing) ? existing : NewBuffer();
                    next[id] = buffer;
                }

                ordered[i] = buffer;
                _away.Remove(id);
            }

            foreach (var (id, buffer) in _series)
            {
                if (!next.ContainsKey(id) && _count > 0 && (_away.ContainsKey(id) || _away.Count < MostAway))
                {
                    next[id] = buffer;
                    _away.TryAdd(id, 0);
                }
            }

            _series = next;
            _ordered = ordered;
        }
    }

    /// <summary>Appends one sample per sensor, in the order given to <see cref="SetSensors"/>.</summary>
    public void Append(long timestampUnixMs, ReadOnlySpan<float?> values)
    {
        lock (_lock)
        {
            if (values.Length != _ordered.Length)
            {
                throw new ArgumentException($"Expected {_ordered.Length} values, got {values.Length}.", nameof(values));
            }

            _times[_head] = timestampUnixMs;
            for (var i = 0; i < values.Length; i++)
            {
                _ordered[i][_head] = values[i] ?? float.NaN;
            }

            if (_away.Count > 0)
            {
                AppendNothing();
            }

            _head = (_head + 1) % _capacity;
            if (_count < _capacity)
            {
                _count++;
            }
        }
    }

    /// <summary>No reading for the sensors that are away; those without any left are dropped.</summary>
    private void AppendNothing()
    {
        foreach (var id in _away.Keys.ToArray())
        {
            _series[id][_head] = float.NaN;
            if (++_away[id] >= _capacity)
            {
                _away.Remove(id);
                _series.Remove(id);
            }
        }
    }

    /// <summary>
    /// Room for this many samples from now on, keeping what is there: a shorter interval needs more for the same time. Never
    /// fewer, or the samples of the shorter interval before would go at once.
    /// </summary>
    public void Grow(int capacity)
    {
        lock (_lock)
        {
            if (capacity <= _capacity)
            {
                return;
            }

            var start = (_head - _count + _capacity) % _capacity;
            T[] Moved<T>(T[] old, T nothing)
            {
                var larger = new T[capacity];
                Array.Fill(larger, nothing, _count, capacity - _count);
                for (var k = 0; k < _count; k++)
                {
                    larger[k] = old[(start + k) % _capacity];
                }

                return larger;
            }

            _times = Moved(_times, 0L);
            var moved = _series.ToDictionary(s => s.Value, s => Moved(s.Value, float.NaN));
            _series = _series.ToDictionary(s => s.Key, s => moved[s.Value], StringComparer.Ordinal);
            _ordered = [.. _ordered.Select(b => moved[b])];
            _capacity = capacity;
            _head = _count;
        }
    }

    /// <summary>Timestamp of the oldest sample in memory, or null when empty.</summary>
    public long? OldestTimestamp
    {
        get
        {
            lock (_lock)
            {
                return _count == 0 ? null : _times[(_head - _count + _capacity) % _capacity];
            }
        }
    }

    /// <summary>Returns samples newer than <paramref name="windowSeconds"/> before <paramref name="nowUnixMs"/>, oldest first.</summary>
    public HistorySlice Query(IReadOnlyList<string> ids, int windowSeconds, long nowUnixMs) =>
        Query(ids, nowUnixMs - (Math.Max(windowSeconds, 0) * 1000L), nowUnixMs);

    /// <summary>Returns samples with timestamps in [<paramref name="fromUnixMs"/>, <paramref name="toUnixMs"/>], oldest first.</summary>
    public HistorySlice Query(IReadOnlyList<string> ids, long fromUnixMs, long toUnixMs)
    {
        ArgumentNullException.ThrowIfNull(ids);
        lock (_lock)
        {
            var start = (_head - _count + _capacity) % _capacity;
            var slots = new List<int>(_count);
            for (var k = 0; k < _count; k++)
            {
                var slot = (start + k) % _capacity;
                if (_times[slot] >= fromUnixMs && _times[slot] <= toUnixMs)
                {
                    slots.Add(slot);
                }
            }

            // After the clock was set back they are in the order they came, not of their times (stable, unlike List.Sort).
            slots = [.. slots.OrderBy(slot => _times[slot])];
            var times = new long[slots.Count];
            for (var j = 0; j < slots.Count; j++)
            {
                times[j] = _times[slots[j]];
            }

            var values = new float?[ids.Count][];
            for (var i = 0; i < ids.Count; i++)
            {
                var series = new float?[slots.Count];
                if (_series.TryGetValue(ids[i], out var buffer))
                {
                    for (var j = 0; j < slots.Count; j++)
                    {
                        var v = buffer[slots[j]];
                        series[j] = float.IsNaN(v) ? null : v;
                    }
                }

                values[i] = series;
            }

            return new HistorySlice(times, values);
        }
    }

    private float[] NewBuffer()
    {
        var buffer = new float[_capacity];
        Array.Fill(buffer, float.NaN);
        return buffer;
    }
}
