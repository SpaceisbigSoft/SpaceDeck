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
        Assert.Equal(BarState.Normal, State(Cpu with { Rule = new AlertRule { WarningAbove = 86 } }, 85));
        Assert.Equal(BarState.Normal, State(Cpu with { TileWarning = 85.5 }, 85));
        Assert.Equal(BarState.Warning, State(Cpu, 84));
        Assert.Equal(BarState.Normal, State(Cpu with { Rule = new AlertRule { WarningAbove = 85, Enabled = false } }, 84));
    }

    [Fact]
    public void WhatNobodyAskedFor_IsFollowedToo()
    {
        State(Cpu, 90);
        _memory.Observe(_ => 60); // no place showed it meanwhile
        Assert.Equal(BarState.Normal, State(Cpu, 84));

        State(Cpu, 90);
        _memory.Observe(_ => null);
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
        Assert.Equal([BarState.Warning, BarState.Warning, BarState.Normal, BarState.Warning], States(rail, 11.8, 11.85, 12, 12.2));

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
        Assert.True(Assert.Single(new ClosestToLimit().Update([new LimitReading(facts, "cpu", 84)], 0)).IsPast);
        var display = PumpDisplayModel.Of(new PumpDisplayReading(facts, 84, 90), null, null, null, culture: CultureInfo.InvariantCulture)!;
        Assert.Equal((PumpDisplayState.Warning, "Warns at 85 °C"), (display.Main.State, display.Alert?.Text)); // the words with the mark
    }
}
