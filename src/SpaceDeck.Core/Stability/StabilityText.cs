using System.Globalization;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Stability;

/// <summary>The "N hours clean" figure of the stability logbook.</summary>
public static class StabilityText
{
    /// <summary>
    /// Since when the PC has had neither a WHEA error nor an unexpected shutdown: the newest of the two, or the start of
    /// the logbook when it has neither.
    /// </summary>
    public static long CleanSinceUnixMs(StabilityMessage stability)
    {
        ArgumentNullException.ThrowIfNull(stability);
        var since = stability.LogbookFromUnixMs;
        if (stability.LastWheaUnixMs is { } whea && whea > since)
        {
            since = whea;
        }

        if (stability.LastUnexpectedShutdownUnixMs is { } crash && crash > since)
        {
            since = crash;
        }

        return since;
    }

    /// <summary>
    /// Until when the "clean" figure may count: now while the log is being read, else the last time it was, and null when
    /// that isn't known, or an incident came after it. Errors since then would be missing, so the hours must not go on.
    /// </summary>
    /// <param name="lastReadUnixMs">When the log was last known to be read; null when it never was.</param>
    public static long? CleanUntilUnixMs(StabilityMessage stability, bool connected, long? lastReadUnixMs, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(stability);
        if (connected && stability.Problem is null)
        {
            return nowUnixMs;
        }

        return lastReadUnixMs >= CleanSinceUnixMs(stability) ? lastReadUnixMs : null;
    }

    /// <summary>True when the logbook has a WHEA error or an unexpected shutdown at all.</summary>
    public static bool HasIncidents(StabilityMessage stability)
    {
        ArgumentNullException.ThrowIfNull(stability);
        return stability.LastWheaUnixMs is not null || stability.LastUnexpectedShutdownUnixMs is not null;
    }

    /// <summary>"45 minutes", "1 hour", "37 hours", "290 hours (12 days)".</summary>
    public static string Duration(TimeSpan span, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span.TotalHours < 1)
        {
            var minutes = (int)span.TotalMinutes;
            return string.Create(culture, $"{minutes} {(minutes == 1 ? "minute" : "minutes")}");
        }

        var hours = (long)span.TotalHours;
        var text = string.Create(culture, $"{hours:N0} {(hours == 1 ? "hour" : "hours")}");
        return hours >= 48 ? string.Create(culture, $"{text} ({(long)span.TotalDays:N0} days)") : text;
    }
}
