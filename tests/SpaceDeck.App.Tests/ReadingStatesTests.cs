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
    public void ACore_GoesByTheProcessorsLimits()
    {
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
        ReadingStates.Attach(store);
        store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
        [
            new SensorInfo("cpu/t/0", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
            new SensorInfo("cpu/t/1", "cpu", "P-Core #1", SensorKind.Temperature, "°C", "lhm", null),
        ]));
        store.SensorsById["cpu/t/0"].Rule = new AlertRule { SensorId = "cpu/t/0", WarningAbove = 85, CriticalAbove = 95 };
        var core = store.SensorsById["cpu/t/1"];

        core.Update(96, 30, 96, 1000);
        Assert.Equal(BarState.Critical, ReadingStates.StateOf(core, ReadingStates.FactsOf(core)).State);
        core.Update(90, 30, 96, 2000);
        Assert.Equal(BarState.Warning, ReadingStates.StateOf(core, ReadingStates.FactsOf(core)).State);
        Assert.Null(core.Rule); // no alert of its own

        // A recording counts what the chosen look shows: the classic one colours a core from 80 and 90 °C.
        Assert.Equal(ValueLevel.Warning, RecordingService.LevelOf(core, newLook: true));
        Assert.Equal(ValueLevel.Critical, RecordingService.LevelOf(core, newLook: false));
        core.Update(82, 30, 96, 3000);
        Assert.Equal((ValueLevel.Normal, ValueLevel.Warning), (RecordingService.LevelOf(core, newLook: true), RecordingService.LevelOf(core, newLook: false)));

        // A new sensor list has new items: the limits come from those.
        store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
        [
            new SensorInfo("cpu/t/0", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
            new SensorInfo("cpu/t/1", "cpu", "P-Core #1", SensorKind.Temperature, "°C", "lhm", null),
        ]));
        Assert.Same(store.SensorsById["cpu/t/0"], ReadingStates.LimitsFrom(store.SensorsById["cpu/t/1"]));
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
        item.FindTimes();
        Assert.Equal(80_000, item.MaxAt?.ToUnixTimeMilliseconds());
        Assert.Null(item.MinAt);
    }
}
