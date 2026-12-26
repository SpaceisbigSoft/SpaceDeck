using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Tests;

/// <summary>Around a dashboard's tiles: since when its lows and peaks count.</summary>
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
}
