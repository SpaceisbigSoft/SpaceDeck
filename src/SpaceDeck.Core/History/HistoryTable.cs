namespace SpaceDeck.Core.History;

/// <summary>
/// History rows for a fixed list of sensors, oldest first: one timestamp and one value per sensor per row (NaN = no
/// reading). <see cref="Min"/>/<see cref="Max"/> are present when rows already summarize several samples.
/// </summary>
public sealed class HistoryTable
{
    public HistoryTable(int columns, bool withRange = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(columns);
        Columns = columns;
        if (withRange)
        {
            Min = [];
            Max = [];
        }
    }

    public int Columns { get; }

    public List<long> Times { get; } = [];

    /// <summary>Per row: the value (or average) of each column.</summary>
    public List<float[]> Values { get; } = [];

    public List<float[]>? Min { get; }

    public List<float[]>? Max { get; }

    public int Count => Times.Count;

    public void Add(long time, float[] values, float[]? min = null, float[]? max = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        Times.Add(time);
        Values.Add(values);
        Min?.Add(min ?? values);
        Max?.Add(max ?? values);
    }

    /// <summary>Sorts rows by time (rows from several files arrive interleaved).</summary>
    public void SortByTime()
    {
        if (IsSorted())
        {
            return;
        }

        var order = Enumerable.Range(0, Count).OrderBy(i => Times[i]).ToArray();
        Reorder(Times, order);
        Reorder(Values, order);
        if (Min is not null)
        {
            Reorder(Min, order);
        }

        if (Max is not null)
        {
            Reorder(Max, order);
        }
    }

    /// <summary>
    /// Makes one row of neighbouring rows with the same time (sort first): the lowest and highest of all, the mean of their
    /// averages (each counts as much as the others), and where only one row has a reading, that one.
    /// </summary>
    public void MergeSameTimes()
    {
        var last = 0;
        int[]? counts = null; // how many averages are in each value of the row so far; only there while rows are merged
        for (var r = 1; r < Count; r++)
        {
            if (Times[r] == Times[last])
            {
                // New arrays: a row's lowest and highest can be the very array of its values.
                var low = Merge(Min?[last], Min?[r], Math.Min);
                var high = Merge(Max?[last], Max?[r], Math.Max);
                counts ??= [.. Values[last].Select(v => float.IsNaN(v) ? 0 : 1)];
                var values = new float[Columns];
                for (var c = 0; c < values.Length; c++)
                {
                    var (a, b) = (Values[last][c], Values[r][c]);
                    values[c] = float.IsNaN(b) ? a : float.IsNaN(a) ? b : ((a * counts[c]) + b) / (counts[c] + 1);
                    counts[c] += float.IsNaN(b) ? 0 : 1;
                }

                Values[last] = values;
                Set(last, Values[last], low, high);
                continue;
            }

            last++;
            counts = null;
            if (last != r)
            {
                Times[last] = Times[r];
                Set(last, Values[r], Min?[r], Max?[r]);
            }
        }

        var extra = Count - last - 1;
        if (extra > 0)
        {
            Times.RemoveRange(last + 1, extra);
            Values.RemoveRange(last + 1, extra);
            Min?.RemoveRange(last + 1, extra);
            Max?.RemoveRange(last + 1, extra);
        }

        void Set(int row, float[] values, float[]? low, float[]? high)
        {
            Values[row] = values;
            if (Min is not null)
            {
                Min[row] = low!;
            }

            if (Max is not null)
            {
                Max[row] = high!;
            }
        }

        static float[]? Merge(float[]? a, float[]? b, Func<float, float, float> both) => a is null || b is null
            ? null
            : [.. a.Zip(b, (x, y) => float.IsNaN(x) ? y : float.IsNaN(y) ? x : both(x, y))];
    }

    /// <summary>The same rows with only these columns, in this order.</summary>
    public HistoryTable Select(int[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        var result = new HistoryTable(columns.Length, Min is not null);
        float[] Pick(float[] row) => [.. columns.Select(c => row[c])];
        for (var r = 0; r < Count; r++)
        {
            result.Add(Times[r], Pick(Values[r]), Min is null ? null : Pick(Min[r]), Max is null ? null : Pick(Max[r]));
        }

        return result;
    }

    /// <summary>The same rows with one more column at the end, or with <paramref name="column"/> replaced.</summary>
    /// <param name="values">One per row.</param>
    public HistoryTable With(float[] values, int column = -1)
    {
        ArgumentNullException.ThrowIfNull(values);
        var result = new HistoryTable(column < 0 ? Columns + 1 : Columns, Min is not null);
        for (var r = 0; r < Count; r++)
        {
            float[] Put(float[] row)
            {
                float[] copy = column < 0 ? [.. row, 0] : [.. row];
                copy[column < 0 ? ^1 : column] = values[r];
                return copy;
            }

            result.Add(Times[r], Put(Values[r]), Min is null ? null : Put(Min[r]), Max is null ? null : Put(Max[r]));
        }

        return result;
    }

    /// <summary>Adds another table's rows (its values only when this table has no range).</summary>
    public HistoryTable Append(HistoryTable other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var i = 0; i < other.Count; i++)
        {
            Add(other.Times[i], other.Values[i], other.Min?[i], other.Max?[i]);
        }

        return this;
    }

    /// <summary>Keeps rows [start, start + count).</summary>
    public HistoryTable Slice(int start, int count)
    {
        var slice = new HistoryTable(Columns, Min is not null);
        for (var i = start; i < start + count && i < Count; i++)
        {
            slice.Add(Times[i], Values[i], Min?[i], Max?[i]);
        }

        return slice;
    }

    /// <summary>Column-major nullable arrays for the wire format.</summary>
    public static float?[][] ToColumns(List<float[]> rows, int columns)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var result = new float?[columns][];
        for (var c = 0; c < columns; c++)
        {
            var column = new float?[rows.Count];
            for (var r = 0; r < rows.Count; r++)
            {
                var v = rows[r][c];
                column[r] = float.IsNaN(v) ? null : v;
            }

            result[c] = column;
        }

        return result;
    }

    private bool IsSorted()
    {
        for (var i = 1; i < Times.Count; i++)
        {
            if (Times[i] < Times[i - 1])
            {
                return false;
            }
        }

        return true;
    }

    private static void Reorder<T>(List<T> list, int[] order)
    {
        var copy = order.Select(i => list[i]).ToList();
        list.Clear();
        list.AddRange(copy);
    }
}

/// <summary>Averages history rows into at most N evenly spaced points, keeping each point's min and max.</summary>
public static class HistoryBuckets
{
    /// <param name="table">Rows, oldest first.</param>
    /// <param name="maxPoints">0 = every row as it is.</param>
    /// <param name="rowMs">What one row stands for (a minute, an hour), so one missing row is a gap; 0 = samples, whose gaps
    /// <see cref="HistoryGaps"/> finds.</param>
    /// <returns>Points with a range. Where there are no samples (the PC was off), one point without readings breaks the line.</returns>
    public static HistoryTable Bucket(HistoryTable table, long fromUnixMs, long toUnixMs, int maxPoints, long rowMs = 0)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (maxPoints <= 0)
        {
            return table;
        }

        var step = rowMs > 0 ? rowMs : HistoryGaps.UsualStep(table.Times);
        bool GapBefore(int r) => rowMs > 0
            ? r > 0 && table.Times[r] - table.Times[r - 1] > rowMs + (rowMs / 2)
            : HistoryGaps.IsBefore(table.Times, r, step);

        var nothing = new float[table.Columns];
        Array.Fill(nothing, float.NaN);
        if (table.Count <= maxPoints)
        {
            // Callers asked for points: always include a range, even when nothing had to be combined.
            var withRange = new HistoryTable(table.Columns, withRange: true);
            for (var i = 0; i < table.Count; i++)
            {
                if (GapBefore(i))
                {
                    withRange.Add(table.Times[i - 1] + Math.Max(1, step), nothing);
                }

                withRange.Add(table.Times[i], table.Values[i], table.Min?[i], table.Max?[i]);
            }

            if (withRange.Count <= maxPoints)
            {
                return withRange;
            }
        }

        var span = Math.Max(1, toUnixMs - fromUnixMs + 1);
        var width = Math.Max(1, (span + maxPoints - 1) / maxPoints);
        var result = new HistoryTable(table.Columns, withRange: true);
        var columns = table.Columns;
        var sum = new double[columns];
        var count = new int[columns];
        var min = new float[columns];
        var max = new float[columns];
        long timeSum = 0;
        var rows = 0;
        var bucket = long.MinValue;

        void Reset()
        {
            Array.Clear(sum);
            Array.Clear(count);
            Array.Fill(min, float.NaN);
            Array.Fill(max, float.NaN);
            timeSum = 0;
            rows = 0;
        }

        void Flush()
        {
            if (rows == 0)
            {
                return;
            }

            var avg = new float[columns];
            for (var c = 0; c < columns; c++)
            {
                avg[c] = count[c] == 0 ? float.NaN : (float)(sum[c] / count[c]);
            }

            result.Add(timeSum / rows, avg, (float[])min.Clone(), (float[])max.Clone());
        }

        Reset();
        for (var r = 0; r < table.Count; r++)
        {
            var t = table.Times[r];
            var b = Math.Max(0, (t - fromUnixMs) / width);
            if (b != bucket)
            {
                Flush();
                Reset();

                // Skipped buckets with a gap (collector off): a NaN point stops charts drawing a line across it. Without
                // one, the points are only closer together than the samples.
                if (bucket != long.MinValue && b > bucket + 1 && GapBefore(r))
                {
                    result.Add(fromUnixMs + ((bucket + 1) * width), nothing);
                }

                bucket = b;
            }

            timeSum += t;
            rows++;
            var values = table.Values[r];
            var lows = table.Min?[r] ?? values;
            var highs = table.Max?[r] ?? values;
            for (var c = 0; c < columns; c++)
            {
                var v = values[c];
                if (!float.IsNaN(v))
                {
                    sum[c] += v;
                    count[c]++;
                }

                min[c] = Lower(min[c], lows[c]);
                max[c] = Higher(max[c], highs[c]);
            }
        }

        Flush();
        return result;
    }

    private static float Lower(float a, float b) => float.IsNaN(a) ? b : float.IsNaN(b) ? a : Math.Min(a, b);

    private static float Higher(float a, float b) => float.IsNaN(a) ? b : float.IsNaN(b) ? a : Math.Max(a, b);
}
