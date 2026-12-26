using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Dashboards;

/// <summary>Since when the lows and peaks on a dashboard count.</summary>
public static class PeaksSince
{
    /// <summary>
    /// The latest of: the background service's start, its last reset of all sensors, and this dashboard's own reset, which the
    /// service doesn't report back (Unix ms; null or 0 = never). Null when nothing is known.
    /// </summary>
    public static long? Start(long? started, long? allReset, long? dashboardReset)
    {
        var latest = Math.Max(started ?? 0, Math.Max(allReset ?? 0, dashboardReset ?? 0));
        return started is > 0 ? latest : null;
    }

    /// <summary>"Lows and peaks since 11:26 PM yesterday".</summary>
    /// <param name="time">How the app writes a time of day.</param>
    public static string Text(DateTime since, DateTime now, Func<DateTime, string> time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return "Lows and peaks since " + (since.Date == now.Date.AddDays(-1) ? $"{time(since)} yesterday" : StatusNames.When(since, now, time));
    }
}
