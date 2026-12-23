using System.Globalization;

namespace SpaceDeck.Core.History;

/// <summary>Turns times into the words below a chart: local time, in the user's clock and calendar.</summary>
public sealed class RangeClock
{
    /// <summary>Up to this long a day's name says which day it was.</summary>
    internal const long NamedDaysMs = 8L * 24 * 60 * 60 * 1000;

    private readonly TimeZoneInfo _zone;
    private readonly string _short;
    private readonly string _hour;
    private readonly string _seconds;
    private readonly string _date;

    /// <param name="twelveHours">Null = as the culture has it.</param>
    public RangeClock(TimeZoneInfo zone, CultureInfo culture, bool? twelveHours = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(culture);
        _zone = zone;
        Culture = culture;
        _short = twelveHours switch
        {
            true => "h:mm tt",
            false => "HH:mm",
            null => culture.DateTimeFormat.ShortTimePattern,
        };
        var hasHalves = _short.Contains('t', StringComparison.Ordinal) && !string.IsNullOrEmpty(culture.DateTimeFormat.AMDesignator);
        _hour = !hasHalves ? _short : _short.StartsWith('t') ? "tt h" : "h tt";

        // 11:32:10 without "PM": the whole minutes beside it have it.
        var minutes = _short.IndexOf("mm", StringComparison.Ordinal);
        _seconds = minutes < 1 ? "HH:mm:ss" : _short.Insert(minutes + 2, _short[minutes - 1] + "ss");
        _date = culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM", StringComparison.Ordinal);
    }

    public CultureInfo Culture { get; }

    public DateTime Local(long unixMs) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(unixMs), _zone).DateTime, DateTimeKind.Unspecified);

    /// <summary>When the clock showed this: twice in the hour that repeats in autumn, never in the one skipped in spring.</summary>
    /// <param name="isDayStart">Where the clocks change at midnight, the day starts at the first time there is.</param>
    public IReadOnlyList<long> Instants(DateTime local, bool isDayStart = false)
    {
        if (_zone.IsInvalidTime(local))
        {
            if (!isDayStart)
            {
                return [];
            }

            while (_zone.IsInvalidTime(local))
            {
                local = local.AddMinutes(15);
            }
        }

        if (_zone.IsAmbiguousTime(local))
        {
            var instants = _zone.GetAmbiguousTimeOffsets(local).Select(o => new DateTimeOffset(local, o).ToUnixTimeMilliseconds()).Order().ToArray();
            return isDayStart ? instants[..1] : instants;
        }

        return [new DateTimeOffset(local, _zone.GetUtcOffset(local)).ToUnixTimeMilliseconds()];
    }

    /// <summary>True when the times of a range need their day: it is longer than a day (and an hour, when the clocks change).</summary>
    public bool ShowsDays(long fromUnixMs, long toUnixMs) =>
        toUnixMs - fromUnixMs > 26L * 60 * 60 * 1000 && Local(fromUnixMs).Date != Local(toUnixMs).Date;

    /// <summary>"11:32 PM"; with seconds "11:32:10", or "11:32:10 PM" where it stands alone.</summary>
    public string Time(DateTime local, bool seconds = false, bool isAlone = false) =>
        Text(local, !seconds ? _short : isAlone ? _seconds : _seconds.Replace("t", "", StringComparison.Ordinal).Trim());

    /// <summary>"4 AM", or "04:00" with a 24-hour clock.</summary>
    public string Hour(DateTime local) => Text(local.Date.AddHours(local.Hour), _hour);

    /// <summary>"Wed", in a longer range "Dec 24".</summary>
    public string Day(DateTime local, long spanMs) => spanMs <= NamedDaysMs ? Text(local, "ddd") : Date(local);

    /// <summary>"Dec 24".</summary>
    public string Date(DateTime local) => Text(local, _date);

    /// <summary>"Nov", "Dec", "Jan 2027"; alone (one per year) "2027".</summary>
    public string Month(DateTime local, bool isAlone = false) => Text(local, isAlone ? "yyyy" : local.Month == 1 ? "MMM yyyy" : "MMM");

    /// <summary>Newer Windows puts a narrow no-break space before "PM", which not every font of the skins has.</summary>
    private string Text(DateTime local, string pattern) => local.ToString(pattern, Culture).Replace('\u202F', ' ').Replace('\u00A0', ' ');
}
