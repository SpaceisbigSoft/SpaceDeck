using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.History;

/// <summary>Asks the collector for one request's history.</summary>
public delegate Task<HistoryResponse> HistoryAsk(HistoryRequest request, CancellationToken cancellationToken);

/// <summary>
/// Loads any range of up to a year for a chart: asks the collector stretch by stretch, follows long answers to their end and
/// puts minutes and hours together. One load at a time: a newer one ends the one before it.
/// </summary>
public sealed class HistoryRangeLoader(HistoryAsk ask)
{
    private readonly Lock _lock = new();
    private CancellationTokenSource? _current;

    /// <summary>The range's lines, one per sensor; null when a newer load, <see cref="Cancel"/> or the token ended this one.</summary>
    /// <remarks>Whatever the request throws comes out, unless this load was already ended.</remarks>
    public async Task<HistoryRangeData?> LoadAsync(
        IReadOnlyList<HistorySource> sources, long fromUnixMs, long toUnixMs, int maxPoints, HistoryReach reach, long nowUnixMs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var mine = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_lock)
        {
            _current?.Cancel();
            _current = mine;
        }

        try
        {
            var data = await ReadAsync(ask, sources, fromUnixMs, toUnixMs, maxPoints, reach, nowUnixMs, mine.Token).ConfigureAwait(false);
            lock (_lock)
            {
                return mine.IsCancellationRequested ? null : data;
            }
        }
        catch (Exception) when (mine.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            lock (_lock)
            {
                if (_current == mine)
                {
                    _current = null;
                }

                mine.Dispose();
            }
        }
    }

    /// <summary>Ends the load under way.</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            _current?.Cancel();
        }
    }

    /// <summary>A range without any reading: a line per sensor, without points.</summary>
    public static HistoryRangeData Empty(IReadOnlyList<HistorySource> sources, long fromUnixMs, long toUnixMs)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return new HistoryRangeData(fromUnixMs, toUnixMs, 1, [.. sources.Select(s => new HistoryLine(s.SensorId, []))]);
    }

    private static async Task<HistoryRangeData> ReadAsync(
        HistoryAsk ask, IReadOnlyList<HistorySource> list, long from, long to, int maxPoints, HistoryReach reach, long now, CancellationToken cancellationToken)
    {
        from = Math.Max(from, to - HistoryReach.YearMs);
        var sources = new HistorySources(list);
        if (from > to || sources.Ids.Length == 0)
        {
            return Empty(list, from, to);
        }

        var lines = new HistoryLines();
        foreach (var stretch in HistoryPlan.Of(from, to, now, reach))
        {
            await foreach (var answer in PagesAsync(ask, stretch, sources.Ids, now, cancellationToken).ConfigureAwait(false))
            {
                // Where the collector has nothing as fine, it answers with its minutes or hours.
                var step = Math.Max(stretch.StepMs, StepOf(answer));
                lines.Add(sources.Read(answer), step, step > 0 || IsCombined(answer), sources.ReadMinutes(answer), sources.ReadRecorded(answer));
            }
        }

        return lines.Build(sources, [.. list.Select(s => s.SensorId)], from, to, Math.Clamp(maxPoints, 2, 5000));
    }

    /// <summary>The answers for one stretch, following <see cref="HistoryResponse.NextFromUnixMs"/>.</summary>
    internal static async IAsyncEnumerable<HistoryResponse> PagesAsync(
        HistoryAsk ask, HistoryStretch stretch, string[] ids, long now, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        long? from = stretch.FromUnixMs;
        while (from is { } start && start <= stretch.ToUnixMs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var answer = await ask(stretch.Request(ids, start, now), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            yield return Within(answer, start, stretch.ToUnixMs);

            // Only ever forward: an answer that doesn't advance would otherwise loop forever.
            from = answer.NextFromUnixMs is { } next && next > start ? next : null;
        }
    }

    /// <summary>
    /// Without the rows outside the times asked for: a collector that only knows a window sends all of it.
    /// </summary>
    private static HistoryResponse Within(HistoryResponse answer, long from, long to)
    {
        var times = answer.TimestampsUnixMs ?? [];
        int[] keep = [.. Enumerable.Range(0, times.Length).Where(r => times[r] >= from && times[r] <= to)];
        if (keep.Length == times.Length)
        {
            return answer;
        }

        return answer with
        {
            TimestampsUnixMs = [.. keep.Select(r => times[r])],
            Values = Pick(answer.Values) ?? [],
            Min = Pick(answer.Min),
            Max = Pick(answer.Max),
            RowMinutes = answer.RowMinutes is { } minutes ? [.. minutes.Select(m => m is null ? [] : keep.Select(r => r < m.Length ? m[r] : 0).ToArray())] : null,
        };

        float?[][]? Pick(float?[][]? columns) =>
            columns is null ? null : [.. columns.Select(c => c is null ? [] : keep.Select(r => r < c.Length ? c[r] : null).ToArray())];
    }

    /// <summary>
    /// What one row of an answer stands for; 0 = samples. Where the collector doesn't say, it is told by the times: minutes and
    /// hours are stored with the time they begin, samples with the millisecond.
    /// </summary>
    internal static long StepOf(HistoryResponse answer) =>
        answer.RowMs is { } known && known is 0 or HistoryPlan.MinuteMs or HourRollup.HourMs ? known
        : answer.TimestampsUnixMs is not { Length: > 0 } times ? 0
        : times.Length > 1 && Array.TrueForAll(times, t => t % HourRollup.HourMs == 0) ? HourRollup.HourMs
        : Array.TrueForAll(times, t => t % HistoryPlan.MinuteMs == 0) ? HistoryPlan.MinuteMs
        : 0;

    private static bool IsCombined(HistoryResponse answer)
    {
        for (var c = 0; c < answer.Min?.Length && c < answer.Max?.Length; c++)
        {
            var (min, max) = (answer.Min[c] ?? [], answer.Max[c] ?? []);
            for (var r = 0; r < min.Length && r < max.Length; r++)
            {
                if (min[r] is { } low && max[r] is { } high && low < high)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
