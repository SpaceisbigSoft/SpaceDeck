using System.Globalization;
using System.IO;
using System.Text;
using SpaceDeck.Core.History;

namespace SpaceDeck.App.Services;

/// <summary>CSV files of sensor history: one row per sample or average (its last column says which), one column per sensor, values in base units.</summary>
public static class HistoryExport
{
    /// <summary>Header cell: "CPU Package [°C] (Intel Core i9-14900K)".</summary>
    public static string ColumnName(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var unit = string.IsNullOrEmpty(sensor.Unit) ? "" : $" [{sensor.Unit}]";
        return $"{sensor.Name}{unit} ({sensor.GroupName})";
    }

    /// <summary>
    /// A text cell. One that a spreadsheet would take for a formula gets an apostrophe; "+12V" and "-5V" are none.
    /// </summary>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 0 && (text[0] is '=' or '@' or '\t' or '\r' or '\n' || (text[0] is '+' or '-' && !IsRailName(text))))
        {
            text = "'" + text;
        }

        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    /// <summary>"+12V [V] (Board)", "-5V", "+3.3V": one number with its unit first, and nothing that calls a program or a cell.</summary>
    private static bool IsRailName(string text) =>
        text.Length > 1 && char.IsAsciiDigit(text[1]) && text.IndexOfAny(['|', '!', '=', '&', '"', ';', '<', '>', '^', '*']) < 0
        && text[1..].TakeWhile(c => c != ' ').ToArray() is var first
        && first.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_') && char.IsAsciiLetter(first[^1]) // "+1 +HYPERLINK(…)" starts with a number too
        && !text.Contains(" +", StringComparison.Ordinal) && !text.Contains(" -", StringComparison.Ordinal);

    public static string Cell(float? value) =>
        value is { } v && !float.IsNaN(v) ? v.ToString("G7", CultureInfo.InvariantCulture) : "";

    public static string Time(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes what is stored of <paramref name="sensors"/> between two times (paging through the collector's answers),
    /// corrected like the app shows them: every sample, and one-minute or one-hour averages where only those are kept. Returns the number of rows written. The file appears only when it is
    /// complete: a cancelled or failed export leaves an older file of that name as it was.
    /// </summary>
    /// <param name="store">Computes calculated sensors from their inputs; without it their columns stay empty.</param>
    public static async Task<int> ExportAsync(
        CollectorClient client,
        IReadOnlyList<SensorItem> sensors,
        long fromUnixMs,
        long toUnixMs,
        string path,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default,
        SensorStore? store = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(sensors);
        var partial = $"{path}.{Guid.NewGuid().ToString("N")[..8]}.partial"; // never a file of the user's
        try
        {
            IReadOnlyList<HistorySource> sources = store is null ? [.. sensors.Select(s => new HistorySource(s.Id, s.CorrectRaw))] : HistoryLoader.SourcesOf(store, sensors);
            int rows;
            await using (var writer = new StreamWriter(new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)))
            {
                await writer.WriteLineAsync(string.Join(",", new[] { "Time" }.Concat(sensors.Select(s => Escape(ColumnName(s)))).Append(HistoryCsv.RowHeader))).ConfigureAwait(false);
                rows = await HistoryCsv.WriteAsync(
                    client.RequestHistoryAsync, sources, fromUnixMs, toUnixMs, writer, Time, Cell, progress, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested(); // up to the last moment the older file stays
            File.Move(partial, path, overwrite: true);
            return rows;
        }
        catch
        {
            try
            {
                File.Delete(partial);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The export's own problem is the one to report.
            }

            throw;
        }
    }
}
