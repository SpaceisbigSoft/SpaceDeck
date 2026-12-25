namespace SpaceDeck.App.Services;

/// <summary>
/// A sensor's recent history: a fixed-size ring of (timestamp, value) samples, the older ones thinned out where that is asked for. Missing values are NaN; so are
/// non-finite readings (±Infinity), so charts never get infinite coordinates.
/// Lives on the UI thread; <see cref="Changed"/> tells sparklines and charts to redraw.
/// </summary>
public sealed class TimeSeries
{
    /// <summary>A sample this much older than the newest one means time went backwards, not a late frame.</summary>
    private const long ClockJumpBackMs = 5 * 60 * 1000;

    /// <summary>Thinning out leaves this much at the end as it was read, and two samples for every such step before: an hour fits well.</summary>
    private const long WholeMs = 5 * 60 * 1000;
    private const long ThinnedStepMs = 4000;

    private readonly long _keepMs;
    private readonly long[] _times;
    private readonly float[] _values;
    private int _head;
    private int _count;

    /// <param name="keepMs">
    /// When the ring is full before it spans this long (readings come faster than once a second), the older samples are thinned
    /// out instead of dropping the oldest samples, so a one-hour graph covers an hour. 0 = always drop the oldest.
    /// </param>
    public TimeSeries(int capacity, long keepMs = 0)
    {
        _keepMs = keepMs;
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
        _times = new long[capacity];
        _values = new float[capacity];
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

        // Keep the newest samples that fit, or all of them thinned out (Push).
        var start = _keepMs > 0 ? 0 : Math.Max(0, available - _times.Length);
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
        if (_count == _times.Length && time - FirstTime < _keepMs)
        {
            ThinOut();
        }

        _times[_head] = time;
        _values[_head] = value;
        _head = (_head + 1) % _times.Length;
        _count = Math.Min(_count + 1, _times.Length);
    }

    /// <summary>
    /// All but the last minutes: of each few seconds the lowest and the highest sample stay, in their order, so no peak goes
    /// missing. The times that stay don't depend on the values: sensors read together keep samples at the same times.
    /// </summary>
    private void ThinOut()
    {
        var times = new long[_count];
        var values = new float[_count];
        var read = 0;
        ForEach((t, v) => (times[read], values[read++]) = (t, v));

        var whole = times[^1] - WholeMs;
        _head = 0;
        _count = 0;
        for (var i = 0; i < times.Length;)
        {
            var end = i + 1;
            while (end < times.Length && times[end] < whole && times[end] / ThinnedStepMs == times[i] / ThinnedStepMs)
            {
                end++;
            }

            if (end - i <= 2)
            {
                Push(times[i], values[i]); // thinned out before, or read slowly
                i++;
                continue;
            }

            var half = (end - i) / 2;
            var (first, second) = Extremes(values.AsSpan(i, end - i), half);
            Push(times[i], first);
            Push(times[i + half], second);
            i = end;
        }
    }

    private static (float First, float Second) Extremes(ReadOnlySpan<float> samples, int half)
    {
        int low = 0, high = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            if (float.IsNaN(samples[i]))
            {
                // A pause stays one, in its half.
                return i < half ? (float.NaN, samples[half]) : (samples[0], float.NaN);
            }

            low = samples[i] < samples[low] ? i : low;
            high = samples[i] > samples[high] ? i : high;
        }

        return low < high ? (samples[low], samples[high]) : (samples[high], samples[low]);
    }

    private static float Sanitize(float? value) => value is { } v && float.IsFinite(v) ? v : float.NaN;
}
