using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>The History page's data: what the app adds to the tested parts in SpaceDeck.Core.</summary>
public sealed class HistoryDataTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

    public HistoryDataTests() => AppSettings.UseDirectory(_folder);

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
            new SensorInfo("lhm:/b", "lhm:/cpu", "Core", SensorKind.Temperature, "°C", "lhm", null),
        ]);

    /// <summary>Waits without blocking the UI thread the task goes on on.</summary>
    private static T Wait<T>(Task<T> task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void Marks_AreThePastAlerts_TheCrashes_AndTheRecordings() => WpfApp.Run(() =>
    {
        Directory.CreateDirectory(_folder);
        var yesterday = DateTime.Now.Date.AddDays(-1).AddHours(12);
        File.WriteAllText(Path.Combine(_folder, "alerts.log"),
            FormattableString.Invariant($"{yesterday:yyyy-MM-dd HH:mm:ss}  Warning         Package (CPU)  96.0 °C (limit 95.0 °C)\r\n{yesterday.AddMinutes(5):yyyy-MM-dd HH:mm:ss}  Back to normal  Package (CPU)  90.0 °C\r\n"));

        var settings = new AppSettings();
        var customizations = new SensorCustomizationService();
        var store = new SensorStore(_client, settings, customizations);
        var tray = (TrayService)RuntimeHelpers.GetUninitializedObject(typeof(TrayService)); // no icon on this PC; nothing here notifies
        using var alerts = new AlertService(store, settings, tray, new SensorLinker(customizations, settings), new NtfyService(settings));
        var recordings = new RecordingsViewModel(new RecordingService(store), store, new DialogService(store, settings, new FanProfileService(settings)));
        var marks = new HistoryMarks(alerts, store, recordings);
        store.ApplyCatalog(Catalog);

        var now = DateTimeOffset.Now;
        var summary = new RecordingSummary { Name = RecordingService.Unnamed, Start = now.AddHours(-2), End = now.AddHours(-1) };
        recordings.Items.Add(new RecordingRow(summary, summary.Name, "", "", "", HasAlerts: false));
        store.Stability = new StabilityMessage(0, 0, 0, 0, null, now.AddHours(-3).ToUnixTimeMilliseconds(), [], [], [], null, false);

        var found = Wait(marks.LoadAsync(now.AddDays(-3).ToUnixTimeMilliseconds(), now.ToUnixTimeMilliseconds()));
        var alert = Assert.Single(found, m => m.Kind == HistoryMarkKind.Warning);
        Assert.Equal(("Package: 96.0 °C (limit 95.0 °C)", "lhm:/a", 5 * 60_000L), (alert.Text, alert.SensorId, alert.ToUnixMs - alert.FromUnixMs));
        Assert.Equal("Unnamed recording", Assert.Single(found, m => m.Kind == HistoryMarkKind.Recording).Text);
        Assert.Single(found, m => m.Kind == HistoryMarkKind.Crash);

        var presets = marks.Presets();
        Assert.Equal(["Last night", "Unnamed recording"], presets.Select(p => p.Name));
        Assert.Equal(summary.Start.ToUnixTimeMilliseconds(), presets[1].FromUnixMs);
    });

    [Fact]
    public void ACalculatedSensor_IsLoadedByItsInputs_AlsoOneThatIsGone() => WpfApp.Run(() =>
    {
        var difference = new CalculatedSensor { Id = "d", Operation = CalcOperation.Difference, Inputs = ["lhm:/a", "lhm:/gone"] };
        var store = new SensorStore(_client, new AppSettings { CalculatedSensors = [difference] }, new SensorCustomizationService());
        store.ApplyCatalog(Catalog);
        store.Customizations.Set("lhm:/a", new SensorOverride { Offset = 5 });
        store.Customizations.Set("lhm:/gone", new SensorOverride { Scale = 2 });

        var sources = new HistorySources(HistoryLoader.SourcesOf(store, [store.SensorsById["calc:d"], store.SensorsById["lhm:/b"]]));
        Assert.Equal(["lhm:/a", "lhm:/gone", "lhm:/b"], sources.Ids);
        var table = sources.Read(new HistoryResponse(1, [1000], sources.Ids, [[80f], [10f], [7f]]));
        Assert.Equal([65f, 7f], table.Values[0]);
    });

    [Fact]
    public void WithoutACollector_ThereIsAReason_NotAnError() => WpfApp.Run(() =>
    {
        var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        store.ApplyCatalog(Catalog);
        var load = Wait(new HistoryLoader(store).LoadAsync([store.SensorsById["lhm:/a"]], 0, 1000));
        Assert.Equal("Not connected to the collector.", load?.Problem);
        Assert.Empty(Assert.Single(load!.Data.Lines).Points);

        // Connected, but the collector hasn't said yet what it keeps: not "only the last hour".
        store.CollectorProtocolVersion = ProtocolInfo.Version;
        store.ConnectionState = ConnectionState.Connected;
        load = Wait(new HistoryLoader(store).LoadAsync([store.SensorsById["lhm:/a"]], 0, 1000));
        Assert.Equal(("Not connected to the collector.", null), (load?.Problem, load?.Limit));
    });
}
