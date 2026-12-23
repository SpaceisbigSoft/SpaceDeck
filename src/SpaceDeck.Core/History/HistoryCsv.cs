using System.Text;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.History;

/// <summary>
/// Sensor history as CSV rows: every sample where the collector still has them, and before that its averages, which the
/// last column says on every row (last, so the others stay where they were in 0.2.3's files).
/// </summary>
public static class HistoryCsv
{
    /// <summary>The last column: what a row's values are.</summary>
    public const string RowHeader = "Row";

    public static string RowText(long stepMs) => stepMs switch
    {
        0 => "sample",
        HistoryPlan.MinuteMs => "1 min average",
        _ => "1 h average",
    };

    /// <summary>Writes the rows between two times, oldest first, without the header. Returns how many.</summary>
    /// <param name="time">Writes a row's time.</param>
    /// <param name="cell">Writes a value ("" for none).</param>
    public static async Task<int> WriteAsync(
        HistoryAsk ask,
        IReadOnlyList<HistorySource> list,
        long fromUnixMs,
        long toUnixMs,
        TextWriter writer,
        Func<long, string> time,
        Func<float?, string> cell,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(cell);
        var sources = new HistorySources(list);
        if (sources.Ids.Length == 0)
        {
            return 0;
        }

        var rows = 0;
        var line = new StringBuilder();
        long? from = fromUnixMs;
        while (from is { } start && start <= toUnixMs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var answer = await ask(new HistoryRequest(0, sources.Ids, 0, start, toUnixMs), cancellationToken).ConfigureAwait(false);
            var table = sources.Read(answer);
            var row = RowText(HistoryRangeLoader.StepOf(answer));
            for (var r = 0; r < table.Count; r++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                line.Clear().Append(time(table.Times[r]));
                foreach (var value in table.Values[r])
                {
                    line.Append(',').Append(cell(value));
                }

                line.Append(',').Append(row);
                await writer.WriteLineAsync(line, cancellationToken).ConfigureAwait(false);
                rows++;
            }

            if (table.Count > 0)
            {
                progress?.Report(table.Times[^1]);
            }

            // Only ever forward: a reply that doesn't advance would otherwise loop forever.
            from = answer.NextFromUnixMs is { } next && next > start ? next : null;
        }

        return rows;
    }
}
