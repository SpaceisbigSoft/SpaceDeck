using SpaceDeck.Core.History;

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

    /// <summary>How long after the newest sample <see cref="AddGap"/> puts its own: no reading comes that soon, so it is known by that.</summary>
    private const long PauseMs = 1;

    /// <summary>Marks that readings stopped: a missing sample right after the newest, so no line is drawn across the pause.</summary>
    public void AddGap()
    {
        if (_count > 0 && !float.IsNaN(_values[(_head - 1 + _values.Length) % _values.Length]))
        {
            Add(LastTime + PauseMs, null);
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

    /// <summary>The same for the samples from <paramref name="sinceUnixMs"/> on; looks only at those, however long the series is.</summary>
    public void ForEach(long sinceUnixMs, Action<long, float> visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        for (var k = FirstSince(sinceUnixMs); k < _count; k++)
        {
            visit(TimeAt(k), _values[IndexOf(k)]);
        }
    }

    /// <summary>
    /// The samples from <paramref name="sinceUnixMs"/> on, thinned out for a small graph: for each <paramref name="stepMs"/> the
    /// mean of its readings, and by itself a reading more than <paramref name="calm"/> away from it that is the highest or the
    /// lowest around: a peak of one second stays, and a reading that is never still doesn't become a comb. Then the newest reading
    /// itself, so the line ends at the printed value. A NaN stands where the line must break. The steps are fixed in time: a point
    /// stays where it is while the graph moves on. Looks only at that part of the samples.
    /// </summary>
    /// <returns>How many points were written; at most as many as fit, the newest reading always.</returns>
    public int Thin(long sinceUnixMs, long stepMs, float calm, Span<long> times, Span<float> values)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stepMs, 1);
        var steps = _steps ??= [];
        steps.Clear();
        var newest = TakeSteps(FirstSince(sinceUnixMs), stepMs, steps);

        var room = Math.Min(times.Length, values.Length);
        var points = 0;
        Span<(long Time, float Value)> own = stackalloc (long, float)[3];
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var count = step.Write(own, IsPeak(steps, i, calm, 1), IsPeak(steps, i, calm, -1));
            for (var p = 0; p < count && points < room - 1; p++)
            {
                (times[points], values[points]) = own[p];
                points++;
            }
        }

        if (newest is { } now && points < room)
        {
            (times[points], values[points]) = now;
            points++;
        }

        return points;
    }

    /// <summary>A peak is higher than this many steps before it, and no lower than as many after it.</summary>
    private const int PeakReach = 2;

    /// <summary>For <see cref="Thin"/>, which runs for every small graph with every reading.</summary>
    [ThreadStatic]
    private static List<Step>? _steps;

    [ThreadStatic]
    private static List<long>? _readTimes;

    /// <summary>Puts the readings into steps, an empty one where the line must break. The newest reading is in none: it is returned.</summary>
    private (long Time, float Value)? TakeSteps(int first, long stepMs, List<Step> steps)
    {
        var readTimes = _readTimes ??= [];
        readTimes.Clear();
        for (var k = first; k < _count; k++)
        {
            if (!float.IsNaN(_values[IndexOf(k)]))
            {
                readTimes.Add(TimeAt(k));
            }
        }

        var longestJoin = HistoryGaps.LongestJoin(HistoryGaps.UsualStep(readTimes));
        var step = default(Step);
        var last = -1; // the reading before
        for (var k = first; k < _count; k++)
        {
            var (time, value) = (TimeAt(k), _values[IndexOf(k)]);
            if (float.IsNaN(value))
            {
                continue;
            }

            var (isGap, isNewest) = (last >= 0 && IsGap(last, k, longestJoin), k == _count - 1);
            if (step.Count > 0 && (isGap || isNewest || time / stepMs != TimeAt(last) / stepMs))
            {
                steps.Add(step);
                step = default;
            }

            if (isGap)
            {
                steps.Add(new Step { Low = (TimeAt(last) + 1, float.NaN) });
            }

            if (isNewest)
            {
                return (time, value);
            }

            step.Take(time, value);
            last = k;
        }

        if (step.Count > 0)
        {
            steps.Add(step);
        }

        return null;
    }

    /// <param name="sign">1 = the step's highest reading, -1 = its lowest.</param>
    private static bool IsPeak(List<Step> steps, int index, float calm, int sign)
    {
        float Top(int i) => steps[i] is { Count: > 0 } step ? sign * (sign > 0 ? step.High : step.Low).Value : float.MinValue;
        var top = Top(index);
        if (steps[index].Count < 2 || top - (sign * steps[index].Mean) <= calm)
        {
            return false;
        }

        for (var i = Math.Max(0, index - PeakReach); i <= index + PeakReach && i < steps.Count; i++)
        {
            if (i < index ? Top(i) >= top : Top(i) > top)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The readings of one step of <see cref="Thin"/>. Without any: a break in the line, at the time of <see cref="Low"/>.</summary>
    private struct Step
    {
        private double _sum;
        private long _sumOfTimes;

        public int Count { get; private set; }

        public (long Time, float Value) Low { get; set; }

        public (long Time, float Value) High { get; private set; }

        public readonly float Mean => (float)(_sum / Count);

        public void Take(long time, float value)
        {
            (Low, High) = (Count == 0 || value < Low.Value ? (time, value) : Low, Count == 0 || value > High.Value ? (time, value) : High);
            _sum += value;
            _sumOfTimes += time;
            Count++;
        }

        /// <summary>Its points, oldest first: the peaks by themselves, and the mean of the others.</summary>
        public readonly int Write(Span<(long Time, float Value)> points, bool withHigh, bool withLow)
        {
            if (Count == 0)
            {
                points[0] = Low;
                return 1;
            }

            var (sum, sumOfTimes, rest, count) = (_sum, _sumOfTimes, Count, 0);
            if (withHigh)
            {
                points[count++] = High;
                (sum, sumOfTimes, rest) = (sum - High.Value, sumOfTimes - High.Time, rest - 1);
            }

            if (withLow)
            {
                points[count++] = Low;
                (sum, sumOfTimes, rest) = (sum - Low.Value, sumOfTimes - Low.Time, rest - 1);
            }

            if (rest > 0)
            {
                points[count++] = (sumOfTimes / rest, (float)(sum / rest));
            }

            points[..count].Sort((a, b) => a.Time.CompareTo(b.Time));
            return count;
        }
    }

    /// <summary>The line must not run from one reading to the next: too long without one. By the rule of the large charts (<see cref="HistoryGaps"/>).</summary>
    private bool IsGap(int from, int to, long longestJoin)
    {
        var length = TimeAt(to) - TimeAt(from);
        if (length <= longestJoin || to - from > 1)
        {
            return length > longestJoin || TimeAt(from + 1) == TimeAt(from) + PauseMs;
        }

        // Nothing is missing between them: when a step beside is about as long, the update rate was made slower.
        var before = from > 0 ? TimeAt(from) - TimeAt(from - 1) : long.MaxValue;
        var after = to + 1 < _count ? TimeAt(to + 1) - TimeAt(to) : long.MaxValue;
        return Math.Min(before, after) is var beside && (beside == long.MaxValue || length / HistoryGaps.Steps > beside);
    }

    /// <summary>The first sample of that time or later, counted from the oldest; <see cref="Count"/> when there is none.</summary>
    private int FirstSince(long sinceUnixMs)
    {
        var first = _count;
        while (first > 0 && TimeAt(first - 1) >= sinceUnixMs)
        {
            first--;
        }

        return first;
    }

    private int IndexOf(int k) => (_head - _count + k + _times.Length) % _times.Length;

    private long TimeAt(int k) => _times[IndexOf(k)];

    /// <summary>Min and max of real (non-NaN) values newer than <paramref name="sinceUnixMs"/>; NaN when none.</summary>
    public (float Min, float Max) Range(long sinceUnixMs)
    {
        var min = float.NaN;
        var max = float.NaN;
        ForEach(sinceUnixMs, (_, v) =>
        {
            if (float.IsNaN(v))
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
