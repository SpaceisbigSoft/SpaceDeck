namespace SpaceDeck.App.Services;

/// <summary>
/// A sensor's recent history: a fixed-size ring of (timestamp, value) samples. Missing values are NaN; so are
/// non-finite readings (±Infinity), so charts never get infinite coordinates.
/// Lives on the UI thread; <see cref="Changed"/> tells sparklines and charts to redraw.
/// </summary>
public sealed class TimeSeries
{
    /// <summary>A sample this much older than the newest one means time went backwards, not a late frame.</summary>
    private const long ClockJumpBackMs = 5 * 60 * 1000;

    /// <summary>What a series that may grow holds at least: the longest time a graph of live readings shows.</summary>
    private const long HoldsMs = 3600 * 1000;

    private readonly int _most;
    private long[] _times;
    private float[] _values;
    private int _head;
    private int _count;

    /// <param name="most">With a short update interval it grows up to this, until it holds an hour; 0 = it never grows.</param>
    public TimeSeries(int capacity, int most = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
        _times = new long[capacity];
        _values = new float[capacity];
        _most = Math.Max(capacity, most);
    }

    public int Count => _count;

    /// <summary>Timestamp (Unix ms) of the oldest sample, or 0 when empty.</summary>
    public long FirstTime => _count == 0 ? 0 : _times[(_head - _count + _times.Length) % _times.Length];

    /// <summary>Timestamp (Unix ms) of the newest sample, or 0 when empty.</summary>
    public long LastTime => _count == 0 ? 0 : _times[(_head - 1 + _times.Length) % _times.Length];

    public event Action? Changed;

    private bool _isStopped;

    /// <summary>No readings come any more (<see cref="SensorItem.IsLost"/>): the new look draws its line faint, or it would look live.</summary>
    public bool IsStopped
    {
        get => _isStopped;
        internal set
        {
            if (value != _isStopped)
            {
                _isStopped = value;
                Changed?.Invoke();
            }
        }
    }

    private bool _hasEnded;

    /// <summary>The readings of every sensor stopped (<see cref="SensorItem.Blank"/>): the newest sample isn't "now". The next one ends it.</summary>
    public bool HasEnded
    {
        get => _hasEnded;
        internal set
        {
            if (value != _hasEnded)
            {
                _hasEnded = value;
                Changed?.Invoke();
            }
        }
    }

    public void Add(long timeUnixMs, float? value)
    {
        // Ignore duplicates and out-of-order samples (e.g. live frames overlapping a backfill). A big jump back is
        // the clock being set back or a replay starting over: start the history again, or it would freeze until
        // time caught up with the newest sample.
        if (_count > 0 && timeUnixMs <= LastTime)
        {
            if (timeUnixMs >= LastTime - ClockJumpBackMs)
            {
                return;
            }

            _head = 0;
            _count = 0;
        }

        Push(timeUnixMs, Sanitize(value));
        _hasEnded = false;
        Changed?.Invoke();
    }

    /// <summary>Marks that readings stopped: a missing sample right after the newest, so no line is drawn across the pause.</summary>
    public void AddGap()
    {
        if (_count > 0 && !float.IsNaN(_values[(_head - 1 + _values.Length) % _values.Length]))
        {
            Add(LastTime + 1, null);
        }
    }

    /// <summary>Takes over another series' samples (the same sensor in a new catalog).</summary>
    public void CopyFrom(TimeSeries other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _head = 0;
        _count = 0;
        other.ForEach(Push);
        _hasEnded = other._hasEnded;
        Changed?.Invoke();
    }

    /// <summary>
    /// Merges history from the collector (oldest first): it replaces the samples in its own time span; older ones (a
    /// restarted collector remembers nothing from before) and newer live ones stay.
    /// </summary>
    public void Backfill(long[] times, float?[] values)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(values);

        // A reply with fewer values than timestamps is cut to the pairs it has.
        var available = Math.Min(times.Length, values.Length);
        if (available == 0)
        {
            return;
        }

        // Keep live samples newer than the backfill so nothing is lost while the request was in flight.
        var older = new List<(long, float)>();
        var live = new List<(long, float)>();
        ForEach((t, v) =>
        {
            if (t < times[0])
            {
                older.Add((t, v));
            }
            else if (t > times[available - 1])
            {
                live.Add((t, v));
            }
        });

        _head = 0;
        _count = 0;
        foreach (var (t, v) in older)
        {
            Push(t, v);
        }

        // Keep the newest samples that fit.
        var start = Math.Max(0, available - _most);
        for (var i = start; i < available; i++)
        {
            Push(times[i], Sanitize(values[i]));
        }

        foreach (var (t, v) in live)
        {
            Push(t, v);
        }

        Changed?.Invoke();
    }

    /// <summary>Re-maps every stored value in place (a sensor's scale/offset correction changed).</summary>
    public void Map(Func<float, float> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var start = (_head - _count + _values.Length) % _values.Length;
        for (var k = 0; k < _count; k++)
        {
            var i = (start + k) % _values.Length;
            _values[i] = Sanitize(map(_values[i]));
        }

        Changed?.Invoke();
    }

    /// <summary>Visits samples oldest → newest.</summary>
    public void ForEach(Action<long, float> visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        var start = (_head - _count + _times.Length) % _times.Length;
        for (var k = 0; k < _count; k++)
        {
            var i = (start + k) % _times.Length;
            visit(_times[i], _values[i]);
        }
    }

    /// <summary>
    /// The samples from <paramref name="sinceUnixMs"/> on, thinned out for a small graph: one point for each
    /// <paramref name="stepMs"/>, the mean of its readings (NaN when it has none), then the newest reading itself, so the line
    /// ends at the printed value. The steps are fixed in time: a point stays where it is while the graph moves on. Looks only at
    /// that part of the samples, however long the series is.
    /// </summary>
    /// <returns>How many points were written; at most as many as fit.</returns>
    public int Thin(long sinceUnixMs, long stepMs, Span<long> times, Span<float> values)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stepMs, 1);
        var newest = _count - 1;
        var first = _count;
        while (first > 0 && TimeAt(first - 1) >= sinceUnixMs)
        {
            first--;
        }

        var points = 0;
        for (var k = first; k <= newest && points < times.Length;)
        {
            var step = TimeAt(k) / stepMs;
            var (start, sum, sumOfTimes, read, count) = (TimeAt(k), 0.0, 0L, 0, 0);
            for (; k <= newest && TimeAt(k) / stepMs == step; k++)
            {
                var value = _values[IndexOf(k)];
                if (k == newest && !float.IsNaN(value))
                {
                    break; // stands for itself
                }

                count++;
                if (!float.IsNaN(value))
                {
                    (sum, sumOfTimes, read) = (sum + value, sumOfTimes + TimeAt(k) - start, read + 1);
                }
            }

            if (count > 0)
            {
                (times[points], values[points]) = read == 0 ? (start, float.NaN) : (start + (sumOfTimes / read), (float)(sum / read));
                points++;
            }

            if (k == newest && points < times.Length)
            {
                (times[points], values[points]) = (TimeAt(k), _values[IndexOf(k)]);
                points++;
                break;
            }
        }

        return points;
    }

    private int IndexOf(int k) => (_head - _count + k + _times.Length) % _times.Length;

    private long TimeAt(int k) => _times[IndexOf(k)];

    /// <summary>Min and max of real (non-NaN) values newer than <paramref name="sinceUnixMs"/>; NaN when none.</summary>
    public (float Min, float Max) Range(long sinceUnixMs)
    {
        var min = float.NaN;
        var max = float.NaN;
        ForEach((t, v) =>
        {
            if (t < sinceUnixMs || float.IsNaN(v))
            {
                return;
            }

            min = float.IsNaN(min) ? v : Math.Min(min, v);
            max = float.IsNaN(max) ? v : Math.Max(max, v);
        });
        return (min, max);
    }

    /// <summary>The newest sample that is a reading, or null when there is none.</summary>
    public (long Time, float Value)? LastReading()
    {
        for (var k = 1; k <= _count; k++)
        {
            var i = (_head - k + _times.Length) % _times.Length;
            if (!float.IsNaN(_values[i]))
            {
                return (_times[i], _values[i]);
            }
        }

        return null;
    }

    private void Push(long time, float value)
    {
        if (_count == _times.Length && _count < _most && time - FirstTime < HoldsMs)
        {
            Grow();
        }

        _times[_head] = time;
        _values[_head] = value;
        _head = (_head + 1) % _times.Length;
        _count = Math.Min(_count + 1, _times.Length);
    }

    private void Grow()
    {
        var size = Math.Min(_most, _times.Length * 2);
        var (times, values) = (new long[size], new float[size]);
        var next = 0;
        ForEach((t, v) => (times[next], values[next++]) = (t, v));
        (_times, _values, _head) = (times, values, next % size);
    }

    private static float Sanitize(float? value) => value is { } v && float.IsFinite(v) ? v : float.NaN;
}
