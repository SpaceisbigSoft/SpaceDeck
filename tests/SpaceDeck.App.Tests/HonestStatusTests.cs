using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>Says only what is known: replacements, coolant, stopped readings and the names of memory sticks.</summary>
public sealed class HonestStatusTests : IDisposable
{
    private const string MissingCard = "lhm:/gpu-nvidia/0/temperature/0";
    private const string Cpu = "lhm:/intelcpu/0/temperature/0";
    private const string NewCard = "lhm:/gpu-amd/0/temperature/0";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;

    public HonestStatusTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static SensorItem Item(string name, HardwareKind hardware = HardwareKind.Cooler, SensorKind kind = SensorKind.Temperature) =>
        new(new SensorInfo("x:/" + name, "x:/h", name, kind, "", "x", null), "Hardware", hardware, new DisplayOptions());

    private static SensorInfo Temperature(string id, string hardware, string name) => new(id, hardware, name, SensorKind.Temperature, "°C", "lhm", null);

    private static SensorStore Store(AppSettings settings, SensorCustomizationService customizations, params SensorInfo[] sensors)
    {
        var store = new SensorStore(new CollectorClient("SpaceDeck.App.Tests.None"), settings, customizations);
        store.ApplyCatalog(new SensorCatalog(1,
            [
                new HardwareInfo("lhm:/intelcpu/0", "Core i9", HardwareKind.Cpu, null, "lhm"),
                new HardwareInfo("lhm:/gpu-amd/0", "RX 7800 XT", HardwareKind.Gpu, null, "lhm"),
                new HardwareInfo("lhm:/memory/dimm/1", "Stick (#1)", HardwareKind.Memory, null, "lhm"),
                new HardwareInfo("lhm:/memory/dimm/3", "Stick (#3)", HardwareKind.Memory, null, "lhm"),
            ],
            sensors));
        return store;
    }

    [Theory]
    [InlineData(Cpu, false)]
    [InlineData(NewCard, true)]
    public void Relink_TakesLimitsAndNameAlong_OnlyToTheSameKindOfHardware(string replacement, bool goesAlong) => WpfApp.Run(() =>
    {
        var settings = new AppSettings();
        settings.AlertRules.Add(new AlertRule { SensorId = MissingCard, WarningAbove = 95 });
        settings.HistorySensors.Add(MissingCard);
        var customizations = new SensorCustomizationService();
        customizations.Set(MissingCard, new SensorOverride { Name = "My card" });
        var store = Store(settings, customizations, Temperature(Cpu, "lhm:/intelcpu/0", "CPU Package"), Temperature(NewCard, "lhm:/gpu-amd/0", "GPU Core"));

        new SensorLinker(customizations, settings).Relink(MissingCard, store.SensorsById[replacement]);

        var kept = goesAlong ? replacement : MissingCard;
        Assert.Equal(kept, Assert.Single(settings.AlertRules, r => r.WarningAbove == 95).SensorId);
        Assert.Equal("My card", customizations.Get(kept)?.Name);
        Assert.Contains(replacement, settings.HistorySensors);
        Assert.DoesNotContain(MissingCard, settings.HistorySensors);
    });

    [Theory]
    [InlineData(NewCard, true)]
    [InlineData("lhm:/gpu-amd/0/fan/0", false)]
    public void Relink_ChangesRulesAndCalculations_OnlyToTheSameKindOfReading(string replacement, bool goesAlong) => WpfApp.Run(() =>
    {
        var settings = new AppSettings();
        settings.Automation.Rules.Add(new Core.Automation.AutomationRule { SensorId = MissingCard, Threshold = 80 });
        settings.CalculatedSensors.Add(new Core.Calculated.CalculatedSensor { Id = "x", Inputs = [Cpu, MissingCard] });
        settings.HistorySensors.Add(MissingCard);
        var customizations = new SensorCustomizationService();
        customizations.RecordKnown([new SensorItem(Temperature(MissingCard, "lhm:/gpu-nvidia/0", "GPU Core"), "RTX 3060 Ti", HardwareKind.Gpu, new DisplayOptions())]);
        var store = Store(settings, customizations, Temperature(NewCard, "lhm:/gpu-amd/0", "GPU Core"),
            new SensorInfo("lhm:/gpu-amd/0/fan/0", "lhm:/gpu-amd/0", "GPU Fan", SensorKind.Fan, "RPM", "lhm", null));

        new SensorLinker(customizations, settings).Relink(MissingCard, store.SensorsById[replacement]);

        var expected = goesAlong ? replacement : MissingCard;
        Assert.Equal(expected, settings.Automation.Rules[0].SensorId);
        Assert.Equal([Cpu, expected], settings.CalculatedSensors[0].Inputs);
        Assert.Equal([replacement], settings.HistorySensors); // a chart may show anything
    });

    [Fact]
    public void Relink_NeverMakesATotalCountASensorTwice() => WpfApp.Run(() =>
    {
        var settings = new AppSettings();
        settings.CalculatedSensors.Add(new Core.Calculated.CalculatedSensor { Id = "x", Inputs = [NewCard, MissingCard], Kind = SensorKind.Temperature });
        settings.CalculatedSensors.Add(new Core.Calculated.CalculatedSensor { Id = "y", Inputs = [Cpu, MissingCard], Kind = SensorKind.Temperature });
        var customizations = new SensorCustomizationService();
        var store = Store(settings, customizations, Temperature(Cpu, "lhm:/intelcpu/0", "CPU Package"), Temperature(NewCard, "lhm:/gpu-amd/0", "GPU Core"));
        var linker = new SensorLinker(customizations, settings);

        linker.Relink(MissingCard, store.SensorsById["calc:x"]);
        Assert.Equal([Cpu, MissingCard], settings.CalculatedSensors[1].Inputs); // no calculated input: it could count itself
        linker.Relink(MissingCard, store.SensorsById[NewCard]);
        Assert.Equal([NewCard, MissingCard], settings.CalculatedSensors[0].Inputs);
        Assert.Equal([Cpu, NewCard], settings.CalculatedSensors[1].Inputs);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReplaceWindow_ListsOtherHardwareApart(bool newLook) => WpfApp.Run(newLook, () =>
    {
        var store = Store(new AppSettings(), new SensorCustomizationService(), Temperature(Cpu, "lhm:/intelcpu/0", "CPU Package"));
        var model = new RelinkViewModel(store, MissingCard);
        Assert.False(model.HasSuggestions);
        Assert.Equal(Cpu, Assert.Single(model.Others).Id);
        Assert.True(model.ShowsOthers);
        Assert.Equal("Search all sensors", model.SearchHeading);

        using var errors = new BindingErrors();
        var window = new RelinkWindow(model) { Left = -10000, Top = -10000, ShowActivated = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
        window.Show();
        WpfApp.Settle();
        window.Close();
        errors.AssertNone();

        model.SearchText = "package";
        Assert.False(model.ShowsOthers);
        Assert.Single(model.SearchResults);
    });

    [Fact]
    public void Coolant_IsNeverJustAnyTemperatureOfTheCooler() => WpfApp.Run(true, () =>
    {
        Assert.Null(Sections.Coolant([Item("Pump Motor"), Item("Temperature")]));
        Assert.Null(Sections.Coolant([Item("Water", HardwareKind.SuperIo)]));
        Assert.Equal("Liquid", Sections.Coolant([Item("Pump Motor"), Item("Liquid")])?.OriginalName);
    });

    /// <summary>A sidebar from 0.2.3 has that row: updating doesn't take it away.</summary>
    [Fact]
    public void Coolant_InTheClassicLook_IsWhatItWas() => WpfApp.Run(() =>
    {
        Assert.Equal("Pump Motor", Sections.Coolant([Item("Pump Motor"), Item("Temperature")])?.OriginalName);
        Assert.Equal("Liquid", Sections.Coolant([Item("Pump Motor"), Item("Liquid")])?.OriginalName);
        Assert.Null(Sections.Coolant([Item("Water", HardwareKind.SuperIo)]));
    });

    [Fact]
    public void AStoppedSensor_MarksItsCurve_UntilItIsBack()
    {
        var item = Item("CPU Package", HardwareKind.Cpu);
        item.Update(50, 50, 50, 1000);
        item.Update(null, 50, 50, 2000);
        Assert.False(item.History.IsStopped); // one missed reading changes nothing
        item.Blank();
        Assert.True(item.History.IsStopped);
        item.Update(51, 50, 51, 9000);
        Assert.False(item.History.IsStopped);
    }

    /// <summary>Under a graph "now" is only said while readings come in, of whatever sensor.</summary>
    [Fact]
    public void AGraphWhoseReadingsAllStopped_SaysWhenItEnds()
    {
        var item = Item("CPU Package", HardwareKind.Cpu);
        var other = Item("Core Average", HardwareKind.Cpu);
        var last = new DateTimeOffset(new DateTime(2026, 12, 23, 21, 14, 0, DateTimeKind.Local));
        IReadOnlyList<Controls.TrendLine> lines =
            [new(item.History, System.Windows.Media.Brushes.Black, false, ""), new(other.History, System.Windows.Media.Brushes.Black, false, "")];
        item.Update(50, 50, 50, last.ToUnixTimeMilliseconds());
        other.Update(50, 50, 50, last.ToUnixTimeMilliseconds());
        Assert.Equal(("5 min ago", "now"), Controls.TrendGraph.TimesOf(lines, 300, last.LocalDateTime));

        item.Blank();
        other.Blank();
        var at = last.LocalDateTime;
        Assert.Equal((Appearance.Time(at.AddMinutes(-5)), Appearance.Time(at)), Controls.TrendGraph.TimesOf(lines, 300, at.AddHours(1)));

        other.Update(51, 50, 51, last.AddSeconds(30).ToUnixTimeMilliseconds());
        Assert.Equal(("5 min ago", "now"), Controls.TrendGraph.TimesOf(lines, 300, at));
        Assert.Equal(("5 min ago", "now"), Controls.TrendGraph.TimesOf([], 300, at));
    }

    [Fact]
    public void MemorySticks_HaveTheSlotsNumber_InTheNewLookOnly() => WpfApp.Run(true, () =>
    {
        var customizations = new SensorCustomizationService();
        const string first = "lhm:/memory/dimm/1/temperature/0";
        const string second = "lhm:/memory/dimm/3/temperature/0";
        var store = Store(new AppSettings(), customizations, Temperature(first, "lhm:/memory/dimm/1", "DIMM #1"), Temperature(second, "lhm:/memory/dimm/3", "DIMM #3"));
        MemoryModule Module(int slot) => new(slot, "", "", "", 0);

        store.NameSticks([Module(2), Module(4)]);
        var stick = store.SensorsById[first];
        Assert.Equal(("DIMM 2", "DIMM #1", false), (stick.Name, stick.OriginalName, stick.IsRenamed));
        Assert.Equal("DIMM 4", store.SensorsById[second].Name);
        Assert.Equal(("Stick (DIMM 2)", "Stick (#1)"), (stick.GroupHeading, stick.GroupName));
        Assert.Equal("DIMM 2", ClosestToLimitTile.NameOf(stick, ReadingStates.FactsOf(stick)));

        customizations.Set(first, new SensorOverride { Name = "Top stick" });
        Assert.Equal(("Top stick", true), (stick.Name, stick.IsRenamed));
        customizations.Set(first, null);
        Assert.Equal("DIMM 2", stick.Name);

        SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Equal(("DIMM #1", "Stick (#1)"), (stick.Name, stick.GroupHeading));
    });
}
