using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Tests;

public class ReadingStatesTests
{
    private static SensorItem Item(string id, string name, SensorKind kind, HardwareKind hardware) =>
        new(new SensorInfo(id, "hw", name, kind, "", "lhm", null), "Hardware", hardware, new DisplayOptions());

    [Fact]
    public void ALoadThatWasFullForAWhile_IsBlueAtOnce()
    {
        var load = Item("states/load", "GPU Core", SensorKind.Load, HardwareKind.Gpu);
        for (var s = 1; s <= 11; s++)
        {
            load.Update(99, 0, 100, s * 1000);
        }

        Assert.Equal(BarState.FullLoad, ReadingStates.StateOf(load, ReadingStates.FactsOf(load)).State);
    }

    [Fact]
    public void ATemperatureWithoutARule_WarnsOnlyInTheClassicLook()
    {
        var core = Item("states/core", "P-Core #1", SensorKind.Temperature, HardwareKind.Cpu);
        core.Update(92, 30, 92, 1000);
        Assert.Equal(ValueLevel.Critical, core.Level);
        Assert.Equal(BarState.Normal, ReadingStates.StateOf(core, ReadingStates.FactsOf(core)).State);
    }

    [Fact]
    public void AMemoryStick_GetsItsOwnLimitsOr55And85()
    {
        var stick = Item("states/dimm", "DIMM #1", SensorKind.Temperature, HardwareKind.Memory);
        Assert.Equal((55, 85), Limits(DefaultAlertRules.For(stick)));
        stick.StickLimits = (60, 90);
        Assert.Equal((60, 90), Limits(DefaultAlertRules.For(stick)));
        Assert.Null(DefaultAlertRules.For(Item("states/limit", "Thermal Sensor High Limit", SensorKind.Temperature, HardwareKind.Memory)));

        static (double?, double?) Limits(AlertRule? rule) => (rule?.WarningAbove, rule?.CriticalAbove);
    }

    [Fact]
    public void PeakTimes_ComeFromTheHistoryWhenTheAppStartsLater()
    {
        var item = Item("states/peak", "CPU Package", SensorKind.Temperature, HardwareKind.Cpu);
        item.Update(45, 30, 71, 100_000);
        Assert.Null(item.MaxAt);
        item.History.Backfill([80_000, 90_000, 100_000], [71, 40, 45]);
        item.FindExtremeTimes();
        Assert.Equal(80_000, item.MaxAt?.ToUnixTimeMilliseconds());
        Assert.Null(item.MinAt);
    }
}
