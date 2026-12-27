namespace SpaceDeck.Core.History;

/// <summary>Turns stored rows (samples, minutes and hours) into the lines a chart draws, with their extremes and averages.</summary>
public sealed class HistoryLines
{
    private readonly List<Row> _rows = [];

    /// <summary>One stored row: its middle, and the lowest, average and highest per sensor.</summary>
    /// <param name="Minutes">With an hour: in how many minutes each sensor had readings. One with one minute of them counts for a minute in an average.</param>
    private readonly record struct Row(long Middle, long StepMs, bool IsCombined, float[] Values, float[] Low, float[] High, int[]? Minutes, bool[]? Recorded)
    {
        public double Share(int column) => Minutes is not null && Minutes[column] is > 0 and < 60 and var minutes ? minutes / 60.0 : 1;
    }

    /// <param name="stepMs">The time one row stands for, from its timestamp on; 0 = a sample.</param>
    /// <param name="isCombined">A row can stand for several samples.</param>
    /// <param name="minutes">With hourly rows: per row, in how many minutes of it each sensor had readings; 0 or null = not known, so all of them.</param>
    /// <param name="recorded">Per row, which sensors' values are recorded and not worked out from averages (<see cref="HistorySources.ReadRecorded"/>).</param>
    public void Add(HistoryTable table, long stepMs, bool isCombined, IReadOnlyList<int[]>? minutes = null, IReadOnlyList<bool[]>? recorded = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        for (var r = 0; r < table.Count; r++)
        {
            _rows.Add(new Row(table.Times[r] + (stepMs / 2), stepMs, isCombined, table.Values[r], table.Min?[r] ?? table.Values[r], table.Max?[r] ?? table.Values[r],
                stepMs == HourRollup.HourMs && r < minutes?.Count ? minutes[r] : null,
                r < recorded?.Count ? recorded[r] : null));
        }
    }

    public HistoryRangeData Build(HistorySources sources, IReadOnlyList<string> ids, long fromUnixMs, long toUnixMs, int maxPoints)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(ids);
        var width = Math.Max(1, (toUnixMs - fromUnixMs + maxPoints) / maxPoints);

        // By time: after the clock was set back, readings of the repeated stretch arrive out of order.
        Row[] rows = [.. _rows.OrderBy(r => r.Middle)];
        var (starts, ends, usual) = Spans(rows);
        var pointMs = Math.Max(width, usual);
        var lines = new HistoryLine[ids.Count];
        for (var c = 0; c < lines.Length; c++)
        {
            lines[c] = Line(c);
        }

        return new HistoryRangeData(fromUnixMs, toUnixMs, pointMs, lines);

        HistoryLine Line(int c)
        {
            var points = new List<HistoryPoint>();
            HistoryPoint? highest = null, lowest = null;
            var (total, time, fromAverages) = (0.0, 0.0, false);
            var (cell, end) = (long.MinValue, 0L); // the point being put together, and until when there were readings
            var (start, sum, weight, low, high) = (0L, 0.0, 0.0, 0f, 0f);
            long? longestJoin = null, lastSample = null;

            for (var r = 0; r < rows.Length; r++)
            {
                var row = rows[r];
                var value = row.Values[c];
                var isInside = row.StepMs == 0
                    ? row.Middle >= fromUnixMs && row.Middle <= toUnixMs
                    : ends[r] > fromUnixMs && (starts[r] < toUnixMs || toUnixMs <= fromUnixMs);
                if (float.IsNaN(value) || !isInside)
                {
                    continue;
                }

                // A sample weighs the time until its neighbours, so a slower update rate counts for no less.
                var rowStart = Math.Max(starts[r], fromUnixMs);
                var rowEnd = Math.Min(ends[r], toUnixMs);
                var span = Math.Max(1, rowEnd - rowStart) * row.Share(c);
                var middle = Math.Clamp(row.Middle, fromUnixMs, toUnixMs);
                pointMs = Math.Max(pointMs, row.StepMs);
                fromAverages |= sources.IsCalculated(c) && row.IsCombined && row.Recorded?[c] != true;
                var point = new HistoryPoint(middle, value, row.Low[c], row.High[c]);
                highest = highest is null || point.High > highest.Value.High ? point : highest;
                lowest = lowest is null || point.Low < lowest.Value.Low ? point : lowest;
                total += value * span;
                time += span;

                var next = (middle - fromUnixMs) / width;
                var isGap = cell != long.MinValue && rowStart - end >= width;
                if (isGap && row.StepMs == 0 && lastSample is { } before)
                {
                    longestJoin ??= HistoryGaps.LongestJoin(HistoryGaps.UsualStep([.. rows.Where(r => r.StepMs == 0 && !float.IsNaN(r.Values[c])).Select(r => r.Middle)]));
                    isGap = row.Middle - before > longestJoin;
                }

                lastSample = row.StepMs == 0 ? row.Middle : null;
                if (next != cell || isGap)
                {
                    var gapFrom = end;
                    Flush();
                    if (isGap)
                    {
                        Put(gapFrom + ((rowStart - gapFrom) / 2), float.NaN, float.NaN, float.NaN);
                    }

                    (cell, start, sum, weight, low, high) = (next, rowStart, 0, 0, row.Low[c], row.High[c]);
                }

                sum += value * span;
                weight += span;
                low = Math.Min(low, row.Low[c]);
                high = Math.Max(high, row.High[c]);
                end = Math.Max(end, rowEnd);
            }

            Flush();
            return new HistoryLine(ids[c], points)
            {
                Highest = highest,
                Lowest = lowest,
                Average = time > 0 ? (float)(total / time) : float.NaN,
                FromAverages = fromAverages,
            };

            void Flush()
            {
                if (cell != long.MinValue)
                {
                    Put(start + ((end - start) / 2), (float)(sum / weight), low, high);
                }
            }

            // Always forward, also where two gaps or a repeated hour leave no room between them.
            void Put(long at, float average, float min, float max) =>
                points.Add(new HistoryPoint(points.Count > 0 ? Math.Max(at, points[^1].AtUnixMs + 1) : at, average, min, max));
        }
    }

    /// <summary>Between two samples of the slowest update rate, or two points an older collector made of a week's.</summary>
    private const long LongestInterval = 3 * HistoryPlan.MinuteMs;

    /// <summary>
    /// From when until when each row counts. A minute or hour is its own; a sample reaches halfway to its neighbours, but
    /// not across a stretch without samples. Also the usual step between samples (0 = no samples).
    /// </summary>
    private static (long[] Starts, long[] Ends, long Usual) Spans(Row[] rows)
    {
        var starts = new long[rows.Length];
        var ends = new long[rows.Length];
        long[] samples = [.. rows.Where(r => r.StepMs == 0).Select(r => r.Middle)];
        var usual = HistoryGaps.UsualStep(samples);
        if (samples.Length == 2)
        {
            // The one step there is isn't "usual" when the PC slept in between: no interval is that long.
            usual = Math.Min(usual, LongestInterval);
        }

        var half = Math.Max(1, usual) / 2;
        var s = 0;
        for (var r = 0; r < rows.Length; r++)
        {
            var (middle, step) = (rows[r].Middle, rows[r].StepMs);
            if (step > 0)
            {
                (starts[r], ends[r]) = (middle - (step / 2), middle + (step / 2));
            }
            else
            {
                starts[r] = s > 0 && !HistoryGaps.IsBefore(samples, s, usual) ? samples[s - 1] + ((middle - samples[s - 1]) / 2) : middle - half;
                ends[r] = s + 1 < samples.Length && !HistoryGaps.IsBefore(samples, s + 1, usual) ? middle + ((samples[s + 1] - middle) / 2) : middle + half;
                s++;
            }
        }

        return (starts, ends, usual);
    }
}
