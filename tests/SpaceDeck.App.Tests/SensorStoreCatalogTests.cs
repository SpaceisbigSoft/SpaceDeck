using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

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
    public void ACoresLoad_IsThatOfItsBusiestThread() => WpfApp.Run(true, () =>
    {
        var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        store.ApplyCatalog(Threads(1));
        var second = store.SensorsById["lhm:/CPU Core #1 Thread #2"];
        store.SensorsById["lhm:/CPU Core #1 Thread #1"].Update(0, 0, 10, 1000);
        second.Update(100, 0, 100, 1000);
        store.UpdateCoreLoads(1000);

        var cores = CoreMap.Cores(store.Sensors);
        Assert.Equal((100f, 100f), (cores[0].Load!.Value, cores[0].Load!.Max));
        Assert.Same(store.SensorsById["lhm:/CPU Core #2"], cores[1].Load);
        Assert.DoesNotContain(cores[0].Load!, store.Sensors); // no list or picker offers it
        Assert.Same(cores[0].Load, store.SensorsById[cores[0].Load!.Id]);

        store.ApplyCatalog(Threads(2)); // reconnected
        Assert.Equal(100, CoreMap.Cores(store.Sensors)[0].Load!.Value);
    });

    [Fact]
    public void ResettingACoresPeak_ResetsItsThreads()
    {
        _store.ApplyCatalog(Threads(1));
        var core = CoreMapCore();
        Assert.Equal([core, "lhm:/CPU Core #1 Thread #1", "lhm:/CPU Core #1 Thread #2"], _store.WithThreads([core]));
        Assert.Equal(["lhm:/a"], _store.WithThreads(["lhm:/a"]));
        Assert.Null(_store.WithThreads(null));

        string CoreMapCore() => Assert.Single(_store.CoreLoadItems).Id;
    }

    [Fact]
    public async Task ARefusedReset_ResetsNothing()
    {
        _store.ApplyCatalog(Catalog(1));
        Tick(50);
        Tick(80);
        Tick(60);
        Assert.Equal(80, _store.SensorsById[_sum.SensorId].Max);

        Assert.Equal("Couldn't reach the collector.", await _store.ResetMinMaxAsync(null)); // nothing there: nothing reset either
        Tick(60);
        Assert.Equal(80, _store.SensorsById[_sum.SensorId].Max);

        _store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "", null, ChangesRefused: "Not from here.");
        Assert.Equal("Not from here.", await _store.ResetMinMaxAsync(null));
        Tick(60);
        Assert.Equal(80, _store.SensorsById[_sum.SensorId].Max);
    }

    [Fact]
    public void AReplacedInput_StartsTheCalculatedSensorAfresh()
    {
        _store.ApplyCatalog(Catalog(1));
        Tick(80);
        var before = _store.SensorsById[_sum.SensorId];
        _store.CalculatedSensors[0].Inputs[0] = "lhm:/gone"; // as SensorLinker does
        Tick(60);
        var after = _store.SensorsById[_sum.SensorId];
        Assert.NotSame(before, after);
        Assert.Equal((null, null), (after.Value, after.Max));
        Assert.Contains(after, _store.Sensors);
        Assert.DoesNotContain(before, _store.Sensors);
    }

    /// <summary>The app is busy while a reading and its repeat arrive: the reading must not be lost under it.</summary>
    [Fact]
    public void AReadingOvertakenByItsRepeat_StaysAReading() => WpfApp.Run(() =>
    {
        var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        store.ApplyCatalog(Catalog(1));
        store.OnValues(new ValuesMessage(1, 0, 1000, [97], [97], [97]));
        store.OnValues(new ValuesMessage(1, 1, 1001, [97], [97], [97], [97]));
        WpfApp.Settle();
        var sensor = store.SensorsById["lhm:/a"];
        Assert.Equal((97f, false), (sensor.Value, sensor.IsRepeated));

        store.OnValues(new ValuesMessage(1, 2, 3000, [null], [97], [97], [97])); // over 2 s late
        WpfApp.Settle();
        Assert.Equal((97f, true), (sensor.Value, sensor.IsRepeated));
    });

    private long _time = 1000;

    /// <summary>One reading, applied at once.</summary>
    private void Tick(float value)
    {
        _store.OnValues(new ValuesMessage(1, 0, _time += 1000, [value], [value], [value]));
        WpfApp.Settle();
    }

    [Fact]
    public void ACoresLoad_InTheClassicLook_IsItsFirstThreads_AsBefore() => WpfApp.Run(() =>
    {
        var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        store.ApplyCatalog(Threads(1));
        Assert.Same(store.SensorsById["lhm:/CPU Core #1 Thread #1"], CoreMap.Cores(store.Sensors)[0].Load);
    });

    private static SensorCatalog Threads(int version)
    {
        SensorInfo Load(string name) => new("lhm:/" + name, "lhm:/cpu", name, SensorKind.Load, "%", "lhm", null);
        return new(version, [new HardwareInfo("lhm:/cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
            [Load("CPU Core #1 Thread #1"), Load("CPU Core #1 Thread #2"), Load("CPU Core #2")]);
    }
}
