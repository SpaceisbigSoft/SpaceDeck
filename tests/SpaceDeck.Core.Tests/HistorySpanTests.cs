using System.Globalization;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class HistorySpanTests
{
    private const long Minute = 60_000;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 20, 14, 0, TimeSpan.Zero); // 15:14 in New York
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    [Fact]
    public void EarlierAndLater_KeepTheLength_AndStopAtNow()
    {
        var span = new HistorySpan(100 * Minute, 160 * Minute);
        Assert.Equal(new HistorySpan(40 * Minute, 100 * Minute), span.Earlier());
        Assert.Equal(span, span.Earlier().Later(1000 * Minute));
        Assert.Equal(new HistorySpan(120 * Minute, 180 * Minute), span.Later(180 * Minute));
        Assert.True(span.Later(180 * Minute).EndsAt(180 * Minute));
        Assert.False(span.EndsAt(180 * Minute));
    }

    [Fact]
    public void AVeryShortSpan_GrowsAroundItsMiddle()
    {
        Assert.Equal(new HistorySpan(95_500, 105_500), new HistorySpan(100_000, 101_000).AtLeastShortest(1_000_000));
        Assert.Equal(new HistorySpan(91_000, 101_000), new HistorySpan(100_000, 101_000).AtLeastShortest(101_000));
    }

    [Fact]
    public void AMark_IsShownCloser_WithWhatWasAround()
    {
        var day = new HistorySpan(0, 1440 * Minute);
        Assert.Equal(new HistorySpan(480 * Minute, 720 * Minute), day.Around(600 * Minute, 600 * Minute, 1440 * Minute));
        Assert.Equal(new HistorySpan(1200 * Minute, 1440 * Minute), day.Around(1430 * Minute, 1440 * Minute, 1440 * Minute));
        Assert.Equal(900 * Minute, day.Around(300 * Minute, 900 * Minute, 1440 * Minute).LengthMs); // a long one fits whole
        var close = new HistorySpan(0, 5 * Minute);
        Assert.Equal(close.LengthMs, close.Around(Minute, Minute, 1440 * Minute).LengthMs); // never further away
    }

    [Fact]
    public void APickedTime_IsLocal_AndEmptyBoxesHaveAMeaning()
    {
        Assert.Equal(Span("2026-12-23T03:00Z", "2026-12-23T12:00Z"), Parse("12/22/2026", "10 PM", "12/23/2026", "7:00 AM"));
        Assert.Equal(Span("2026-12-23T03:00Z", "2026-12-23T12:00Z"), Parse("2026-12-22", "22:00", "2026-12-23", "7:00"));
        Assert.Equal(Span("2026-12-23T05:00Z", "2026-12-23T20:14Z"), Parse("", "", "", "")); // today until now
        Assert.Equal(Span("2026-12-01T05:00Z", "2026-12-02T05:00Z"), Parse("12/1/2026", null, null, null)); // that whole day

        // 1 to 2 AM came twice that night: the day has 25 hours, and "1:30" is the first one. In March 2 to 3 AM never came.
        Assert.Equal(Span("2026-11-01T04:00Z", "2026-11-02T05:00Z"), Parse("11/1/2026", null, null, null));
        Assert.Equal(Span("2026-11-01T05:30Z", "2026-11-01T06:45Z"), Parse("11/1/2026", "1:30 AM", null, "1:45 AM"));
        Assert.Equal(Span("2026-03-08T07:30Z", "2026-03-08T08:00Z"), Parse("3/8/2026", "2:30 AM", null, "4:00 AM"));
    }

    [Fact]
    public void AnEndThatSummerTimeLeavesOut_MovesAsAStartDoes()
    {
        // Lord Howe Island: half an hour is left out at 2 AM on October 4.
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Lord_Howe");
        var (span, _) = HistorySpan.Parse("10/4/2026", "1:00 AM", null, "2:15 AM", Now, zone, English);
        Assert.Equal(75 * Minute, span!.Value.LengthMs);
    }

    [Theory]
    [InlineData("soon", "", "", "", "“soon” isn’t a date.")]
    [InlineData("", "25:00", "", "", "“25:00” isn’t a time.")]
    [InlineData("", "9:00 AM", "", "8:00 AM", "The end must be after the start.")]
    [InlineData("", "11:00 PM", "", "", "That time hasn’t come yet.")]
    [InlineData("1/1/2024", "", "1/1/2026", "", "At most a year fits on a chart.")]
    public void AWrongTime_IsExplained(string fromDate, string fromTime, string toDate, string toTime, string problem) =>
        Assert.Equal((null, problem), HistorySpan.Parse(fromDate, fromTime, toDate, toTime, Now, NewYork, English));

    [Fact]
    public void Sensors_AreGroupedByUnit_InAFixedOrder()
    {
        var groups = HistoryGroups.Of(
        [
            new(SensorKind.SmallData, "MB"), new(SensorKind.Voltage, "V"), new(SensorKind.Control, "%"), new(SensorKind.Temperature, "°C"),
            new(SensorKind.Load, "%"), new(SensorKind.Data, "GB"), new(SensorKind.Temperature, "°C", IsSteady: true),
        ]);
        Assert.Equal(["Temperatures", "Load and other percentages", "Voltages", "Data (GB)", "Data (MB)"], groups.Select(g => g.Title));
        Assert.Equal([3, 6], groups[0].Places);
        Assert.Equal([2, 4], groups[1].Places);
        Assert.Equal([false, false, true, false, false], groups.Select(g => g.ZoomsScale));
        Assert.True(HistoryGroups.Of([new(SensorKind.Temperature, "°C", IsSteady: true)])[0].ZoomsScale);
        Assert.Equal("Fan duty", HistoryGroups.Of([new(SensorKind.Control, "%")])[0].Title);
        Assert.Empty(HistoryGroups.Of([]));
    }

    private static HistorySpan? Parse(string? fromDate, string? fromTime, string? toDate, string? toTime)
    {
        var (span, problem) = HistorySpan.Parse(fromDate, fromTime, toDate, toTime, Now, NewYork, English);
        Assert.Null(problem);
        return span;
    }

    private static HistorySpan? Span(string from, string to) => new HistorySpan(Ms(from), Ms(to));

    private static long Ms(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
}
