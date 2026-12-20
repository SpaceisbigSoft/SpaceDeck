using System.Globalization;

namespace SpaceDeck.Core.Stability;

/// <summary>
/// When the collector keeps ending unexpectedly. Windows restarts the service 5 s after every failure, without end, so a
/// fault that comes back at every start (a crash while opening the hardware, the poll failing twice) would restart it
/// every 10 to 20 s forever. After <see cref="Limit"/> such ends within <see cref="Window"/> the collector stays up
/// instead, tells the app, and waits longer between tries.
/// </summary>
public static class RestartLoop
{
    /// <summary>Unexpected ends within <see cref="Window"/> that count as a loop.</summary>
    public const int Limit = 4;

    /// <summary>How far back unexpected ends count.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>The unexpected ends within <see cref="Window"/> before <paramref name="nowUnixMs"/>, oldest first.</summary>
    /// <remarks>A time after now (the clock was set back) is dropped: it would otherwise count for a long time.</remarks>
    public static long[] Recent(IEnumerable<long> endsUnixMs, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(endsUnixMs);
        var from = nowUnixMs - (long)Window.TotalMilliseconds;
        return [.. endsUnixMs.Where(t => t > from && t <= nowUnixMs).Order().TakeLast(Limit * 4)];
    }

    /// <summary>True when the collector is in a restart loop.</summary>
    public static bool IsLooping(IReadOnlyCollection<long> recent)
    {
        ArgumentNullException.ThrowIfNull(recent);
        return recent.Count >= Limit;
    }

    /// <summary>Parses the file of unexpected ends (one Unix ms per line); lines that aren't a number are skipped.</summary>
    public static IEnumerable<long> Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines)
        {
            if (long.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var t))
            {
                yield return t;
            }
        }
    }

    /// <summary>The status line the app shows while the collector is in a restart loop.</summary>
    public static string Message(int ends, TimeSpan delay) => string.Create(CultureInfo.InvariantCulture,
        $"The collector stopped unexpectedly {ends} times in {Window.TotalMinutes:0} minutes. So it doesn't restart without end, it now stays on and tries to read the hardware again every {Math.Max(1, (int)Math.Round(delay.TotalMinutes))} minutes. Restarting the PC may help; the collector's log says what failed.");
}
