using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Storage;

/// <summary>Answers <see cref="HistoryRequest"/>s from memory (recent hour) or disk (older), averaged when asked.</summary>
public static class HistoryQuery
{
    public const int MaxIds = 512;

    /// <summary>Values per response (all arrays together), keeping frames well under the 16 MB limit.</summary>
    public const int MaxValues = 1_000_000;

    public const int MaxPoints = 5000;

    /// <summary>Longest span one request may cover (disk history keeps at most 366 days).</summary>
    public const long MaxSpanMs = 366L * 86_400_000;

    /// <summary>
    /// Values read from disk for one chart request before averaging (rows × sensors, about 128 MB), so asking for every
    /// sample of many sensors over a long span can't exhaust the service's memory. Bigger spans use per-minute or hourly rows.
    /// </summary>
    public const long MaxDiskValues = 32_000_000;

    public static HistoryResponse Answer(SensorHub hub, HistoryRequest request, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(request);
        var ids = (request.SensorIds ?? []).Where(id => id is not null).Distinct(StringComparer.Ordinal).Take(MaxIds).ToArray();
        var maxPoints = Math.Clamp(request.MaxPoints, 0, MaxPoints);

        if (request.FromUnixMs is null && request.ToUnixMs is null && maxPoints == 0)
        {
            // v1/v2 request: the last WindowSeconds from memory; ids capped so ids × samples fits one frame.
            var samples = Math.Max(1, hub.History.Count);
            ids = [.. ids.Take(Math.Clamp(MaxValues / samples, 1, MaxIds))];
            var slice = hub.History.Query(ids, Math.Clamp(request.WindowSeconds, 1, 86_400), nowUnixMs);
            return new HistoryResponse(request.RequestId, slice.TimestampsUnixMs, ids, slice.Values);
        }

        // Clamped so the span arithmetic below can't overflow (a client may send long.MinValue).
        var to = Math.Clamp(request.ToUnixMs ?? nowUnixMs, 0, Math.Max(0, nowUnixMs));
        var from = request.FromUnixMs ?? (to - (Math.Clamp((long)request.WindowSeconds, 1, 366L * 86_400) * 1000));
        from = Math.Max(from, to - MaxSpanMs);
        if (ids.Length == 0 || from > to)
        {
            return new HistoryResponse(request.RequestId, [], ids, [.. ids.Select(_ => Array.Empty<float?>())]);
        }

        var perRow = ids.Length * (maxPoints > 0 ? 3 : 1);
        var maxRows = Math.Max(1, MaxValues / Math.Max(1, perRow));
        long? next = null;

        HistoryTable table;
        long rowMs = 0; // samples
        Dictionary<long, int[]>? minutes = null;
        if (hub.Disk is null || (hub.History.OldestTimestamp is { } oldest && from >= oldest))
        {
            table = FromSlice(hub.History.Query(ids, from, to), ids.Length);
        }
        else
        {
            var disk = hub.Disk;
            if (maxPoints > 0)
            {
                var tier = ChartTier(disk, from, to, maxPoints, ids.Length);
                rowMs = RowMs(tier);
                var limit = (int)Math.Min(int.MaxValue, MaxDiskValues / (ids.Length * (tier == HistoryTier.Raw ? 1 : 3)));
                if (tier == HistoryTier.Hour)
                {
                    table = disk.ReadHours([.. ids, HourRollup.MinutesId, .. ids.Select(HourRollup.MinutesIdOf)], from, to, Math.Max(1, limit / 3));
                    minutes = MinutesOf(table, ids.Length);
                    table = table.Select([.. Enumerable.Range(0, ids.Length)]);
                }
                else
                {
                    table = disk.Read(tier, ids, from, to, limit);
                }
            }
            else
            {
                // Exports: every sample as far back as there are any, before that minute rows, before that hourly rows.
                // One kind per answer; the next request goes on where the finer rows begin.
                var rawFirst = disk.FirstTime(HistoryTier.Raw, from);
                var minuteFirst = disk.FirstTime(HistoryTier.Minute, from);
                var (tier, finerFirst) =
                    ReachesFurther(HistoryTier.Hour, disk.FirstTime(HistoryTier.Hour, from), Math.Min(minuteFirst, rawFirst)) ? (HistoryTier.Hour, Math.Min(minuteFirst, rawFirst))
                    : ReachesFurther(HistoryTier.Minute, minuteFirst, rawFirst) ? (HistoryTier.Minute, rawFirst)
                    : (HistoryTier.Raw, long.MaxValue);
                rowMs = RowMs(tier);
                var finerStart = finerFirst == long.MaxValue ? long.MaxValue : finerFirst - (finerFirst % RowMs(tier));
                var rowsTo = Math.Min(to, finerStart - 1);
                if (tier == HistoryTier.Hour)
                {
                    // As for a chart: an hour a calculated sensor was recorded in only a part of must not pass for a whole one.
                    table = disk.Read(tier, [.. ids, HourRollup.MinutesId, .. ids.Select(HourRollup.MinutesIdOf)], from, rowsTo, maxRows + 1);
                    minutes = MinutesOf(table, ids.Length);
                    table = table.Select([.. Enumerable.Range(0, ids.Length)]);
                }
                else
                {
                    table = disk.Read(tier, ids, from, rowsTo, maxRows + 1);
                }

                if (tier != HistoryTier.Raw)
                {
                    table = new HistoryTable(ids.Length, withRange: false).Append(table); // values only, like raw rows
                    next = finerStart <= to ? finerStart : null;
                }
            }
        }

        var stored = table;
        table = HistoryBuckets.Bucket(stored, from, to, maxPoints, rowMs);
        var isCombined = IsCombined(stored, table);

        // Too much for one frame: send the first part and say where to continue.
        perRow = ids.Length * (table.Min is null ? 1 : 3);
        maxRows = Math.Max(1, MaxValues / Math.Max(1, perRow));
        if (table.Count > maxRows)
        {
            next = table.Times[maxRows];
            table = table.Slice(0, maxRows);
        }

        return new HistoryResponse(
            request.RequestId,
            [.. table.Times],
            ids,
            HistoryTable.ToColumns(table.Values, ids.Length),
            table.Min is null ? null : HistoryTable.ToColumns(table.Min, ids.Length),
            table.Max is null ? null : HistoryTable.ToColumns(table.Max, ids.Length),
            next,
            isCombined ? null : rowMs,
            isCombined || minutes is null ? null : [.. ids.Select((_, c) => table.Times.Select(t => minutes.GetValueOrDefault(t)?[c] ?? 0).ToArray())]);
    }

    /// <summary>In how many minutes of each hour each sensor had readings: its own number, else the one for all; 0 = never noted.</summary>
    private static Dictionary<long, int[]> MinutesOf(HistoryTable hours, int sensors)
    {
        var minutes = new Dictionary<long, int[]>();
        for (var r = 0; r < hours.Count; r++)
        {
            var row = hours.Max![r];
            minutes[hours.Times[r]] = [.. Enumerable.Range(0, sensors).Select(c =>
                row[sensors + 1 + c] is var own and > 0 ? (int)Math.Round(own) : row[sensors] is var all and > 0 ? (int)Math.Round(all) : 0)];
        }

        return minutes;
    }

    /// <summary>Points made of several stored rows: fewer of them have a row's own time than there were rows.</summary>
    private static bool IsCombined(HistoryTable stored, HistoryTable points)
    {
        if (ReferenceEquals(stored, points))
        {
            return false;
        }

        if (stored.Count > points.Count)
        {
            return true;
        }

        var times = stored.Times.ToHashSet();
        return points.Times.Count(times.Contains) < stored.Count;
    }

    /// <summary>What one row of a tier stands for (0: a sample).</summary>
    private static long RowMs(HistoryTier tier) => tier switch
    {
        HistoryTier.Raw => 0,
        HistoryTier.Minute => 60_000,
        _ => HourRollup.HourMs,
    };

    /// <summary>
    /// The rows a chart is made of: no finer than its points need, coarser when only those reach back to its start, and
    /// coarser when they would be too much to hold. One kind for the whole range, so its points are evenly spaced.
    /// </summary>
    private static HistoryTier ChartTier(DiskHistory disk, long from, long to, int maxPoints, int sensors)
    {
        var pointMs = (to - from) / maxPoints;
        var tier = pointMs >= RowMs(HistoryTier.Hour) ? HistoryTier.Hour
            : pointMs >= RowMs(HistoryTier.Minute) ? HistoryTier.Minute
            : HistoryTier.Raw;
        var first = tier == HistoryTier.Hour ? from : disk.FirstTime(tier, from);
        for (var coarser = tier + 1; coarser <= HistoryTier.Hour; coarser++)
        {
            var coarserFirst = disk.FirstTime(coarser, from);
            if (ReachesFurther(coarser, coarserFirst, first) || TooMuch(tier, Math.Min(first, coarserFirst)))
            {
                tier = coarser;
                first = coarserFirst;
            }
        }

        return tier;

        // Raw rows: at the fastest poll interval.
        bool TooMuch(HistoryTier rows, long start) => rows == HistoryTier.Raw
            ? (to - start) / CollectorOptions.MinPollIntervalMs * sensors > MaxDiskValues
            : (to - start) / RowMs(rows) * sensors * 3 > MaxDiskValues;
    }

    /// <summary>True when a coarser tier has older rows than a finer one: by more than one row, which starts before its samples.</summary>
    private static bool ReachesFurther(HistoryTier coarser, long coarserFirst, long finerFirst) => coarserFirst < finerFirst - RowMs(coarser);

    private static HistoryTable FromSlice(HistorySlice slice, int columns)
    {
        var table = new HistoryTable(columns);
        for (var r = 0; r < slice.TimestampsUnixMs.Length; r++)
        {
            var row = new float[columns];
            for (var c = 0; c < columns; c++)
            {
                row[c] = slice.Values[c][r] ?? float.NaN;
            }

            table.Add(slice.TimestampsUnixMs[r], row);
        }

        return table;
    }
}
