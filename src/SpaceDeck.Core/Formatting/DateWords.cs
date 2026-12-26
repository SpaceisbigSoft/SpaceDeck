using System.Globalization;

namespace SpaceDeck.Core.Formatting;

/// <summary>Dates as people read them, in the order the culture has: "Dec 17" for the US, "17 Dec" for Britain.</summary>
public static class DateWords
{
    private const string Weekday = "dddd";
    private const string Year = "yyyy";

    /// <summary>"Dec 17"; with the year "Dec 17, 2025", with the weekday "Wed, Dec 17".</summary>
    public static string Short(DateTime date, CultureInfo culture, bool year = false, bool weekday = false)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return Text(date, Pattern(culture, year, weekday).Replace("MMMM", "MMM", StringComparison.Ordinal).Replace(Weekday, "ddd", StringComparison.Ordinal), culture);
    }

    /// <summary><see cref="Short(DateTime, CultureInfo, bool, bool)"/>, with the year only when it isn't this one.</summary>
    public static string Short(DateTime date, DateTime now, CultureInfo culture, bool weekday = false) =>
        Short(date, culture, date.Year != now.Year, weekday);

    /// <summary>"Thursday, December 17".</summary>
    public static string Long(DateTime date, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return Text(date, Pattern(culture, year: false, weekday: true), culture);
    }

    /// <summary>
    /// Built around the month and day, because the long date can be set freely in Windows. It only says where the year
    /// and the weekday go, if it has the same month and day in it.
    /// </summary>
    private static string Pattern(CultureInfo culture, bool year, bool weekday)
    {
        var day = culture.DateTimeFormat.MonthDayPattern;
        if (!day.Contains('M', StringComparison.Ordinal) || !day.Contains('d', StringComparison.Ordinal))
        {
            day = "MMMM d";
        }

        var whole = culture.DateTimeFormat.LongDatePattern;
        var monthFirst = day.IndexOf('M', StringComparison.Ordinal) < day.IndexOf('d', StringComparison.Ordinal);
        var pattern = !year ? day : WithYear(whole, day) ?? (monthFirst ? $"{day}, {Year}" : $"{day} {Year}");
        if (!weekday)
        {
            return pattern;
        }

        return whole.IndexOf(Weekday, StringComparison.Ordinal) switch
        {
            0 => Weekday + (whole.StartsWith(Weekday + ",", StringComparison.Ordinal) ? ", " : " ") + pattern,
            > 0 => $"{pattern} ({Weekday})", // Japan and others: after the date
            _ => Weekday + (monthFirst ? ", " : " ") + pattern,
        };
    }

    /// <summary>The part of the long date from the month and day to the year, or the other way round.</summary>
    private static string? WithYear(string whole, string day)
    {
        var (dayAt, yearAt) = (whole.IndexOf(day, StringComparison.Ordinal), whole.IndexOf(Year, StringComparison.Ordinal));
        if (dayAt < 0 || yearAt < 0)
        {
            return null;
        }

        var part = dayAt < yearAt ? whole[dayAt..(yearAt + Year.Length)] : whole[yearAt..(dayAt + day.Length)];
        return part.Contains(Weekday, StringComparison.Ordinal) ? null : part;
    }

    /// <summary>Newer Windows writes no-break spaces, which not every font of the skins has.</summary>
    private static string Text(DateTime date, string pattern, CultureInfo culture) =>
        date.ToString(pattern, culture).Replace('\u202F', ' ').Replace('\u00A0', ' ');
}
