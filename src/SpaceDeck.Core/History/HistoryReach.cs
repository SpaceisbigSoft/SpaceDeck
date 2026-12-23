using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.History;

/// <summary>How far back a collector can answer, by its version and settings.</summary>
/// <param name="Ms">Milliseconds back from now.</param>
/// <param name="HasHours">It answers from the hourly files, not only from samples and minutes.</param>
public sealed record HistoryReach(long Ms, bool HasHours)
{
    public const long DayMs = 86_400_000L;

    /// <summary>The longest range one load covers, as the collector does.</summary>
    public const long YearMs = 366 * DayMs;

    /// <summary>The minutes the collector keeps by default. Older readings come from the hours.</summary>
    public const long MinutesMs = 7 * DayMs;

    /// <summary>Every sample is kept this long by default.</summary>
    public const long SamplesMs = DayMs;

    /// <summary>The first collector that reads the hourly files (it wrote them since 0.2.3, but answered nothing from them).</summary>
    private static readonly Version HoursSince = new(0, 3, 0);

    /// <param name="serverVersion">From the collector's Hello.</param>
    /// <param name="historySeconds">What it keeps in memory (<see cref="CollectorStatusMessage.HistorySeconds"/>).</param>
    public static HistoryReach Of(int protocol, bool diskHistory, string? serverVersion, int historySeconds) =>
        protocol < ProtocolInfo.LongHistoryVersion || !diskHistory ? new(Math.Clamp(historySeconds, 60, 86_400) * 1000L, false)
        : VersionOf(serverVersion) >= HoursSince ? new(YearMs, true)
        : new(MinutesMs, false);

    /// <summary>What a range that starts at <paramref name="fromUnixMs"/> can't show, for the user; null when nothing is out of reach.</summary>
    public string? Limit(long fromUnixMs, long nowUnixMs)
    {
        // A minute of slack: "the last 7 days" was worked out a moment ago.
        if (HasHours || fromUnixMs >= nowUnixMs - Ms - 60_000)
        {
            return null;
        }

        if (Ms == MinutesMs)
        {
            return "This collector only shows the last 7 days. Update the collector to see up to a year.";
        }

        var minutes = Ms / 60_000;
        var span = minutes == 60 ? "hour" : minutes % 60 == 0 ? $"{minutes / 60} hours" : $"{minutes} minutes";
        return $"Only the last {span} can be shown: this collector keeps no history on disk.";
    }

    private static Version VersionOf(string? text) =>
        Version.TryParse((text ?? "").Split('-', '+')[0], out var version) ? version : new Version(0, 0);
}
