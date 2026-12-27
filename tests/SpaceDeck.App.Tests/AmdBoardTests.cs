using System.IO;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>What the motherboards of AMD PCs report, by LibreHardwareMonitor 0.9.6's names, and that the owner's own PC shows what it did.</summary>
public sealed class AmdBoardTests
{
    private const HardwareKind Chip = HardwareKind.SuperIo;
    private const HardwareKind Ec = HardwareKind.EmbeddedController;

    /// <summary>One reading: its device, kind, number there, name, and what it reads (null: nothing).</summary>
    private sealed record Reading(string Device, HardwareKind Hardware, SensorKind Kind, int Index, string Name, float? Value)
    {
        public string Id => $"{Device}/{Kind.ToString().ToLowerInvariant()}/{Index}";
    }

    private static IEnumerable<Reading> Fans(string device, params (string Name, float? Rpm)[] fans) =>
        fans.Select((f, i) => new Reading(device, Chip, SensorKind.Fan, i, f.Name, f.Rpm));

    private static readonly Reading Cpu = new("lhm:/amdcpu/0", HardwareKind.Cpu, SensorKind.Temperature, 0, "Core (Tctl/Tdie)", 60);

    /// <summary>MSI Z790-A, NCT6687D, with a Lian Li cooler that reports its pump too.</summary>
    private static Reading[] OwnersPc(float? header = 3000) =>
    [
        new("lhm:/lpc/nct6687d/0", Chip, SensorKind.Temperature, 1, "System", 38),
        .. Fans("lhm:/lpc/nct6687d/0", ("CPU Fan", 1200), ("Pump Fan", header), ("System Fan #1", 700), ("System Fan #2", 0), ("System Fan #3", 0), ("System Fan #4", 0), ("System Fan #5", 0), ("System Fan #6", 900)),
        new("lhm:/lpc/nct6687d/0", Chip, SensorKind.Control, 1, "Pump Fan", 100),
        new("lhm:/intelcpu/0", HardwareKind.Cpu, SensorKind.Temperature, 0, "CPU Package", 60),
        new("lianli:/LianLi/0", HardwareKind.Cooler, SensorKind.Fan, 0, "Lian Li GA II LCD Pump RPM", 3056),
        new("lianli:/LianLi/0", HardwareKind.Cooler, SensorKind.Fan, 1, "Lian Li GA II LCD Fan RPM", 1500),
        new("lhm:/gpu-nvidia/0", HardwareKind.Gpu, SensorKind.Fan, 0, "GPU Fan 1", 1000),
    ];

    /// <summary>The dashboard page of a PC without a collector or the real settings.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private readonly AppSettings _settings = new();
        private readonly FanProfileService _fans;
        private readonly DialogService _dialogs;
        private Reading[] _readings = [];
        private int _version;
        private long _time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public Pc(string board, params Reading[] readings)
        {
            AppSettings.UseDirectory(_folder);
            Board = board;
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, _settings, customizations);
            _fans = new FanProfileService(_settings);
            _dialogs = new DialogService(Store, _settings, _fans);
            Repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            Dashboards = new DashboardViewModel(Store, _fans, Repository, _dialogs, _settings, new SensorLinker(customizations, _settings));
            Store.ShowSettling(true);
            Find(readings);
        }

        public string Board { get; }

        public AppSettings Settings => _settings;

        public SensorStore Store { get; }

        public DashboardRepository Repository { get; }

        public DashboardViewModel Dashboards { get; }

        public DashboardDocument First => Dashboards.Dashboards[0].Document;

        /// <summary>A sensor list, without values yet.</summary>
        public void Find(params Reading[] readings)
        {
            _readings = readings;
            Store.ApplyCatalog(new SensorCatalog(++_version,
                [new HardwareInfo("lhm:/motherboard", Board, HardwareKind.Motherboard, null, "lhm"),
                    .. readings.DistinctBy(r => r.Device).Select(r => new HardwareInfo(r.Device, r.Device, r.Hardware, null, "lhm"))],
                [.. readings.Select(r => new SensorInfo(r.Id, r.Device, r.Name, r.Kind, "", "lhm", r.Kind == SensorKind.Voltage ? VoltageRails.InferNominal(r.Name) : null))]));
        }

        public void Read()
        {
            float?[] values = [.. _readings.Select(r => r.Value)];
            Store.OnValues(new ValuesMessage(_version, 0, _time += 1000, values, values, values, null));
            WpfApp.Settle();
        }

        /// <summary>Other values for the same sensor list.</summary>
        public void Read(params Reading[] readings)
        {
            Assert.Equal(_readings.Select(r => r.Id), readings.Select(r => r.Id));
            _readings = readings;
            Read();
        }

        public string? PumpTile => First.Tiles.Find(t => t.Title is "Pump" or "Board pump" or "Cooler pump") is { } tile ? NameOf(tile.Sensors[0]) : null;

        public string NameOf(string id) => Store.SensorsById[id].OriginalName;

        public IReadOnlyList<string> Rows(SectionKind kind, string? layout = null) =>
            [.. Sections.Plan(new TileSpec { Type = WidgetType.Section, Section = kind.Key, Layout = layout }, Store.Sensors).Rows.Select(r => r.Label)];

        public DiagnosticsViewModel Checks()
        {
            var page = new DiagnosticsViewModel(Store, _fans, _settings, _dialogs, new ReplayRecorder(_client));
            page.Refresh();
            return page;
        }

        public void Dispose()
        {
            _fans.Dispose();
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(true, "Board pump")]
    [InlineData(false, "Pump")]
    public void TheOwnersPc_ShowsWhatItDid(bool newLook, string title) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc("MSI PRO Z790-A WIFI (MS-7E07)", OwnersPc());
        var before = DashboardRepository.Serialize(pc.First);
        pc.Read();
        pc.Store.ShowSettling(false);
        pc.Read();
        Assert.Equal(before, DashboardRepository.Serialize(pc.First));
        Assert.Equal("Pump Fan", pc.PumpTile);
        Assert.Contains(pc.First.Tiles, t => t.Title == title);
        Assert.Equal("Pump Fan", DefaultDashboard.PumpToShow(DefaultDashboard.Pumps(pc.Store.Sensors))!.OriginalName);
        Assert.Equal(["System"], pc.First.Tiles.Where(t => t.Title == "System").Select(t => pc.NameOf(t.Sensors[0])));

        var fans = pc.First.Tiles.Single(t => t.Type == WidgetType.Fans);
        Assert.Equal(["CPU Fan", "Pump Fan", "System Fan #1", "System Fan #2", "System Fan #3", "System Fan #4", "System Fan #5", "System Fan #6"], fans.Sensors.Select(pc.NameOf));
        static IEnumerable<string> Picks(DashboardDocument doc) => doc.Tiles.Select(t => $"{t.Title} {t.Col} {t.Row} {t.ColSpan} {t.RowSpan} {string.Join(' ', t.Sensors)}");
        Assert.Equal(Picks(DefaultDashboard.Create(pc.Store.Sensors, as030: true)), Picks(DefaultDashboard.Create(pc.Store.Sensors)));
        Assert.Equal("Pump Fan", pc.Store.Sensors.Single(s => s.OriginalName == "Pump Fan" && s.Kind == SensorKind.Fan).Duty?.OriginalName);
        Assert.Null(pc.Store.Sensors.Single(s => s.OriginalName == "CPU Fan").Duty);
    });

    [Fact]
    public void AnEmptyPumpHeader_GivesWayToTheCoolersPump() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("MSI PRO Z790-A WIFI (MS-7E07)", OwnersPc(header: 0));
        Assert.Equal("Pump Fan", pc.PumpTile); // nobody knows yet
        pc.Read();
        Assert.Equal("Lian Li GA II LCD Pump RPM", pc.PumpTile);
        Assert.Contains(pc.Repository.LoadAll()[0].Tiles, t => t.Title == "Cooler pump");
        Assert.Equal("Lian Li GA II LCD Pump RPM", DefaultDashboard.PumpToShow(DefaultDashboard.Pumps(pc.Store.Sensors))!.OriginalName);
    });

    [Fact]
    public void WithoutAnyPump_TheEmptyHeadersTileGoes_OnceAPumpHadItsTime() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("ASUS ROG STRIX X870E-E GAMING WIFI", [Cpu, .. Fans("lhm:/lpc/nct6701d/0", ("CPU Fan", 1200), ("AIO Pump", 0))]);
        pc.Read();
        Assert.Equal("AIO Pump", pc.PumpTile);
        pc.Store.ShowSettling(false);
        pc.Read();
        Assert.Null(pc.PumpTile);
        Assert.Null(DefaultDashboard.PumpToShow(DefaultDashboard.Pumps(pc.Store.Sensors)));
    });

    [Fact]
    public void OfTwoPumpHeaders_TheOneThatTurnsIsShown() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("ASUS ROG CROSSHAIR X870E APEX", [Cpu, .. Fans("lhm:/lpc/nct6701d/0", ("CPU Fan", 1200), ("Water Pump", 0), ("AIO Pump", 2900))]);
        pc.Read();
        Assert.Equal("AIO Pump", pc.PumpTile);
    });

    [Fact]
    public void ADashboardSomebodyChanged_KeepsItsPump() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("MSI PRO Z790-A WIFI (MS-7E07)", OwnersPc(header: 0));
        pc.Dashboards.Dashboards[0].Name = "Mine";
        pc.Read();
        Assert.Equal("Pump Fan", pc.PumpTile);
    });

    private static Reading[] TenHeaders() =>
        [Cpu, .. Fans("lhm:/lpc/nct6687dr/0", ("CPU Fan", 1200), ("Pump Fan #1", 3000), ("Chipset Fan", 0), ("EZ-Connect Fan", 0), ("System Fan #1", 700),
            ("System Fan #2", 0), ("System Fan #3", 0), ("System Fan #4", 0), ("System Fan #5", 0), ("System Fan #6", 900)),
            new("lhm:/lpc/nct6687dr/0", Chip, SensorKind.Control, 0, "CPU Fan", 40), new("lhm:/lpc/nct6687dr/0", Chip, SensorKind.Control, 1, "Pump Fan", 100)];

    [Fact]
    public void ABoardWithTenHeaders_ShowsAllOfThem() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("MSI MAG X870E TOMAHAWK WIFI", TenHeaders());
        var fans = pc.First.Tiles.Single(t => t.Type == WidgetType.Fans);
        Assert.Equal(10, fans.Sensors.Count);
        Assert.Equal("System Fan #6", pc.NameOf(fans.Sensors[^1]));
    });

    /// <summary>Gigabyte's X670E AORUS MASTER: LibreHardwareMonitor has no names for its two chips.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoChipsWithoutNames_AreToldApart_AndWhatTurnsComesFirst(bool newLook) => WpfApp.Run(newLook, () =>
    {
        const string A = "ITE IT8689E", B = "ITE IT87952E";
        using var pc = new Pc("Gigabyte X670E AORUS MASTER", [Cpu,
            .. Fans(A, ("Fan #1", 1200), ("Fan #2", 0), ("Fan #3", 800), ("Fan #4", 0), ("Fan #5", 0), ("Fan #6", 0)), new(A, Chip, SensorKind.Voltage, 8, "CMOS Battery", 3.1f),
            .. Fans(B, ("Fan #1", 0), ("Fan #2", 0), ("Fan #3", 1130)), new(B, Chip, SensorKind.Voltage, 8, "CMOS Battery", 3.05f)]);
        pc.Read();
        var tiles = pc.Dashboards.Dashboards[0].Tiles;
        var fans = tiles.Single(t => t.Spec.Type == WidgetType.Fans);
        string[] expected = ["Fan #1 · IT8689E", "Fan #3 · IT8689E", "Fan #3 · IT87952E", "Fan #2 · IT8689E", "Fan #4", "Fan #5", "Fan #6", "Fan #1 · IT87952E", "Fan #2 · IT87952E"];
        Assert.Equal(expected, fans.Readings.Select(r => r.Name));
        Assert.Equal(expected, fans.FanRows.Select(r => r.Name));
        var battery = Assert.Single(tiles.Single(t => t.Spec.Type == WidgetType.Rails).Readings);
        Assert.Equal((A, "CMOS Battery"), (battery.Sensor.HardwareId, battery.Name));
    });

    [Fact]
    public void APumpWhoseDutyHasAnotherName_StillHasIt() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("MSI MAG X870E TOMAHAWK WIFI", TenHeaders());
        SensorItem Fan(string name) => pc.Store.Sensors.Single(s => s.Kind == SensorKind.Fan && s.OriginalName == name);
        Assert.Equal("Pump Fan", Fan("Pump Fan #1").Duty?.OriginalName);
        Assert.Equal("CPU Fan", Fan("CPU Fan").Duty?.OriginalName);
        Assert.Null(Fan("Chipset Fan").Duty);
    });

    [Fact]
    public void ADutyWithAnotherFansName_IsNotTaken() => WpfApp.Run(true, () =>
    {
        const string Board = "lhm:/lpc/x/0";
        using var pc = new Pc("Board", [Cpu, .. Fans(Board, ("Fan A", 1), ("Fan B", 1)), new(Board, Chip, SensorKind.Control, 0, "Fan B", 50)]);
        SensorItem Fan(string name) => pc.Store.Sensors.Single(s => s.Kind == SensorKind.Fan && s.OriginalName == name);
        Assert.Null(Fan("Fan A").Duty);
        Assert.Equal("Fan B", Fan("Fan B").Duty?.OriginalName);
    });

    [Theory]
    [InlineData("System #1", Chip)] // Gigabyte
    [InlineData("Motherboard", Ec)] // ASUS
    public void TheBoardsTemperature_IsFoundUnderItsOtherNames(string name, HardwareKind hardware) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("Board", Cpu, new("lhm:/lpc/x/0", hardware, SensorKind.Temperature, 0, name, 36));
        Assert.Equal(name, pc.NameOf(pc.First.Tiles.Single(t => t.Title == "System").Sensors[0]));
    });

    /// <summary>An untouched automatic dashboard of 0.3.0: what this version chooses differently doesn't come into it, a new device does.</summary>
    [Fact]
    public void ADashboardMadeBeforeTheUpdate_StaysAsItIs() => WpfApp.Run(true, () =>
    {
        Reading[] board = [new("lhm:/lpc/x/0", Chip, SensorKind.Temperature, 0, "System #1", 36), .. TenHeaders()];
        using var pc = new Pc("Board", board);
        pc.First.Tiles = DefaultDashboard.Create(pc.Store.Sensors, as030: true).Tiles;
        AutomaticLayout.Mark(pc.First);
        pc.Store.ShowSettling(false);
        pc.Read(); // the check for the pump is over
        var before = DashboardRepository.Serialize(pc.First);
        pc.Find(board);
        Assert.Equal(before, DashboardRepository.Serialize(pc.First));

        pc.Find([.. board, new("lhm:/amdcpu/0", HardwareKind.Cpu, SensorKind.Power, 0, "Package", 80)]);
        Assert.Contains(pc.First.Tiles, t => t.Title == "CPU power");
        Assert.Contains(pc.First.Tiles, t => t.Title == "System");
    });

    private static Reading[] Crosshair(float? waterOut) =>
    [
        new("lhm:/lpc/nct6798d/0", Chip, SensorKind.Temperature, 0, "CPU", 60),
        .. Fans("lhm:/lpc/nct6798d/0", ("CPU Fan", 1100)),
        new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 0, "Chipset", 58),
        new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 1, "CPU", 61),
        new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 2, "T Sensor", null),
        new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 3, "Water In", null),
        new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 4, "Water Out", waterOut),
        new("lhm:/lpc/ec", Ec, SensorKind.Fan, 0, "Chipset Fan", 2500),
        Cpu,
    ];

    [Fact]
    public void WithoutAProbe_ThereIsNoCoolant() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("ASUS ROG CROSSHAIR VIII HERO", Crosshair(null));
        pc.Read();
        pc.Store.ShowSettling(false);
        Assert.DoesNotContain("Coolant", pc.Rows(Sections.Cooling, SectionLayouts.Part));
        var starter = DefaultDashboard.CreateStarter(DashboardStarter.WideScreen, pc.Store.Sensors).Document;
        Assert.DoesNotContain("Coolant", starter.Tiles.Single(t => t.Section == "cooling").BigRows!);
    });

    [Fact]
    public void TheProbeThatIsThere_IsTheCoolant_AlsoOnATileMadeBeforeItsFirstReading() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("ASUS ROG CROSSHAIR VIII HERO", Crosshair(31));
        using var tile = new SectionTile(new TileSpec { Type = WidgetType.Section, Section = "cooling", Layout = SectionLayouts.Part }, pc.Store);
        SensorItem? Shown() => tile.Part.Big.Concat(tile.Part.Rows).FirstOrDefault(r => r.Key == "Coolant")?.Sensor;
        Assert.Null(Shown());
        pc.Read();
        Assert.Equal("Water Out", Shown()?.OriginalName);
    });

    [Fact]
    public void TheMotherboardSection_HasWhatOnlyTheEmbeddedControllerReads() => WpfApp.Run(() =>
    {
        using var pc = new Pc("ASUS ROG CROSSHAIR VIII HERO", Crosshair(null));
        pc.First.Tiles = [new TileSpec { Type = WidgetType.Section, Section = "motherboard" }];
        pc.Dashboards.Dashboards[0].Rebuild(); // before the first readings
        pc.Read();
        Assert.Equal(["CPU", "Chipset", "CPU Fan", "Chipset Fan"], pc.Dashboards.Dashboards[0].Tiles[0].Section!.Rows.Select(r => r.Label));
    });

    [Fact]
    public void AnInputOfTheChipThatNeverReads_DoesntHideTheEmbeddedControllers() => WpfApp.Run(() =>
    {
        const HardwareKind chip = HardwareKind.SuperIo;
        using var pc = new Pc("ASUS ROG CROSSHAIR VIII HERO", Cpu,
            new("lhm:/lpc/nct6798d/0", chip, SensorKind.Temperature, 0, "Motherboard", null),
            new("lhm:/lpc/nct6798d/0", chip, SensorKind.Temperature, 1, "CPU", 45),
            new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 0, "Motherboard", 38),
            new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 1, "CPU", 46));
        pc.First.Tiles = [new TileSpec { Type = WidgetType.Section, Section = "motherboard" }];
        pc.Read();
        pc.Dashboards.Dashboards[0].Rebuild();
        var rows = pc.Dashboards.Dashboards[0].Tiles[0].Section!.Rows;
        Assert.Equal(["Motherboard", "CPU", "Motherboard"], rows.Select(r => r.Label));
    });

    [Theory]
    [InlineData("Framework FRANMFCP02", true)]
    [InlineData("ASUS ROG CROSSHAIR X670E HERO", false)] // its chip is missing: the embedded controller has one fan of many
    public void AFrameworkPc_HasItsFansOnTheEmbeddedController(string board, bool isRead) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(board, Cpu, new("lhm:/lpc/ec", Ec, SensorKind.Fan, 0, "Fan 1", 1200));
        pc.Read();
        var line = pc.Checks().Checks.Single(c => c.Title == "Motherboard fans and voltages");
        Assert.Equal(isRead ? DiagnosticState.Ok : DiagnosticState.Warning, line.State);
        Assert.Contains(Sections.Available(pc.Store.Sensors), c => c.Kind == Sections.Motherboard);
    });

    private static Reading[] TwoPumps(float water, float aio) => [Cpu, .. Fans("lhm:/lpc/nct6701d/0", ("CPU Fan", 1200), ("Water Pump", water), ("AIO Pump", aio))];

    [Fact]
    public void ThePumpIsChosenOnce_AlsoWhileStillStarting() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("ASUS ROG CROSSHAIR X870E APEX", TwoPumps(0, 2900));
        pc.Read();
        Assert.Equal("AIO Pump", pc.PumpTile);
        var tiles = pc.First.Tiles;
        pc.Read(TwoPumps(2000, 0));
        pc.Read(TwoPumps(0, 2900));
        pc.Store.ShowSettling(false);
        pc.Read(TwoPumps(2000, 0));
        Assert.Same(tiles, pc.First.Tiles);
    });

    /// <summary>The graphics card's reader starts again just when the fans are chosen.</summary>
    [Fact]
    public void ACardThatIsGoneForAMoment_KeepsItsTiles() => WpfApp.Run(true, () =>
    {
        Reading card = new("lhm:/gpu-nvidia/0", HardwareKind.Gpu, SensorKind.Temperature, 0, "GPU Core", 50);
        using var pc = new Pc("ASUS ROG STRIX X870E-E GAMING WIFI", [.. TwoPumps(0, 2900), card]);
        pc.Find(TwoPumps(0, 2900));
        pc.Read();
        Assert.Contains(pc.First.Tiles, t => t.Sensors.Contains(card.Id));
        pc.Find([.. TwoPumps(0, 2900), card]);
        pc.Read();
        Assert.Contains(pc.First.Tiles, t => t.Sensors.Contains(card.Id));
        Assert.Equal("AIO Pump", pc.PumpTile);
    });

    /// <summary>What is still missing when the start is over doesn't matter any more: nothing changes by itself afterwards.</summary>
    [Fact]
    public void TheChoice_EndsWithTheStart() => WpfApp.Run(true, () =>
    {
        Reading card = new("lhm:/gpu-nvidia/0", HardwareKind.Gpu, SensorKind.Temperature, 0, "GPU Core", 50);
        using var pc = new Pc("ASUS ROG STRIX X870E-E GAMING WIFI", [.. TwoPumps(0, 2900), card]);
        pc.Find(TwoPumps(0, 2900));
        pc.Read();
        pc.Store.ShowSettling(false);
        pc.Read();
        var tiles = pc.First.Tiles;
        pc.Find([.. TwoPumps(0, 2900), card]);
        pc.Read();
        Assert.Same(tiles, pc.First.Tiles);
        Assert.Contains(tiles, t => t.Sensors.Contains(card.Id));
    });

    /// <summary>The motherboard comes only after PawnIO was installed, long after the start.</summary>
    [Theory]
    [InlineData(2900)]
    [InlineData(0)] // also an empty header's: a dashboard that was completed isn't touched again
    public void ABoardThatComesLater_BringsItsPump_AndTheDashboardStaysSo(float rpm) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc("ASUS ROG STRIX X870E-E GAMING WIFI", Cpu);
        pc.Read();
        pc.Store.ShowSettling(false);
        pc.Read();
        pc.Find([Cpu, .. Fans("lhm:/lpc/nct6701d/0", ("CPU Fan", 1200), ("AIO Pump", null))]);
        Assert.Equal("AIO Pump", pc.PumpTile);
        var tiles = pc.First.Tiles;
        pc.Read();
        pc.Read([Cpu, .. Fans("lhm:/lpc/nct6701d/0", ("CPU Fan", 1200), ("AIO Pump", rpm))]);
        Assert.Same(tiles, pc.First.Tiles);
    });

    /// <summary>A fan's speed counts only after a few readings, the temperatures at once.</summary>
    [Fact]
    public void AnEmbeddedControllersFanThatComesLater_JoinsTheMotherboardSection() => WpfApp.Run(() =>
    {
        Reading[] board = Crosshair(null);
        Reading[] first = [.. board.Select(r => r.Name == "Chipset Fan" ? r with { Value = null } : r)];
        using var pc = new Pc("ASUS ROG CROSSHAIR VIII HERO", first);
        pc.First.Tiles = [new TileSpec { Type = WidgetType.Section, Section = "motherboard" }];
        pc.Dashboards.Dashboards[0].Rebuild();
        pc.Read();
        var tile = pc.Dashboards.Dashboards[0].Tiles[0];
        Assert.Contains("Chipset", tile.Section!.Rows.Select(r => r.Label));
        pc.Read(board);
        Assert.Same(tile, pc.Dashboards.Dashboards[0].Tiles[0]); // together with whatever else comes
        pc.Store.ShowSettling(false);
        pc.Read(board);
        tile = pc.Dashboards.Dashboards[0].Tiles[0];
        Assert.Contains("Chipset Fan", tile.Section!.Rows.Select(r => r.Label));
        pc.Read(Crosshair(31));
        Assert.Same(tile, pc.Dashboards.Dashboards[0].Tiles[0]); // that was the last time
    });

    /// <summary>Gigabyte's MA790X-DS4 has two duties for the processor's fan, the second under the number of another fan.</summary>
    [Fact]
    public void ADutyNamedForAnotherFan_IsNotTaken() => WpfApp.Run(true, () =>
    {
        const string Board = "lhm:/lpc/it8718f/0";
        using var pc = new Pc("Gigabyte GA-MA790X-DS4", [Cpu, .. Fans(Board, ("CPU Fan", 1200), ("System Fan #1", 800), ("System Fan #2", 700)),
            new(Board, Chip, SensorKind.Control, 0, "CPU Fan DC Control", 50), new(Board, Chip, SensorKind.Control, 1, "System Fan #1 Control", 50), new(Board, Chip, SensorKind.Control, 2, "CPU Fan PWM Control", 50)]);
        SensorItem Fan(string name) => pc.Store.Sensors.Single(s => s.Kind == SensorKind.Fan && s.OriginalName == name);
        Assert.Equal("CPU Fan DC Control", Fan("CPU Fan").Duty?.OriginalName);
        Assert.Equal("System Fan #1 Control", Fan("System Fan #1").Duty?.OriginalName);
        Assert.Null(Fan("System Fan #2").Duty);
    });

    /// <summary>The chip's own reading takes the place of the controller's, also when it comes later.</summary>
    [Fact]
    public void AReadingBothHave_IsShownOnce_AlsoWhenTheChipsComesLater() => WpfApp.Run(() =>
    {
        Reading[] Board(float? chip) => [Cpu, new("lhm:/lpc/nct6798d/0", Chip, SensorKind.Temperature, 0, "Motherboard", chip), new("lhm:/lpc/ec", Ec, SensorKind.Temperature, 0, "Motherboard", 36)];
        using var pc = new Pc("ASUS ROG CROSSHAIR VIII HERO", Board(null));
        pc.First.Tiles = [new TileSpec { Type = WidgetType.Section, Section = "motherboard" }];
        pc.Dashboards.Dashboards[0].Rebuild();
        pc.Read();
        pc.Read(Board(37));
        pc.Store.ShowSettling(false);
        pc.Read(Board(37));
        Assert.Single(pc.Dashboards.Dashboards[0].Tiles[0].Section!.Rows);
    });

    [Fact]
    public void ADutyOfFanTen_IsNotTakenForFanOnes() => WpfApp.Run(true, () =>
    {
        const string Board = "lhm:/lpc/x/0";
        using var pc = new Pc("Board", [Cpu, .. Fans(Board, ("System Fan #1", 1), ("System Fan #10", 1), ("CPU Fan", 1), ("CPU Fan #2", 1)),
            new(Board, Chip, SensorKind.Control, 1, "System Fan #10 PWM", 50), new(Board, Chip, SensorKind.Control, 3, "CPU Fan #2 PWM", 50)]);
        string? Duty(string name) => pc.Store.Sensors.Single(s => s.Kind == SensorKind.Fan && s.OriginalName == name).Duty?.OriginalName;
        Assert.Equal((null, "System Fan #10 PWM", null, "CPU Fan #2 PWM"), (Duty("System Fan #1"), Duty("System Fan #10"), Duty("CPU Fan"), Duty("CPU Fan #2")));
    });

    /// <summary>"System Fan #5 / Pump" with a case fan that its curve stops, as on Gigabyte's X570 boards.</summary>
    [Fact]
    public void ACaseFanOnAHeaderThatTakesEither_MayStop_UntilItIsNamedAPump() => WpfApp.Run(true, () =>
    {
        const string Board = "lhm:/lpc/it8792e/0";
        Reading[] Pc570(float rpm) => [Cpu, .. Fans("lhm:/lpc/it8688e/0", ("CPU Fan", 1200)), .. Fans(Board, ("System Fan #5 / Pump", rpm)), new(Board, Chip, SensorKind.Control, 0, "System Fan #5 / Pump", 0)];
        using var pc = new Pc("Gigabyte X570 AORUS PRO", Pc570(900));
        using var alerts = new AlertService(pc.Store, pc.Settings, WpfApp.SilentTray(), new SensorLinker(pc.Store.Customizations, pc.Settings), new NtfyService(pc.Settings));
        pc.Find(Pc570(900));
        pc.Read();
        pc.Find(Pc570(0));
        pc.Read();
        var fan = pc.Store.SensorsById[$"{Board}/fan/0"];
        Assert.Null(fan.Rule);
        Assert.Equal((ReadingStateKind.StoppedFan, ValueLevel.Normal), (fan.State.Kind, fan.Level));
        Assert.Null(pc.PumpTile);

        pc.Store.Customizations.Set(fan.Id, new SpaceDeck.Core.Customization.SensorOverride { Name = "AIO pump" });
        Assert.Equal(200, fan.Rule?.CriticalBelow);
        Assert.Equal(ReadingStateKind.Live, fan.State.Kind);
        Assert.Equal(fan, DefaultDashboard.Pumps(pc.Store.Sensors).Single());
        pc.Store.Customizations.Set(fan.Id, new SpaceDeck.Core.Customization.SensorOverride { Name = "Front fan" });
        Assert.Null(fan.Rule);
    });
}
