using System.Globalization;

namespace SpaceDeck.Core.Replay;

/// <summary>The two files of a recording made in the app: <c>name.csv</c> and <c>name.summary.json</c>.</summary>
public static class RecordingFiles
{
    public const string CsvExtension = ".csv";
    public const string SummaryExtension = ".summary.json";

    /// <summary>
    /// Creates the CSV of a new recording, never over another recording's files: when the name is taken, "name (2)" and
    /// so on.
    /// </summary>
    /// <exception cref="IOException">It can't be created.</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be created.</exception>
    public static (FileStream Csv, string SummaryPath) Create(string folder, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(name);
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(folder, n == 1 ? name : $"{name} ({n.ToString(CultureInfo.InvariantCulture)})");
            var csv = path + CsvExtension;
            if (File.Exists(path + SummaryExtension) || File.Exists(csv))
            {
                continue;
            }

            try
            {
                return (new FileStream(csv, FileMode.CreateNew, FileAccess.Write, FileShare.Read), path + SummaryExtension);
            }
            catch (IOException) when (File.Exists(csv))
            {
                // Made by another program a moment ago: the next name.
            }
        }
    }

    /// <summary>
    /// Takes back a CSV that <see cref="Create"/> made and whose first line couldn't be written. Never throws: on a full disk
    /// closing the file tries to write once more and fails again.
    /// </summary>
    public static void Discard(TextWriter? writer, FileStream csv)
    {
        ArgumentNullException.ThrowIfNull(csv);
        foreach (var close in new Action[] { () => writer?.Dispose(), csv.Dispose, () => File.Delete(csv.Name) })
        {
            try
            {
                close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Closed all the same; a file that can't be deleted stays, and has no summary, so the list doesn't show it.
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="csvFile"/>, the CSV a summary names, is that recording's own. A summary changed by hand can
    /// name another recording's.
    /// </summary>
    public static bool IsOwnCsv(string summaryPath, string csvFile)
    {
        ArgumentNullException.ThrowIfNull(summaryPath);
        ArgumentNullException.ThrowIfNull(csvFile);
        var summary = Path.GetFileName(summaryPath);
        return summary.EndsWith(SummaryExtension, StringComparison.OrdinalIgnoreCase)
            && string.Equals(summary[..^SummaryExtension.Length] + CsvExtension, Path.GetFileName(csvFile), StringComparison.OrdinalIgnoreCase);
    }
}
