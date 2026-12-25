using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Integrations.FanControl;

namespace SpaceDeck.App.Tests;

/// <summary>Automation rules whose sensor is gone, and following the profile FanControl has loaded.</summary>
public sealed class AutomationAppTests : IDisposable
{
    private const string Package = "lhm:/cpu/temperature/0";
    private const string Download = "lhm:/nic/x/throughput/8";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;

    public AutomationAppTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static SensorStore Store(TemperatureUnit unit)
    {
        var store = new SensorStore(new CollectorClient("SpaceDeck.App.Tests.None"), new AppSettings { TemperatureUnit = unit }, new SensorCustomizationService());
        store.ApplyCatalog(new SensorCatalog(1,
            [new HardwareInfo("lhm:/cpu", "Core i9", HardwareKind.Cpu, null, "lhm"), new HardwareInfo("lhm:/nic/x", "Ethernet", HardwareKind.Network, null, "lhm")],
            [new SensorInfo(Package, "lhm:/cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
             new SensorInfo(Download, "lhm:/nic/x", "Download", SensorKind.Throughput, "B/s", "lhm", null)]));
        return store;
    }

    private static AutomationRule Rule(string sensor, double threshold) =>
        new() { Trigger = TriggerKind.SensorAbove, SensorId = sensor, Threshold = threshold, Profile = "Max" };

    private static double SavedThreshold(SensorStore store, AutomationRule rule, string newSensor, string? typed = null)
    {
        using var editor = new RuleEditorViewModel(store, ["Max"], [], rule);
        editor.SelectedSensor = store.SensorsById[newSensor];
        editor.ThresholdText = typed ?? editor.ThresholdText;
        editor.SaveCommand.Execute(null);
        Assert.Null(editor.Error);
        return editor.Result!.Threshold;
    }

    [Fact]
    public void AnotherSensorForAMissingOne_KeepsTheValueInItsUnit() => WpfApp.Run(() =>
    {
        var store = Store(TemperatureUnit.Fahrenheit);
        using (var editor = new RuleEditorViewModel(store, ["Max"], [], Rule("lhm:/gone/temperature/0", 80)))
        {
            Assert.Equal("176", editor.ThresholdText);
            Assert.Equal("°F", editor.UnitText);
        }

        using (var editor = new RuleEditorViewModel(store, ["Max"], [], Rule("lhm:/lpc/x/fan/0", 800)))
        {
            Assert.Equal("RPM", editor.UnitText);
        }

        Assert.Equal(80, SavedThreshold(store, Rule("lhm:/gone/temperature/0", 80), Package), 3);
        Assert.Equal(5 * 1024 * 1024, SavedThreshold(store, Rule("lhm:/nic/gone/throughput/8", 5 * 1024 * 1024), Download), 3);
    });

    [Fact]
    public void AnotherKindOfSensor_OrAnUnknownOne_AsksForANewValue() => WpfApp.Run(() =>
    {
        var store = Store(TemperatureUnit.Fahrenheit);
        foreach (var missing in new[] { "calc:gone", "lhm:/lpc/x/fan/0" })
        {
            using (var editor = new RuleEditorViewModel(store, ["Max"], [], Rule(missing, 80)))
            {
                editor.SelectedSensor = store.SensorsById[Package];
                Assert.Equal("", editor.ThresholdText);
            }

            Assert.Equal(80, SavedThreshold(store, Rule(missing, 80), Package, typed: "176"), 3);
        }
    });

    [Fact]
    public void ARuleNamesItsMissingSensor_AndSaysWhatBecomesOfIt() => WpfApp.Run(true, () =>
    {
        var store = Store(TemperatureUnit.Celsius);
        var rule = Rule(Package, 80);
        var row = new AutomationRuleRow(rule, store, () => { });
        row.Update(isActive: true, isWithoutReading: false, store);
        Assert.Null(row.Problem);
        Assert.False(row.IsSensorGone);

        row.Update(isActive: true, isWithoutReading: true, store); // there, but silent
        Assert.Contains("stays on", row.Problem, StringComparison.Ordinal);
        Assert.False(row.IsSensorGone);

        store.Customizations.RecordKnown(store.Sensors);
        store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo("lhm:/nic/x", "Ethernet", HardwareKind.Network, null, "lhm")],
            [new SensorInfo(Download, "lhm:/nic/x", "Download", SensorKind.Throughput, "B/s", "lhm", null)]));
        row.Refresh(store);
        row.Update(isActive: false, isWithoutReading: false, store);
        Assert.Contains("CPU Package", row.Summary, StringComparison.Ordinal);
        Assert.Contains("°C", row.Summary, StringComparison.Ordinal);
        Assert.Contains("can’t turn on", row.Problem, StringComparison.Ordinal);
        Assert.True(row.IsSensorGone);

        rule.Enabled = false;
        row.Update(isActive: false, isWithoutReading: false, store);
        Assert.Null(row.Problem);
    });

    [Fact]
    public void FanControlsFolderMayComeLater_AndAProfilePickedThereIsTheUsersChoice() => WpfApp.Run(() =>
    {
        var configs = Path.Combine(_folder, "fc", "Configurations");
        var exe = Path.Combine(_folder, "fc", "FanControl.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllBytes(exe, []);
        using var fans = new FanProfileService(new AppSettings { FanControlExePath = exe });
        fans.Refresh(); // nothing to watch yet

        Directory.CreateDirectory(configs);
        File.WriteAllText(Path.Combine(configs, "Quiet.json"), "{ \"a\": 1 }");
        File.WriteAllText(Path.Combine(configs, "Loud.json"), "{ \"a\": 1 }");
        File.WriteAllText(Path.Combine(configs, "CACHE"), """{ "CurrentConfigFileName": "Quiet.json" }""");
        fans.Refresh();
        Assert.Equal("Quiet", fans.LastProfile);

        var picked = new List<string>();
        fans.ManuallySwitched += picked.Add;
        File.WriteAllText(Path.Combine(configs, "CACHE"), """{ "CurrentConfigFileName": "Loud.json" }""");
        Wait(() => picked.Count > 0);
        Assert.Equal(["Loud"], picked);
        Assert.Equal("Loud", fans.LastProfile);
    });

    [Fact]
    public void ASwitchThatFails_SaysSo_AndChangesNothing() => WpfApp.Run(() =>
    {
        var configs = Path.Combine(_folder, "fc", "Configurations");
        var exe = Path.Combine(_folder, "fc", "FanControl.exe");
        Directory.CreateDirectory(configs);
        File.WriteAllBytes(exe, []);
        File.WriteAllText(Path.Combine(configs, "Quiet.json"), "{ \"a\": 1 }");
        using var fans = new FanProfileService(new AppSettings { FanControlExePath = exe, LastFanProfile = "Before" });
        fans.ProfileSwitched += _ => Assert.Fail("Nothing was switched.");

        // Held open for writing, so the switcher can't open it: no program is started.
        using var held = new FileStream(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var switching = fans.SwitchAsync("Quiet", automatic: true);
        Wait(() => switching.IsCompleted);
        Assert.Equal(SwitchOutcome.Failed, switching.Result.Outcome);
        Assert.Equal("Before", fans.LastProfile);
    });

    private static void Wait(Func<bool> done)
    {
        for (var i = 0; !done() && i < 500; i++)
        {
            Thread.Sleep(20);
            WpfApp.Settle();
        }

        Assert.True(done());
    }
}
