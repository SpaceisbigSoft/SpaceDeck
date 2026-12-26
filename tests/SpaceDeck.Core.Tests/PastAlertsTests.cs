using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

public sealed class PastAlertsTests : IDisposable
{
    private const long Day = 86_400_000;

    /// <summary>US eastern rules, made here so the tests don't depend on the machine.</summary>
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-5), "test", "test", "test summer",
    [
        TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday)),
    ]);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.Core.Tests." + Guid.NewGuid().ToString("N"));

    public PastAlertsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static long Utc(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();

    private static PastAlertEvent Event(long at, AlertLevel? from, AlertLevel to, string id = "a") => new(at, id, "CPU Package", "CPU", from, to, "97.0 °C");

    [Fact]
    public void TheTextLog_IsRead_AndOtherLinesAreLeftOut()
    {
        var events = PastAlerts.FromLog(
        [
            "2026-12-20 21:14:03  Critical        Fan (rear) (Nuvoton (LPC))  0 RPM (below 100 RPM)",
            "",
            "2026-12-20 21:15:03  Down to Warning  CPU Package (Intel Core i9)  91.0 °C",
            "2026-12-20 21:16:03  Back to normal  CPU Package (Intel Core i9)  80.0 °C",
            "2026-12-20 21:17:03  Warning         GPU Hot Spot (RTX)  96.0 °C (limit 95.0 °C)\r".TrimEnd('\r'),
            "2026-13-20 21:17:03  Warning         GPU Hot Spot (RTX)  96.0 °C",
            "2026-12-20 21:1",
            "half a line (x)  1",
        ], Eastern);
        Assert.Equal(4, events.Count);
        Assert.Equal(new PastAlertEvent(Utc("2026-12-21 02:14:03"), null, "Fan (rear)", "Nuvoton (LPC)", null, AlertLevel.Critical, "0 RPM (below 100 RPM)") { OffsetMinutes = -300 }, events[0]);
        Assert.Equal((AlertLevel.Critical, AlertLevel.Warning), (events[1].From, events[1].To));
        Assert.Equal(AlertLevel.Normal, events[2].To);
        Assert.Equal(("GPU Hot Spot", "RTX", "96.0 °C (limit 95.0 °C)"), (events[3].Name, events[3].Group, events[3].Message));
    }

    [Fact]
    public void TheHourThatComesTwice_IsPutInOrder()
    {
        // 1 November 2026: 1:30 AM comes twice.
        string Line(string time) => $"2026-11-01 {time}  Warning         CPU (Intel)  96.0 °C";
        var events = PastAlerts.FromLog([Line("01:10:00"), Line("01:50:00"), Line("01:20:00"), Line("02:10:00")], Eastern);
        Assert.Equal([Utc("2026-11-01 05:10"), Utc("2026-11-01 05:50"), Utc("2026-11-01 06:20"), Utc("2026-11-01 07:10")], events.Select(e => e.AtUnixMs));

        // 8 March 2026: 2:30 AM doesn't exist.
        Assert.Equal(Utc("2026-03-08 07:30"), LocalTimes.ToUnixMs(new DateTime(2026, 3, 8, 2, 30, 0), Eastern));
    }

    [Fact]
    public void AnAlert_LastsFromItsFirstLimit_AndShowsItsWorst()
    {
        var alert = Assert.Single(PastAlerts.Combine(
            [Event(100, AlertLevel.Normal, AlertLevel.Warning), Event(200, AlertLevel.Warning, AlertLevel.Critical), Event(300, AlertLevel.Critical, AlertLevel.Warning), Event(400, AlertLevel.Warning, AlertLevel.Normal)],
            new HashSet<string>(), 1000));
        Assert.Equal((100, 400L, AlertLevel.Critical), (alert.FromUnixMs, alert.ToUnixMs, alert.Worst.To));
    }

    [Fact]
    public void AnEndNobodySaw_IsUnknown_AndAnActiveAlertLastsUntilNow()
    {
        PastAlertEvent[] events =
        [
            Event(100, AlertLevel.Normal, AlertLevel.Critical), // then SpaceDeck was closed
            Event(500, AlertLevel.Normal, AlertLevel.Critical),
            Event(600, AlertLevel.Normal, AlertLevel.Warning, "b"),
            Event(700, AlertLevel.Warning, AlertLevel.Normal, "c"), // its start is too old to be kept
        ];
        var alerts = PastAlerts.Combine(events, new HashSet<string> { "a" }, 1000);
        Assert.Equal([(100, null), (500, 1000), (600, null)], alerts.Select(a => (a.FromUnixMs, a.ToUnixMs)));
    }

    [Fact]
    public void AClockSetBack_NeverEndsAnAlertBeforeItsStart()
    {
        var alert = Assert.Single(PastAlerts.Combine([Event(5000, AlertLevel.Normal, AlertLevel.Warning), Event(2000, AlertLevel.Warning, AlertLevel.Normal)], new HashSet<string>(), 9000));
        Assert.Null(alert.ToUnixMs);
    }

    [Fact]
    public void Lines_ComeBackAsWritten_AndDamagedOnesAreSkipped()
    {
        var entry = new PastAlertEvent(5, "lhm:/a", "Näme \"x\"", "G", AlertLevel.Normal, AlertLevel.Warning, "m", SensorKind.Temperature, 96.4, 95, false);
        Assert.Equal(entry, PastAlerts.FromLine(PastAlerts.ToLine(entry)));
        Assert.Null(PastAlerts.FromLine(PastAlerts.ToLine(entry)[..30]));
        Assert.Null(PastAlerts.FromLine(""));
        Assert.Null(PastAlerts.FromLine("[1]"));
        Assert.Null(PastAlerts.FromLine("""{"AtUnixMs":5,"Name":"x","To":"Severe"}"""));
        Assert.Null(PastAlerts.FromLine(PastAlerts.ToLine(entry with { Value = double.NaN }))!.Value);
    }

    [Fact]
    public void TheFile_TakesTheLogOver_Once_AndKeepsAYear()
    {
        var (path, log) = (Path.Combine(_folder, "alert-history.jsonl"), Path.Combine(_folder, "alerts.log"));
        File.WriteAllText(log + ".old", "2026-12-01 10:00:00  Warning         CPU (Intel)  96.0 °C\r\n");
        File.WriteAllText(log, "2026-12-02 10:00:00  Back to normal  CPU (Intel)  90.0 °C\r\n");
        var now = Utc("2026-12-23 12:00");
        var file = new PastAlertFile(path, log, Eastern);
        file.Append(Event(now - 1000, AlertLevel.Normal, AlertLevel.Warning));
        File.AppendAllText(log, "2026-12-23 06:59:59  Warning         CPU Package (CPU)  97.0 °C\r\n"); // the log goes on beside it
        Assert.Equal([null, null, "a"], file.Read(now).Select(e => e.SensorId));

        // A line cut off by a crash costs only itself.
        File.AppendAllText(path, "{\"AtUni");
        file = new PastAlertFile(path, log, Eastern);
        file.Append(Event(now, AlertLevel.Warning, AlertLevel.Normal));
        Assert.Equal(4, file.Read(now).Count);

        // 400 days after the first ones, only the last two are younger than the year and the slack: the file shrinks too.
        Assert.Equal(2, file.Read(now + (370 * Day) - (25 * Day)).Count(e => e.SensorId == "a"));
        file.Append(Event(now + (400 * Day), AlertLevel.Normal, AlertLevel.Warning));
        Assert.Single(file.Read(now + (400 * Day)));
        Assert.Single(File.ReadAllLines(path));
    }

    /// <summary>0.2.3, used again for a while, writes only the log.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(9)] // meanwhile the PC flew east: the log's clock times were another zone's
    public void WhatOnlyTheLogGotSince_IsTakenOver_Once(int hoursEast)
    {
        var (path, log) = (Path.Combine(_folder, "alert-history.jsonl"), Path.Combine(_folder, "alerts.log"));
        File.WriteAllText(log, "2026-12-19 10:00:00  Warning         CPU Package (CPU)  97.0 °C\n2026-12-20 10:00:00  Warning         CPU Package (CPU)  97.0 °C\n");
        var zone = TimeZoneInfo.CreateCustomTimeZone("east", Eastern.BaseUtcOffset + TimeSpan.FromHours(hoursEast), "east", "east");
        var now = Utc("2026-12-25 12:00");
        Assert.Equal(2, new PastAlertFile(path, log, Eastern).Read(now).Count);
        Assert.Equal(2, new PastAlertFile(path, log, zone).Read(now).Count); // nothing twice

        File.AppendAllText(log, "2026-12-22 10:00:00  Critical        GPU Core (RTX)  90.0 °C (limit 88.0 °C)\n");
        var file = new PastAlertFile(path, log, zone);
        file.Append(Event(now, AlertLevel.Normal, AlertLevel.Warning));
        Assert.Equal(["CPU Package", "CPU Package", "GPU Core", "CPU Package"], file.Read(now).Select(e => e.Name));
        Assert.Equal(4, File.ReadAllLines(path).Length);

        // The log started over meanwhile: by the time alone.
        File.WriteAllText(log, "2026-12-24 01:00:00  Warning         GPU Core (RTX)  81.0 °C\n2026-12-25 23:00:00  Warning         GPU Core (RTX)  82.0 °C\n");
        Assert.Equal("82.0 °C", new PastAlertFile(path, log, Eastern).Read(now + Day).Skip(4).Single().Message);
    }

    /// <summary>The same alert twice in a day, then west: by UTC alone the earlier line would be the nearer one.</summary>
    [Fact]
    public void ARepeatedAlert_IsNotTakenTwice_AfterFlyingWest()
    {
        var (path, log) = (Path.Combine(_folder, "alert-history.jsonl"), Path.Combine(_folder, "alerts.log"));
        var pacific = TimeZoneInfo.CreateCustomTimeZone("west", TimeSpan.FromHours(-8), "west", "west");
        var now = Utc("2026-12-25 12:00");
        var file = new PastAlertFile(path, log, Eastern);
        foreach (var hour in new[] { 10, 12 })
        {
            file.Append(Event(Utc($"2026-12-20 {hour + 5}:00:00") + 400, AlertLevel.Normal, AlertLevel.Warning));
            File.AppendAllText(log, $"2026-12-20 {hour}:00:00  Warning         CPU Package (CPU)  97.0 °C\n");
        }

        Assert.Equal(2, new PastAlertFile(path, log, pacific).Read(now).Count);
        File.AppendAllText(log, "2026-12-20 12:30:00  Warning         CPU Package (CPU)  97.0 °C\n");
        Assert.Equal(3, new PastAlertFile(path, log, pacific).Read(now).Count);
    }

    [Fact]
    public void AFullFile_DropsTheOldest()
    {
        var path = Path.Combine(_folder, "alert-history.jsonl");
        var file = new PastAlertFile(path, Path.Combine(_folder, "none.log"), Eastern, maxBytes: 4000);
        for (var i = 1; i <= 100; i++)
        {
            file.Append(Event(i, AlertLevel.Normal, AlertLevel.Warning));
        }

        Assert.InRange(new FileInfo(path).Length, 1, 8000); // also when nobody opens History
        var kept = file.Read(1000);
        Assert.InRange(kept.Count, 10, 60);
        Assert.Equal(100, kept[^1].AtUnixMs);
        Assert.InRange(new FileInfo(path).Length, 1, 4000);
    }

    [Fact]
    public void Marks_SayTheReadingAndItsLimit()
    {
        var worst = new PastAlertEvent(5, "a", "GPU hot spot", "GPU", AlertLevel.Normal, AlertLevel.Warning, "96.0 °C (limit 95.0 °C)", SensorKind.Temperature, 96, 95);
        string Text(PastAlertEvent e, TemperatureUnit unit = TemperatureUnit.Celsius) => HistoryMarkList.Alert(new PastAlert(e, 5, 9), unit, CultureInfo.InvariantCulture).Text;
        Assert.Equal("GPU hot spot 96.0 °C, warns at 95.0 °C", Text(worst));
        Assert.Equal("GPU hot spot 204.8 °F, warns at 203.0 °F", Text(worst, TemperatureUnit.Fahrenheit));
        Assert.Equal("GPU hot spot 96.0 °C, critical from 95.0 °C", Text(worst with { To = AlertLevel.Critical }));
        Assert.Equal("Pump 0 RPM, critical at or below 500 RPM", Text(worst with { Name = "Pump", To = AlertLevel.Critical, Kind = SensorKind.Fan, Value = 0, Limit = 500, IsBelow = true }));
        Assert.Equal("GPU hot spot: 96.0 °C (limit 95.0 °C)", Text(worst with { Kind = null }));
        Assert.Equal(new HistoryMark(HistoryMarkKind.Warning, 5, 9, "GPU hot spot 96.0 °C, warns at 95.0 °C", "a"), HistoryMarkList.Alert(new PastAlert(worst, 5, 9), TemperatureUnit.Celsius, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Crashes_AreMarkedAtTheirLastReading_AndOnce()
    {
        CrashReport Report(long logged, long? last) =>
            new("x", logged, last, "Blue screen", 0, null, null, [], [], false, null, null, null, 0, 0, [], null, 0);
        StabilityMessage Message(long? last, params CrashReport[] reports) => new(0, 0, 0, 0, null, last, [], [], reports, null, false);

        Assert.Empty(HistoryMarkList.Crashes(null));
        var marks = HistoryMarkList.Crashes(Message(5_000_000, Report(5_000_500, 4_000_000), Report(1_000_000, null)));
        Assert.Equal([(4_000_000, "Blue screen"), (1_000_000, "Blue screen, noticed at the next start")], marks.Select(m => (m.FromUnixMs, m.Text)));
        Assert.Equal("The PC stopped without shutting down, noticed at the next start", Assert.Single(HistoryMarkList.Crashes(Message(7))).Text);

        HistoryMark Span(long from, long? to) => new(HistoryMarkKind.Recording, from, to, "");
        Assert.Equal([Span(5, 20), Span(12, null)], HistoryMarkList.Within([Span(12, null), Span(5, 20), Span(3, 9), Span(21, 30), Span(9, null)], 10, 20));
    }

    [Theory]
    [InlineData("2026-12-23 20:14", "2026-12-23 03:00", "2026-12-23 12:00")] // in the afternoon: last night
    [InlineData("2026-12-23 07:00", "2026-12-23 03:00", "2026-12-23 07:00")] // 2 AM: until now
    [InlineData("2026-12-24 04:00", "2026-12-23 03:00", "2026-12-23 12:00")] // 11 PM: tonight isn't last night
    [InlineData("2026-03-08 20:00", "2026-03-08 03:00", "2026-03-08 11:00")] // an hour shorter
    [InlineData("2026-11-01 20:00", "2026-11-01 02:00", "2026-11-01 12:00")] // an hour longer
    public void LastNight_IsTenToSeven(string now, string from, string to)
    {
        var night = HistoryPresets.LastNight(DateTimeOffset.FromUnixTimeMilliseconds(Utc(now)), Eastern, t => t.ToString("HH:mm", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        Assert.Equal((Utc(from), Utc(to)), (night.FromUnixMs, night.ToUnixMs));
        Assert.Contains("22:00 to ", night.Detail);
        Assert.Null(night.Kind);
    }
}
