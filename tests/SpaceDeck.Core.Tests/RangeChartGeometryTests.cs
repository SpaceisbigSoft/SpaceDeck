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
    }

    [Theory]
    [InlineData(SensorKind.Temperature)]
    [InlineData(SensorKind.Load)]
    public void Scale_FromZeroToAHundred_StaysForATenthMore(SensorKind kind)
    {
        Assert.Equal((0, 100), Ends(RangeChartGeometry.Scale(kind, -0.1, 100.1, culture: Us)));
        Assert.Equal(1, RangeChartGeometry.Scale(kind, 0, 100.1, culture: Us).PositionOf(100.1)); // drawn at the edge
        Assert.Equal((0, 125), Ends(RangeChartGeometry.Scale(kind, 0, 112, culture: Us))); // a graphics card's share of its power limit
        Assert.Equal((0, 100), Ends(RangeChartGeometry.Scale(kind, 0, 60, culture: Us, limit: 100)));
        Assert.Equal((0, 125), Ends(RangeChartGeometry.Scale(kind, 0, 60, culture: Us, limit: 100.5))); // a limit must be on it
    }

    private static (double Low, double High) Ends(RangeScale scale) => (scale.Low, scale.High);

    /// <summary>The scale after each of these peaks, one after the other.</summary>
    private static double[] Tops(SensorKind kind, double limit, params double[] peaks)
    {
        RangeScale? scale = null;
        return [.. peaks.Select(p => (scale = RangeChartGeometry.SteadyScale(scale, kind, 30, p, culture: Us, limit: limit)).High)];
    }

    [Fact]
    public void SteadyScale_GrowsAtOnce_AndShrinksOnlyWhenThePeakIsWellGone()
    {
        Assert.Equal([100, 100, 125, 125, 125, 125, 100, 100], Tops(SensorKind.Temperature, double.NaN, 99.9, 100.1, 101.5, 100.9, 101.5, 96, 90, 100.1));
        Assert.Equal([125, 125, 100], Tops(SensorKind.Temperature, 100, 104, 99, 90)); // a limit at the edge doesn't hold the longer one
        Assert.Equal([100, 125, 125, 100], Tops(SensorKind.Load, double.NaN, 99, 103, 99, 60));

        // Watts: a round number above the highest, likewise.
        var tops = Tops(SensorKind.Power, double.NaN, 299, 301, 299, 301, 290, 150);
        Assert.Equal(300, tops[0]);
        Assert.True(tops[1] > 300);
        Assert.Equal([tops[1], tops[1], tops[1], tops[1]], tops[1..5]);
        Assert.True(tops[5] < 300);
    }

    [Fact]
    public void SteadyScale_NeverCutsReadingsOff_AndEndsLikeAFreshOne()
    {
        foreach (var kind in new[] { SensorKind.Temperature, SensorKind.Load, SensorKind.Power, SensorKind.Clock, SensorKind.Throughput, SensorKind.Voltage })
        {
            foreach (var zooms in new[] { false, true })
            {
                RangeScale? scale = null;
                var random = new Random(7);
                for (var i = 0; i < 2000; i++)
                {
                    var low = random.NextDouble() * 60;
                    var high = low + (random.NextDouble() * 180);
                    var fresh = RangeChartGeometry.Scale(kind, low, high, zooms, culture: Us);
                    scale = RangeChartGeometry.SteadyScale(scale, kind, low, high, zooms, culture: Us);
                    Assert.True(scale.Low <= Math.Max(low, fresh.Low) && scale.High >= Math.Min(high, fresh.High), $"{kind} {zooms}: {low} to {high} on {scale.Low} to {scale.High}");
                    Assert.True(scale.High - scale.Low <= (zooms ? 6 : 3) * (fresh.High - fresh.Low), $"{kind} {zooms}: {low} to {high} on {scale.Low} to {scale.High}");
                }
            }
        }

        // Without a reading there is nothing to change for.
        var before = RangeChartGeometry.Scale(SensorKind.Fan, 0, 1500, culture: Us);
        Assert.Same(before, RangeChartGeometry.SteadyScale(before, SensorKind.Fan, double.NaN, double.NaN, culture: Us));
    }

    [Fact]
    public void SteadyScale_ZoomedOnCoolant_SettlesOnOne()
    {
        // These two went from 24..32 to 26..34 and back for ever.
        RangeScale? scale = null;
        var ends = new List<(double, double)>();
        for (var i = 0; i < 20; i++)
        {
            scale = RangeChartGeometry.SteadyScale(scale, SensorKind.Temperature, i % 2 == 0 ? 26.0 : 26.2, i % 2 == 0 ? 31.9 : 32.01, zooms: true, culture: Us);
            ends.Add(Ends(scale));
        }

        Assert.Single(ends.Skip(2).Distinct());

        // The peak is well gone: closer again.
        Assert.True(RangeChartGeometry.SteadyScale(RangeChartGeometry.Scale(SensorKind.Temperature, 26, 60, true), SensorKind.Temperature, 26, 32, zooms: true).High < 45);
    }

    /// <summary>Whatever round numbers the readings lie at, a scale that grew stays while they waver by less than the promised share.</summary>
    [Theory]
    [InlineData(SensorKind.Temperature)]
    [InlineData(SensorKind.TemperatureDifference)]
    [InlineData(SensorKind.Voltage)]
    public void SteadyScale_Zoomed_NeverJumpsToAndFro(SensorKind kind)
    {
        var random = new Random(11);
        for (var run = 0; run < 3000; run++)
        {
            var unit = random.Next(2) == 0 ? TemperatureUnit.Celsius : TemperatureUnit.Fahrenheit;
            var ticks = random.Next(2, 7);
            var low = kind switch
            {
                SensorKind.Temperature => 22 + (random.NextDouble() * 20),
                SensorKind.Voltage => random.NextDouble() * 12,
                _ => (random.NextDouble() * 20) - 10,
            };
            var high = low + (kind == SensorKind.Voltage ? low * random.NextDouble() * 0.6 : random.NextDouble() * 15);
            var scale = RangeChartGeometry.Scale(kind, low, high, true, ticks, unit, Us);
            if (random.Next(2) == 0)
            {
                high = scale.High; // at its edge
            }

            var (grew, changes) = (false, 0);
            for (var i = 0; i < 160; i++)
            {
                var waver = 0.045 * (scale.High - scale.Low);
                var lowest = low + (waver * (random.NextDouble() - 0.5));
                var highest = Math.Max(lowest, high + (waver * (random.NextDouble() - 0.5)));
                var next = RangeChartGeometry.SteadyScale(scale, kind, lowest, highest, true, ticks, unit, Us);
                Assert.True(next.Low <= lowest + 1e-9 && next.High >= highest - 1e-9, $"{lowest} to {highest} on {Ends(next)}");
                var isOther = Ends(next) != Ends(scale);
                Assert.False(grew && isOther, $"run {run}: {low} to {high}, {unit}, {ticks} ticks: {Ends(scale)}, then {Ends(next)}");
                grew |= isOther && (next.Low < scale.Low || next.High > scale.High);
                changes += isOther ? 1 : 0;
                scale = next;
            }

            Assert.True(changes <= 4, $"run {run}: {low} to {high}, {unit}, {ticks} ticks: {changes} changes");
        }
    }

    [Fact]
    public void ARate_IsWrittenInTheUnitOfItsAxis()
    {
        const double Peak = 1010 * 1024;
        var scale = RangeChartGeometry.Scale(SensorKind.Throughput, 0, Peak, culture: Us);
        Assert.EndsWith(" MB/s", scale.Ticks[^1].Text, StringComparison.Ordinal);
        Assert.Equal("1.0 MB/s", RangeChartGeometry.ValueText(SensorKind.Throughput, Peak, culture: Us, rateUnit: scale.RateUnit));
        Assert.Equal("5.0 KB/s", RangeChartGeometry.ValueText(SensorKind.Throughput, 5 * 1024, culture: Us, rateUnit: scale.RateUnit)); // not "0.0 MB/s"
        Assert.Null(RangeChartGeometry.Scale(SensorKind.Power, 0, 100, culture: Us).RateUnit);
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
        Assert.Equal("Critical from 203 °F", RangeChartGeometry.LimitText(SensorKind.Temperature, 95, true, TemperatureUnit.Fahrenheit, Us));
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

    private static readonly RangeBox Plot = new(0, 20, 400, 150);

    /// <summary>A line on a scale from 0 to 100, one point per value from the left to the right edge.</summary>
    private static RangeInk Ink(params float[] values) => RangeInk.Of(
        Line(Minute, [.. values.Select((v, i) => P(i * Minute, v))]), Plot, 0, (values.Length - 1) * Minute, RangeChartGeometry.Scale(SensorKind.Load, 0, 100, culture: Us));

    private static RangeTextPlacer Placer(IReadOnlyList<RangeInk> lines, params RangeBox[] taken) => new(Plot, lines, taken);

    [Fact]
    public void Ink_IsTheLengthOfTheLineInABox()
    {
        var flat = Ink(50, 50); // at 95
        Assert.Equal(80, flat.In(new RangeBox(100, 87, 80, 16)));
        Assert.Equal(0, flat.In(new RangeBox(100, 70, 80, 16)));
        Assert.Equal(0, flat.In(new RangeBox(100, 100, 80, 16)));

        // A steep one counts by its height, and between its points as well.
        Assert.InRange(Ink(0, 100, 0, 100, 0, 100, 0, 100, 0).In(new RangeBox(100, 87, 100, 16)), 30, 45);
        Assert.InRange(Ink(0, 100).In(new RangeBox(180, 87, 40, 16)), 30, 45);
        Assert.Equal(0, Ink(0, 100).In(new RangeBox(0, 20, 40, 16)));

        // Nothing is drawn in a gap.
        Assert.Equal(0, Ink(50, 50, float.NaN, float.NaN, 50, 50).In(new RangeBox(100, 87, 100, 16)));
        Assert.InRange(Ink(float.NaN, 50, float.NaN).In(new RangeBox(100, 87, 200, 16)), 1, 2); // a point between two gaps
    }

    [Fact]
    public void PlacePeak_StaysInsideAndClearOfOthers()
    {
        Assert.Equal(new RangePlace(new RangeBox(155, 78, 90, 16), 0), Placer([]).PlacePeak(200, 100, 90, 16));

        var placer = Placer([]);
        var taken = new List<RangeBox>();
        for (var i = 0; i < 6; i++)
        {
            // Six peaks at nearly the same place, at the right edge.
            if (placer.PlacePeak(395, 60 + i, 90, 16) is { Box: var box })
            {
                Assert.True(Plot.Contains(box));
                Assert.DoesNotContain(taken, box.Overlaps);
                taken.Add(box);
            }
        }

        Assert.InRange(taken.Count, 2, 6);
        Assert.Null(placer.PlacePeak(60, 30, 500, 16));
    }

    [Fact]
    public void PlacePeak_LeavesTheReadingsVisible()
    {
        // The highest point of a lower line, right under another one: free ground is further up, with a thin line to it.
        RangeInk[] lines = [Ink(60, 60), Ink(70, 70), Ink(80, 80)]; // at 80, 65, 50
        var place = Placer(lines).PlacePeak(200, 80, 90, 14)!.Value;
        Assert.True(lines.Sum(l => l.In(place.Box)) <= RangeTextPlacer.FewUnits);

        // Steep all over from the bottom to the top: no text is better than a hidden line.
        var full = Ink([.. Enumerable.Range(0, 200).Select(i => i % 2 * 100f)]);
        Assert.Null(Placer([full]).PlacePeak(200, 20, 90, 16));

        // Free ground only far above: no text there either, it would be taken for another point's.
        var low = Ink([.. Enumerable.Range(0, 200).Select(i => i % 2 * 70f)]);
        Assert.Null(Placer([low]).PlacePeak(200, 120, 90, 16));

        // Nothing free beside it, but only a spike behind the words: they stay.
        Assert.Equal(0, Placer([Ink([.. Enumerable.Range(0, 41).Select(i => i % 4 == 2 ? 100f : 0f)])]).PlacePeak(200, 100, 30, 16)?.Index);
    }

    /// <summary>The owner's chart: a peak of 81 under limits at 85 and 95, whose lines run behind the words with and without the marks' strip.</summary>
    [Fact]
    public void PlacePeak_StandsAboveItsPoint_WithAndWithoutMarks()
    {
        foreach (var plot in (RangeBox[])[new(67, 10, 960, 188), new(67, 32, 960, 166)])
        {
            var scale = RangeChartGeometry.Scale(SensorKind.Temperature, 24, 81, culture: Us);
            double YOf(double value) => plot.Bottom - (value / 100 * plot.Height);
            var points = Enumerable.Range(0, 361).Select(i => P(i * Minute, Math.Max(36 + (i % 5), 81 - (20 * Math.Abs(i - 94))))).ToArray();
            var ink = RangeInk.Of(Line(Minute, points), plot, 0, 360 * Minute, scale);
            var (x, y) = (plot.Left + (94 / 360.0 * plot.Width), YOf(81));
            var limits = RangeTextPlacer.PlaceLimits(plot, [(YOf(95), 194), (YOf(85), 175)], 16).OfType<RangeBox>();
            var place = new RangeTextPlacer(plot, [ink], [.. limits, new RangeBox(x - 3, y - 3, 6, 6)]).PlacePeak(x, y, 160, 16)!.Value;
            Assert.Equal((0, -22, -80, null), (place.Index, Math.Round(place.Box.Top - y, 6), Math.Round(place.Box.Left - x, 6), place.Leader));
        }
    }

    [Fact]
    public void PlacePeak_GoesFurtherAway_OnlyForOtherTexts()
    {
        Assert.Equal(1, Placer([], new RangeBox(150, 60, 100, 32)).PlacePeak(200, 100, 90, 16)?.Index); // above is taken: right
        Assert.Equal(2, Placer([]).PlacePeak(395, 25, 90, 16)?.Index); // no room above nor right: left
        Assert.Equal(3, Placer([], new RangeBox(0, 20, 400, 76), new RangeBox(210, 96, 190, 9), new RangeBox(0, 96, 190, 9)).PlacePeak(200, 100, 90, 16)?.Index); // only below

        // Every place within two heights is another text's: now a thin line leads away.
        var far = Placer([], new RangeBox(0, 55, 400, 40), new RangeBox(0, 95, 190, 10), new RangeBox(210, 95, 190, 10), new RangeBox(0, 105, 400, 45)).PlacePeak(200, 100, 90, 16);
        Assert.Null(far); // the way to it would run through a text
        far = Placer([], new RangeBox(0, 55, 195, 95), new RangeBox(205, 55, 195, 95)).PlacePeak(200, 100, 90, 16);
        Assert.True(far!.Value.Box.Bottom <= 55 || far.Value.Box.Top >= 150);
        Assert.NotNull(far.Value.Leader);
    }

    /// <summary>Tops of 16 high words at lines of these heights.</summary>
    private static double?[] LimitTops(RangeBox plot, params double[] heights) =>
        [.. RangeTextPlacer.PlaceLimits(plot, [.. heights.Select(y => (y, 100.0))], 16).Select(b => b?.Top)];

    [Fact]
    public void PlaceLimits_StandAtTheRightEdge_UnderTheirLines() =>
        Assert.Equal(
            [new RangeBox(210, 28, 190, 16), new RangeBox(230, 45, 170, 16)],
            RangeTextPlacer.PlaceLimits(Plot, [(27.5, 190), (44.5, 170)], 16));

    [Fact]
    public void PlaceLimits_StandTheSame_WithAndWithoutMarks()
    {
        // The strip for the marks takes 22 from the plot's top: the words keep their edge and stand as far under their lines.
        double YOf(RangeBox plot, double value) => plot.Bottom - (value / 100 * plot.Height);
        foreach (var plot in (RangeBox[])[new(67, 8, 960, 188), new(67, 30, 960, 166)])
        {
            var (critical, warning) = (YOf(plot, 95), YOf(plot, 85));
            var boxes = RangeTextPlacer.PlaceLimits(plot, [(critical, 194), (warning, 175)], 16);
            Assert.Equal([(1027, 0.5), (1027, 0.5)], boxes.Zip([critical, warning], (b, y) => (b!.Value.Right, Math.Round(b.Value.Top - y, 6))));
        }
    }

    [Fact]
    public void PlaceLimits_CloseTogether_AreStacked()
    {
        Assert.Equal([40.5, 56.5, 72.5, 120.5], LimitTops(Plot, 40, 44, 50, 120));
        Assert.Equal([40.5, 56.5], LimitTops(Plot, 40, 40));

        // A little nearer moves them a little: nothing jumps.
        for (var second = 60.0; second > 40; second -= 0.5)
        {
            Assert.InRange(LimitTops(Plot, 40, second)[1]!.Value - LimitTops(Plot, 40, second - 0.5)[1]!.Value, 0, 0.5);
        }
    }

    [Fact]
    public void PlaceLimits_NearThePlotsBottom_StandAboveTheirLine()
    {
        Assert.Equal([143.5], LimitTops(Plot, 160)); // the plot ends at 170
        Assert.Equal([60.5, 143.5], LimitTops(Plot, 60, 160));
        Assert.Equal([127.5, 143.5], LimitTops(Plot, 150, 160));
    }

    [Fact]
    public void PlaceLimits_InASmallPlot_NeverOverlapNorLeaveIt()
    {
        foreach (var height in (double[])[30, 40, 60, 100])
        {
            var plot = new RangeBox(0, 10, 200, height);
            var boxes = RangeTextPlacer.PlaceLimits(plot, [.. Enumerable.Range(0, 5).Select(i => (10 + (i * height / 4), 150.0))], 16).OfType<RangeBox>().ToList();
            Assert.Equal(Math.Min(5, (int)(height / 16)), boxes.Count);
            Assert.All(boxes, b => Assert.True(plot.Contains(b)));
            Assert.All(boxes.Zip(boxes.Skip(1)), pair => Assert.False(pair.First.Overlaps(pair.Second)));
        }

        // Narrow: words as wide as the plot fit, wider ones are left out and take no place from the others.
        Assert.Equal([null, new RangeBox(0, 28.5, 120, 16)], RangeTextPlacer.PlaceLimits(new RangeBox(0, 10, 120, 100), [(20, 121), (28, 120)], 16));
    }

    [Fact]
    public void PlaceGap_StandsInTheMiddle_OrBesideOtherWords()
    {
        // The plot is 150 high from 20 on: the middle of 16 high words is at 87.
        Assert.Equal(new RangeBox(150, 87, 100, 16), RangeTextPlacer.PlaceGap(Plot, 100, 300, 100, 16, []));
        Assert.Null(RangeTextPlacer.PlaceGap(Plot, 100, 210, 100, 16, []));
        Assert.Equal(96, RangeTextPlacer.PlaceGap(Plot, 100, 300, 100, 16, [new(0, 80, 400, 16)])?.Top); // right under

        // No room under them: above. Before, the gap had no words then.
        Assert.Equal(64, RangeTextPlacer.PlaceGap(Plot, 100, 300, 100, 16, [new(0, 80, 400, 80)])?.Top);

        // Long words don't fit beside a limit's, short ones do: the caller tries them next.
        RangeBox[] full = [new(220, 20, 180, 150)];
        Assert.Null(RangeTextPlacer.PlaceGap(Plot, 0, 400, 100, 16, full));
        Assert.Equal(87, RangeTextPlacer.PlaceGap(Plot, 0, 400, 30, 16, full)?.Top);
    }

    [Fact]
    public void PlacePeak_GivesWayToTheLimits_WhateverIsRead()
    {
        // Readings that climb through the words' place, one more each time: the peak's text goes elsewhere.
        var limits = RangeTextPlacer.PlaceLimits(Plot, [(27.5, 190), (44.5, 170)], 16).OfType<RangeBox>().ToArray();
        for (var count = 2; count < 40; count++)
        {
            var values = Enumerable.Range(0, count).Select(i => 40f + (i * 1.4f)).ToArray();
            var y = 170 - (values[^1] * 1.5);
            var peak = Placer([Ink(values)], limits).PlacePeak(400, y, 90, 16);

            // Only a point among the limits' words may go without: a line from it to words elsewhere would strike these out.
            Assert.True(peak is not null || y < limits[^1].Bottom, $"no words at {y}");
            Assert.DoesNotContain(limits, l => peak is { } place && place.Box.Overlaps(l));
        }
    }

    [Fact]
    public void Places_StayWhileNoneIsMuchBetter()
    {
        Assert.Equal(1, Placer([]).PlacePeak(200, 100, 90, 16, 1)?.Index); // also when the first is free again

        // A line grows into the text: now it moves.
        Assert.NotEqual(1, Placer([Ink(47, 47)]).PlacePeak(200, 100, 90, 16, 1)?.Index);
    }

    [Fact]
    public void Places_AreFoundQuickly_WithAYearOfPoints()
    {
        var lines = Enumerable.Range(0, 6).Select(n => Ink([.. Enumerable.Range(0, 10_000).Select(i => 40f + ((i * (n + 3)) % 50))])).ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            var placer = Placer(lines);
            for (var n = 0; n < 6; n++)
            {
                placer.PlacePeak(60 * n, 35, 120, 16);
            }

        }

        Assert.True(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds / 20.0} ms for one drawing"); // far more than it takes, for a busy machine
    }

    [Fact]
    public void PeakTimeText_SaysWhatTheTableSays()
    {
        var to = At(2026, 12, 24, 0, 5);
        string Words(long at, bool isExact, long span, long pointMs) => RangeChartGeometry.PeakTimeText(P(at, 1), isExact, to - span, to, pointMs, Clock);
        Assert.Equal("Dec 23, 7:55 PM", Words(At(2026, 12, 23, 19, 55), true, 30 * Day, Hour));
        Assert.Equal("Dec 11, about 8:30 PM", Words(At(2026, 12, 11, 20, 30), true, 30 * Day, Hour));
        Assert.Equal("Dec 11, about 8:30 PM", Words(At(2026, 12, 11, 20, 30), true, 365 * Day, Day));
        Assert.Equal("7:55 PM", Words(At(2026, 12, 23, 19, 55), true, Day, Minute));
        Assert.Equal("Wed 7:55 PM", Words(At(2026, 12, 23, 19, 55), true, 7 * Day, 5 * Minute));
        Assert.Equal("Dec 23, 7 PM", Words(At(2026, 12, 23, 19, 55), false, 30 * Day, Hour)); // a drawn point stands for its hour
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

    /// <summary>A growing highest rate never makes the scale shorter, also not where the unit changes.</summary>
    [Fact]
    public void Scale_OfARate_DoesNotJumpBackAtTheNextUnit()
    {
        var before = 0.0;
        for (var highest = 900.0; highest < 3 * 1024 * 1024; highest *= 1.001)
        {
            var scale = RangeChartGeometry.Scale(SensorKind.Throughput, 0, highest, culture: Us);
            Assert.True(scale.High >= highest && scale.High >= before, $"{highest}: {before} to {scale.High}");
            before = scale.High;
        }

        Assert.Equal(
            RangeChartGeometry.Scale(SensorKind.Throughput, 0, 1023 * 1024, culture: Us).High,
            RangeChartGeometry.Scale(SensorKind.Throughput, 0, 1024 * 1024, culture: Us).High);
    }
}
