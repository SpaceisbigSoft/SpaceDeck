using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>The pieces that decide whether an alert is raised and told: wake, remembered fans, reminders, stopped readings.</summary>
public class AlertReachTests
{
    private const long T0 = 1_765_000_000_000;
    private static readonly DateTimeOffset Noon = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static bool Reading(ReadingGuard guard, double? volts, long at)
    {
        guard.Frame(at);
        return guard.Counts("rail", SensorKind.Voltage, volts, at);
    }

    [Fact]
    public void Guard_ThirteenSecondsOfZeroVoltsAfterAWake_RaiseNothing()
    {
        var guard = new ReadingGuard();
        var tracker = new AlertTracker("rail");
        var rule = new AlertRule { SensorId = "rail", CriticalBelow = 11.04 };
        Assert.True(Reading(guard, 12.1, T0));

        guard.Resumed();
        for (var s = 1; s <= 120; s++)
        {
            var volts = s <= 13 ? 0 : 12.1;
            var counts = Reading(guard, volts, T0 + (s * 1000));
            Assert.Null(tracker.Update(rule, counts ? volts : null, T0 + (s * 1000)));
        }
    }

    [Fact]
    public void Guard_AGapInTheReadings_IsAWakeToo()
    {
        var guard = new ReadingGuard();
        Assert.True(Reading(guard, 12, T0));
        Assert.False(Reading(guard, 12, T0 + 3_600_000));
        Assert.False(Reading(guard, 12, T0 + 3_600_000 + ReadingGuard.WakeGraceMs - 1));
        Assert.True(Reading(guard, 12, T0 + 3_600_000 + ReadingGuard.WakeGraceMs));
    }

    [Fact]
    public void Guard_ADeadRail_CountsAfterAMinute()
    {
        var guard = new ReadingGuard();
        Assert.True(Reading(guard, 12, T0));
        Assert.False(Reading(guard, 0, T0 + 1000));
        Assert.False(Reading(guard, 0, T0 + 30_000));
        Assert.True(Reading(guard, 0, T0 + 1000 + ReadingGuard.ZeroVoltsMs));
        Assert.True(Reading(guard, 12, T0 + 62_000)); // back: counts at once
        Assert.False(Reading(guard, 0, T0 + 63_000)); // and the wait starts over
    }

    [Fact]
    public void Guard_LowButNotZeroVolts_AndAStoppedFan_CountAtOnce()
    {
        var guard = new ReadingGuard();
        guard.Frame(T0);
        Assert.True(guard.Counts("rail", SensorKind.Voltage, 10.2, T0));
        Assert.True(guard.Counts("pump", SensorKind.Fan, 0, T0));
    }

    [Fact]
    public void Guard_ClockSetBack_DoesNotStretchTheGrace()
    {
        var guard = new ReadingGuard();
        Reading(guard, 12, T0);
        guard.Resumed();
        Assert.False(Reading(guard, 12, T0 + 1000));
        Assert.True(Reading(guard, 12, T0 - 3_600_000));
    }

    [Fact]
    public void FanMemory_RemembersAHeldSpeed_NotAnEmptyHeaderOrAGlitch()
    {
        var saved = new Dictionary<string, float>();
        var memory = new FanMemory(saved);
        var changes = 0;
        for (var s = 0; s < 60; s++)
        {
            var at = T0 + (s * 1000);
            changes += memory.Add("pump", 2800 + (s % 3), at) ? 1 : 0;
            memory.Add("empty", s == 20 ? 1500 : 0, at);
            memory.Add("misread", 65535, at);
        }

        Assert.Equal(1, changes); // small wobbles aren't saved again
        Assert.Equal(new[] { "pump" }, saved.Keys);
        Assert.Equal(2800f, memory.For("pump"));
        Assert.Null(memory.For("empty"));
    }

    [Fact]
    public void FanMemory_SavesAgainWhenAFanRunsClearlyFaster()
    {
        var saved = new Dictionary<string, float> { ["fan"] = 180 };
        var memory = new FanMemory(saved);
        for (var s = 0; s < 10; s++)
        {
            memory.Add("fan", 900, T0 + (s * 1000));
        }

        Assert.Equal(900f, saved["fan"]);
    }

    [Fact]
    public void Reminders_RepeatWhileCritical_TogetherInOne()
    {
        var reminders = new AlertReminders();
        var every = TimeSpan.FromMinutes(15);
        reminders.Raised("a", Noon, notified: true);
        reminders.Raised("b", Noon.AddMinutes(5), notified: true);

        Assert.Empty(reminders.Due(Noon.AddMinutes(14), every, _ => true));
        Assert.Equal(new[] { "a", "b" }, reminders.Due(Noon.AddMinutes(15), every, _ => true).Order());
        Assert.Empty(reminders.Due(Noon.AddMinutes(20), every, _ => true));

        reminders.Cleared("a");
        Assert.Equal(new[] { "b" }, reminders.Due(Noon.AddMinutes(30), every, _ => true));
    }

    [Fact]
    public void Reminders_AlertFromQuietHours_IsToldOnceAfterwards_EvenWithoutRepeats()
    {
        var reminders = new AlertReminders();
        reminders.Raised("night", Noon, notified: false);
        reminders.Raised("told", Noon, notified: true);

        Assert.Equal(new[] { "night" }, reminders.Due(Noon.AddHours(5), TimeSpan.Zero, _ => true));
        Assert.Empty(reminders.Due(Noon.AddHours(9), TimeSpan.Zero, _ => true));
    }

    [Fact]
    public void Reminders_WaitWhileTheReadingIsNotCritical()
    {
        var reminders = new AlertReminders();
        reminders.Raised("a", Noon, notified: true);
        Assert.Empty(reminders.Due(Noon.AddHours(1), TimeSpan.FromMinutes(15), _ => false));
        Assert.Single(reminders.Due(Noon.AddHours(1), TimeSpan.FromMinutes(15), _ => true));
    }

    [Fact]
    public void Stopped_AfterAMinuteAwake_AndBackWithTheReadings()
    {
        var watch = new StoppedReadings();
        var now = Noon;
        Assert.False(watch.Update(false, now));
        var seconds = 0;
        while (!watch.Update(true, now += StoppedReadings.CheckEvery))
        {
            seconds += 5;
            Assert.True(seconds < 90);
        }

        Assert.InRange(seconds, 60, 65);
        Assert.True(watch.IsStopped);
        Assert.False(watch.Update(true, now += StoppedReadings.CheckEvery)); // said once
        Assert.True(watch.Update(false, now + StoppedReadings.CheckEvery));
        Assert.False(watch.IsStopped);
    }

    [Fact]
    public void Stopped_ANightAsleep_IsNotAMinuteWithoutReadings()
    {
        var watch = new StoppedReadings();
        watch.Update(false, Noon);
        Assert.False(watch.Update(true, Noon.AddHours(9)));
        Assert.False(watch.Update(true, Noon.AddHours(9).AddSeconds(5)));
        Assert.False(watch.Update(false, Noon.AddHours(9).AddSeconds(10)));
        Assert.False(watch.IsStopped);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(429, true)]
    [InlineData(503, true)]
    [InlineData(403, false)]
    [InlineData(404, false)]
    public void PhoneRetry_OnlyWhenItCanHelp(int? status, bool expected) => Assert.Equal(expected, PhoneRetry.IsWorthwhile(status));

    [Theory]
    [InlineData("CPU Package", true)]
    [InlineData("Core Max", true)]
    [InlineData("CCDs Max (Tdie)", true)]
    [InlineData("GPU Memory Junction", true)]
    [InlineData("Coolant Flow", true)]
    [InlineData("P-Core #1 Distance to TjMax", false)]
    [InlineData("Thermal Sensor Critical High Limit", false)]
    [InlineData("Thermal Sensor Low Limit", false)]
    [InlineData("Temperature Sensor Resolution", false)]
    [InlineData("Critical Temperature", false)]
    public void IsRealTemperature_LeavesOutLimitsAndHeadroom(string name, bool expected) =>
        Assert.Equal(expected, TemperatureNames.IsRealTemperature(name));

    [Theory]
    [InlineData(false, false, true)] // as always: sounds have their own switch
    [InlineData(false, true, true)]
    [InlineData(true, false, false)] // "Monitoring stopped" with every notification off stays silent
    [InlineData(true, true, true)]
    public void Sound_NewKindsOfAlertNeedNotificationsOn(bool isNewKind, bool notificationsOn, bool expected) =>
        Assert.Equal(expected, AlertSound.Allowed(isNewKind, notificationsOn));
}
