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

    [Theory]
    [InlineData(SensorKind.Temperature, true)]
    [InlineData(SensorKind.TemperatureDifference, true)]
    [InlineData(SensorKind.Fan, true)]
    [InlineData(SensorKind.Flow, true)]
    [InlineData(SensorKind.Voltage, false)]
    [InlineData(SensorKind.Level, false)]
    [InlineData(SensorKind.Load, false)]
    [InlineData(SensorKind.Other, false)]
    public void OnlyHeatFanAndPumpAlerts_DriveTheFanProfile(SensorKind kind, bool drives) =>
        Assert.Equal(drives, CoolingAlerts.DrivesFans(kind));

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
    public void Reminders_TwoAlerts_FirstRepeatOnTheirOwnTime_ThenTogether()
    {
        var reminders = new AlertReminders();
        reminders.Raised("a", Noon, notified: true);
        reminders.Raised("b", Noon.AddMinutes(5), notified: true);

        Assert.Equal(new[] { "15:a", "20:b", "75:a+b", "315:a+b", "555:a+b" }, Told(reminders, 0, 600, 15));
    }

    [Fact]
    public void Reminders_ANewAlert_NeitherDelayedNorMakingTheOldOneInsistent()
    {
        var reminders = new AlertReminders();
        reminders.Raised("old", Noon, notified: true);
        Assert.Equal(new[] { "15:old", "75:old" }, Told(reminders, 0, 310, 15));

        reminders.Raised("new", Noon.AddMinutes(310), notified: true); // 5 minutes before the old one's turn
        Assert.Equal(new[] { "315:old", "325:new", "385:new", "555:old", "625:new" }, Told(reminders, 311, 700, 15));
    }

    [Theory]
    [InlineData(15, "15 75 315 555")]
    [InlineData(1, "1 5 21 85 325 565")]
    [InlineData(90, "90 330 570")]
    [InlineData(240, "240 480")]
    [InlineData(300, "300 600")] // longer than 4 hours: the user's own interval
    public void Reminders_TheGapGrows_UpToFourHours(int minutes, string expected)
    {
        var reminders = new AlertReminders();
        reminders.Raised("a", Noon, notified: true);
        Assert.Equal(expected, string.Join(' ', Told(reminders, 0, 700, minutes).Select(t => t.Split(':')[0])));
    }

    [Fact]
    public void Reminders_StartOverWhenTheAlertComesBack()
    {
        var reminders = new AlertReminders();
        reminders.Raised("a", Noon, notified: true);
        Told(reminders, 0, 100, 15);
        reminders.Cleared("a");
        Assert.Empty(Told(reminders, 101, 400, 15));

        reminders.Raised("a", Noon.AddMinutes(400), notified: true);
        Assert.Equal(new[] { "415:a", "475:a" }, Told(reminders, 401, 500, 15));
    }

    [Fact]
    public void Reminders_VoltagesAreToldOnce_MonitoringStoppedDoesNotSlowDown()
    {
        var reminders = new AlertReminders();
        reminders.Raised("cmos", Noon, notified: true, AlertReminders.PaceFor(SensorKind.Voltage));
        reminders.Raised("night", Noon, notified: false, AlertReminders.PaceFor(SensorKind.Voltage));
        reminders.Raised("stopped", Noon, notified: true, ReminderPace.Steady);

        Assert.Equal(new[] { "1:night", "15:stopped", "30:stopped", "45:stopped", "60:stopped" }, Told(reminders, 1, 70, 15));
        Assert.Equal(ReminderPace.Slowing, AlertReminders.PaceFor(SensorKind.Temperature));
        Assert.Equal(ReminderPace.Slowing, AlertReminders.PaceFor(SensorKind.Fan));
    }

    [Fact]
    public void Reminders_LaptopBatteryChargeIsToldOnce_ItsOtherSensorsAreNot()
    {
        Assert.Equal(ReminderPace.Once, AlertReminders.PaceFor(SensorKind.Level, HardwareKind.Battery));
        Assert.Equal(ReminderPace.Once, AlertReminders.PaceFor(SensorKind.Voltage, HardwareKind.Battery));
        Assert.Equal(ReminderPace.Slowing, AlertReminders.PaceFor(SensorKind.Temperature, HardwareKind.Battery));
        Assert.Equal(ReminderPace.Slowing, AlertReminders.PaceFor(SensorKind.Power, HardwareKind.Battery));
    }

    [Fact]
    public void Reminders_AMissedPhoneMessage_IsSentAgainLater_UntilItGoesOut()
    {
        var reminders = new AlertReminders();
        reminders.Raised("cmos", Noon, notified: true, ReminderPace.Once);
        reminders.PhoneMissed("cmos", Noon.AddMinutes(2), wasRepeat: false);

        Assert.Empty(reminders.PhoneDue(Noon.AddMinutes(16), _ => true));
        Assert.Equal(new[] { ("cmos", false) }, reminders.PhoneDue(Noon.AddMinutes(17), _ => true));
        Assert.Empty(reminders.PhoneDue(Noon.AddHours(3), _ => true)); // went out this time

        // Missed again: again later. Not while the reading isn't critical, nor once silenced or cleared.
        reminders.PhoneMissed("cmos", Noon.AddHours(3), wasRepeat: false);
        Assert.Empty(reminders.PhoneDue(Noon.AddHours(4), _ => false));
        reminders.Silence("cmos");
        Assert.Empty(reminders.PhoneDue(Noon.AddHours(4), _ => true));
        reminders.Cleared("cmos");
        reminders.PhoneMissed("cmos", Noon.AddHours(4), wasRepeat: false);
        Assert.Empty(reminders.PhoneDue(Noon.AddHours(5), _ => true));
        Assert.Empty(reminders.Due(Noon.AddHours(5), TimeSpan.FromMinutes(15), _ => true));
    }

    [Fact]
    public void Reminders_AMissedPhoneMessage_RidesWithTheNextReminder()
    {
        var reminders = new AlertReminders();
        reminders.Raised("cpu", Noon, notified: true);
        reminders.PhoneMissed("cpu", Noon.AddMinutes(1), wasRepeat: false);

        // The missed first message: still a first message (urgent), not a reminder.
        Assert.Equal(new[] { ("cpu", false) }, reminders.Due(Noon.AddMinutes(15), TimeSpan.FromMinutes(15), _ => true));
        Assert.Empty(reminders.PhoneDue(Noon.AddMinutes(16), _ => true));

        reminders.PhoneMissed("cpu", Noon.AddMinutes(17), wasRepeat: true);
        Assert.Equal(new[] { ("cpu", true) }, reminders.PhoneDue(Noon.AddMinutes(32), _ => true));

        // A missed reminder rides with the next one as a reminder.
        reminders.PhoneMissed("cpu", Noon.AddMinutes(33), wasRepeat: true);
        Assert.Equal(new[] { ("cpu", true) }, reminders.Due(Noon.AddMinutes(75), TimeSpan.FromMinutes(15), _ => true));
    }

    [Fact]
    public void Reminders_HeldBackAlert_IsToldAtOnce_ThenFollowsItsOwnGaps()
    {
        var reminders = new AlertReminders();
        reminders.Raised("night", Noon, notified: false);
        Assert.Equal(new[] { "480:night", "495:night", "555:night" }, Told(reminders, 480, 600, 15));
    }

    [Fact]
    public void Reminders_Silenced_UntilItClears()
    {
        var reminders = new AlertReminders();
        reminders.Raised("a", Noon, notified: true);
        reminders.Raised("b", Noon, notified: true);
        reminders.Silence("a");
        Assert.Equal(new[] { "15:b" }, Told(reminders, 0, 30, 15));

        // Down to a warning and up again: not cleared yet.
        reminders.Eased("a");
        Assert.True(reminders.IsSilenced("a"));
        reminders.Raised("a", Noon.AddMinutes(30), notified: true);
        Assert.Equal(new[] { "75:b" }, Told(reminders, 31, 100, 15));

        reminders.Cleared("a");
        Assert.False(reminders.IsSilenced("a"));
        reminders.Raised("a", Noon.AddMinutes(100), notified: true);
        Assert.Equal(new[] { "115:a" }, Told(reminders, 101, 120, 15));
    }

    /// <summary>Asks every minute; "minute:alerts" for each notification.</summary>
    private static List<string> Told(AlertReminders reminders, int from, int to, int every)
    {
        var told = new List<string>();
        for (var minute = from; minute <= to; minute++)
        {
            var due = reminders.Due(Noon.AddMinutes(minute), TimeSpan.FromMinutes(every), _ => true);
            if (due.Count > 0)
            {
                told.Add($"{minute}:{string.Join('+', due.Select(d => d.Id).Order())}");
            }
        }

        return told;
    }

    [Fact]
    public void Reminders_AlertFromQuietHours_IsToldOnceAfterwards_EvenWithoutRepeats()
    {
        var reminders = new AlertReminders();
        reminders.Raised("night", Noon, notified: false);
        reminders.Raised("told", Noon, notified: true);

        Assert.Equal(new[] { ("night", false) }, reminders.Due(Noon.AddHours(5), TimeSpan.Zero, _ => true));
        Assert.Empty(reminders.Due(Noon.AddHours(9), TimeSpan.Zero, _ => true));
    }

    [Fact]
    public void Reminders_AlertFromQuietHours_IsToldAsNew_ThenAsReminders()
    {
        var reminders = new AlertReminders();
        reminders.Raised("night", Noon, notified: false);
        Assert.Equal(new[] { ("night", false) }, reminders.Due(Noon.AddHours(5), TimeSpan.FromMinutes(15), _ => true));
        Assert.Equal(new[] { ("night", true) }, reminders.Due(Noon.AddHours(5).AddMinutes(15), TimeSpan.FromMinutes(15), _ => true));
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

        Assert.InRange(seconds, 55, 60); // and 8 s before the readings count as stopped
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
