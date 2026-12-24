using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Tests;

/// <summary>Around a dashboard's tiles: since when its lows and peaks count, its own window's first size, its style.</summary>
public class DashboardFrameTests
{
    private static string Time(DateTime time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-12-23T01:26", "Lows and peaks since 1:26 AM")]
    [InlineData("2026-12-22T23:26", "Lows and peaks since 11:26 PM yesterday")]
    public void LowsAndPeaks_SaySinceWhen(string since, string expected) =>
        Assert.Equal(expected, PeaksSince.Text(DateTime.Parse(since, CultureInfo.InvariantCulture), new DateTime(2026, 12, 23, 2, 2, 0), Time));

    [Fact]
    public void LowsAndPeaks_FromAnEarlierDay_HaveTheDate()
    {
        var text = PeaksSince.Text(new DateTime(2026, 12, 20, 23, 26, 0), new DateTime(2026, 12, 23, 2, 2, 0), Time);
        Assert.Equal($"Lows and peaks since {DateWords.Short(new DateTime(2026, 12, 20), CultureInfo.CurrentCulture)}, 11:26 PM", text);
    }

    [Theory]
    [InlineData(1000L, null, null, 1000L)]
    [InlineData(1000L, 2000L, null, 2000L)]
    [InlineData(1000L, 2000L, 3000L, 3000L)]
    [InlineData(5000L, null, 3000L, 5000L)] // the service started again since that reset
    [InlineData(0L, null, 3000L, null)] // an older service that doesn't say
    [InlineData(null, null, 3000L, null)] // not connected
    public void LowsAndPeaks_CountFromTheLatestStart(long? started, long? all, long? own, long? expected) =>
        Assert.Equal(expected, PeaksSince.Start(started, all, own));

    private static DashboardWindowFit Fit(int rows, double width, double height, double text = 1) =>
        DashboardWindowFit.For([new TileSpec { Row = rows - 4, RowSpan = 4 }], edge: 16, bar: 41, text, width, height, smallest: 0.7, step: 0.05);

    [Fact]
    public void AWindow_OpensLargeEnoughForEveryTile()
    {
        Assert.Equal(new DashboardWindowFit(GridLayout.FullWidthPx + 34, (18 * 48) - 12 + 75, 1), Fit(18, 1920, 1040));
        var larger = Fit(10, 1920, 1040, text: 1.5);
        Assert.Equal((1, Math.Ceiling((GridLayout.FullWidthPx + 34) * 1.5)), (larger.ContentScale, larger.Width));
    }

    [Theory]
    [InlineData(20, 1920, 860)]
    [InlineData(10, 900, 1040)]
    public void OnASmallerMonitor_TheTilesAreSmaller(int rows, double width, double height)
    {
        var fit = Fit(rows, width, height);
        Assert.InRange(fit.ContentScale, 0.7, 0.95);
        Assert.True(fit.Width <= width && fit.Height <= height);
        Assert.True((GridLayout.FullWidthPx * fit.ContentScale) + 32 <= fit.Width);
        Assert.True((((rows * 48) - 12) * fit.ContentScale) + 32 + 41 <= fit.Height);
    }

    [Fact]
    public void ATallDashboard_StopsAtTheSmallestSize_AndScrolls()
    {
        var fit = Fit(60, 1920, 1040);
        Assert.Equal((0.7, 1040), (fit.ContentScale, fit.Height));
    }

    [Fact]
    public void TheShownStyle_IsNeitherSavedNorCopied()
    {
        var tile = new TileSpec { ShownStyle = DashboardStyles.Headroom };
        Assert.Null(tile.Clone().ShownStyle);
        var doc = new DashboardDocument { Style = DashboardStyles.QuietRuler, Tiles = [tile] };
        var json = DashboardRepository.Serialize(doc);
        Assert.DoesNotContain("shownStyle", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(DashboardStyles.QuietRuler, DashboardRepository.Deserialize(json)!.Style);
    }
}
