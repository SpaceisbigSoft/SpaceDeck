using System.IO;
using System.IO.Pipes;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>Recordings, and the connection their readings come from.</summary>
public sealed class RecordingServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

    public RecordingServiceTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static readonly SensorCatalog Catalog = new(1,
        [new HardwareInfo("lhm:/cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
        [
            new SensorInfo("lhm:/a", "lhm:/cpu", "Package", SensorKind.Temperature, "°C", "lhm", null),
            new SensorInfo("lhm:/b", "lhm:/cpu", "Power", SensorKind.Power, "W", "lhm", null),
        ]);

    /// <summary>The window's thread does nothing between the readings: only the last one would reach the sensors.</summary>
    [Fact]
    public void EveryReadingIsRecorded_WhileTheWindowIsBusy() => WpfApp.Run(() =>
    {
        var double2 = new CalculatedSensor { Id = "d", Name = "Double", Inputs = ["lhm:/b"], Factor = 2, Kind = SensorKind.Power, Unit = "W" };
        var store = new SensorStore(_client, new AppSettings { CalculatedSensors = [double2] }, new SensorCustomizationService());
        using var recorder = new RecordingService(store);
        store.ApplyCatalog(Catalog);
        _client.Received(new CatalogMessage(Catalog));
        store.Customizations.Set("lhm:/a", new SensorOverride { Offset = 5 });
        store.SensorsById["lhm:/a"].Rule = new AlertRule { SensorId = "lhm:/a", WarningAbove = 80 };

        Assert.Null(recorder.Start("Test"));
        var start = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        for (var i = 0; i < 100; i++)
        {
            _client.Received(new ValuesMessage(1, i, start + (i * 1000), [i, 10], [0, 10], [i, 10]));
        }

        var summary = recorder.Stop()!;
        var rows = File.ReadAllLines(summary.CsvPath);
        Assert.Equal(101, rows.Length);
        Assert.EndsWith(",5,10,20", rows[1], StringComparison.Ordinal);
        Assert.EndsWith(",104,10,20", rows[100], StringComparison.Ordinal);
        Assert.Equal((100, false, false), (summary.Samples, summary.InProgress, summary.Incomplete));
        Assert.Equal((5d, 104d, 25d), (summary.Sensors[0].Min, summary.Sensors[0].Max, summary.Sensors[0].WarningSeconds)); // 80 °C from the 75th on
        Assert.Equal(100, Assert.Single(recorder.List()).Samples);
        Assert.Null(recorder.Running);
    });

    [Fact]
    public void TheList_NamesWhatWentPastItsLimits_InTheNewLook() => WpfApp.Run(true, () =>
    {
        RecordingSensorStats Of(string name, string group, double warning) => new(name, name, group, SensorKind.Temperature, "°C", 30, 40, 70, warning, 0);
        string Alerts(params RecordingSensorStats[] sensors)
        {
            var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
            using var recorder = new RecordingService(store);
            store.ApplyCatalog(Catalog);
            recorder.Start("Test");
            var saved = recorder.Stop()!;
            saved.Sensors = [.. sensors];
            File.WriteAllText(saved.SummaryPath, System.Text.Json.JsonSerializer.Serialize(saved));
            var row = Assert.Single(new RecordingsViewModel(recorder, store, new DialogService(store, new AppSettings(), new FanProfileService(new AppSettings()))).Items);
            recorder.Delete(saved);
            return $"{row.NamedHighlights} | {row.NamedAlerts} | {row.Highlights} | {row.Alerts}";
        }

        RecordingSensorStats[] four = [Of("Temperature", "Samsung 990", 5), Of("CPU Package", "CPU", 60), Of("GPU Core", "GPU", 1), Of("Hot Spot", "GPU", 2)];
        RecordingSensorStats Peak(string name, double max) => new(name, name, "Ryzen 9 7950X", SensorKind.Temperature, "°C", 30, 40, max, 0, 0);
        Assert.StartsWith("Peaks: Core (Tctl/Tdie) 96.0 °C · CCD1 (Tdie) 95.0 °C | ", Alerts(Peak("Package", 111), Peak("Core (Tctl/Tdie)", 96), Peak("CCD1 (Tdie)", 95)), StringComparison.Ordinal);
        Assert.Contains("| Past limits: CPU Package, Samsung 990 Temperature and 2 more |", Alerts(four), StringComparison.Ordinal);
        Assert.Equal("Peaks: Samsung 990 Temperature 70.0 °C | Past limits: Samsung 990 Temperature | Peaks: Temperature 70.0 °C | 1 sensor past limits", Alerts(four[0]));
    });

    [Fact]
    public async Task ACollectorThatTakesNothing_IsLeftForANewConnection()
    {
        var name = "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N");
        NamedPipeServerStream Server() => new(name, PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0);
        await using var hanging = Server();
        using var client = new CollectorClient(name) { WriteTimeout = TimeSpan.FromMilliseconds(300) };
        client.TrustServerProcess(Environment.ProcessId);
        var connected = new TaskCompletionSource();
        client.StateChanged += state =>
        {
            if (state == ConnectionState.Connected)
            {
                connected.TrySetResult();
            }
        };
        client.Start();
        await hanging.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await connected.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await using var next = Server();
        await Assert.ThrowsAsync<IOException>(() => client.SendScreenFrameAsync("x", new byte[500_000]));
        await next.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10)); // it came back by itself
    }

    [Fact]
    public void TwoRecordingsOfOneName_HaveAProfileEach()
    {
        var root = Path.Combine(_folder, "replay-profiles");
        Directory.CreateDirectory(Path.Combine(root, "Test")); // from before 0.3.0
        var first = AppMode.ProfileFolder(root, "Test", @"C:\one\Test.sdrec");
        var second = AppMode.ProfileFolder(root, "Test", @"C:\two\Test.sdrec");
        Assert.Equal(Path.Combine(root, "Test"), first);
        Assert.NotEqual(first, second);
        Assert.Equal(first, AppMode.ProfileFolder(root, "Test", @"c:\ONE\Test.sdrec"));
        Assert.Equal(second, AppMode.ProfileFolder(root, "Test", @"C:\two\Test.sdrec"));
    }
}
