using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class AutomationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    private static AutomationInputs At(
        double seconds,
        string[]? processes = null,
        double? cpu = null,
        AlertLevel alert = AlertLevel.Normal,
        DateTimeOffset? baseTime = null,
        bool sensorData = true) =>
        new((baseTime ?? T0).AddSeconds(seconds),
            (processes ?? []).Select(ProcessNames.Normalize).ToHashSet(),
            id => id == "cpu" ? cpu : null,
            alert,
            sensorData);

    private static AutomationSettings GameRule(params AutomationRule[] extra) => new()
    {
        Enabled = true,
        CooldownSeconds = 30,
        Rules =
        [
            new AutomationRule { Id = "game", Trigger = TriggerKind.Process, Processes = ["Game.exe"], Profile = "Gaming" },
            .. extra,
        ],
    };

    [Fact]
    public void ProcessRule_SwitchesAndReturnsAfterCooldown()
    {
        var settings = GameRule();
        var engine = new AutomationEngine("Quiet");

        var start = engine.Evaluate(settings, At(0, ["game"]));
        Assert.True(start.ShouldSwitch);
        Assert.Equal("Gaming", start.Target);
        Assert.Equal("game", start.ActiveRuleId);
        engine.Switched("Gaming", T0);

        // Game closes 10 s later: cool-down holds the switch back.
        var early = engine.Evaluate(settings, At(10));
        Assert.False(early.ShouldSwitch);
        Assert.Equal("Quiet", early.Target);

        var later = engine.Evaluate(settings, At(31));
        Assert.True(later.ShouldSwitch);
        Assert.Equal("Quiet", later.Target);
    }

    [Fact]
    public void AlreadyOnTarget_DoesNotSwitch()
    {
        var engine = new AutomationEngine("Gaming");
        Assert.False(engine.Evaluate(GameRule(), At(0, ["GAME"])).ShouldSwitch);
    }

    [Fact]
    public void FirstActiveRule_Wins()
    {
        var settings = GameRule(new AutomationRule { Id = "night", Trigger = TriggerKind.TimeOfDay, From = "11:00", To = "13:00", Profile = "Night" });
        var engine = new AutomationEngine("Quiet");

        Assert.Equal("Gaming", engine.Evaluate(settings, At(0, ["game.exe"])).Target);
        Assert.Equal("Night", engine.Evaluate(settings, At(1)).Target);
    }

    [Fact]
    public void SensorRule_NeedsSustainedReading_BothWays()
    {
        var settings = new AutomationSettings
        {
            Enabled = true,
            CooldownSeconds = 0,
            Rules = [new AutomationRule { Id = "hot", Trigger = TriggerKind.SensorAbove, SensorId = "cpu", Threshold = 80, ForSeconds = 10, Profile = "Max" }],
        };
        var engine = new AutomationEngine("Quiet");

        Assert.False(engine.Evaluate(settings, At(0, cpu: 85)).ShouldSwitch);
        Assert.False(engine.Evaluate(settings, At(5, cpu: 70)).ShouldSwitch); // spike: timer resets
        Assert.False(engine.Evaluate(settings, At(6, cpu: 85)).ShouldSwitch);
        var on = engine.Evaluate(settings, At(16, cpu: 85));
        Assert.True(on.ShouldSwitch);
        Assert.Equal("Max", on.Target);
        engine.Switched("Max", T0.AddSeconds(16));

        Assert.Equal("Max", engine.Evaluate(settings, At(20, cpu: 70)).Target); // not yet off
        var off = engine.Evaluate(settings, At(30, cpu: 70));
        Assert.True(off.ShouldSwitch);
        Assert.Equal("Quiet", off.Target);
    }

    [Fact]
    public void SensorRule_KeepsItsStateWhileSensorDataIsUnavailable()
    {
        var settings = new AutomationSettings
        {
            Enabled = true,
            CooldownSeconds = 0,
            Rules = [new AutomationRule { Id = "hot", Trigger = TriggerKind.SensorAbove, SensorId = "cpu", Threshold = 80, ForSeconds = 10, Profile = "Max" }],
        };
        var engine = new AutomationEngine("Quiet");
        Assert.False(engine.Evaluate(settings, At(0, cpu: 85)).ShouldSwitch);
        Assert.True(engine.Evaluate(settings, At(10, cpu: 85)).ShouldSwitch);
        engine.Switched("Max", T0.AddSeconds(10));

        // Collector restart (or sleep): no readings for a minute. The rule stays on: no switch back to Quiet.
        for (var t = 11; t <= 70; t++)
        {
            var gap = engine.Evaluate(settings, At(t, sensorData: false));
            Assert.False(gap.ShouldSwitch);
            Assert.Equal("Max", gap.Target);
            Assert.Contains("hot", engine.ActiveRules);
        }

        // Readings are back and still hot: nothing changes.
        Assert.False(engine.Evaluate(settings, At(71, cpu: 85)).ShouldSwitch);

        // Cooled down: off only after ForSeconds of real readings.
        Assert.False(engine.Evaluate(settings, At(72, cpu: 70)).ShouldSwitch);
        Assert.Equal("Quiet", engine.Evaluate(settings, At(82, cpu: 70)).Target);
    }

    [Fact]
    public void SensorRule_OffStaysOffWhileSensorDataIsUnavailable_AndGapIsNotCountedAsHeld()
    {
        var settings = new AutomationSettings
        {
            Enabled = true,
            CooldownSeconds = 0,
            Rules = [new AutomationRule { Id = "hot", Trigger = TriggerKind.SensorAbove, SensorId = "cpu", Threshold = 80, ForSeconds = 10, Profile = "Max" }],
        };
        var engine = new AutomationEngine("Quiet");

        Assert.False(engine.Evaluate(settings, At(0, cpu: 85)).ShouldSwitch); // starts turning on
        Assert.False(engine.Evaluate(settings, At(5, sensorData: false)).ShouldSwitch); // gap: stays off
        Assert.Empty(engine.ActiveRules);

        // Back after the gap: ForSeconds starts over from the first real reading.
        Assert.False(engine.Evaluate(settings, At(20, cpu: 85)).ShouldSwitch);
        Assert.False(engine.Evaluate(settings, At(29, cpu: 85)).ShouldSwitch);
        Assert.True(engine.Evaluate(settings, At(30, cpu: 85)).ShouldSwitch);
    }

    [Fact]
    public void ProcessAndTimeRules_WorkWhileSensorDataIsUnavailable()
    {
        var settings = GameRule(new AutomationRule { Id = "night", Trigger = TriggerKind.TimeOfDay, From = "11:00", To = "13:00", Profile = "Night" });
        settings.CooldownSeconds = 0;
        var engine = new AutomationEngine("Quiet");

        var game = engine.Evaluate(settings, At(0, ["game.exe"], sensorData: false));
        Assert.True(game.ShouldSwitch);
        Assert.Equal("Gaming", game.Target);
        engine.Switched("Gaming", T0);

        var night = engine.Evaluate(settings, At(1, sensorData: false));
        Assert.True(night.ShouldSwitch);
        Assert.Equal("Night", night.Target);
    }

    [Fact]
    public void DefaultProfile_UsedWhenNothingMatches()
    {
        var settings = GameRule();
        settings.DefaultProfile = "Balanced";
        var engine = new AutomationEngine("Quiet");

        var status = engine.Evaluate(settings, At(0));
        Assert.True(status.ShouldSwitch);
        Assert.Equal("Balanced", status.Target);
    }

    [Fact]
    public void ManualSwitch_HoldsRules_ThenResumes()
    {
        var settings = GameRule();
        settings.HoldMinutes = 10;
        var engine = new AutomationEngine("Quiet");
        engine.ManualSwitch("Silent", T0, settings);

        var held = engine.Evaluate(settings, At(60, ["game"]));
        Assert.False(held.ShouldSwitch);
        Assert.True(held.IsHolding);

        var after = engine.Evaluate(settings, At(601, ["game"]));
        Assert.True(after.ShouldSwitch);
        Assert.Equal("Gaming", after.Target);
        engine.Switched("Gaming", T0.AddSeconds(601));

        // Game closes: back to the profile the user picked.
        Assert.Equal("Silent", engine.Evaluate(settings, At(700)).Target);
    }

    [Fact]
    public void Resume_EndsHold()
    {
        var settings = GameRule();
        settings.HoldMinutes = 0; // until resumed
        var engine = new AutomationEngine("Quiet");
        engine.ManualSwitch("Silent", T0, settings);

        Assert.True(engine.Evaluate(settings, At(10_000, ["game"])).IsHolding);
        engine.Resume();
        Assert.True(engine.Evaluate(settings, At(10_001, ["game"])).ShouldSwitch);
    }

    [Fact]
    public void Alert_OverridesHoldAndCooldown_AndReverts()
    {
        var settings = GameRule();
        settings.Alerts = new AlertActions { CriticalProfile = "Full", RevertOnClear = true };
        var engine = new AutomationEngine("Quiet");
        engine.ManualSwitch("Silent", T0, settings);

        var alert = engine.Evaluate(settings, At(1, alert: AlertLevel.Critical));
        Assert.True(alert.ShouldSwitch);
        Assert.Equal("Full", alert.Target);
        engine.Switched("Full", T0.AddSeconds(1));

        var cleared = engine.Evaluate(settings, At(2));
        Assert.True(cleared.ShouldSwitch);
        Assert.Equal("Silent", cleared.Target);
    }

    [Fact]
    public void Alert_WithoutRevert_StaysOnAlertProfile()
    {
        var settings = new AutomationSettings { Alerts = new AlertActions { WarningProfile = "Loud", RevertOnClear = false } };
        var engine = new AutomationEngine("Quiet");

        var alert = engine.Evaluate(settings, At(0, alert: AlertLevel.Critical)); // critical falls back to the warning profile
        Assert.Equal("Loud", alert.Target);
        engine.Switched("Loud", T0);

        Assert.False(engine.Evaluate(settings, At(100)).ShouldSwitch);
    }

    [Fact]
    public void RulesOff_StillRunsAlertActions_ButNotRules()
    {
        var settings = GameRule();
        settings.Enabled = false;
        settings.Alerts.CriticalProfile = "Full";
        var engine = new AutomationEngine("Quiet");

        Assert.False(engine.Evaluate(settings, At(0, ["game"])).ShouldSwitch);
        var alert = engine.Evaluate(settings, At(1, alert: AlertLevel.Critical));
        Assert.Equal((true, "Full"), (alert.ShouldSwitch, alert.Target));
    }

    [Fact]
    public void DisabledRule_IsIgnored()
    {
        var settings = GameRule();
        settings.Rules[0].Enabled = false;
        Assert.False(new AutomationEngine("Quiet").Evaluate(settings, At(0, ["game"])).ShouldSwitch);
    }

    [Fact]
    public void Alert_WithoutRevert_HoldsAgainstRulesAndDefault()
    {
        var settings = GameRule();
        settings.DefaultProfile = "Balanced";
        settings.Alerts = new AlertActions { CriticalProfile = "Full", RevertOnClear = false };
        var engine = new AutomationEngine("Balanced");

        engine.Switched("Full", T0);
        Assert.Equal("Full", engine.Evaluate(settings, At(0, alert: AlertLevel.Critical)).Target);

        var after = engine.Evaluate(settings, At(1, ["game"]));
        Assert.False(after.ShouldSwitch);
        Assert.True(after.IsHolding);
        Assert.Equal("Full", engine.Baseline);
    }

    [Fact]
    public void FailedSwitch_IsNotRetriedEverySecond_EvenForAlerts()
    {
        var settings = new AutomationSettings { CooldownSeconds = 10, Alerts = new AlertActions { CriticalProfile = "Full" } };
        var engine = new AutomationEngine("Quiet");

        Assert.True(engine.Evaluate(settings, At(0, alert: AlertLevel.Critical)).ShouldSwitch);
        engine.SwitchFailed("Full", T0, settings);

        Assert.False(engine.Evaluate(settings, At(1, alert: AlertLevel.Critical)).ShouldSwitch);
        Assert.False(engine.Evaluate(settings, At(29, alert: AlertLevel.Critical)).ShouldSwitch); // at least 30 s
        Assert.True(engine.Evaluate(settings, At(30, alert: AlertLevel.Critical)).ShouldSwitch);
    }

    [Fact]
    public void Restart_RestoresBaselineAndHold()
    {
        var settings = GameRule();
        var engine = new AutomationEngine("Gaming", baseline: "Quiet");

        var status = engine.Evaluate(settings, At(0));
        Assert.True(status.ShouldSwitch);
        Assert.Equal("Quiet", status.Target);

        var held = new AutomationEngine("Silent", "Silent", DateTimeOffset.MaxValue);
        Assert.True(held.Evaluate(settings, At(0, ["game"])).IsHolding);
    }

    [Fact]
    public void EditedSensorRule_StartsOver()
    {
        var rule = new AutomationRule { Id = "r", Trigger = TriggerKind.SensorAbove, SensorId = "cpu", Threshold = 80, ForSeconds = 5, Profile = "Max" };
        var settings = new AutomationSettings { Enabled = true, CooldownSeconds = 0, Rules = [rule] };
        var engine = new AutomationEngine("Quiet");
        engine.Evaluate(settings, At(0, cpu: 85));
        Assert.Equal("Max", engine.Evaluate(settings, At(5, cpu: 85)).Target);

        rule.Threshold = 90; // edited: 85 no longer counts
        Assert.Equal("Quiet", engine.Evaluate(settings, At(6, cpu: 85)).Target);
    }

    private static AutomationSettings SensorRule(TriggerKind trigger, string sensor, double threshold, string profile) => new()
    {
        Enabled = true,
        CooldownSeconds = 0,
        Rules = [new AutomationRule { Id = "r", Trigger = trigger, SensorId = sensor, Threshold = threshold, ForSeconds = 10, Profile = profile }],
    };

    /// <summary>Readings are coming, but <paramref name="value"/> may be missing.</summary>
    private static AutomationInputs Reading(double seconds, double? value) => new(T0.AddSeconds(seconds), new HashSet<string>(), _ => value, AlertLevel.Normal);

    /// <summary>Hot all the time, read every second to every eighth: a cooling rule comes after its ten seconds.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void ACoolingRule_TurnsOnInTime_HoweverSlowTheReads(int every)
    {
        var settings = SensorRule(TriggerKind.SensorAbove, "lhm:/cpu/0/temperature/0", 80, "Max");
        var engine = new AutomationEngine("Q");
        for (var second = 0; second <= 10; second++)
        {
            Assert.DoesNotContain("r", engine.ActiveRules);
            engine.Evaluate(settings, Reading(second, 90) with { IsRepeated = _ => second % every != 0 });
        }

        Assert.Contains("r", engine.ActiveRules);
    }

    /// <summary>A quiet rule doesn't wait for a late read either once the last reading was hot.</summary>
    [Fact]
    public void AQuietRule_EndsInTime_WhileAHotReadingIsRepeated()
    {
        var settings = SensorRule(TriggerKind.SensorBelow, "lhm:/cpu/0/temperature/0", 50, "Quiet");
        var engine = new AutomationEngine("Q");
        for (var second = 0; second <= 15; second++)
        {
            engine.Evaluate(settings, Reading(second, 45));
        }

        Assert.Contains("r", engine.ActiveRules);
        for (var second = 16; second <= 26; second++)
        {
            Assert.Contains("r", engine.ActiveRules);
            engine.Evaluate(settings, Reading(second, 90) with { IsRepeated = _ => second > 16 });
        }

        Assert.DoesNotContain("r", engine.ActiveRules);
    }

    /// <summary>One cool reading, then a stuck hardware read that shows it again: that must not lower the cooling.</summary>
    [Theory]
    [InlineData(TriggerKind.SensorAbove, 80, 85, 79, true)]
    [InlineData(TriggerKind.SensorBelow, 50, 60, 49, false)]
    public void ARepeatedReading_LeavesTheRule_AndItsSecondsStandStill(TriggerKind trigger, double limit, double before, double last, bool isOn)
    {
        var settings = SensorRule(trigger, "lhm:/cpu/0/temperature/0", limit, "P");
        var engine = new AutomationEngine("Q");
        var second = 0;
        void Run(double value, int times, bool isRepeated = false)
        {
            for (var i = 0; i < times; i++)
            {
                engine.Evaluate(settings, Reading(second++, value) with { IsRepeated = _ => isRepeated });
            }
        }

        Run(before, 15);
        Assert.Equal(isOn, engine.ActiveRules.Contains("r"));
        Run(last, 1);
        Run(last, 30, isRepeated: true);
        Assert.Equal(isOn, engine.ActiveRules.Contains("r"));
        Run(last, 9); // ten seconds of readings, the first one before the stall
        Assert.Equal(isOn, engine.ActiveRules.Contains("r"));
        Run(last, 1);
        Assert.Equal(!isOn, engine.ActiveRules.Contains("r"));
    }

    [Theory]
    [InlineData(TriggerKind.SensorAbove, "lhm:/cpu/0/temperature/0", 85)]
    [InlineData(TriggerKind.SensorBelow, "lhm:/lpc/x/fan/0", 60)]
    public void ACoolingRule_StaysOn_WhenItsSensorGoesMissing(TriggerKind trigger, string sensor, double value)
    {
        var settings = SensorRule(trigger, sensor, 80, "Max");
        var engine = new AutomationEngine("Quiet");
        engine.Evaluate(settings, Reading(0, value));
        Assert.Equal("Max", engine.Evaluate(settings, Reading(10, value)).Target);
        engine.Switched("Max", T0.AddSeconds(10));
        Assert.Empty(engine.RulesWithoutReading);

        for (var t = 11; t <= 1000; t++)
        {
            var gone = engine.Evaluate(settings, Reading(t, t % 2 == 0 ? null : double.NaN));
            Assert.Equal("Max", gone.Target);
            Assert.Equal(t >= 21, engine.RulesWithoutReading.Contains("r")); // a short gap is no news
            Assert.Equal(t >= 21, gone.Reason.Contains("no reading", StringComparison.Ordinal));
        }

        // Back, and fine again: off after ForSeconds of real readings.
        var fine = trigger == TriggerKind.SensorAbove ? 40 : 1500;
        Assert.Equal("Max", engine.Evaluate(settings, Reading(1001, fine)).Target);
        Assert.Empty(engine.RulesWithoutReading);
        Assert.Equal("Quiet", engine.Evaluate(settings, Reading(1011, fine)).Target);
    }

    [Fact]
    public void ACoolingRule_StillTurnsOn_WhenItsSensorGoesMissingWhileHot_ButNotFromCool()
    {
        var settings = SensorRule(TriggerKind.SensorAbove, "lhm:/cpu/0/temperature/0", 80, "Max");
        var hot = new AutomationEngine("Quiet");
        hot.Evaluate(settings, Reading(0, 85));
        Assert.Equal("Quiet", hot.Evaluate(settings, Reading(5, null)).Target);
        Assert.Equal("Max", hot.Evaluate(settings, Reading(10, null)).Target);

        var cool = new AutomationEngine("Quiet");
        cool.Evaluate(settings, Reading(0, 40));
        cool.Evaluate(settings, Reading(1, null));
        Assert.Equal("Quiet", cool.Evaluate(settings, Reading(500, null)).Target);
        Assert.Contains("r", cool.RulesWithoutReading); // not silently
    }

    [Fact]
    public void AQuietRule_Ends_WhenItsSensorGoesMissing()
    {
        var settings = SensorRule(TriggerKind.SensorBelow, "lhm:/cpu/0/temperature/0", 50, "Quiet");
        var engine = new AutomationEngine("Normal");
        engine.Evaluate(settings, Reading(0, 40));
        Assert.Equal("Quiet", engine.Evaluate(settings, Reading(10, 40)).Target);
        engine.Switched("Quiet", T0.AddSeconds(10));

        Assert.Equal("Quiet", engine.Evaluate(settings, Reading(11, null)).Target);
        Assert.Equal("Normal", engine.Evaluate(settings, Reading(21, null)).Target);
    }

    [Fact]
    public void AQuietRule_EndsInALongGap_ACoolingRuleDoesNot_AndSleepIsNoGap()
    {
        foreach (var (trigger, value, atTheEnd) in new[] { (TriggerKind.SensorBelow, 40, "Normal"), (TriggerKind.SensorAbove, 90, "Rule") })
        {
            var settings = SensorRule(trigger, "lhm:/cpu/0/temperature/0", 80, "Rule");
            var engine = new AutomationEngine("Normal");
            engine.Evaluate(settings, Reading(0, value));
            engine.Evaluate(settings, Reading(10, value));
            engine.Switched("Rule", T0.AddSeconds(10));

            Assert.Equal("Rule", engine.Evaluate(settings, Reading(11, null) with { SensorDataAvailable = false }).Target);
            Assert.Equal("Rule", engine.Evaluate(settings, Reading(9_000, null) with { SensorDataAvailable = false }).Target); // slept
            for (var t = 9_001; t < 9_130; t++)
            {
                engine.Evaluate(settings, Reading(t, null) with { SensorDataAvailable = false });
            }

            Assert.Equal(atTheEnd, engine.Evaluate(settings, Reading(9_130, null) with { SensorDataAvailable = false }).Target);
        }
    }

    [Fact]
    public void KindOf_WinsOverTheId()
    {
        var settings = SensorRule(TriggerKind.SensorBelow, "calc:1", 500, "Max");
        var engine = new AutomationEngine("Quiet");
        AutomationInputs At(double seconds, double? value) => Reading(seconds, value) with { KindOf = _ => SensorKind.Fan };
        engine.Evaluate(settings, At(0, 100));
        engine.Evaluate(settings, At(10, 100));
        engine.Evaluate(settings, At(11, null));
        Assert.Equal("Max", engine.Evaluate(settings, At(60, null)).Target);
    }

    [Fact]
    public void Restart_KeepsACoolingRuleOn_UntilReadingsShowItIsCool()
    {
        var settings = SensorRule(TriggerKind.SensorAbove, "lhm:/cpu/0/temperature/0", 80, "Max");
        var engine = new AutomationEngine("Max", baseline: "Quiet");
        Assert.False(engine.Evaluate(settings, Reading(0, null) with { SensorDataAvailable = false }).ShouldSwitch);
        Assert.False(engine.Evaluate(settings, Reading(5, 40)).ShouldSwitch);
        Assert.Equal("Quiet", engine.Evaluate(settings, Reading(15, 40)).Target);

        // The user's own profile: the rule wasn't on.
        var own = new AutomationEngine("Max", baseline: "Max");
        own.Evaluate(settings, Reading(0, null));
        Assert.Empty(own.ActiveRules);
    }

    [Fact]
    public void ReplacingTheSensorOfARuleThatIsOn_KeepsItOn_UntilReadingsShowItIsCool()
    {
        var settings = SensorRule(TriggerKind.SensorAbove, "lhm:/cpu/0/temperature/0", 80, "Max");
        var engine = new AutomationEngine("Quiet");
        engine.Evaluate(settings, Reading(0, 85));
        engine.Evaluate(settings, Reading(10, 85));
        engine.Switched("Max", T0.AddSeconds(10));

        settings.Rules[0].SensorId = "lhm:/cpu/0/temperature/1";
        Assert.False(engine.Evaluate(settings, Reading(11, 40)).ShouldSwitch);
        Assert.Equal("Quiet", engine.Evaluate(settings, Reading(21, 40)).Target);
    }

    /// <summary>An hour back, or a day ahead: what waits still takes as long as it should.</summary>
    [Theory]
    [InlineData(-3600)]
    [InlineData(86_400)]
    public void SettingTheClock_ChangesNoWait(double step)
    {
        var settings = SensorRule(TriggerKind.SensorAbove, "cpu", 80, "Max");
        settings.CooldownSeconds = 30;
        settings.HoldMinutes = 10;
        var engine = new AutomationEngine("Quiet");
        AutomationInputs At(double seconds, double cpu, AlertLevel alert = AlertLevel.Normal) =>
            new(T0.AddSeconds(seconds + (seconds > 5 ? step : 0)), new HashSet<string>(), _ => cpu, alert, Uptime: TimeSpan.FromSeconds(1000 + seconds));

        engine.Evaluate(settings, At(0, 85));
        engine.Switched("Quiet", T0); // starts the cool-down
        Assert.False(engine.Evaluate(settings, At(6, 85)).ShouldSwitch);
        Assert.False(engine.Evaluate(settings, At(29, 85)).ShouldSwitch); // the rule is on, the cool-down still runs
        Assert.True(engine.Evaluate(settings, At(30, 85)).ShouldSwitch);

        var held = new AutomationEngine("Quiet");
        held.Evaluate(settings, At(0, 40));
        held.ManualSwitch("Silent", T0, settings);
        Assert.True(held.Evaluate(settings, At(599, 85)).IsHolding);
        Assert.False(held.Evaluate(settings, At(601, 85)).IsHolding);

        settings.Alerts.CriticalProfile = "Full";
        var failed = new AutomationEngine("Quiet");
        failed.Evaluate(settings, At(0, 40, AlertLevel.Critical));
        failed.SwitchFailed("Full", T0, settings);
        Assert.False(failed.Evaluate(settings, At(29, 40, AlertLevel.Critical)).ShouldSwitch);
        Assert.True(failed.Evaluate(settings, At(30, 40, AlertLevel.Critical)).ShouldSwitch);
    }

    [Fact]
    public void ASavedPauseFromAClockAhead_LastsNoLongerThanAPause()
    {
        var settings = GameRule();
        settings.HoldMinutes = 10;
        var engine = new AutomationEngine("Silent", "Silent", T0.AddDays(300));
        Assert.True(engine.Evaluate(settings, At(0, ["game"])).IsHolding);
        Assert.False(engine.Evaluate(settings, At(601, ["game"])).IsHolding);
    }

    [Fact]
    public void AnAlertProfileThatNeverCame_IsNotTheOneToKeep()
    {
        var settings = new AutomationSettings { Alerts = new AlertActions { CriticalProfile = "Full", RevertOnClear = false } };
        var engine = new AutomationEngine("Quiet");
        Assert.True(engine.Evaluate(settings, At(0, alert: AlertLevel.Critical)).ShouldSwitch);
        engine.SwitchFailed("Full", T0, settings);

        var after = engine.Evaluate(settings, At(1));
        Assert.Equal("Quiet", engine.Baseline);
        Assert.False(after.IsHolding);
        Assert.False(engine.Evaluate(settings, At(100)).ShouldSwitch);
    }

    /// <summary>However late it ends, and whatever the user did meanwhile: no second try starts beside it.</summary>
    [Fact]
    public void ASwitchThatHangs_IsWaitedFor_AndALateAnswerCounts()
    {
        var settings = new AutomationSettings { Alerts = new AlertActions { CriticalProfile = "Full", RevertOnClear = false } };
        var engine = new AutomationEngine("Quiet");
        engine.Evaluate(settings, At(0, alert: AlertLevel.Critical));
        engine.SwitchStarted("Full");
        Assert.False(engine.Evaluate(settings, At(90, alert: AlertLevel.Critical)).ShouldSwitch);
        engine.ManualSwitch("Silent", T0.AddSeconds(91), settings); // picked in FanControl
        Assert.False(engine.Evaluate(settings, At(92, alert: AlertLevel.Critical)).ShouldSwitch);
        engine.Evaluate(settings, At(93)); // the alert is over
        engine.Switched("Full", T0.AddSeconds(100));
        engine.Evaluate(settings, At(101));
        Assert.Equal("Full", engine.Baseline);

        engine = new AutomationEngine("Quiet");
        engine.Evaluate(settings, At(0, alert: AlertLevel.Critical));
        engine.SwitchStarted("Full");
        engine.SwitchDropped(); // never tried
        Assert.True(engine.Evaluate(settings, At(1, alert: AlertLevel.Critical)).ShouldSwitch);
    }

    /// <summary>The clock is set between two checks, and a switch ends or the user picks before the next one.</summary>
    [Theory]
    [InlineData(-3600)]
    [InlineData(3600)]
    public void SettingTheClockJustBeforeSomethingIsNoted_CountsOnce(double step)
    {
        var settings = SensorRule(TriggerKind.SensorAbove, "cpu", 80, "Max");
        settings.HoldMinutes = 10;
        settings.CooldownSeconds = 30;
        settings.Rules[0].ForSeconds = 0;
        static TimeSpan Up(double seconds) => TimeSpan.FromSeconds(1000 + seconds);
        AutomationInputs After(double seconds) =>
            new(T0.AddSeconds(seconds + step), new HashSet<string>(), _ => 85, AlertLevel.Normal, Uptime: Up(seconds));
        AutomationEngine Started()
        {
            var engine = new AutomationEngine("Quiet");
            engine.Evaluate(settings, At(0, cpu: 40) with { Uptime = Up(0) });
            return engine;
        }

        var held = Started();
        held.ManualSwitch("Silent", T0.AddSeconds(1 + step), settings, Up(1));
        Assert.True(held.Evaluate(settings, After(599)).IsHolding);
        Assert.False(held.Evaluate(settings, After(602)).IsHolding);

        var paused = Started();
        paused.Pause(T0.AddSeconds(1 + step), settings, Up(1));
        Assert.True(paused.Evaluate(settings, After(599)).IsHolding);
        Assert.False(paused.Evaluate(settings, After(602)).IsHolding);

        var switched = Started();
        switched.Switched("Quiet", T0.AddSeconds(1 + step), Up(1));
        Assert.False(switched.Evaluate(settings, After(30)).ShouldSwitch);
        Assert.True(switched.Evaluate(settings, After(31)).ShouldSwitch);

        var failed = Started();
        failed.SwitchFailed("Max", T0.AddSeconds(1 + step), settings, Up(1));
        Assert.False(failed.Evaluate(settings, After(30)).ShouldSwitch);
        Assert.True(failed.Evaluate(settings, After(31)).ShouldSwitch);
    }

    [Fact]
    public void WhileASwitchIsOnItsWay_NothingElseIsAskedFor_AndALateAlertProfileIsStillKept()
    {
        var settings = new AutomationSettings { Alerts = new AlertActions { CriticalProfile = "Full", RevertOnClear = false } };
        var engine = new AutomationEngine("Quiet");
        Assert.True(engine.Evaluate(settings, At(0, alert: AlertLevel.Critical)).ShouldSwitch);
        engine.SwitchStarted("Full");
        Assert.False(engine.Evaluate(settings, At(1, alert: AlertLevel.Critical)).ShouldSwitch);
        Assert.False(engine.Evaluate(settings, At(2)).ShouldSwitch); // the alert ended first
        engine.Switched("Full", T0.AddSeconds(3));

        Assert.True(engine.Evaluate(settings, At(4)).IsHolding);
        Assert.Equal("Full", engine.Baseline);
    }

    [Theory]
    [InlineData("22:00", "07:00", "23:30", true)]
    [InlineData("22:00", "07:00", "06:59", true)]
    [InlineData("22:00", "07:00", "07:00", false)]
    [InlineData("22:00", "07:00", "12:00", false)]
    [InlineData("09:00", "17:00", "09:00", true)]
    [InlineData("09:00", "17:00", "17:00", false)]
    [InlineData("09:00", "09:00", "09:00", false)]
    [InlineData("bad", "17:00", "10:00", false)]
    public void TimeWindow_Contains(string from, string to, string now, bool expected) =>
        Assert.Equal(expected, TimeWindow.Contains(from, to, TimeOnly.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("22:30", "22:30")]
    [InlineData("7:05", "07:05")]
    [InlineData("10:30 PM", "22:30")]
    [InlineData(" 10:30pm ", "22:30")]
    [InlineData("10:30\u202FPM", "22:30")]
    [InlineData("12:15 AM", "00:15")]
    [InlineData("7 am", "07:00")]
    [InlineData("22:30 PM", null)]
    [InlineData("24:00", null)]
    [InlineData("half past", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TimeWindow_TakesBothClocks_AndSavesOneForm(string? typed, string? saved)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        Assert.Equal(saved is not null, TimeWindow.TryParse(typed, out var time, culture));
        if (saved is not null)
        {
            Assert.Equal(saved, TimeWindow.Saved(time));
        }
    }

    /// <summary>What is shown is read back when the rule is saved again: it must never become another time.</summary>
    [Fact]
    public void TimeWindow_ShowsATimeOnlyInAFormItCanReadBack()
    {
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("10:30 PM", TimeWindow.Shown("22:30", t => t.ToString("h:mm tt", english), english));
        Assert.Equal("22:30", TimeWindow.Shown("22:30", t => t.ToString("HH:mm", english), english));
        Assert.Equal("22:30", TimeWindow.Shown("22:30", t => t.ToString("h:mm ", english), english)); // no word for PM
        Assert.Equal("soon", TimeWindow.Shown("soon", t => t.ToString("h:mm tt", english), english));

        foreach (var culture in System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.SpecificCultures))
        {
            foreach (var pattern in new[] { "t", "h:mm tt", "HH:mm" })
            {
                var shown = TimeWindow.Shown("22:30", t => t.ToString(pattern, culture), culture);
                Assert.True(TimeWindow.TryParse(shown, out var back, culture) && back == new TimeOnly(22, 30), $"{culture.Name} {pattern}: {shown}");
            }
        }
    }

    [Theory]
    [InlineData("Game.exe", "GAME")]
    [InlineData(@"C:\Games\Cyberpunk2077.EXE", "CYBERPUNK2077")]
    [InlineData(" \"eldenring\" ", "ELDENRING")]
    public void ProcessNames_Normalize(string input, string expected) => Assert.Equal(expected, ProcessNames.Normalize(input));

    [Fact]
    public void ProcessNames_Split() =>
        Assert.Equal(new[] { "a.exe", "b", "c" }, ProcessNames.Split("a.exe, b;\nc,,A.exe"));
}
