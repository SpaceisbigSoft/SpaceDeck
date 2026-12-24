namespace SpaceDeck.Core.History;

/// <summary>A time without readings.</summary>
public readonly record struct RangeGap(long FromUnixMs, long ToUnixMs);

/// <summary>One line of a chart, prepared once: where it breaks, and quick answers to "what was it at this time".</summary>
public sealed class RangeLineData
{
    private readonly long[] _times;

    private RangeLineData(HistoryLine line, long[] times, long stepMs, IReadOnlyList<(int Start, int End)> runs)
    {
        Line = line;
        _times = times;
        StepMs = stepMs;
        Runs = runs;
    }

    public HistoryLine Line { get; }

    /// <summary>The usual time between two points.</summary>
    public long StepMs { get; }

    /// <summary>The unbroken pieces: point indexes, <c>End</c> not included.</summary>
    public IReadOnlyList<(int Start, int End)> Runs { get; }

    /// <param name="pointMs">The time one point stands for; 0 = not known.</param>
    public static RangeLineData Of(HistoryLine line, long pointMs = 0)
    {
        ArgumentNullException.ThrowIfNull(line);
        var points = line.Points;
        var times = new long[points.Count];
        for (var i = 0; i < times.Length; i++)
        {
            times[i] = points[i].AtUnixMs;
        }

        var step = Math.Max(HistoryGaps.UsualStep(times), Math.Max(0, pointMs));
        var runs = new List<(int, int)>();
        var start = -1;
        for (var i = 0; i < times.Length; i++)
        {
            if (points[i].IsGap)
            {
                Close(i);
                continue;
            }

            if (start >= 0 && HistoryGaps.IsBefore(times, i, step))
            {
                Close(i);
            }

            start = start < 0 ? i : start;
        }

        Close(times.Length);
        return new RangeLineData(line, times, step, runs);

        void Close(int end)
        {
            if (start >= 0)
            {
                runs.Add((start, end));
                start = -1;
            }
        }
    }

    /// <summary>A point's lowest and highest value, in this order whatever a correction with a negative factor did to them.</summary>
    public static (float Low, float High) SpreadOf(HistoryPoint point)
    {
        var low = float.IsNaN(point.Low) ? point.Average : point.Low;
        var high = float.IsNaN(point.High) ? point.Average : point.High;
        return low <= high ? (low, high) : (high, low);
    }

    /// <summary>The times of the range without a reading. At its ends a few missing points are not yet a gap (the newest is still on its way).</summary>
    public IReadOnlyList<RangeGap> Gaps(long fromUnixMs, long toUnixMs)
    {
        var gaps = new List<RangeGap>();
        var end = fromUnixMs;
        long late = 0;
        var isFirst = true;
        foreach (var (start, stop) in Runs)
        {
            var from = _times[start] - HalfStepAt(start, start, stop);
            var to = _times[stop - 1] + HalfStepAt(stop - 1, start, stop);
            if (to <= fromUnixMs)
            {
                continue;
            }

            if (from >= toUnixMs)
            {
                break;
            }

            if (from - end > (isFirst ? Late(HalfStepAt(start, start, stop)) : 0))
            {
                gaps.Add(new RangeGap(end, from));
            }

            end = to;
            late = Late(HalfStepAt(stop - 1, start, stop));
            isFirst = false;
        }

        if (toUnixMs - end > late)
        {
            gaps.Add(new RangeGap(end, toUnixMs));
        }

        return gaps;

        static long Late(long half) => Math.Max(2000, 2 * half * HistoryGaps.Steps);
    }

    /// <summary>
    /// How far a point at the edge of a piece reaches: half the way to its neighbour. Older points stand for an hour where
    /// new ones stand for a minute, so one step for the whole line would swallow the short gaps of today.
    /// </summary>
    private long HalfStepAt(int index, int start, int end) =>
        (end - start < 2 ? StepMs : Math.Min(StepMs, index > start ? _times[index] - _times[index - 1] : _times[index + 1] - _times[index])) / 2;

    /// <summary>The point that stands for a time, or null in a gap.</summary>
    /// <param name="toleranceMs">How far beside a piece of the line still counts (a pixel or two).</param>
    public HistoryPoint? PointAt(long atUnixMs, long toleranceMs = 0)
    {
        HistoryPoint? nearest = null;
        var distance = long.MaxValue;
        foreach (var (start, end) in Runs)
        {
            if (atUnixMs < _times[start] - Math.Max(HalfStepAt(start, start, end), toleranceMs)
                || atUnixMs > _times[end - 1] + Math.Max(HalfStepAt(end - 1, start, end), toleranceMs))
            {
                continue;
            }

            var i = Array.BinarySearch(_times, start, end - start, atUnixMs);
            i = i >= 0 ? i : Math.Min(~i, end - 1);
            if (i > start && atUnixMs - _times[i - 1] <= Math.Abs(_times[i] - atUnixMs))
            {
                i--;
            }

            if (Math.Abs(_times[i] - atUnixMs) < distance)
            {
                distance = Math.Abs(_times[i] - atUnixMs);
                nearest = Line.Points[i];
            }
        }

        return nearest;
    }

    /// <summary>Whether the drawn line passes through a piece of time and values. Looks only at the points of that time.</summary>
    public bool Crosses(long fromUnixMs, long toUnixMs, double low, double high)
    {
        foreach (var (start, end) in Runs)
        {
            if (_times[end - 1] < fromUnixMs)
            {
                continue;
            }

            if (_times[start] > toUnixMs)
            {
                break;
            }

            var first = Array.BinarySearch(_times, start, end - start, fromUnixMs);
            for (var i = Math.Max(start, (first < 0 ? ~first : first) - 1); i < end && _times[i] <= toUnixMs; i++)
            {
                // From this point to the next one, as far as both lie in that time; the last point stands alone.
                var next = Math.Min(i + 1, end - 1);
                var (a, b) = (ValueAt(i, next, fromUnixMs), ValueAt(i, next, toUnixMs));
                if (_times[next] >= fromUnixMs && Math.Min(a, b) <= high && Math.Max(a, b) >= low)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The drawn line's value between two points, at a time or at the nearer end.</summary>
    private double ValueAt(int from, int to, long atUnixMs)
    {
        double value = Line.Points[from].Average;
        var length = _times[to] - _times[from];
        return length <= 0 ? value : value + ((Line.Points[to].Average - value) * Math.Clamp((atUnixMs - _times[from]) / (double)length, 0, 1));
    }

    /// <summary>The first and last point to draw for a range: one beyond each edge, so that the line runs off it.</summary>
    public (int First, int Last) Around(long fromUnixMs, long toUnixMs)
    {
        var first = Array.BinarySearch(_times, fromUnixMs);
        var last = Array.BinarySearch(_times, toUnixMs);
        return (Math.Max(0, (first < 0 ? ~first : first) - 1), Math.Min(_times.Length - 1, last < 0 ? ~last : last + 1));
    }

    /// <summary>The points with the lowest and the highest value in the range; null without a reading there.</summary>
    public (HistoryPoint Lowest, HistoryPoint Highest)? Extremes(long fromUnixMs, long toUnixMs)
    {
        HistoryPoint? lowest = null;
        HistoryPoint? highest = null;
        foreach (var point in Line.Points)
        {
            if (point.IsGap || point.AtUnixMs < fromUnixMs || point.AtUnixMs > toUnixMs)
            {
                continue;
            }

            var (low, high) = SpreadOf(point);
            lowest = lowest is { } l && SpreadOf(l).Low <= low ? l : point;
            highest = highest is { } h && SpreadOf(h).High >= high ? h : point;
        }

        // The store knows them more exactly than the points here may.
        bool IsInside(HistoryPoint? p) => p is { IsGap: false } q && q.AtUnixMs >= fromUnixMs && q.AtUnixMs <= toUnixMs;
        if (IsInside(Line.Highest) && (highest is not { } a || SpreadOf(Line.Highest!.Value).High >= SpreadOf(a).High))
        {
            highest = Line.Highest;
        }

        if (IsInside(Line.Lowest) && (lowest is not { } b || SpreadOf(Line.Lowest!.Value).Low <= SpreadOf(b).Low))
        {
            lowest = Line.Lowest;
        }

        return lowest is { } from && highest is { } to ? (from, to) : null;
    }
}
