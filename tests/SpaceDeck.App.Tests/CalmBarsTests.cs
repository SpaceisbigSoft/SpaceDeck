using System.IO;
using System.Reflection;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Tests;

/// <summary>How a section's bars follow the readings in the new look: calmly, but never away from the truth.</summary>
public sealed class CalmBarsTests
{
    private const string Card = "lhm:/gpu-nvidia/calm";

    [Theory]
    [InlineData(1920, 100, 1)] // all it can give now
    [InlineData(1920, 60, 0.96)]
    [InlineData(1700, 100, 0.85)] // really slow
    public void AFansBar_IsFullALittleEarlierAtFullDuty(float rpm, float duty, double expected) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Read(fan: rpm, duty: duty);
        using var tile = pc.Section();
        var cell = Cell(tile, "Fan");
        Assert.Equal(expected, cell.Fraction, 10);
        pc.Read(fan: rpm, duty: duty);
        Assert.Equal(expected, cell.Fraction, 10);
        Assert.Equal($"{rpm:N0} RPM", cell.Text); // the number stays the reading

        using var bar = new ReadingBar(pc[SensorKind.Fan], null, pc.Store.Display);
        Assert.Equal(expected, bar.Position, 10); // the other pages show the same
    });

    [Fact]
    public void AWobble_MovesTheBarLittle_AndTheNumberAtOnce() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Read(load: 50);
        using var tile = pc.Section();
        var cell = Cell(tile, "Load");
        pc.Read(load: 50);
        Assert.Equal((0.5, "50 %"), (cell.Fraction, cell.Text));

        pc.Read(load: 60);
        Assert.Equal("60 %", cell.Text);
        Assert.InRange(cell.Fraction, 0.51, 0.55);

        // The same reading again: nothing changed, but the bar goes on.
        var before = cell.Fraction;
        pc.Read(load: 60);
        Assert.InRange(cell.Fraction, before + 0.01, 0.59);

        pc.Read(load: 50);
        Assert.Equal("50 %", cell.Text);
        Assert.InRange(cell.Fraction, 0.51, 0.59);
    });

    [Fact]
    public void AMissingReading_EmptiesTheBarAtOnce_AndTheNextOneFillsIt() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Read(load: 50);
        using var tile = pc.Section();
        var cell = Cell(tile, "Load");
        pc.Read(load: 50);

        pc.Read(load: null);
        Assert.True(double.IsNaN(cell.Fraction));
        pc.Read(load: 80);
        Assert.Equal(0.8, cell.Fraction, 10);
    });

    [Fact]
    public void PastALimit_TheBarIsTheReading_AndGoesOnFromThere() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc[SensorKind.Temperature].Rule = new AlertRule { SensorId = Pc.Id(SensorKind.Temperature), WarningAbove = 85, CriticalAbove = 95 };
        pc.Read(temperature: 60);
        using var tile = pc.Section();
        var cell = Cell(tile, "Temperature");
        pc.Read(temperature: 60);

        pc.Read(temperature: 87);
        Assert.Equal(BarState.Warning, cell.State.State);
        Assert.Equal(0.87, cell.Fraction, 10);

        pc.Read(temperature: 84);
        Assert.Equal(BarState.Warning, cell.State.State); // not clearly back yet
        pc.Read(temperature: 83);
        Assert.Equal(BarState.Normal, cell.State.State);
        Assert.InRange(cell.Fraction, 0.83, 0.87); // not back to where a calm bar would have been
    });

    [Fact]
    public void ADisposedTile_NoLongerListensToTheReadings() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Read(load: 50);
        var before = Listeners();
        var tile = pc.Section();
        Assert.NotEmpty(tile.Section!.Look.Rows);
        Assert.Equal(before + 1, Listeners());
        tile.Dispose();
        Assert.Equal(before, Listeners());

        int Listeners() => ((Delegate?)typeof(SensorStore).GetField(nameof(SensorStore.ValuesApplied), BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(pc.Store))?.GetInvocationList().Length ?? 0;
    });

    private static SectionCell Cell(TileViewModel tile, string key) => tile.Section!.Look.Rows.First(r => r.Row.Key == key).Bar!;

    /// <summary>A graphics card whose fan reaches 2,000 RPM at full duty; its readings come a second apart, as from the collector.</summary>
    private sealed class Pc : IDisposable
    {
        private static readonly SensorKind[] Kinds = [SensorKind.Temperature, SensorKind.Load, SensorKind.Fan, SensorKind.Control];

        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private long _time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        private long _sequence;

        public Pc()
        {
            AppSettings.UseDirectory(_folder);
            var settings = new AppSettings();
            settings.FanFullRpm[Id(SensorKind.Fan)] = 2000;
            FanScale.Initialize(settings, null!, _ => null);
            Store = new SensorStore(_client, settings, new SensorCustomizationService());
            ReadingStates.Attach(Store);
            Store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo(Card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")],
                [.. Kinds.Select(k => new SensorInfo(Id(k), Card, k is SensorKind.Fan or SensorKind.Control ? "GPU Fan" : "GPU Core", k, "", "lhm", null))]));
            Store.ShowSettling(false);
            Assert.Same(this[SensorKind.Control], this[SensorKind.Fan].Duty);
        }

        public SensorStore Store { get; }

        public SensorItem this[SensorKind kind] => Store.SensorsById[Id(kind)];

        public static string Id(SensorKind kind) => $"{Card}/{kind}";

        public TileViewModel Section()
        {
            string[] bars = ["Temperature", "Load", "Fan"];
            return new(new TileSpec { Type = WidgetType.Section, Section = "gpu", BarRows = [.. bars], BarNumberRows = [.. bars] }, Store, null!);
        }

        public void Read(float? temperature = 50, float? load = 20, float? fan = 1000, float? duty = 50)
        {
            float?[] values = [temperature, load, fan, duty]; // in the order of Kinds
            Store.OnValues(new ValuesMessage(1, ++_sequence, _time += 1000, values, values, values));
            WpfApp.Settle();
        }

        public void Dispose()
        {
            FanScale.Initialize(null!, null!, _ => null); // as before any test: nothing learned
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }
}
