using System.IO;
using System.Text.Json;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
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

    [Fact]
    public void NewLook_SendsWhatTheBarsShowAndTheStatusLine()
    {
        using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [_dashboard], Status, newLook: true));
        Assert.Equal(["Critical", Status.Text], json.RootElement.GetProperty("st").EnumerateArray().Select(e => e.GetString()));

        var rows = json.RootElement.GetProperty("b").GetProperty("list").EnumerateArray().Select(r => r.EnumerateArray().ToList()).ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(12, r.Count)); // the page reads them by place
        Assert.Equal(("Not found", "RTX 3060 Ti"), (rows[0][8].GetString(), rows[0][9].GetString()));
        Assert.Equal((3, 0.97, 0.85), (rows[1][0].GetInt32(), rows[1][1].GetDouble(), rows[1][2].GetDouble()));
        Assert.Equal("Critical", rows[1][7].GetString());
        Assert.Equal(JsonValueKind.Null, rows[1][8].ValueKind);
    }

    [Fact]
    public void Classic_SendsNoneOfIt()
    {
        using var json = JsonDocument.Parse(RemoteSnapshot.Values(_store, 1000, [_dashboard], Status, newLook: false));
        Assert.Equal(["t", "v"], json.RootElement.EnumerateObject().Select(p => p.Name));
    }
}
