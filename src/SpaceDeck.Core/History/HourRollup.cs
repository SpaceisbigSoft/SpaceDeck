namespace SpaceDeck.Core.History;

/// <summary>Turns per-minute history rows into one lowest/average/highest row per UTC hour (for long-term history).</summary>
public static class HourRollup
{
    public const long HourMs = 3_600_000L;

    /// <summary>The column of an hour file that says how many minutes of the hour had readings (since 0.3.0; no sensor's id).</summary>
    public const string MinutesId = "spacedeck:minutes-of-hour";

    /// <summary>The same for one sensor, where it had readings in fewer minutes than others.</summary>
    public static string MinutesIdOf(string sensorId) => $"{MinutesId}/{sensorId}";

    /// <summary>For each row of <see cref="Build"/>: in how many minutes each column had a reading (a minute given twice counts once).</summary>
    public static IReadOnlyList<int[]> MinuteCounts(HistoryTable minutes)
    {
        ArgumentNullException.ThrowIfNull(minutes);
        return
        [
            .. Enumerable.Range(0, minutes.Count).GroupBy(r => HourStart(minutes.Times[r])).OrderBy(g => g.Key).Select(g =>
            {
                // A clock set back brings a minute twice: it counts once.
                var counts = new int[minutes.Columns];
                foreach (var minute in g.GroupBy(r => minutes.Times[r] / HistoryPlan.MinuteMs))
                {
                    for (var c = 0; c < counts.Length; c++)
                    {
                        counts[c] += minute.All(r => float.IsNaN(minutes.Values[r][c])) ? 0 : 1;
                    }
                }

                return counts;
            }),
        ];
    }

    /// <summary>For each row of <see cref="Build"/>: how many different minutes it is made of.</summary>
    public static float[] MinutesPerHour(HistoryTable minutes)
    {
        ArgumentNullException.ThrowIfNull(minutes);
        return [.. minutes.Times.Select(t => t / HistoryPlan.MinuteMs).Distinct().GroupBy(m => HourStart(m * HistoryPlan.MinuteMs)).OrderBy(g => g.Key).Select(g => (float)g.Count())];
    }

    /// <summary>
    /// One row per hour that has minute rows, stamped with the hour's start. Lowest and highest come from the minutes'
    /// lowest and highest; the average is the mean of the minutes' averages (minutes hold about the same number of
    /// samples, and the minute files keep no counts). NaN where a sensor had no reading that hour.
    /// </summary>
    public static HistoryTable Build(HistoryTable minutes)
    {
        ArgumentNullException.ThrowIfNull(minutes);
        var columns = minutes.Columns;
        var result = new HistoryTable(columns, withRange: true);
        var sum = new double[columns];
        var count = new int[columns];
        var low = new float[columns];
        var high = new float[columns];
        var hour = long.MinValue;

        void Reset()
        {
            Array.Clear(sum);
            Array.Clear(count);
            Array.Fill(low, float.NaN);
            Array.Fill(high, float.NaN);
        }

        void Flush()
        {
            if (hour == long.MinValue)
            {
                return;
            }

            var avg = new float[columns];
            for (var c = 0; c < columns; c++)
            {
                avg[c] = count[c] == 0 ? float.NaN : (float)(sum[c] / count[c]);
            }

            result.Add(hour, avg, (float[])low.Clone(), (float[])high.Clone());
        }

        Reset();
        var order = Enumerable.Range(0, minutes.Count).OrderBy(i => minutes.Times[i]);
        foreach (var r in order)
        {
            var h = HourStart(minutes.Times[r]);
            if (h != hour)
            {
                Flush();
                Reset();
                hour = h;
            }

            var values = minutes.Values[r];
            var lows = minutes.Min?[r] ?? values;
            var highs = minutes.Max?[r] ?? values;
            for (var c = 0; c < columns; c++)
            {
                if (!float.IsNaN(values[c]))
                {
                    sum[c] += values[c];
                    count[c]++;
                }

                if (!float.IsNaN(lows[c]))
                {
                    low[c] = float.IsNaN(low[c]) ? lows[c] : Math.Min(low[c], lows[c]);
                }

                if (!float.IsNaN(highs[c]))
                {
                    high[c] = float.IsNaN(high[c]) ? highs[c] : Math.Max(high[c], highs[c]);
                }
            }
        }

        Flush();
        return result;
    }

    /// <summary>
    /// What <paramref name="saved"/> (hour rows of the same sensors, one per hour) lacks of <paramref name="built"/>: only
    /// hours with something missing, NaN where the value is saved already.
    /// </summary>
    public static HistoryTable Missing(HistoryTable built, HistoryTable saved)
    {
        ArgumentNullException.ThrowIfNull(built);
        ArgumentNullException.ThrowIfNull(saved);
        var rowOf = new Dictionary<long, int>();
        for (var r = 0; r < saved.Count; r++)
        {
            rowOf[saved.Times[r]] = r;
        }

        var result = new HistoryTable(built.Columns, withRange: true);
        for (var r = 0; r < built.Count; r++)
        {
            var have = rowOf.TryGetValue(built.Times[r], out var s) ? saved.Values[s] : null;
            var any = false;
            float[] Lacking(float[] values) => [.. values.Select((v, c) => have is null || float.IsNaN(have[c]) ? v : float.NaN)];
            var average = Lacking(built.Values[r]);
            foreach (var v in average)
            {
                any |= !float.IsNaN(v);
            }

            if (any)
            {
                result.Add(built.Times[r], average, Lacking(built.Min?[r] ?? built.Values[r]), Lacking(built.Max?[r] ?? built.Values[r]));
            }
        }

        return result;
    }

    /// <summary>Start of the UTC hour holding this time (also for times before 1970).</summary>
    public static long HourStart(long unixMs) => unixMs - (((unixMs % HourMs) + HourMs) % HourMs);

    /// <summary>Stored by the hour: its time is the middle of that hour. The middle of a minute is never there.</summary>
    public static bool IsOfAnHour(HistoryPoint point) => point.AtUnixMs % HourMs == HourMs / 2;
}
