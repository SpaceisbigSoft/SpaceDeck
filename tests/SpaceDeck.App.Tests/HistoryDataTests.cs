using System.IO;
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
        var tray = WpfApp.SilentTray();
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

    /// <summary>While <see cref="HistoryRangeViewModel.IsExporting"/> is set the button only cancels: it must never stay set.</summary>
    [Fact]
    public void AnExportToAnImpossiblePath_SaysSo_AndCanBeTriedAgain() => WpfApp.Run(() =>
    {
        var settings = new AppSettings();
        var customizations = new SensorCustomizationService();
        var store = new SensorStore(_client, settings, customizations);
        var dialogs = new DialogService(store, settings, new FanProfileService(settings));
        var history = new HistoryViewModel(store, settings, new SensorLinker(customizations, settings), dialogs, new RecordingsViewModel(new RecordingService(store), store, dialogs));

        var export = history.Range.ExportToAsync([], new HistorySpan(0, 1000), Path.Combine(_folder, "a\0b.csv")); // an ArgumentException
        Wait(export.ContinueWith(t => t.IsCompletedSuccessfully, TaskScheduler.Default));
        Assert.True(export.IsCompletedSuccessfully);
        Assert.False(history.Range.IsExporting);
        Assert.StartsWith("Export failed", history.Range.ExportStatus, StringComparison.Ordinal);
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
        var recorded = new CalculatedColumn(CalcOperation.Difference, ["lhm:/a", "lhm:/gone"], [1, 2], [5, 0]).StoredId(); // with the corrections
        Assert.Equal(["lhm:/a", "lhm:/gone", "lhm:/b", recorded, CalculatedColumn.RecordedIdOf(recorded)], sources.Ids);
        var table = sources.Read(new HistoryResponse(1, [1000], sources.Ids, [[80f], [10f], [7f]]));
        Assert.Equal([65f, 7f], table.Values[0]);
        difference.Inputs[1] = "calc:x";
        Assert.Null(store.ColumnOf(difference)); // the collector doesn't know that input
    });

    /// <summary>The classic page's longer ranges: the collector doesn't know a calculated sensor by its own id.</summary>
    [Fact]
    public void ALongRange_HasTheCalculatedSensorsToo() => WpfApp.Run(() =>
    {
        var sum = new CalculatedSensor { Id = "s", Operation = CalcOperation.Sum, Inputs = ["lhm:/a", "lhm:/b"] };
        var store = new SensorStore(_client, new AppSettings { CalculatedSensors = [sum] }, new SensorCustomizationService());
        store.ApplyCatalog(Catalog);
        var sources = new HistorySources(HistoryLoader.SourcesOf(store, [store.SensorsById["calc:s"], store.SensorsById["lhm:/b"]]));
        var response = new HistoryResponse(1, [1000, 2000], sources.Ids, [[80f, 81f], [10f, null]], [[70f, 71f], [9f, null]], [[90f, 91f], [11f, null]]);

        var series = HistoryViewModel.SeriesOf(sources, response);
        Assert.Equal(2, series.Count);
        Assert.Equal((90f, 90f), series[0].Values.Range(0));
        Assert.Equal((10f, 10f), series[1].Values.Range(0));
        Assert.Equal((9f, 11f), (series[1].Low!.Range(0).Min, series[1].High!.Range(0).Max));
        Assert.Null(HistoryViewModel.SeriesOf(sources, response with { Min = null, Max = null })[0].Low);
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

    [Fact]
    public void ALiveSeries_HoldsAnHour_AlsoAtAShortInterval()
    {
        var series = new TimeSeries(SensorItem.HistoryCapacity, most: 4 * SensorItem.HistoryCapacity);
        for (var i = 0; i < 20_000; i++)
        {
            series.Add(1_000_000 + (i * 250L), i);
        }

        Assert.Equal(4 * SensorItem.HistoryCapacity, series.Count);
        Assert.InRange(series.LastTime - series.FirstTime, 3_599_000, 3_600_000);
        var next = 20_000 - series.Count;
        series.ForEach((_, v) => Assert.Equal(next++, v));

        // Once a second it needs no more than before.
        var slow = new TimeSeries(100, most: 400);
        for (var i = 0; i < 1000; i++)
        {
            slow.Add(1_000_000 + (i * 60_000L), i);
        }

        Assert.Equal(100, slow.Count);
        slow.Backfill([.. Enumerable.Range(0, 300).Select(i => 1_000L * i)], new float?[300]);
        Assert.InRange(slow.Count, 100, 400);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("+cmd,x", "\"'+cmd,x\"")]
    [InlineData("+12V [V] (Board)", "+12V [V] (Board)")]
    [InlineData("-5V", "-5V")]
    [InlineData("+3.3V [V] (ROG Z790-E)", "+3.3V [V] (ROG Z790-E)")]
    [InlineData("+1+cmd|'/C calc'!A0", "'+1+cmd|'/C calc'!A0")]
    [InlineData("-1+1", "'-1+1")]
    [InlineData("\n=1", "\"'\n=1\"")]
    [InlineData("CPU", "CPU")]
    [InlineData("+1 & WEBSERVICE(x)", "'+1 & WEBSERVICE(x)")]
    [InlineData("+1 +HYPERLINK(x)", "'+1 +HYPERLINK(x)")]
    [InlineData("+1V +HYPERLINK(x)", "'+1V +HYPERLINK(x)")]
    public void ACsvHeading_IsNeverAFormula(string name, string cell) => Assert.Equal(cell, HistoryExport.Escape(name));

    [Fact]
    public void ASmallGraph_SaysItsTime_AndEveryLineItsReadings() => WpfApp.Run(() =>
    {
        Assert.Equal(300, Controls.TrendGraph.RoundSeconds(299_000, 300));
        Assert.Equal(180, Controls.TrendGraph.RoundSeconds(187_000, 300));
        Assert.Equal(45, Controls.TrendGraph.RoundSeconds(45_000, 300));

        // One that stopped long ago with a high reading, and one that goes on.
        var (gone, live) = (new TimeSeries(10), new TimeSeries(10));
        gone.Add(1_000, 900);
        gone.IsStopped = true;
        live.Add(10_000_000, 20);
        live.Add(10_010_000, 30);
        var graph = new Controls.TrendGraph
        {
            Lines =
            [
                new(gone, System.Windows.Media.Brushes.Black, false, "Old"),
                new(live, System.Windows.Media.Brushes.Black, false, "CPU", v => FormattableString.Invariant($"{v} W")),
            ],
            ShowsTimes = true,
        };
        Assert.Equal("Old: no reading. CPU: now 30 W, lowest 20 W, highest 30 W.", graph.Summary());
        live.IsStopped = true;
        Assert.EndsWith("CPU: stopped, lowest 20 W, highest 30 W.", graph.Summary(), StringComparison.Ordinal);
        live.IsStopped = false;
        BindingErrors.AssertNone(WpfApp.Show(() => graph, 300, 140));
    });
}
