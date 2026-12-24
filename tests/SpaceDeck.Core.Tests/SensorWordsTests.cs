using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class SensorWordsTests
{
    [Theory]
    [InlineData("fan", "pmp", true, "No fan matches “pmp”.", "Clear search and filter")]
    [InlineData("sensor", " pmp ", false, "No sensor matches “pmp”.", "Clear search")]
    [InlineData("stopped fan", "", true, "No stopped fan here.", "Clear filter")]
    [InlineData("sensor", null, false, "No sensor yet.", null)]
    public void AnEmptyList_NamesWhatHidesTheRows(string one, string? search, bool filtered, string text, string? button) =>
        Assert.Equal(new EmptyList(text, button), SensorWords.Empty(one, search, filtered));

    [Fact]
    public void EveryType_IsAWord() =>
        Assert.All(Enum.GetValues<SensorKind>(), k => Assert.DoesNotMatch("[a-z][A-Z]", SensorWords.For(k)));

    [Theory]
    [InlineData(SensorKind.Fan, "2,860 RPM", "2,860")]
    [InlineData(SensorKind.Throughput, "1.5 MB/s", "1.5 MB/s")]
    [InlineData(SensorKind.Temperature, "—", "—")]
    public void TheUnit_IsSaidOnce(SensorKind kind, string text, string expected) =>
        Assert.Equal(expected, SensorWords.WithoutUnit(kind, text));

    [Fact]
    public void AFanThatIsDrivenButStandsStill_IsNamed()
    {
        Assert.Equal("Not turning at 45 % duty: stalled or unplugged?", SensorWords.Stalled(0, 45, "45 %"));
        Assert.Null(SensorWords.Stalled(0, 10, "10 %"));
        Assert.Null(SensorWords.Stalled(900, 45, "45 %"));
        Assert.Null(SensorWords.Stalled(0, null, "—"));
    }

    [Theory]
    [InlineData("2026-12-22 21:40", "2026-12-22 22:05", "h:mm tt", "Dec 22, 9:40 to 10:05 PM")]
    [InlineData("2026-12-22 11:40", "2026-12-22 12:05", "h:mm tt", "Dec 22, 11:40 AM to 12:05 PM")]
    [InlineData("2026-12-22 21:40", "2026-12-22 22:05", "HH:mm", "Dec 22, 21:40 to 22:05")]
    [InlineData("2026-12-22 23:40", "2026-12-23 00:05", "h:mm tt", "Dec 22, 11:40 PM to Dec 23, 12:05 AM")]
    [InlineData("2025-12-22 21:40", "2025-12-22 22:05", "HH:mm", "Dec 22, 2025, 21:40 to 22:05")]
    public void Period(string start, string end, string clock, string expected)
    {
        var culture = CultureInfo.InvariantCulture;
        Assert.Equal(expected, SensorWords.Period(DateTime.Parse(start, culture), DateTime.Parse(end, culture),
            new DateTime(2026, 12, 23), t => t.ToString(clock, culture), culture));
    }

    [Theory]
    [InlineData(1014, 120, 170)] // the window as it opens
    [InlineData(880, 0, 170)]
    [InlineData(654, 0, 0)] // the narrowest window
    public void ColumnsThatDontFit_LeaveTheNameItsRoom(double available, double extra, double limit)
    {
        var columns = new SensorColumns(112, 120, 84, 170).Fit(available, buttons: 213);

        Assert.Equal((extra, limit), (columns.Extra, columns.Limit));
        Assert.True(available - 213 - SensorColumns.Gap - columns.Widths.Sum(w => w > 0 ? w + SensorColumns.Gap : 0) >= 100);
    }
}
