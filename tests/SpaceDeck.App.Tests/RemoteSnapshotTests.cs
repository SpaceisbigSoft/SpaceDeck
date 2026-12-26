using System.IO;
using System.Text.Json;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Tests;

/// <summary>What the phone page gets: more in the new look, as before in the classic one.</summary>
public sealed class RemoteSnapshotTests : IDisposable
{
    private const string Cpu = "lhm:/intelcpu/0/temperature/0";
    private const string Gpu = "lhm:/gpu-nvidia/0/temperature/0";
    private static readonly StatusLine Status = new(StatusSeverity.Critical, "CPU package is 97 °C, critical from 95.");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;
    private readonly DashboardDocumentViewModel _dashboard;

    public RemoteSnapshotTests()
    {
        AppSettings.UseDirectory(_folder);
        _store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        _store.ShowSettling(false);
        Catalog(1, "NVIDIA GeForce RTX 3060 Ti");
        Catalog(2, "NVIDIA GeForce GT 1030"); // swapped: the same ids
        _store.SensorsById[Cpu].Rule = new AlertRule { SensorId = Cpu, WarningAbove = 85, CriticalAbove = 95 };
        _store.SensorsById[Cpu].Update(97, 38, 97, 1000);
        _dashboard = new DashboardDocumentViewModel(
            new DashboardDocument { Tiles = [new TileSpec { Id = "list", Type = WidgetType.List, Sensors = [Gpu, Cpu] }] },
            new DashboardServices(_store, null!, null!, null!, null!));
    }

    public void Dispose()
    {
        _dashboard.Dispose();
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private void Catalog(int version, string card) => _store.ApplyCatalog(new SensorCatalog(version,
        [
            new HardwareInfo("lhm:/intelcpu/0", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
            new HardwareInfo("lhm:/gpu-nvidia/0", card, HardwareKind.Gpu, null, "lhm"),
        ],
        [
            new SensorInfo(Cpu, "lhm:/intelcpu/0", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
            new SensorInfo(Gpu, "lhm:/gpu-nvidia/0", "GPU Core", SensorKind.Temperature, "°C", "lhm", null),
        ]));

    /// <summary>A laptop's time left, on a tile, in the battery group, in the rule dialog and on the phone.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheTimeLeft_IsInHoursAndMinutes_Everywhere(bool newLook) => WpfApp.Run(newLook, () =>
    {
        const string battery = "lhm:/battery/x";
        const string time = battery + "/timespan/0";
        const string shown = "1\u00A0h\u00A054 min";
        _store.ApplyCatalog(new SensorCatalog(3, [new HardwareInfo(battery, "Battery", HardwareKind.Battery, null, "lhm")],
            [new SensorInfo(time, battery, "Remaining Time (Estimated)", SensorKind.TimeSpan, "s", "lhm", null)]));
        var sensor = _store.SensorsById[time];
        sensor.Update(6840, 1990, 6840, 1000);
        Assert.Equal((shown, "1\u00A0h\u00A054", "min", "33 min"), (sensor.DisplayValue, sensor.DisplayNumber, sensor.DisplayUnit, sensor.DisplayMin));

        using var tile = new TileReading(sensor, new TileSpec { Type = WidgetType.BigNumber, Sensors = [time], Decimals = 1 }, _store.Display);
        Assert.Equal((shown, "1\u00A0h\u00A054", " min", "Peak " + shown), (tile.DisplayValue, tile.Bar.Number, tile.Bar.Unit, tile.Bar.PeakText));

        using var section = new SectionTile(new TileSpec { Type = WidgetType.Section, Section = "battery" }, _store);
        Assert.Contains(section.Rows.SelectMany(r => r.Values).OfType<SectionValue>(), v => v.DisplayValue == shown);

        using var rule = new RuleEditorViewModel(_store, [], [], new Core.Automation.AutomationRule { Trigger = Core.Automation.TriggerKind.SensorBelow, SensorId = time, Threshold = 600 });
        Assert.Equal(("s", "Now: " + shown), (rule.UnitText, rule.CurrentValueText)); // typed in seconds

        using var phone = new DashboardDocumentViewModel(new DashboardDocument { Tiles = [new TileSpec { Id = "n", Type = WidgetType.BigNumber, Sensors = [time] }] },
            new DashboardServices(_store, null!, null!, null!, null!));
        using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [phone], Status, newLook, revision: 7, profile: null));
        Assert.Equal((6840, shown), (json.RootElement.GetProperty("v").GetProperty(time)[0].GetDouble(), json.RootElement.GetProperty("v").GetProperty(time)[1].GetString()));
    });

    [Fact]
    public void NewLook_SendsWhatTheBarsShowAndTheStatusLine()
    {
        using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [_dashboard], Status, newLook: true, revision: 7, profile: "Quiet"));
        Assert.Equal((7, "Quiet"), (json.RootElement.GetProperty("rev").GetInt32(), json.RootElement.GetProperty("fp").GetString()));
        Assert.Equal(["Critical", Status.Text], json.RootElement.GetProperty("st").EnumerateArray().Select(e => e.GetString()));

        var rows = json.RootElement.GetProperty("b").GetProperty("list").EnumerateArray().Select(r => r.EnumerateArray().ToList()).ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(12, r.Count)); // the page reads them by place
        Assert.Equal(("Not found", "RTX 3060 Ti"), (rows[0][8].GetString(), rows[0][9].GetString()));
        Assert.Equal((3, 0.97, 0.85), (rows[1][0].GetInt32(), rows[1][1].GetDouble(), rows[1][2].GetDouble()));
        Assert.Equal("Critical", rows[1][7].GetString());
        Assert.Equal(JsonValueKind.Null, rows[1][8].ValueKind);
    }

    /// <summary>The path holds the Windows user's name, and the page shows no pictures.</summary>
    [Fact]
    public void APicturesPath_StaysOnThePc()
    {
        var tile = new TileSpec { Id = "picture", Type = WidgetType.Image, Media = @"C:\Users\Bob\Pictures\cat.gif", ColSpan = 5 };
        var sent = RemoteSnapshot.Shown(tile, _store);
        Assert.Equal(("picture", null, 5), (sent.Id, sent.Media, sent.ColSpan));
        Assert.NotNull(tile.Media); // the dashboard keeps it
    }

    /// <summary>"Choose rows…" shows a copy with other rows: marks by row number would stand beside other sensors.</summary>
    [Fact]
    public void ATileThatShowsAPreview_SendsNoBars()
    {
        var saved = _dashboard.Document.Tiles[0];
        var preview = saved.Clone();
        preview.Id = saved.Id;
        preview.Sensors = [Cpu];
        _dashboard.PreviewRows(saved, preview);
        Assert.Empty(Bars());
        _dashboard.PreviewRows(saved, null);
        Assert.Equal(["list"], Bars());

        List<string> Bars()
        {
            using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [_dashboard], Status, newLook: true, revision: 0, profile: null));
            return [.. json.RootElement.GetProperty("b").EnumerateObject().Select(p => p.Name)];
        }
    }

    [Fact]
    public void Classic_SendsNoneOfIt()
    {
        using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [_dashboard], Status, newLook: false, revision: 7, profile: null));
        Assert.Equal(["t", "rev", "fp", "v"], json.RootElement.EnumerateObject().Select(p => p.Name));
    }

    /// <summary>A repeated value is shown, but the page's graph must not draw a point for it.</summary>
    [Fact]
    public void ARepeatedValue_IsMarked()
    {
        Assert.Equal(5, Sent().Count);
        _store.SensorsById[Cpu].Update(97, 38, 97, 2000, isRepeated: true);
        var sent = Sent();
        Assert.Equal((6, 97, 1), (sent.Count, sent[0].GetInt32(), sent[5].GetInt32()));
        _store.SensorsById[Cpu].Update(96, 38, 97, 3000);
        Assert.Equal(5, Sent().Count);

        List<JsonElement> Sent()
        {
            using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [_dashboard], Status, newLook: false, revision: 0, profile: null));
            return [.. json.RootElement.GetProperty("v").GetProperty(Cpu).EnumerateArray().Select(e => e.Clone())];
        }
    }

    [Fact]
    public void ASwitchedOffCard_IsCalledThatOnThePage()
    {
        _store.ApplyCatalog(new SensorCatalog(3, [new HardwareInfo("lhm:/intelcpu/0", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
            [new SensorInfo(Cpu, "lhm:/intelcpu/0", "CPU Package", SensorKind.Temperature, "°C", "lhm", null)]));
        _store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: false);
        using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [_dashboard], Status, newLook: true, revision: 7, profile: null));
        var row = json.RootElement.GetProperty("b").GetProperty("list")[0];
        Assert.Equal(("Switched off", "RTX 3060 Ti"), (row[8].GetString(), row[9].GetString()));
    }

    /// <summary>The samples are copied on the UI thread and written on another, while readings go on.</summary>
    [Fact]
    public async Task History_IsWrittenOffTheUiThreadFromACopy()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var history = _store.SensorsById[Cpu].History;
        history.Add(now - 90_000, 50); // before the minute asked for
        history.Add(now - 3000, 61.5f);
        history.Add(now - 2000, null);
        var samples = RemoteSnapshot.Samples(_store, [Cpu, Cpu, "gone"], 60);
        history.Add(now - 1000, 70); // too late for this answer

        using var json = JsonDocument.Parse(await Task.Run(() => RemoteSnapshot.History(samples)));
        var sensor = Assert.Single(json.RootElement.EnumerateObject());
        Assert.Equal(Cpu, sensor.Name);
        Assert.Equal([now - 3000, now - 2000], sensor.Value[0].EnumerateArray().Select(t => t.GetInt64()));
        Assert.Equal((61.5, JsonValueKind.Null), (sensor.Value[1][0].GetDouble(), sensor.Value[1][1].ValueKind));
    }
}
