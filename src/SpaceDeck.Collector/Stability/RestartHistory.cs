using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Stability;

/// <summary>
/// Remembers runs that didn't stop cleanly (a crash, an error exit, a kill, a power cut): a marker file exists while the
/// collector runs and is removed when it stops; finding it at a start means the last run ended unexpectedly.
/// </summary>
internal static class RestartHistory
{
    internal const string MarkerFile = "collector.running";
    internal const string EndsFile = "unexpected-ends.txt";

    /// <summary>Counts the last run if it didn't stop cleanly and marks this one as running.</summary>
    /// <param name="bootUnixMs">When the PC started: ends before it don't count, so a restart of the PC ends a loop.</param>
    /// <returns>The unexpected ends within <see cref="RestartLoop.Window"/>, this start's included, when the last run ended
    /// unexpectedly; empty after a clean stop (a start after one is never a loop, whatever the file holds) and if the files
    /// can't be used.</returns>
    public static long[] Start(string directory, long nowUnixMs, long bootUnixMs = long.MinValue)
    {
        var marker = Path.Combine(directory, MarkerFile);
        var ends = Path.Combine(directory, EndsFile);
        try
        {
            var known = File.Exists(ends) ? RestartLoop.Parse(File.ReadLines(ends)).Where(t => t >= bootUnixMs).ToList() : [];
            var endedUnexpectedly = File.Exists(marker);
            if (endedUnexpectedly)
            {
                known.Add(nowUnixMs);
            }

            var recent = RestartLoop.Recent(known, nowUnixMs);
            File.WriteAllLines(ends, recent.Select(t => t.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            File.WriteAllText(marker, nowUnixMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return endedUnexpectedly ? recent : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // only a guard: without it the service runs as before
        }
    }

    /// <summary>A clean stop: the next start isn't counted. Called when the host starts stopping, since Windows may end the
    /// process at shutdown before it gets further.</summary>
    public static void Stopped(string directory)
    {
        try
        {
            File.Delete(Path.Combine(directory, MarkerFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start counts this run once; harmless.
        }
    }
}
