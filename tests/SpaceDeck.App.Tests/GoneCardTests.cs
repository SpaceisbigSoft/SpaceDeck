using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.Tests;

/// <summary>A graphics card that is gone: which one it is, which tiles are its own, and what the status line offers for them.</summary>
public sealed class GoneCardTests
{
    private const string Card = "NVIDIA GeForce RTX 3060 Ti";
    private const string First = "lhm:/gpu-nvidia/0";
    private const string Second = "lhm:/gpu-nvidia/1";
    private const string Amd = "lhm:/gpu-amd/0";
    private const string Fan = "lhm:/lpc/fan/9";
    private const string Core = "/temperature/0";
    private const string HotSpot = "/temperature/2";

    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private readonly AlertService _alerts;
        private int _version;
        private long _now = Environment.TickCount64;

        public Pc(params TileSpec[] tiles)
        {
            AppSettings.UseDirectory(_folder);
            var settings = new AppSettings();
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, customizations);
            Catalog(true, (First, Card), (Second, Card), (Amd, "AMD Radeon RX 6600"));
            Store.ShowSettling(false);
            var repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            repository.Save(new DashboardDocument { Id = "main", Name = "Main", Tiles = [.. tiles] });
            var fans = new FanProfileService(settings);
            var linker = new SensorLinker(customizations, settings);
            _alerts = new AlertService(Store, settings, WpfApp.SilentTray(), linker, new NtfyService(settings));
            Dashboards = new DashboardViewModel(Store, fans, repository, new DialogService(Store, settings, fans), settings, linker);
            var recorder = new RecordingService(Store);
            Status = new StatusLineService(Store, _alerts, new AutomationService(settings, fans, Store, _alerts, recorder), recorder, Dashboards) { ClockMs = () => _now };
            Store.ConnectionState = ConnectionState.Connected;
            Store.LastUpdate = DateTime.Now;
            ForgetNotices();
        }

        public SensorStore Store { get; }

        public DashboardViewModel Dashboards { get; }

        public StatusLineService Status { get; }

        public DashboardDocumentViewModel Main => Dashboards.Dashboards[0];

        public TileViewModel Tile(string id) => Main.Tiles.Single(t => t.Id == id);

        /// <summary>The board with or without its fan, and these cards; one whose name ends in "!" has lost its hot spot.</summary>
        public void Catalog(bool hasFan, params (string Id, string Name)[] cards) => Store.ApplyCatalog(new SensorCatalog(++_version,
            [new HardwareInfo("lhm:/lpc", "Board", HardwareKind.SuperIo, null, "lhm"), .. cards.Select(c => new HardwareInfo(c.Id, c.Name.TrimEnd('!'), HardwareKind.Gpu, null, "lhm"))],
            [
                new SensorInfo("lhm:/lpc/fan/1", "lhm:/lpc", "System Fan #1", SensorKind.Fan, "RPM", "lhm", null),
                .. hasFan ? new[] { new SensorInfo(Fan, "lhm:/lpc", "System Fan #9", SensorKind.Fan, "RPM", "lhm", null) } : [],
                .. cards.Select(c => new SensorInfo(c.Id + Core, c.Id, "GPU Core", SensorKind.Temperature, "°C", "lhm", null)),
                .. cards.Where(c => !c.Name.EndsWith('!')).Select(c => new SensorInfo(c.Id + HotSpot, c.Id, "GPU Hot Spot", SensorKind.Temperature, "°C", "lhm", null)),
            ]));

        /// <summary>The status line with the dashboard open, after the wait for a card that comes back.</summary>
        public StatusLine Look()
        {
            _now += DeviceWait.DurationMs;
            Status.OpenDashboardId = null;
            WpfApp.Settle();
            Status.OpenDashboardId = "main";
            WpfApp.Settle();
            return Status.Line;
        }

        public void Dispose()
        {
            _alerts.Dispose();
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    /// <summary>Another test's unreadable file would come first in the line.</summary>
    internal static void ForgetNotices()
    {
        while (StorageNotices.Shared.Current is not null)
        {
            StorageNotices.Shared.Dismiss();
        }
    }

    private static TileSpec Number(string id, string sensor, string? card = Card) => new() { Id = id, Type = WidgetType.BigNumber, Sensors = [sensor], HardwareName = card };

    private static TileSpec List(string id, params string[] sensors) => new()
    {
        Id = id, Type = WidgetType.List, Sensors = [.. sensors],
        SensorDevices = sensors.Where(s => s.Contains("gpu", StringComparison.Ordinal)).ToDictionary(s => s, s => s.StartsWith(Amd, StringComparison.Ordinal) ? "AMD Radeon RX 6600" : Card),
    };

    /// <summary>Two cards of one model: the one that is gone is missed although its twin is there, and each has its own tiles.</summary>
    [Fact]
    public void OneOfTwoEqualCards_IsMissed_AndOnlyItsTilesAreIts() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Number("a", First + Core), Number("b", Second + Core), Number("c", Second + HotSpot));
        pc.Catalog(true, (First, Card), (Amd, "AMD Radeon RX 6600"));
        pc.Look();
        var line = pc.Look(); // the twin is seen all the time
        Assert.Equal((StatusSeverity.Warning, "Graphics card not found: RTX 3060 Ti. 2 tiles have no readings."), (line.Severity, line.Text));
        Assert.Equal(["b", "c"], pc.Main.TilesOf(line.Second!.Device!).Select(t => t.Id).Order(StringComparer.Ordinal));

        pc.Catalog(true, (Amd, "AMD Radeon RX 6600"));
        pc.Look();
        line = pc.Look();
        Assert.Contains("1 more problem.", line.Text, StringComparison.Ordinal);
        Assert.Equal(2, pc.Status.Alerts.Count(a => a.Row.Text.StartsWith("Graphics card not found: RTX 3060 Ti.", StringComparison.Ordinal)));
        var gone = pc.Tile("a").GoneCard!;
        Assert.Equal(["a"], pc.Main.TilesOf(gone.Key).Select(t => t.Id));
        Assert.StartsWith("Remove the tile of RTX 3060 Ti from", pc.Dashboards.RemoveQuestion(gone.Key, pc.Main), StringComparison.Ordinal);
        Assert.Equal("RTX 3060 Ti", gone.ShortName);
    });

    /// <summary>The collector tells the switch first and opens the card afterwards. One that then doesn't come is missing as ever.</summary>
    [Fact]
    public void ACardSwitchedOnAgain_IsWaitedFor_ThenMissed() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Number("a", First + Core));
        void Switch(bool isOn) => pc.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: isOn);
        Switch(true);
        Assert.False(pc.Store.IsSettling); // told for the first time: nothing was switched on
        Switch(false);
        Assert.False(pc.Store.IsSettling);
        pc.Catalog(true);
        pc.Look();
        Switch(true);
        var line = pc.Look();
        Assert.Equal((StatusSeverity.Waiting, "Waiting for RTX 3060 Ti."), (line.Severity, line.Text));

        pc.Store.ShowSettling(false);
        line = pc.Look();
        Assert.Equal((StatusSeverity.Warning, "Graphics card not found: RTX 3060 Ti. 1 tile has no readings."), (line.Severity, line.Text));
    });

    /// <summary>The card is there and only one of its sensors isn't: as before, information and a button on the tile.</summary>
    [Fact]
    public void ACardThatLostOneSensor_IsNotGone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Number("a", First + HotSpot), List("b", First + Core, First + HotSpot));
        pc.Catalog(true, (First, Card + "!"), (Amd, "AMD Radeon RX 6600!"));
        var line = pc.Look();
        Assert.Equal((StatusSeverity.Info, "Not found: RTX 3060 Ti."), (line.Severity, line.Text));
        Assert.Equal((false, null, true), (pc.Tile("a").IsQuiet, pc.Tile("a").GoneCard, pc.Tile("a").CanReplace));
        Assert.True(pc.Tile("b").NeedsRepair);
    });

    /// <summary>The status line has the buttons for the cards, the tile only the one for the fan.</summary>
    [Fact]
    public void ATileWithMoreThanOneMissing_HasAButtonOnlyForWhatIsNoCard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(List("cards", First + Core, Amd + Core), List("mixed", First + Core, Fan), List("some", First + Core, Fan, "lhm:/lpc/fan/1"));
        pc.Catalog(false, (Second, "NVIDIA GeForce RTX 4070"));
        pc.Store.ShowSettling(false);

        var cards = pc.Tile("cards");
        Assert.Equal((true, null, 2), (cards.IsQuiet, cards.GoneCard, cards.MissingCards.Count)); // neither card's own
        Assert.Equal((false, false), (cards.CanChooseDevice, cards.CanReplace));

        var mixed = pc.Tile("mixed");
        Assert.Equal((false, null), (mixed.IsQuiet, mixed.GoneCard));
        Assert.Equal((false, true), (mixed.CanChooseDevice, mixed.CanReplace));
        Assert.Equal([Fan], mixed.SensorsToReplace(null));

        var some = pc.Tile("some");
        Assert.Equal((true, false), (some.NeedsRepair, some.RepairsDevice));
        Assert.Equal([Fan], some.SensorsToReplace(null));
        Assert.Equal([First + Core], some.SensorsToReplace(some.MissingCards[0].Device));
    });

    /// <summary>A tile that misses a card and a processor: its button, the button's words and its choices are all the processor's.</summary>
    [Fact]
    public void TheTilesButton_IsWhollyAboutTheOtherDevice() => WpfApp.Run(true, () =>
    {
        const string cpu = "lhm:/intelcpu/0", newCpu = "lhm:/amdcpu/0";
        using var pc = new Pc(List("both", First + Core, cpu + Core));
        void Processor(int version, string id, string name) => pc.Store.ApplyCatalog(new SensorCatalog(version, [new HardwareInfo(id, name, HardwareKind.Cpu, null, "lhm")],
            [new SensorInfo(id + Core, id, "Core (Tctl/Tdie)", SensorKind.Temperature, "°C", "lhm", null)]));
        Processor(11, cpu, "AMD Ryzen 5 7600");
        Processor(12, newCpu, "AMD Ryzen 9 9950X");
        var both = pc.Tile("both");
        Assert.Equal((true, "Choose processor…"), (both.CanChooseDevice, both.ChooseText)); // there is no other card, but another processor
        Assert.Equal([newCpu], pc.Main.DevicesFor(both).Select(d => d.Value));
    });

    /// <summary>"Choose card…" is about the card the line names, also on a tile that misses another one first.</summary>
    [Fact]
    public void ChooseCard_OpensTheChoicesForTheCardOfTheMessage() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(List("both", First + Core, Amd + HotSpot));
        pc.Catalog(true, (Second, "NVIDIA GeForce RTX 4070!")); // it has the core, but no hot spot
        var both = pc.Tile("both");
        Assert.Equal([true, false], both.MissingCards.Select(c => c.HasOther));

        (TileViewModel Tile, TileDevice? Device)? asked = null;
        pc.Main.ChooseDeviceRequested += (t, d) => asked = (t, d);
        pc.Main.AskForDevice(both.MissingCards[1].Device.Key);
        Assert.Null(asked); // nothing to choose for that one
        pc.Main.AskForDevice(both.MissingCards[0].Device.Key);
        Assert.Equal(First, asked?.Device?.Id);

        pc.Catalog(true, (Second, "NVIDIA GeForce RTX 4070"));
        both = pc.Tile("both");
        var amd = both.MissingCards[1].Device;
        pc.Main.AskForDevice(amd.Key);
        Assert.Equal(Amd, asked?.Device?.Id);
        Assert.Equal([Second], pc.Main.DevicesFor(both, amd).Select(d => d.Value));
        pc.Main.SetDevice(both, Second, missing: amd);
        Assert.Equal([First + Core, Second + HotSpot], pc.Main.Document.Tiles[0].Sensors); // the other one still misses its card
    });
}
