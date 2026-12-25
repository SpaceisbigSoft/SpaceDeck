using System.Globalization;

namespace SpaceDeck.Core.History;

/// <summary>A piece of time on the History page (Unix milliseconds, from before to), and the ways to get to another one.</summary>
public readonly record struct HistorySpan(long FromUnixMs, long ToUnixMs)
{
    /// <summary>Closer than this there is nothing more to see: a reading comes about once a second.</summary>
    public const long ShortestMs = 10_000;

    public const long LongestMs = 366L * 24 * 3600 * 1000;

    private const long MarkMs = 10 * 60_000;

    public long LengthMs => ToUnixMs - FromUnixMs;

    /// <summary>As long as this one, right before it.</summary>
    public HistorySpan Earlier() => new(FromUnixMs - LengthMs, FromUnixMs);

    /// <summary>As long as this one, right after it, but never past now.</summary>
    public HistorySpan Later(long now)
    {
        var to = Math.Min(ToUnixMs + LengthMs, now);
        return new(to - LengthMs, to);
    }

    /// <summary>It ends now, or so close to it that a chart couldn't show the difference.</summary>
    public bool EndsAt(long now) => now - ToUnixMs <= Math.Max(1000, LengthMs / 200);

    /// <summary>At least <see cref="ShortestMs"/> long, around the same middle, and not past now.</summary>
    public HistorySpan AtLeastShortest(long now)
    {
        if (LengthMs >= ShortestMs)
        {
            return this;
        }

        var to = Math.Min(FromUnixMs + (LengthMs / 2) + (ShortestMs / 2), now);
        return new(to - ShortestMs, to);
    }

    /// <summary>
    /// Shows something that happened from <paramref name="from"/> to <paramref name="to"/> with what was around it: closer than
    /// what is shown now, never further away unless it wouldn't fit.
    /// </summary>
    public HistorySpan Around(long from, long to, long now)
    {
        var length = Math.Max(Math.Clamp(LengthMs / 6, Math.Min(LengthMs, MarkMs), LengthMs), (to - from) * 3 / 2);
        length = Math.Clamp(length, ShortestMs, LongestMs);
        var end = Math.Min(from + ((to - from) / 2) + (length / 2), now);
        return new(end - length, end);
    }

    /// <summary>
    /// What the user typed under "Pick a time…", in local time. An empty date is today (the end's: the start's day), an empty
    /// time the day's start or end. Returns the span, or what is wrong with it in one sentence.
    /// </summary>
    public static (HistorySpan? Span, string? Problem) Parse(
        string? fromDate, string? fromTime, string? toDate, string? toTime, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(culture);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        if (Day(fromDate, today) is not { } firstDay)
        {
            return (null, $"“{fromDate}” isn’t a date.");
        }

        if (Day(toDate, firstDay) is not { } lastDay)
        {
            return (null, $"“{toDate}” isn’t a date.");
        }

        if (Time(fromTime, TimeSpan.Zero) is not { } start)
        {
            return (null, $"“{fromTime}” isn’t a time.");
        }

        if (Time(toTime, TimeSpan.FromDays(1)) is not { } end)
        {
            return (null, $"“{toTime}” isn’t a time.");
        }

        var nowMs = now.ToUnixTimeMilliseconds();
        var from = LocalTimes.ToUnixMs(firstDay + start, zone); // in the hour that comes twice in autumn: the first one
        var to = Utc(lastDay + end);
        if (to <= from)
        {
            return (null, "The end must be after the start.");
        }

        if (from >= nowMs)
        {
            return (null, "That time hasn’t come yet.");
        }

        to = Math.Min(to, nowMs);
        return to - from > LongestMs
            ? (null, "At most a year fits on a chart.")
            : (new HistorySpan(from, to).AtLeastShortest(nowMs), null);

        DateTime? Day(string? text, DateTime otherwise) =>
            string.IsNullOrWhiteSpace(text) ? otherwise
            : DateTime.TryParse(text, culture, DateTimeStyles.None, out var day) && day.Year is > 1970 and < 9999 ? day.Date
            : null;

        TimeSpan? Time(string? text, TimeSpan otherwise) =>
            string.IsNullOrWhiteSpace(text) ? otherwise
            : TimeOnly.TryParse(text, culture, DateTimeStyles.None, out var time)
              || TimeOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out time) ? time.ToTimeSpan() // "9:40 PM" on a 24-hour PC
            : null;

        long Utc(DateTime local)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(local))
            {
                return LocalTimes.ToUnixMs(local, zone); // left out in spring: as at the start
            }

            // Of a time that comes twice in autumn the second one, so that the whole hour is in it.
            return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUnixTimeMilliseconds();
        }
    }
}
