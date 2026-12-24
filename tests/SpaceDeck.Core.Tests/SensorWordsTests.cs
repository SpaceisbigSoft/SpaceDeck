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

    /// <summary>The widths of the tables in windows of 1320, 960 and 768, with what the pictures of the two skins measure.</summary>
    [Theory]
    [InlineData(1021, false, 120, 165, false)] // the window as it opens
    [InlineData(822, false, 0, 0, false)]
    [InlineData(630, false, 0, 0, true)] // the narrowest window
    [InlineData(1021, true, 0, 170, false)]
    [InlineData(822, true, 0, 0, false)]
    [InlineData(630, true, 0, 0, true)]
    public void ColumnsThatDontFit_LeaveTheNameItsRoom(double available, bool highContrast, double extra, double limit, bool inMenu)
    {
        var (all, buttons, menuButton, limitWords) = highContrast
            ? (new SensorColumns(124, 120, 93, 170), 213, 38, 222) // 16 px and bold
            : (new SensorColumns(112, 120, 81, 165), 196, 36, 194);
        var columns = all.Fit(available, buttons, menuButton, limitWords);

        Assert.Equal((extra, limit, inMenu), (columns.Extra, columns.Limit, columns.ButtonsInMenu));
        Assert.Equal((all.Now, all.Extreme), (columns.Now, columns.Extreme));
        Assert.True(columns.NameIn(available, inMenu ? menuButton : buttons) >= (limit > 0 ? SensorColumns.LeastName : limitWords));
    }

    [Theory]
    [InlineData(1021)]
    [InlineData(822)]
    [InlineData(630)]
    [InlineData(480)] // text at 200 %
    public void TheName_NeverGoesUnderItsLeast(double available)
    {
        var columns = new SensorColumns(124, 120, 93, 170).Fit(available, 213, 38, 222);
        Assert.True(columns.NameIn(available, columns.ButtonsInMenu ? 38 : 213) >= SensorColumns.LeastName);
        Assert.Equal(available < 600, columns.Extreme == 0);
    }

    [Theory]
    [InlineData("warns below 11.4 or above 12.6", "warns outside 11.4–12.6")]
    [InlineData("warns below 11.4 or above 12.6, critical below 11.04 or above 12.96", "critical outside 11.04–12.96")]
    [InlineData("warns below 500, critical below 200 or above 3,000", "critical outside 200–3,000")]
    [InlineData("critical below 200 or above 3,000", "critical outside 200–3,000")]
    [InlineData("warns below 1.5 MB/s or above 20 MB/s", "warns outside 1.5 MB/s–20 MB/s")]
    [InlineData("warns at 85, critical from 95", "warns 85, critical 95")]
    [InlineData("warns below 2.8", "warns below 2.8")]
    [InlineData("if it stops", "if it stops")]
    public void AShortLimit_KeepsItsNumbers(string limit, string expected) => Assert.Equal(expected, SensorWords.ShortLimit(limit));

    [Fact]
    public void TheLineUnderAName_SaysFirstWhatNoColumnSays()
    {
        Assert.Equal("Voltage · since 11:14 PM", SensorWords.Detail("No reading since 11:14 PM", SensorKind.Voltage, null, [null, ""]));
        Assert.Equal("No reading since 11:14 PM · Voltage", SensorWords.Detail("No reading since 11:14 PM", SensorKind.Voltage, null, [], inFull: true));
        Assert.Equal("Voltage · warns outside 11.4–12.6 · +0.8 % off nominal",
            SensorWords.Detail(null, SensorKind.Voltage, "warns below 11.4 or above 12.6", ["+0.8 % off nominal"]));
        Assert.Equal("Voltage · warns below 11.4 or above 12.6 · Renamed",
            SensorWords.Detail(null, SensorKind.Voltage, "warns below 11.4 or above 12.6", ["Renamed"], inFull: true));
        Assert.Equal("Waiting for the graphics card · Fan", SensorWords.Detail("Waiting for the graphics card", SensorKind.Fan, null, []));
    }
}
