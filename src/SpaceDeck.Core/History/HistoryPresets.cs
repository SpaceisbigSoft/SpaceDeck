using System.Globalization;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.History;

/// <summary>A range to jump to on the History page.</summary>
/// <param name="Name">"Last night", or the recording's name.</param>
/// <param name="Detail">When that was: "21 Dec, 10:00 PM to 22 Dec, 7:00 AM".</param>
/// <param name="Kind">What it comes from; null for "Last night".</param>
public sealed record HistoryPreset(string Name, string Detail, long FromUnixMs, long ToUnixMs, HistoryMarkKind? Kind = null);

public static class HistoryPresets
{
    private const int NightStartHour = 22;
    private const int NightEndHour = 7;

    /// <summary>
    /// The newest night that has begun and isn't tonight: 10 PM to 7 AM. Before 7 AM it is the night still going on, until
    /// now; in the evening after 10 PM it is still the one before.
    /// </summary>
    /// <param name="time">The clock format the user chose.</param>
    public static HistoryPreset LastNight(DateTimeOffset now, TimeZoneInfo zone, Func<DateTime, string> time, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var start = LocalTimes.ToUnixMs(local.Date.AddHours(NightStartHour - 24), zone);
        var end = Math.Min(LocalTimes.ToUnixMs(local.Date.AddHours(NightEndHour), zone), now.ToUnixTimeMilliseconds());
        DateTime Local(long at) => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(at), zone).DateTime;
        return new HistoryPreset("Last night", SensorWords.Period(Local(start), Local(end), local, time, culture), start, end);
    }
}

/// <summary>Local times written without their offset, as moments.</summary>
public static class LocalTimes
{
    /// <summary>
    /// The moment a local time stands for. The hour that comes twice when summer time ends is its first one, unless that is
    /// before <paramref name="notBefore"/>; an hour that is left out when it starts moves forward.
    /// </summary>
    public static long ToUnixMs(DateTime local, TimeZoneInfo zone, long notBefore = long.MinValue)
    {
        ArgumentNullException.ThrowIfNull(zone);
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsAmbiguousTime(local))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(local);
            var first = new DateTimeOffset(local, offsets.Max()).ToUnixTimeMilliseconds();
            var second = new DateTimeOffset(local, offsets.Min()).ToUnixTimeMilliseconds();
            return first < notBefore && second >= notBefore ? second : first;
        }

        // In the hour left out, the offset from before it.
        var offset = zone.IsInvalidTime(local) ? zone.GetUtcOffset(local.AddHours(-3)) : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUnixTimeMilliseconds();
    }
}
