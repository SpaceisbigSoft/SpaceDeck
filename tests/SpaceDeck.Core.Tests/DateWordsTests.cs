using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;

namespace SpaceDeck.Core.Tests;

public class DateWordsTests
{
    private static readonly DateTime Day = new(2025, 12, 17, 21, 14, 0); // a Wednesday

    [Theory]
    [InlineData("en-US", "Dec 17", "Dec 17, 2025", "Wed, Dec 17", "Wednesday, December 17")]
    [InlineData("en-GB", "17 Dec", "17 Dec 2025", "Wed 17 Dec", "Wednesday 17 December")]
    [InlineData("de-DE", "17. Dez", "17. Dez 2025", "Mi 17. Dez", "Mittwoch 17. Dezember")]
    [InlineData("ja-JP", "12月17日", "2025年12月17日", "12月17日 (水)", "12月17日 (水曜日)")]
    [InlineData("", "Dec 17", "Dec 17, 2025", "Wed, Dec 17", "Wednesday, December 17")]
    public void ADate_ReadsAsTheCultureHasIt(string name, string date, string withYear, string withWeekday, string whole)
    {
        var culture = CultureInfo.GetCultureInfo(name);

        // How Windows punctuates the British and German weekday and "Dez." changes with its version.
        string Plain(string text) => name is "en-GB" or "de-DE" ? text.Replace(",", "").Replace("Dez.", "Dez").Replace("Mi.", "Mi") : text;
        Assert.Equal(date, Plain(DateWords.Short(Day, culture)));
        Assert.Equal(withYear, Plain(DateWords.Short(Day, culture, year: true)));
        Assert.Equal(withWeekday, Plain(DateWords.Short(Day, culture, weekday: true)));
        Assert.Equal(whole, Plain(DateWords.Long(Day, culture)));
        Assert.Equal(DateWords.Short(Day, culture), new RangeClock(TimeZoneInfo.Utc, culture).Date(Day)); // the charts' axis
    }

    [Fact]
    public void TheYear_IsSaidOnlyWhenItIsAnother()
    {
        var us = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("Dec 17", DateWords.Short(Day, new DateTime(2025, 12, 31), us));
        Assert.Equal("Dec 17, 2025", DateWords.Short(Day, new DateTime(2026, 1, 1), us));
    }

    /// <summary>The long date can be typed freely in Windows; the date must still be one.</summary>
    [Theory]
    [InlineData("MMMM d", "yyyy-MM-dd", "Wed, Dec 17, 2025")]
    [InlineData("MMMM d", "", "Wed, Dec 17, 2025")]
    [InlineData("MMMM d", "yyyy, dddd, MMMM d", "Dec 17, 2025 (Wed)")]
    [InlineData("d MMMM", "yyyy-MM-dd", "Wed 17 Dec 2025")]
    [InlineData("MMMM", "dddd, MMMM d, yyyy", "Wed, Dec 17, 2025")]
    public void AnOddPattern_StillGivesADate(string monthDay, string longDate, string expected)
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.DateTimeFormat.MonthDayPattern = monthDay;
        culture.DateTimeFormat.LongDatePattern = longDate;

        Assert.Equal(expected, DateWords.Short(Day, culture, year: true, weekday: true));
    }

    [Fact]
    public void NoCulture_LosesTheDayOrFails() =>
        Assert.All(CultureInfo.GetCultures(CultureTypes.AllCultures), culture =>
        {
            var inIts = culture.Calendar.GetDayOfMonth(Day).ToString(CultureInfo.InvariantCulture);
            Assert.Contains(inIts, DateWords.Short(Day, culture), StringComparison.Ordinal);
            Assert.Contains(inIts, DateWords.Short(Day, culture, year: true, weekday: true), StringComparison.Ordinal);
            Assert.Contains(inIts, DateWords.Long(Day, culture), StringComparison.Ordinal);
        });
}
