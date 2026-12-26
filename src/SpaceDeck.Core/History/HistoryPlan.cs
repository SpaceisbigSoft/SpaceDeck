using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.History;

/// <summary>One request to the collector: a stretch of time and how finely it is kept.</summary>
/// <param name="StepMs">The time one stored row stands for (a minute, an hour); 0 = samples.</param>
public sealed record HistoryStretch(long FromUnixMs, long ToUnixMs, long StepMs)
{
    /// <summary>Points of a request for samples: all of them, or the collector combines them into this many.</summary>
    private const int SamplePoints = 5000;

    /// <summary>
    /// The request for this stretch, or for what is left of it. Minutes and hours are asked for so that each stored row is
    /// one point (the collector combines nothing, so an extreme keeps its own minute or hour).
    /// </summary>
    public HistoryRequest Request(string[] ids, long fromUnixMs, long nowUnixMs)
    {
        // Collectors before protocol 3 know only the window. They ignore the rest, and send samples from memory.
        var window = (int)Math.Clamp(((nowUnixMs - fromUnixMs) / 1000) + 1, 1, 86_400);
        return StepMs == 0
            ? new HistoryRequest(0, ids, window, fromUnixMs, ToUnixMs, SamplePoints)
            : new HistoryRequest(0, ids, window, fromUnixMs - 1, ToUnixMs, (int)Math.Max(1, (ToUnixMs - fromUnixMs + 1) / StepMs));
    }
}

/// <summary>Splits a range where the collector's files change from hours to minutes, and picks samples for short recent ranges.</summary>
public static class HistoryPlan
{
    public const long MinuteMs = 60_000;

    /// <summary>From this span on minutes are fine enough (600 of them); samples would make the collector read a day of large files.</summary>
    private const long MinutesFromSpan = 600 * MinuteMs;

    /// <summary>Rows per request: under the collector's 5,000 points.</summary>
    private const int RowsPerRequest = 4000;

    public static IReadOnlyList<HistoryStretch> Of(long fromUnixMs, long toUnixMs, long nowUnixMs, HistoryReach reach)
    {
        ArgumentNullException.ThrowIfNull(reach);
        var to = Math.Min(toUnixMs, nowUnixMs);
        var from = reach.HasHours ? fromUnixMs : Math.Max(fromUnixMs, nowUnixMs - reach.Ms);
        if (from > to)
        {
            return [];
        }

        var result = new List<HistoryStretch>();
        if (reach.HasHours)
        {
            // The collector deletes minutes by whole days, so this hour is still there from its start. "The last 7 days"
            // must not begin with an hour: every time on its chart would then be only as exact as that.
            var minutesFrom = HourRollup.HourStart(nowUnixMs - HistoryReach.MinutesMs);
            if (from < minutesFrom)
            {
                Add(result, from, Math.Min(to, minutesFrom - 1), HourRollup.HourMs, nowUnixMs);
                from = minutesFrom;
            }
        }

        if (from > to)
        {
            return result;
        }

        var keptByMinute = reach.Ms > HistoryReach.SamplesMs;
        if (keptByMinute && (to - from >= MinutesFromSpan || from < nowUnixMs - HistoryReach.SamplesMs))
        {
            Add(result, from, to, MinuteMs, nowUnixMs);
        }
        else
        {
            result.Add(new HistoryStretch(from, to, 0));
        }

        return result;
    }

    /// <summary>
    /// Whole steps: a short range long ago still gets the minute or hour it lies in. One that ends with a step doesn't get
    /// the next: midnight belongs to the day after, and so would its highest reading.
    /// </summary>
    private static void Add(List<HistoryStretch> result, long from, long to, long step, long now)
    {
        var start = Floor(from, step);
        var end = Math.Max(Floor(to - 1, step), start) + step;
        if (end > now + 1 && end - step > start)
        {
            end -= step; // not over yet: nothing is stored for it, and the collector would cut the request to less than a point per row
        }

        for (var at = start; at < end; at += RowsPerRequest * step)
        {
            result.Add(new HistoryStretch(at, Math.Min(end, at + (RowsPerRequest * step)) - 1, step));
        }
    }

    private static long Floor(long time, long step) => time - (((time % step) + step) % step);
}
