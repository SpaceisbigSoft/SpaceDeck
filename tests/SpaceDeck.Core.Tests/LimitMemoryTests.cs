using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

public sealed class LimitMemoryTests
{
    private static readonly ReadingFacts Cpu = new("cpu", SensorKind.Temperature, HardwareKind.Cpu, "CPU Package")
    {
        Rule = new AlertRule { SensorId = "cpu", WarningAbove = 85, CriticalAbove = 95 },
    };

    private readonly LimitMemory _memory = new();

    /// <summary>As the app does it: the memory's answer goes into the facts, and every place decides from those.</summary>
    private BarState State(ReadingFacts facts, double? value) =>
        ReadingRules.Decide(facts with { Held = _memory.LevelOf(facts, value) }, value, isFullLoad: false).State;

    private List<BarState> States(ReadingFacts facts, params double[] values) => [.. values.Select(v => State(facts, v))];

    [Fact]
    public void AReadingAtItsLimit_KeepsItsMark_UntilItIsClearlyBack()
    {
        var (calm, warns, critical) = (BarState.Normal, BarState.Warning, BarState.Critical);
        Assert.Equal([calm, warns, warns, warns, warns, calm, calm, warns], States(Cpu, 84.9, 85, 84.9, 85, 83.3, 83.2, 84.9, 85)); // 85 less 2 %
        Assert.Equal([critical, critical, critical, warns, warns, critical, calm], States(Cpu, 95, 94.9, 93.1, 93, 94.9, 95, 60));
    }

    [Fact]
    public void AskingTwice_ChangesNothing_AndAMissedReadingNeither()
    {
        Assert.Equal([BarState.Warning, BarState.Warning, BarState.Warning], States(Cpu, 85, 84, 84));
        Assert.Equal(BarState.Normal, State(Cpu, null)); // nothing to mark
        Assert.Equal(BarState.Warning, State(Cpu, 84));
    }

    [Fact]
    public void AnotherLimit_StartsOver_AndEachTilesOwnIsKeptApart()
    {
        Assert.Equal(BarState.Warning, State(Cpu, 85));
        Assert.Equal(BarState.Normal, State(Cpu with { TileWarning = 85.5 }, 85));
        Assert.Equal(BarState.Warning, State(Cpu, 84));
        Assert.Equal(BarState.Normal, State(Cpu with { Rule = new AlertRule { WarningAbove = 86 } }, 85));
        Assert.Equal(BarState.Normal, State(Cpu with { Rule = new AlertRule { WarningAbove = 85, Enabled = false } }, 84));
    }

    /// <summary>Asked several hundred times with every update: a query here made a third of all the garbage while nothing happens.</summary>
    [Fact]
    public void ACalmReading_MakesHardlyAnyGarbage()
    {
        const int times = 1000;
        State(Cpu with { Id = "other" }, 90); // one is past its limit
        _memory.LevelOf(Cpu, 60);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < times; i++)
        {
            _memory.LevelOf(Cpu, 60);
        }

        Assert.InRange((GC.GetAllocatedBytesForCurrentThread() - before) / times, 0, 100); // bytes; it was over 300
        Assert.Equal(BarState.Warning, State(Cpu with { Id = "other" }, 84)); // and the other one is remembered
    }

    [Fact]
    public void WhatNobodyAskedFor_IsFollowedToo()
    {
        State(Cpu, 90);
        _memory.Observe(_ => 60, 1000); // no place showed it meanwhile
        Assert.Equal(BarState.Normal, State(Cpu, 84));

        State(Cpu, 90);
        _memory.Observe(_ => null, 2000);
        Assert.Equal(BarState.Warning, State(Cpu, 84));
        _memory.Forget(id => id != "cpu");
        Assert.Equal(BarState.Warning, State(Cpu, 84));
        _memory.Forget();
        Assert.Equal(BarState.Normal, State(Cpu, 84));
    }

    /// <summary>The total is the sum of two readings and never quite the same.</summary>
    [Fact]
    public void UsedMemoryInGigabytes_IsRememberedByItsPercentages()
    {
        ReadingFacts Ram(double total) => new("ram", SensorKind.Data, HardwareKind.Memory, "Memory Used") { Maximum = total, MaximumIsReal = true };
        Assert.Equal(BarState.Warning, State(Ram(32), 25.6));
        Assert.Equal(BarState.Warning, State(Ram(32.01), 25.5));
        Assert.Equal(BarState.Normal, State(Ram(32.01), 25));
    }

    [Fact]
    public void LowerLimits_WorkTheSameWay()
    {
        var pump = new ReadingFacts("pump", SensorKind.Fan, HardwareKind.Cooler, "Pump") { Rule = new AlertRule { CriticalBelow = 1000 } };
        Assert.Equal([BarState.Normal, BarState.Critical, BarState.Critical, BarState.Normal, BarState.Normal], States(pump, 1010, 1000, 1010, 1021, 1010));
    }

    /// <summary>With 2 % on each side the margins met in the middle, and nothing in between counted as back: also not for an alert.</summary>
    [Fact]
    public void LimitsCloseTogether_LeaveRoomForBeingBack()
    {
        var rule = new AlertRule { WarningBelow = 11.8, WarningAbove = 12.2 };
        var rail = new ReadingFacts("rail", SensorKind.Voltage, HardwareKind.SuperIo, "+12V") { Nominal = 12, Rule = rule };
        Assert.Equal([BarState.Warning, BarState.Warning, BarState.Normal, BarState.Warning], States(rail, 11.8, 11.83, 11.85, 12.2));

        var alert = new AlertTracker("rail");
        for (var i = 0; i < 3; i++)
        {
            alert.Update(rule, 11.8, i);
        }

        Assert.Equal(AlertLevel.Warning, alert.Level);
        for (var i = 3; i < 8; i++)
        {
            alert.Update(rule, 12, i);
        }

        Assert.Equal(AlertLevel.Normal, alert.Level);
    }

    /// <summary>The status line, the closest to limit and the cooler displays go by the same facts as the marks.</summary>
    [Fact]
    public void EveryPlace_SaysTheSame()
    {
        State(Cpu, 85);
        var facts = Cpu with { Held = _memory.LevelOf(Cpu, 84) };
        Assert.Equal(AlertLevel.Warning, LimitWatch.LevelOf(new ShownReading(facts, "cpu", 84)));
        Assert.Equal(BarState.Warning, Assert.Single(new ClosestToLimit().Update([new LimitReading(facts, "cpu", 84)], 0)).State);
        Assert.False(Assert.Single(new ClosestToLimit().Update([new LimitReading(facts, "cpu", 84)], 0)).IsPast); // but the words go by the reading
        var display = PumpDisplayModel.Of(new PumpDisplayReading(facts, 84, 90), null, null, null, culture: CultureInfo.InvariantCulture)!;
        Assert.Equal((PumpDisplayState.Warning, "Warns at 85 °C"), (display.Main.State, display.Alert?.Text)); // the words with the mark
    }

    private long _nowMs;

    /// <summary>One update of the app: every place asks, then the memory follows.</summary>
    private AlertLevel Read(ReadingFacts facts, double? value, int afterSeconds = 1)
    {
        _memory.LevelOf(facts, value);
        _memory.Observe(_ => value, _nowMs += afterSeconds * 1000L);
        return _memory.LevelOf(facts, value);
    }

    [Theory]
    [InlineData(85, 84, AlertLevel.Warning, AlertLevel.Normal)]
    [InlineData(95, 93.5, AlertLevel.Critical, AlertLevel.Warning)]
    public void ATouchOfALimit_MarksForTenSeconds(double touch, double after, AlertLevel marked, AlertLevel then)
    {
        Read(Cpu, 80);
        Assert.Equal(marked, Read(Cpu, touch));
        for (var i = 1; i < 10; i++)
        {
            Assert.Equal(marked, Read(Cpu, after));
        }

        _memory.LevelOf(Cpu, after);
        Assert.Equal(["cpu"], _memory.Observe(_ => after, _nowMs += 1000)); // the reading is the same: the places must be told
        Assert.Equal(then, _memory.LevelOf(Cpu, after));
        Assert.Equal(then, Read(Cpu, after));
    }

    /// <summary>The last value stands on screen while a read is late: past the limit it is marked, but the ten seconds go on.</summary>
    [Fact]
    public void ARepeatedValue_DoesNotStartTheTimeOver()
    {
        Read(Cpu, 85);
        for (var i = 0; i < 12; i++)
        {
            Assert.Empty(_memory.Observe(_ => 85, _nowMs += 1000, _ => true));
            Assert.Equal(AlertLevel.Warning, _memory.LevelOf(Cpu, 85));
        }

        Assert.Equal(AlertLevel.Normal, Read(Cpu, 84));
    }

    [Fact]
    public void AReadingThatKeepsTouchingItsLimit_KeepsItsMark()
    {
        for (var i = 0; i < 60; i++)
        {
            Assert.Equal(AlertLevel.Warning, Read(Cpu, i % 5 == 0 ? 85 : 84.5));
        }
    }

    [Fact]
    public void AfterALongSilence_ItStartsOver()
    {
        Read(Cpu, 86);
        Assert.Equal(AlertLevel.Normal, Read(Cpu, 84, afterSeconds: 31)); // sleep
        Read(Cpu, 86);
        Read(Cpu, null, 20);
        Assert.Equal(AlertLevel.Normal, Read(Cpu, null, 11));
        Assert.Equal(AlertLevel.Normal, Read(Cpu, 84));
        Read(Cpu, 86);
        Assert.Equal(AlertLevel.Warning, Read(Cpu, 86, 31)); // still past it
    }

    /// <summary>A core borrows the processor's rule: the same facts with another id.</summary>
    [Theory]
    [InlineData("CPU Package")]
    [InlineData("P-Core #1")]
    public void ARuleSwitchedOffAndOn_OrChangedAndBack_StartsOver(string name)
    {
        var facts = Cpu with { Id = name, Name = name };
        Read(facts, 86);
        Read(facts with { Rule = new AlertRule { WarningAbove = 85, CriticalAbove = 95, Enabled = false } }, 84);
        Assert.Equal(AlertLevel.Normal, Read(facts, 84));

        Read(facts, 86);
        Read(facts with { Rule = new AlertRule { WarningAbove = 88, CriticalAbove = 95 } }, 84);
        Assert.Equal(AlertLevel.Normal, Read(facts, 84));

        Read(facts, 86);
        Read(facts with { TileWarning = 90 }, 84); // a tile's own limit says nothing about the rule
        Assert.Equal(AlertLevel.Warning, Read(facts, 84));
    }

    /// <summary>2 % of 11.4 V is more than a third of what lies between 12 V and the limit: 11.60 V was "past it".</summary>
    [Fact]
    public void ARail_IsBackAFifthOfTheWayToItsNominalValue()
    {
        var twelve = new ReadingFacts("+12V", SensorKind.Voltage, HardwareKind.SuperIo, "+12V") { Nominal = 12 };
        Assert.Equal([BarState.Warning, BarState.Warning, BarState.Normal], States(twelve, 11.39, 11.51, 11.53));
        var lowOnly = twelve with { Rule = new AlertRule { WarningBelow = 11.4 } };
        Assert.Equal([BarState.Warning, BarState.Warning, BarState.Normal], States(lowOnly, 11.39, 11.51, 11.53));
        var battery = twelve with { Id = "battery", Nominal = 3 };
        Assert.Equal([BarState.Warning, BarState.Warning, BarState.Normal], States(battery, 2.8, 2.83, 2.85));
    }

    // ---- The status line beside the marks ------------------------------------------------------------------------------

    private readonly LimitWatch _watch = new();

    private StatusReport Look(double value)
    {
        Read(Cpu, value);
        var now = new DateTime(2026, 12, 26, 21, 0, 0).AddMilliseconds(_nowMs);
        var past = _watch.Update([new(Cpu with { Held = _memory.LevelOf(Cpu, value) }, "cpu", value)], [], now, _ => new("CPU package", SensorKind.Temperature, value));
        return StatusPicker.Pick(new StatusInput
        {
            Now = now,
            Time = t => t.ToString("HH:mm", CultureInfo.InvariantCulture),
            Culture = CultureInfo.InvariantCulture,
            HasReadings = true,
            IsConnected = true,
            Sensors = [new("cpu", "cpu", "", HardwareKind.Cpu, SensorKind.Temperature, "CPU Package", "CPU package", (float)value, false, null, true)],
            Alerts = past,
            HasUncountedMarks = _watch.HasUncounted,
            HasFreshMarks = _watch.HasUncountedNow,
        });
    }

    /// <summary>84, once 85, then 84 for good was "1 warning" for hours, and once 95 then 93.5 stayed critical.</summary>
    [Fact]
    public void ATouchOfALimit_IsNeverCounted()
    {
        Look(84);
        Look(85);
        for (var i = 0; i < 100; i++)
        {
            Assert.Null(Look(84).Badge);
        }

        Assert.Equal("All within limits", Look(84).Header.Text);

        Look(95);
        for (var i = 0; i < 100; i++)
        {
            Assert.NotEqual(AlertLevel.Critical, Look(93.5).Badge?.Level);
        }

        Assert.Equal("1 warning", Look(93.5).Header.Text); // that it really is
    }

    /// <summary>At its limit all the time: the mark stands, so the top counts it too, without a word that comes and goes.</summary>
    [Fact]
    public void AReadingHoveringAtItsLimit_IsCountedOnce_AndStays()
    {
        Look(80);
        for (var i = 0; i < 6; i++)
        {
            Look(i % 2 == 0 ? 85 : 84.6);
        }

        for (var i = 0; i < 60; i++)
        {
            var report = Look(i % 2 == 0 ? 85 : 84.6);
            Assert.Equal("1 warning", report.Header.Text);
            Assert.StartsWith("CPU package is 85 °C, warns at 85", report.Line.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WhatIsJustBack_IsSaidToBe_AndThenNoLongerCounted()
    {
        for (var i = 0; i < 5; i++)
        {
            Look(87);
        }

        Look(84);
        Look(84);
        Assert.StartsWith("CPU package is back at 84 °C, warns at 85", Look(84).Line.Text, StringComparison.Ordinal);
        for (var i = 0; i < 15; i++)
        {
            Look(84);
        }

        Assert.Null(Look(84).Badge);
    }
}
