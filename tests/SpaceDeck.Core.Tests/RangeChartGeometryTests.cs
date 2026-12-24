using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class RangeChartGeometryTests
{
    private const long Minute = 60_000;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>New York's rules, made here so that the test doesn't depend on the machine: UTC−5, summer time from the second Sunday in March to the first in November.</summary>
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.CreateCustomTimeZone(
        "Test/Eastern", TimeSpan.FromHours(-5), "Eastern", "Eastern", "Eastern summer",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday)),
        ]);

    private static readonly RangeClock Clock = new(NewYork, Us, twelveHours: true);

    private static long At(int year, int month, int day, int hour = 0, int minute = 0, int second = 0, int offset = -5) =>
        new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.FromHours(offset)).ToUnixTimeMilliseconds();

    private static HistoryPoint P(long at, float value, float? low = null, float? high = null) => new(at, value, low ?? value, high ?? value);

    private static RangeLineData Line(long pointMs, params HistoryPoint[] points) => RangeLineData.Of(new HistoryLine("s", points), pointMs);

    private static string[] Texts(RangeScale scale) => [.. scale.Ticks.Select(t => t.Text)];

    private static string[] Times(long from, long to, int most = 8, RangeClock? clock = null) => [.. RangeChartGeometry.TimeTicks(from, to, most, clock ?? Clock).Select(t => t.Text)];

    // ── The scale ──

    [Fact]
    public void Scale_OfTemperatures_IsAlways0To100()
    {
        var scale = RangeChartGeometry.Scale(SensorKind.Temperature, 31, 62, culture: Us);
        Assert.Equal((0, 100), (scale.Low, scale.High));
        Assert.Equal(["0", "25", "50", "75", "100 °C"], Texts(scale));
        Assert.Equal(0.62, scale.PositionOf(62), 9);
    }

    [Fact]
    public void Scale_OfTemperatures_GrowsOnlyForAReadingOutside()
    {
        Assert.Equal((0, 125), Ends(RangeChartGeometry.Scale(SensorKind.Temperature, 31, 104, culture: Us)));
        Assert.Equal((-25, 100), Ends(RangeChartGeometry.Scale(SensorKind.Temperature, -3, 40, culture: Us)));
        static (double, double) Ends(RangeScale s) => (s.Low, s.High);
    }

    [Fact]
    public void Scale_InFahrenheit_KeepsTheSameLines()
    {
        var scale = RangeChartGeometry.Scale(SensorKind.Temperature, 31, 62, unit: TemperatureUnit.Fahrenheit, culture: Us);
        Assert.Equal((0, 100), (scale.Low, scale.High)); // still °C: only the texts differ
        Assert.Equal(["32", "77", "122", "167", "212 °F"], Texts(scale));
    }

    [Fact]
    public void Scale_WithLittleRoom_PrintsFewerNumbers() =>
        Assert.Equal(["0", "50", "100 °C"], Texts(RangeChartGeometry.Scale(SensorKind.Temperature, 31, 62, maxTicks: 3, culture: Us)));

    [Theory]
    [InlineData(SensorKind.Clock, 800, 5587, "6,000 MHz")]
    [InlineData(SensorKind.Power, 12, 253, "300 W")]
    [InlineData(SensorKind.Fan, 0, 0, "1.00 RPM")]
    [InlineData(SensorKind.Throughput, 0, 52_428_800, "60 MB/s")]
    [InlineData(SensorKind.Load, 3, 41, "100 %")]
    public void Scale_OfOthers_RunsFromZeroToARoundNumber(SensorKind kind, double low, double high, string top)
    {
        var scale = RangeChartGeometry.Scale(kind, low, high, culture: Us);
        Assert.Equal(0, scale.Low);
        Assert.True(scale.High >= high);
        Assert.InRange(scale.Ticks.Count, 2, 6);
        Assert.StartsWith("0", scale.Ticks[0].Text, StringComparison.Ordinal);
        Assert.Equal(top, scale.Ticks[^1].Text);
    }

    [Fact]
    public void Scale_OfNegativeReadings_ReachesBelowZero()
    {
        var scale = RangeChartGeometry.Scale(SensorKind.Power, -45, 60, culture: Us);
        Assert.True(scale.Low <= -45 && scale.High >= 60);
        Assert.Contains("0", Texts(scale));
    }

    [Theory]
    [InlineData(TemperatureUnit.Celsius, 5)]
    [InlineData(TemperatureUnit.Fahrenheit, 5)]
    public void Scale_Zoomed_FitsTheReadings_ButNotTooClose(TemperatureUnit unit, double least)
    {
        var scale = RangeChartGeometry.Scale(SensorKind.Temperature, 34.1, 34.4, zooms: true, unit: unit, culture: Us);
        Assert.True(scale.Low <= 34.1 && scale.High >= 34.4);
        Assert.InRange(scale.High - scale.Low, least - 0.001, 15);
        Assert.InRange(scale.Ticks.Count, 2, 6);
    }

    [Theory]
    [InlineData(double.NaN, double.NaN, false)]
    [InlineData(double.NaN, double.NaN, true)]
    [InlineData(1e20, 1e20, true)]
    [InlineData(0, 1e-9, false)]
    public void Scale_IsNeverEmpty(double low, double high, bool zooms)
    {
        foreach (var kind in Enum.GetValues<SensorKind>())
        {
            var scale = RangeChartGeometry.Scale(kind, low, high, zooms, culture: Us);
            Assert.True(scale.High > scale.Low, $"{kind}");
            Assert.InRange(scale.Ticks.Count, 2, 65);
        }
    }

    [Fact]
    public void Texts_OfValuesAndLimits()
    {
        Assert.Equal("88 °C", RangeChartGeometry.ValueText(SensorKind.Temperature, 87.6, culture: Us));
        Assert.Equal("34.2 °C", RangeChartGeometry.ValueText(SensorKind.Temperature, 34.2, isFine: true, culture: Us));
        Assert.Equal("190 °F", RangeChartGeometry.ValueText(SensorKind.Temperature, 87.6, TemperatureUnit.Fahrenheit, culture: Us));
        Assert.Equal("142 W", RangeChartGeometry.ValueText(SensorKind.Power, 142.3, culture: Us));
        Assert.Equal("Warns at 85 °C", RangeChartGeometry.LimitText(SensorKind.Temperature, 85, false, culture: Us));
        Assert.Equal("Critical at 203 °F", RangeChartGeometry.LimitText(SensorKind.Temperature, 95, true, TemperatureUnit.Fahrenheit, Us));
    }

    // ── The times ──

    [Fact]
    public void Times_OfADay_AreMidnightHoursAndNoon() =>
        Assert.Equal(
            ["4 PM", "8 PM", "Midnight", "4 AM", "8 AM", "Noon"],
            Times(At(2026, 12, 22, 15, 14), At(2026, 12, 23, 15, 14)));

    [Fact]
    public void Times_OfAMinute_HaveSeconds() =>
        Assert.Equal(
            ["11:59:30", "11:59:40", "11:59:50", "Midnight", "12:00:10", "12:00:20", "12:00:30"],
            Times(At(2026, 12, 22, 23, 59, 30), At(2026, 12, 23, 0, 0, 30)));

    [Fact]
    public void Times_OfAnHour_AreOnTheClock() =>
        Assert.Equal(["2:15 PM", "2:30 PM", "2:45 PM", "3:00 PM"], Times(At(2026, 12, 23, 14, 14), At(2026, 12, 23, 15, 14), 6));

    [Fact]
    public void Times_OfAWeek_AreDayNames()
    {
        var ticks = RangeChartGeometry.TimeTicks(At(2026, 12, 16, 15), At(2026, 12, 23, 15), 8, Clock);
        Assert.Equal(["Thu", "Fri", "Sat", "Sun", "Mon", "Tue", "Wed"], ticks.Select(t => t.Text));
        Assert.All(ticks, t => Assert.True(t.StartsPeriod));
        Assert.Equal(At(2026, 12, 17), ticks[0].AtUnixMs);
    }

    [Fact]
    public void Times_OfTwoDays_NameTheDayAtMidnight() =>
        Assert.Equal(["Noon", "Tue", "Noon", "Wed"], Times(At(2026, 12, 21, 6), At(2026, 12, 23, 6), 6));

    [Fact]
    public void Times_OfAMonth_AreDates() =>
        Assert.Equal(["Nov 29", "Dec 6", "Dec 13", "Dec 20"], Times(At(2026, 11, 23, 15), At(2026, 12, 23, 15), 6));

    [Fact]
    public void Times_OfAYear_AreMonths_WithTheYearInJanuary() =>
        Assert.Equal(
            ["Jan 2026", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"],
            Times(At(2025, 12, 23, 15), At(2026, 12, 23, 15), 14));

    [Fact]
    public void Times_WithA24HourClock() =>
        Assert.Equal(
            ["16:00", "20:00", "Midnight", "04:00", "08:00", "Noon"],
            Times(At(2026, 12, 22, 15, 14), At(2026, 12, 23, 15, 14), clock: new RangeClock(NewYork, Us, twelveHours: false)));

    [Fact]
    public void Times_AfterTheClocksWentForward_StayOnTheClock()
    {
        // 8 March 2026: 2 AM doesn't exist.
        var from = At(2026, 3, 7, 23);
        var ticks = RangeChartGeometry.TimeTicks(from, At(2026, 3, 8, 6, 30, 0, -4), 8, Clock);
        Assert.Equal(["11 PM", "Midnight", "1 AM", "3 AM", "4 AM", "5 AM", "6 AM"], ticks.Select(t => t.Text));
        Assert.All(ticks, t => Assert.Equal(0, (t.AtUnixMs - from) % Hour));
        Assert.Equal(6 * Hour, ticks[^1].AtUnixMs - from);
    }

    [Fact]
    public void Times_AfterTheClocksWentBack_ShowTheRepeatedHourTwice()
    {
        // 1 November 2026: 1 AM comes twice.
        var ticks = RangeChartGeometry.TimeTicks(At(2026, 10, 31, 23, 0, 0, -4), At(2026, 11, 1, 4), 8, Clock);
        Assert.Equal(["11 PM", "Midnight", "1 AM", "1 AM", "2 AM", "3 AM", "4 AM"], ticks.Select(t => t.Text));
        Assert.All(ticks.Zip(ticks.Skip(1)), pair => Assert.Equal(Hour, pair.Second.AtUnixMs - pair.First.AtUnixMs));
    }

    [Fact]
    public void Times_AreFewEnoughFromAMinuteToAYear()
    {
        var to = At(2026, 12, 23, 15, 14);
        for (var span = Minute; span <= 366 * Day; span = span * 5 / 4)
        {
            foreach (var most in (int[])[2, 4, 8, 14])
            {
                var ticks = RangeChartGeometry.TimeTicks(to - span, to, most, Clock);
                Assert.True(ticks.Count <= most + 2, $"{ticks.Count} times in {span} ms with room for {most}");
                Assert.All(ticks.Zip(ticks.Skip(1)), pair => Assert.True(pair.Second.AtUnixMs > pair.First.AtUnixMs));
            }

            Assert.True(RangeChartGeometry.TimeTicks(to - span, to, 8, Clock).Count >= 1, $"no time in {span} ms");
        }

        Assert.Empty(RangeChartGeometry.TimeTicks(to, to, 8, Clock));
    }

    [Fact]
    public void TimeText_IsAsExactAsThePoint()
    {
        var at = At(2026, 12, 22, 23, 32, 10);
        var dayEnd = At(2026, 12, 23, 15);
        Assert.Equal("11:32 PM", RangeChartGeometry.TimeText(at, dayEnd - Day, dayEnd, Minute, Clock));
        Assert.Equal("11:32:10 PM", RangeChartGeometry.TimeText(at, at - Minute, at + Minute, 1000, Clock, withSeconds: true));
        Assert.Equal("Tue 11:32 PM", RangeChartGeometry.TimeText(at, dayEnd - (7 * Day), dayEnd, 5 * Minute, Clock));
        Assert.Equal("Dec 22, 11 PM", RangeChartGeometry.TimeText(at, dayEnd - (30 * Day), dayEnd, Hour, Clock));
        Assert.Equal("Dec 22", RangeChartGeometry.TimeText(at, dayEnd - (365 * Day), dayEnd, Day, Clock));
    }

    // ── Lines and gaps ──

    [Fact]
    public void Line_BreaksWhereAPointIsMissing()
    {
        var line = Line(Minute, P(0, 1), P(Minute, 2), P(2 * Minute, float.NaN), P(3 * Minute, 3), P(10 * Minute, 4), P(11 * Minute, 5));
        Assert.Equal([(0, 2), (3, 4), (4, 6)], line.Runs);
        Assert.Equal([new RangeGap(90_000, 150_000), new RangeGap(210_000, 570_000)], line.Gaps(0, 11 * Minute));
    }

    [Fact]
    public void Gaps_AtTheEnds_NeedMoreThanALatePoint()
    {
        var line = Line(Minute, P(10 * Minute, 1), P(11 * Minute, 1), P(12 * Minute, 1));
        Assert.Empty(line.Gaps(8 * Minute, 14 * Minute));
        Assert.Equal([new RangeGap(0, 570_000), new RangeGap(750_000, 60 * Minute)], line.Gaps(0, 60 * Minute));
        Assert.Equal([new RangeGap(0, Hour)], Line(Minute).Gaps(0, Hour));
        Assert.Equal([new RangeGap(30 * Minute, Hour)], line.Gaps(30 * Minute, Hour)); // all readings are before the range
    }

    [Fact]
    public void Gaps_OfNewPoints_DontShrinkForTheOldCoarseOnes()
    {
        // Hours first, then minutes with five of them missing.
        var line = Line(Hour,
            P(0, 1), P(Hour, 1), P(2 * Hour, 1), P((2 * Hour) + (31 * Minute), 1), P((2 * Hour) + (32 * Minute), 1),
            P((2 * Hour) + (33 * Minute), float.NaN), P((2 * Hour) + (38 * Minute), 1), P((2 * Hour) + (39 * Minute), 1));
        var gap = Assert.Single(line.Gaps(0, (2 * Hour) + (40 * Minute)));
        Assert.Equal(new RangeGap((2 * Hour) + 1_950_000, (2 * Hour) + 2_250_000), gap);
        Assert.Null(line.PointAt((2 * Hour) + (35 * Minute)));
    }

    [Fact]
    public void CommonGaps_AreWhereNoLineHasAReading()
    {
        Assert.Equal(
            [new RangeGap(10, 20), new RangeGap(50, 60)],
            RangeChartGeometry.CommonGaps([[new(0, 20), new(50, 90)], [new(10, 30), new(40, 60)]]));
        Assert.Empty(RangeChartGeometry.CommonGaps([[new(0, 20)], []]));
        Assert.Empty(RangeChartGeometry.CommonGaps([]));
    }

    [Fact]
    public void GapText_SaysWhenReadingsCameBack()
    {
        var from = At(2026, 12, 22, 15);
        var to = from + Day;
        var back = At(2026, 12, 23, 3);
        Assert.Equal(("No reading until 3:00 AM", "No reading"), RangeChartGeometry.GapText(new(from, back - 30_000), from, to, Minute, Clock));
        Assert.Equal("No reading since 3:00 AM", RangeChartGeometry.GapText(new(back, to), from, to, Minute, Clock).Full);
        Assert.Equal("No reading in this time", RangeChartGeometry.GapText(new(from, to), from, to, Minute, Clock).Full);
    }

    [Fact]
    public void PointAt_IsTheNearestOne_AndNothingInAGap()
    {
        var line = Line(10, P(0, 1), P(10, 2), P(20, float.NaN), P(30, 4), P(40, 5));
        Assert.Equal(1, line.PointAt(4)?.Average);
        Assert.Equal(2, line.PointAt(7)?.Average);
        Assert.Null(line.PointAt(20));
        Assert.Equal(5, line.PointAt(44)?.Average);
        Assert.Null(line.PointAt(60));
        Assert.Equal(5, line.PointAt(60, toleranceMs: 20)?.Average);
        Assert.Null(Line(10).PointAt(0, 100));
    }

    [Fact]
    public void Around_IncludesOnePointBeyondEachEdge()
    {
        var line = Line(10, P(0, 1), P(10, 1), P(20, 1), P(30, 1), P(40, 1));
        Assert.Equal((0, 3), line.Around(5, 25));
        Assert.Equal((0, 4), line.Around(0, 40));
        Assert.Equal((4, 4), line.Around(100, 200));
        Assert.Equal((0, -1), Line(10).Around(0, 10));
    }

    [Fact]
    public void Extremes_UseTheSpread_AndOnlyTheRange()
    {
        var line = Line(10, P(0, 99), P(10, 50, 45, 80), P(20, 60, 58, 61), P(30, float.NaN));
        var (lowest, highest) = line.Extremes(5, 30)!.Value;
        Assert.Equal((10, 10), (lowest.AtUnixMs, highest.AtUnixMs));
        Assert.Null(line.Extremes(25, 30));

        var exact = RangeLineData.Of(new HistoryLine("s", [P(10, 50, 45, 80)]) { Highest = P(12, 80, 80, 80), Lowest = P(999, 1) }, 10);
        Assert.Equal((10, 12), (exact.Extremes(0, 30)!.Value.Lowest.AtUnixMs, exact.Extremes(0, 30)!.Value.Highest.AtUnixMs));
    }

    // ── Places ──

    [Fact]
    public void PlaceLabel_StaysInsideAndClearOfOthers()
    {
        var plot = new RangeBox(50, 20, 400, 150);
        var above = RangeChartGeometry.PlaceLabel(200, 100, 90, 16, plot, []);
        Assert.Equal(new RangePlace(new RangeBox(155, 78, 90, 16), 0), above);

        var taken = new List<RangeBox>();
        for (var i = 0; i < 6; i++)
        {
            // Six peaks at nearly the same place, at the right edge near the top.
            if (RangeChartGeometry.PlaceLabel(445, 30 + i, 90, 16, plot, taken) is { Box: var box })
            {
                Assert.True(plot.Contains(box));
                Assert.DoesNotContain(taken, box.Overlaps);
                taken.Add(box);
            }
        }

        Assert.InRange(taken.Count, 2, 6);
        Assert.Null(RangeChartGeometry.PlaceLabel(60, 30, 90, 16, new RangeBox(50, 20, 60, 100), []));
    }

    [Fact]
    public void PlaceLimitText_GoesBelowNearTheTop()
    {
        var plot = new RangeBox(0, 0, 300, 100);
        Assert.Equal(new RangeBox(200, 43, 100, 16), RangeChartGeometry.PlaceLimitText(60, 100, 16, plot, [])?.Box);
        Assert.Equal(new RangeBox(200, 7, 100, 16), RangeChartGeometry.PlaceLimitText(5, 100, 16, plot, [])?.Box);
        Assert.Equal(4, RangeChartGeometry.PlaceLimitText(60, 100, 16, plot, [new RangeBox(200, 0, 100, 100)])?.Box.Left);
    }

    [Fact]
    public void Places_CrossTheFewestLines_AndStayWhileNoneIsBetter()
    {
        var plot = new RangeBox(0, 0, 300, 100);
        int AtRight(RangeBox box) => box.Right > 250 ? 2 : 0;
        int Everywhere(RangeBox box) => 1;

        var place = RangeChartGeometry.PlaceLimitText(60, 100, 16, plot, [], AtRight);
        Assert.Equal((4, 2), (place!.Value.Box.Left, place.Value.Index));
        Assert.Equal(2, RangeChartGeometry.PlaceLimitText(60, 100, 16, plot, [], kept: 2)?.Index); // also when the first is free again
        Assert.Equal(3, RangeChartGeometry.PlaceLimitText(60, 100, 16, plot, [], Everywhere, kept: 3)?.Index);
        Assert.Equal(2, RangeChartGeometry.PlaceLimitText(60, 100, 16, plot, [], AtRight, kept: 1)?.Index);
        Assert.Equal(0, RangeChartGeometry.PlaceLimitText(60, 100, 16, plot, [], Everywhere)?.Index); // a text on a line is better than none

        Assert.Equal(2, RangeChartGeometry.PlaceLabel(200, 50, 90, 16, plot, [], box => box.Right > 195 ? 1 : 0)?.Index);
    }

    [Fact]
    public void Crosses_FollowsTheDrawnLine_NotOnlyItsPoints()
    {
        var line = RangeLineData.Of(new HistoryLine("s", [P(0, 0), P(100, 100), P(200, 0), P(300, float.NaN), P(400, 50), P(500, float.NaN)]), 100);
        Assert.True(line.Crosses(40, 60, 45, 55)); // between two points
        Assert.False(line.Crosses(40, 60, 70, 90));
        Assert.False(line.Crosses(40, 60, 10, 30));
        Assert.True(line.Crosses(90, 110, 95, 200)); // the tip
        Assert.False(line.Crosses(250, 350, 0, 100)); // nothing is drawn in a gap
        Assert.True(line.Crosses(390, 410, 40, 60)); // a point between two gaps
        Assert.False(line.Crosses(600, 700, 0, 100));
    }

    [Fact]
    public void GroupMarks_JoinsNeighboursUnderTheMostSeriousOne()
    {
        HistoryMark M(HistoryMarkKind kind, long at, long? to = null) => new(kind, at, to, kind.ToString());
        var groups = RangeChartGeometry.GroupMarks(
            [M(HistoryMarkKind.Crash, 500), M(HistoryMarkKind.Warning, 100), M(HistoryMarkKind.Critical, 115), M(HistoryMarkKind.Recording, -50, 130), M(HistoryMarkKind.Warning, 5000)],
            0, 1000, 20);
        Assert.Equal([(0, HistoryMarkKind.Recording, 1), (100, HistoryMarkKind.Critical, 2), (500, HistoryMarkKind.Crash, 1)], groups.Select(g => (g.AtUnixMs, g.Kind, g.Marks.Count)));
    }

    [Fact]
    public void MarkText_HasTimesAndCutsALongList()
    {
        var from = At(2026, 12, 23, 9);
        var to = At(2026, 12, 23, 15);
        var one = new HistoryMark(HistoryMarkKind.Recording, At(2026, 12, 23, 10), At(2026, 12, 23, 10, 30), "Test run");
        Assert.Equal("10:00 AM to 10:30 AM: Test run", RangeChartGeometry.MarkText(new(one.FromUnixMs, one.Kind, [one]), from, to, Clock));

        var lines = RangeChartGeometry.MarkText(new(one.FromUnixMs, one.Kind, [.. Enumerable.Repeat(one, 9)]), from, to, Clock).Split('\n');
        Assert.Equal(6, lines.Length);
        Assert.Equal("and 4 more", lines[^1]);
    }
}
