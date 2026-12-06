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
