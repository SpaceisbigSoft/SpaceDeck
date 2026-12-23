using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>A new catalog (every reconnect or hardware change) must not start the sensors over.</summary>
public sealed class SensorStoreCatalogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly CalculatedSensor _sum = new() { Id = "sum", Name = "Sum", Inputs = ["lhm:/a"], Kind = SensorKind.Power, Unit = "W" };
    private readonly SensorStore _store;

    public SensorStoreCatalogTests()
    {
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _store = new SensorStore(_client, new AppSettings { CalculatedSensors = [_sum] }, new SensorCustomizationService());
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

    private static SensorCatalog Catalog(int version) => new(version,
        [new HardwareInfo("lhm:/cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
        [new SensorInfo("lhm:/a", "lhm:/cpu", "Package", SensorKind.Power, "W", "lhm", null)]);

    [Fact]
    public void NewCatalogKeepsValuesMinMaxAndHistory()
    {
        _store.ApplyCatalog(Catalog(1));
        _store.SensorsById["lhm:/a"].Update(50, 20, 80, 1000);
        var calculated = _store.SensorsById[_sum.SensorId];
        calculated.Update(50, 20, 80, 1000);

        _store.ApplyCatalog(Catalog(2));

        var sensor = _store.SensorsById["lhm:/a"];
        Assert.Equal(50, sensor.Value);
        Assert.Equal(80, sensor.Max);
        Assert.Equal(1, sensor.History.Count);
        Assert.Same(calculated, _store.SensorsById[_sum.SensorId]);
        Assert.Equal(1, calculated.History.Count);
        Assert.Equal(2, _store.Sensors.Count);
    }

    [Fact]
    public void EmptyCatalogOfAStartingCollectorKeepsTheSensors()
    {
        _store.ApplyCatalog(Catalog(1));

        _store.ApplyCatalog(SensorCatalog.Empty);

        Assert.Equal(2, _store.Sensors.Count);
    }

    [Fact]
    public void ACoresLoad_IsThatOfItsBusiestThread()
    {
        SensorInfo Load(string name) => new("lhm:/" + name, "lhm:/cpu", name, SensorKind.Load, "%", "lhm", null);
        SensorCatalog Threads(int version) => new(version, [new HardwareInfo("lhm:/cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
            [Load("CPU Core #1 Thread #1"), Load("CPU Core #1 Thread #2"), Load("CPU Core #2")]);
        _store.ApplyCatalog(Threads(1));
        var second = _store.SensorsById["lhm:/CPU Core #1 Thread #2"];
        _store.SensorsById["lhm:/CPU Core #1 Thread #1"].Update(0, 0, 10, 1000);
        second.Update(100, 0, 100, 1000);
        _store.UpdateCoreLoads(1000);

        var cores = CoreMap.Cores(_store.Sensors);
        Assert.Equal((100f, 100f), (cores[0].Load!.Value, cores[0].Load!.Max));
        Assert.Same(_store.SensorsById["lhm:/CPU Core #2"], cores[1].Load);
        Assert.DoesNotContain(cores[0].Load!, _store.Sensors); // no list or picker offers it
        Assert.Same(cores[0].Load, _store.SensorsById[cores[0].Load!.Id]);

        _store.ApplyCatalog(Threads(2)); // reconnected
        Assert.Equal(100, CoreMap.Cores(_store.Sensors)[0].Load!.Value);
    }
}
