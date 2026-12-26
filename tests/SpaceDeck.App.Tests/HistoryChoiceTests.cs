using System.IO;
using System.Windows.Data;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>Which sensors the History page starts with and what it calls them.</summary>
public sealed class HistoryChoiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly AppSettings _settings;
    private SensorStore _store = null!;

    public HistoryChoiceTests()
    {
        AppSettings.UseDirectory(_folder);
        _settings = new AppSettings();
    }

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private HistoryViewModel Make()
    {
        var customizations = new SensorCustomizationService();
        _store = new SensorStore(_client, _settings, customizations);
        var dialogs = new DialogService(_store, _settings, new FanProfileService(_settings));
        var history = new HistoryViewModel(_store, _settings, new SensorLinker(customizations, _settings), dialogs, new RecordingsViewModel(new RecordingService(_store), _store, dialogs));
        _store.ApplyCatalog(new SensorCatalog(1,
            [new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo("gpu", "NVIDIA GeForce RTX 4090", HardwareKind.Gpu, null, "lhm")],
            [
                new SensorInfo("cpu/t", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo("cpu/w", "cpu", "CPU Package", SensorKind.Power, "W", "lhm", null),
                new SensorInfo("gpu/t", "gpu", "GPU Core", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo("gpu/share", "gpu", "GPU Power", SensorKind.Load, "%", "lhm", null),
                new SensorInfo("gpu/w", "gpu", "GPU Package", SensorKind.Power, "W", "lhm", null),
            ]));
        return history;
    }

    private static string[] Charted(HistoryViewModel history) => [.. history.Legend.Select(e => e.Sensor.Id)];

    [Fact]
    public void TheWattsAreThereFromTheStart_OnlyInTheNewLook() => WpfApp.Run(false, () =>
    {
        var history = Make();
        Assert.Equal(["cpu/t", "gpu/t"], Charted(history)); // one scale for everything: as before 0.3
        SkinManager.Apply("MonochromeDark", newLook: true);
        Assert.Equal(["cpu/t", "gpu/t", "cpu/w", "gpu/w"], Charted(history));
        SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Equal(["cpu/t", "gpu/t"], Charted(history));
        Assert.Empty(_settings.HistorySensors);

        // What was chosen, also nothing, stays in both.
        history.ToggleCommand.Execute(_store.SensorsById["gpu/w"]);
        SkinManager.Apply("MonochromeDark", newLook: true);
        Assert.Equal(["cpu/t", "gpu/t", "gpu/w"], Charted(history));
        history.ClearCommand.Execute(null);
        SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Empty(history.Legend);
    });

    [Fact]
    public void TwoSensorsOfOneName_SayTheirKind() => WpfApp.Run(true, () =>
    {
        var history = Make();
        Assert.Equal(["CPU Package temperature", "GPU Core", "CPU Package power", "GPU Package"], history.Range.Rows.Select(r => r.Name));
        Assert.StartsWith("CPU Package temperature, ", history.Range.Rows[0].SpokenName, StringComparison.Ordinal);
        Assert.Equal("CPU Package", history.Range.Charts[0].Lines[0].Name); // under "Temperatures"
        Assert.Equal(["CPU Package temperature", "CPU Package power", "GPU Core", "GPU Power", "GPU Package"], _store.Sensors.Select(s => s.PickerName));

        history.ToggleCommand.Execute(_store.SensorsById["cpu/w"]);
        Assert.Equal("CPU Package", history.Range.Rows[0].Name); // alone in the list now
        Assert.Equal("CPU Package temperature", _store.SensorsById["cpu/t"].PickerName);

        using var editor = new RuleEditorViewModel(_store, ["Quiet"], [], new AutomationRule { Trigger = TriggerKind.SensorAbove, SensorId = "cpu/w" });
        Assert.Contains("CPU Package temperature", editor.Sensors.Select(s => s.Name));
        Assert.Equal("CPU Package power", editor.SelectedChoice?.Name);
        editor.SelectedChoice = editor.Sensors.Single(s => s.Sensor.Id == "gpu/t");
        Assert.Equal("gpu/t", editor.SelectedSensor?.Id);
    });

    [Fact]
    public void SearchingPower_ListsTheWattsBeforeThePercentages() => WpfApp.Run(true, () =>
    {
        var history = Make();
        string[] Listed() => [.. ((ListCollectionView)history.Picker).Cast<SensorItem>().Select(s => s.Id)];
        Assert.Equal(["cpu/t", "cpu/w", "gpu/t", "gpu/share", "gpu/w"], Listed());
        history.SearchText = "power";
        Assert.Equal(["cpu/w", "gpu/w", "gpu/share"], Listed()); // under each device
        history.SearchText = "";
        Assert.Equal(["cpu/t", "cpu/w", "gpu/t", "gpu/share", "gpu/w"], Listed());
    });
}
