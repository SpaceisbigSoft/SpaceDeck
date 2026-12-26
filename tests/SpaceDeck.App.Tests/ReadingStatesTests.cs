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
    public void TheWordsFullLoad_GoAtOnce_WhileTheColourWaits()
    {
        var load = Item("states/words", "GPU Core", SensorKind.Load, HardwareKind.Gpu);
        for (var s = 1; s <= 11; s++)
        {
            load.Update(99, 0, 100, s * 1000);
        }

        using var bar = new ReadingBar(load, null, new DisplayOptions());
        Assert.Equal((BarState.FullLoad, "Full load"), (bar.State, bar.StateText));
        load.Update(86, 0, 100, 12_000);
        Assert.Equal((BarState.FullLoad, "Full load"), (bar.State, bar.StateText));
        load.Update(67, 0, 100, 13_000);
        Assert.Equal((BarState.FullLoad, ""), (bar.State, bar.StateText));
    }

    [Fact]
    public void AShortPeakAboveTheHighestHeld_KeepsTheRowsWords()
    {
        PowerScale.Initialize(new AppSettings { PowerMaxWatts = { ["states/power"] = 172 }, PowerBusyWatts = { ["states/power"] = 172 } });
        try
        {
            var power = Item("states/power", "CPU Package", SensorKind.Power, HardwareKind.Cpu);
            power.Update(170, 0, 170, 1000);
            using var bar = new ReadingBar(power, null, new DisplayOptions());
            Assert.Equal("170 of 172 W", bar.RowText);
            power.Update(174, 0, 174, 2000);
            Assert.Equal("174 of 174 W", bar.RowText);
        }
        finally
        {
            PowerScale.Initialize(new AppSettings()); // nothing learned, as before
        }
    }

    [Fact]
    public void AReadingAtItsLimit_KeepsItsMarkEverywhere_UntilItIsClearlyBack()
    {
        var item = Item("states/hover", "GPU Core", SensorKind.Temperature, HardwareKind.Gpu);
        item.Rule = new AlertRule { SensorId = "states/hover", WarningAbove = 80, CriticalAbove = 90 };
        using var bar = new ReadingBar(item, null, new DisplayOptions());
        foreach (var (value, state) in new[] { (79.9f, BarState.Normal), (80, BarState.Warning), (79.9f, BarState.Warning), (90, BarState.Critical), (89.9f, BarState.Critical), (78, BarState.Normal) })
        {
            item.Update(value, 30, 90, 1000);
            Assert.Equal((state, state), (bar.State, ReadingStates.StateOf(item, ReadingStates.FactsOf(item)).State));
            Assert.Equal(state == BarState.Normal ? AlertLevel.Normal : state == BarState.Warning ? AlertLevel.Warning : AlertLevel.Critical,
                Controls.SensorCell.Describe(item, Controls.SensorPart.Name, default).Level);
        }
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
    public void Coolant_WarnsAt45_AndARyzenByItsModel()
    {
        var display = new DisplayOptions();
        SensorItem Of(string name, HardwareKind kind, string hardware) => new(new SensorInfo("states/" + name, "h", name, SensorKind.Temperature, "°C", "lhm", null), hardware, kind, display);
        var coolant = DefaultAlertRules.For(Of("Coolant", HardwareKind.Cooler, "Lian Li Galahad II LCD"));
        Assert.Equal((45, 50), (coolant?.WarningAbove, coolant?.CriticalAbove));
        var chip = DefaultAlertRules.For(Of("Core (Tctl/Tdie)", HardwareKind.Cpu, "AMD Ryzen 7 7800X3D"));
        Assert.Equal((88, 94), (chip?.WarningAbove, chip?.CriticalAbove));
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

    [Fact]
    public void PowerIsAtFullLoad_OnlyOnceItsMaximumWasLearnedUnderLoad_NeverWhileIdle()
    {
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var settings = new AppSettings();
        var store = new SensorStore(client, settings, new SensorCustomizationService());
        ReadingStates.Attach(store);
        PowerScale.Initialize(settings);
        store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo("card", "GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")],
        [
            new SensorInfo("card/power", "card", "GPU Package", SensorKind.Power, "W", "lhm", null),
            new SensorInfo("card/load", "card", "GPU Core", SensorKind.Load, "%", "lhm", null),
        ]));
        var power = store.SensorsById["card/power"];
        settings.PowerMaxWatts[power.Id] = 20; // all an idle card has shown so far
        void Run(float watts, float load, int from)
        {
            for (var s = from; s <= from + 11; s++)
            {
                power.Update(watts, 10, watts, s * 1000);
                store.SensorsById["card/load"].Update(load, 0, 100, s * 1000);
            }
        }

        Run(20, 3, 1);
        using (var idle = new ReadingBar(power, null, store.Display))
        {
            Assert.Equal(BarState.Normal, idle.State);
            Assert.DoesNotContain(" of ", idle.RowText, StringComparison.Ordinal);
        }

        settings.PowerMaxWatts[power.Id] = 200;
        settings.PowerBusyWatts[power.Id] = 200;
        Run(195, 99, 20);
        using var busy = new ReadingBar(power, null, store.Display); // from the history: nothing asked before
        Assert.Equal(BarState.FullLoad, busy.State);
        Assert.Contains(" of ", busy.RowText, StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryWithoutATotal_IsAddedUpFromTheSameReading()
    {
        using var client = new CollectorClient("SpaceDeck.App.Tests.None");
        var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
        ReadingStates.Attach(store);
        store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo("ram", "Total Memory", HardwareKind.Memory, null, "lhm")],
        [
            new SensorInfo("ram/used", "ram", "Memory Used", SensorKind.Data, "GB", "lhm", null),
            new SensorInfo("ram/free", "ram", "Memory Available", SensorKind.Data, "GB", "lhm", null),
        ]));
        var used = store.SensorsById["ram/used"];
        used.Update(8, 8, 8, 1000);
        store.SensorsById["ram/free"].Update(24, 24, 24, 1000);
        using var bar = new ReadingBar(used, null, store.Display);
        used.Update(16, 8, 16, 2000); // its own reading comes first
        store.SensorsById["ram/free"].Update(16, 16, 24, 2000);
        Assert.Equal((32, 0.5), (bar.Maximum, bar.Position));

        // Stopped: the bar is empty, but its scale and limit stay.
        used.Blank();
        store.SensorsById["ram/free"].Blank();
        Assert.Equal((true, 32, double.NaN, 0.8), (bar.HasRuler, bar.Maximum, bar.Position, Math.Round(bar.Mark, 6)));
    }
}
