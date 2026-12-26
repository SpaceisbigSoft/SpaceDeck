using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>After a new graphics card one replaced sensor is enough: the others follow, once the user has seen the list.</summary>
public sealed class RestOfDeviceTests
{
    private const string Card = "NVIDIA GeForce RTX 3060 Ti";
    private const string Nvidia = "lhm:/gpu-nvidia/0";
    private const string Amd = "lhm:/gpu-amd/0";
    private const string Cpu = "lhm:/intelcpu/0";

    /// <summary>Two dashboards, alert limits, a rule, a calculated sensor and History, all of a card that is then swapped.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

        public Pc()
        {
            AppSettings.UseDirectory(_folder);
            Settings = new AppSettings();
            Settings.AlertRules.Add(new AlertRule { SensorId = Nvidia + "/temperature/2", WarningAbove = 97 });
            Settings.Automation.Rules.Add(new AutomationRule { SensorId = Nvidia + "/load/0", Threshold = 80 });
            Settings.CalculatedSensors.Add(new CalculatedSensor { Id = "x", Inputs = [Cpu + "/power/0", Nvidia + "/power/0"], Kind = SensorKind.Power });
            Settings.HistorySensors.Add(Nvidia + "/temperature/3");
            Customizations = new SensorCustomizationService();
            Customizations.Set(Nvidia + "/temperature/2", new SensorOverride { Name = "Hottest" });
            Store = new SensorStore(_client, Settings, Customizations);
            var repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            repository.Save(new DashboardDocument
            {
                Id = "main", Name = "Main",
                Tiles =
                [
                    new TileSpec { Id = "a", Type = WidgetType.BigNumber, Sensors = [Nvidia + "/temperature/0"], HardwareName = Card },
                    new TileSpec { Id = "b", Type = WidgetType.List, Row = 4, Sensors = [Nvidia + "/temperature/0", Nvidia + "/temperature/2", Cpu + "/power/0"] },
                ],
            });
            repository.Save(new DashboardDocument
            {
                Id = "side", Name = "Sidebar", Order = 1,
                Tiles = [new TileSpec { Id = "s", Type = WidgetType.Section, Section = "gpu", Hardware = Nvidia, HardwareName = Card, Rows = ["name", "temp"] }],
            });
            Linker = new SensorLinker(Customizations, Settings);
            var fans = new FanProfileService(Settings);
            var dialogs = new DialogService(Store, Settings, fans)
            {
                ReplaceRest = rest =>
                {
                    Asked.Add(rest);
                    return Answer;
                },
            };
            Dashboards = new DashboardViewModel(Store, fans, repository, dialogs, Settings, Linker);
            Catalog(1, Nvidia, Card, ("temperature/0", "GPU Core", SensorKind.Temperature), ("temperature/2", "GPU Hot Spot", SensorKind.Temperature),
                ("temperature/3", "GPU Memory Junction", SensorKind.Temperature), ("load/0", "GPU Core", SensorKind.Load), ("power/0", "GPU Package", SensorKind.Power));
            Store.ShowSettling(false);
        }

        public AppSettings Settings { get; }

        public SensorCustomizationService Customizations { get; }

        public SensorStore Store { get; }

        public SensorLinker Linker { get; }

        public DashboardViewModel Dashboards { get; }

        public List<RestOfDevice> Asked { get; } = [];

        public RestAnswer Answer { get; set; } = RestAnswer.Replace;

        public TileSpec Tile(string id) => Dashboards.Dashboards.SelectMany(d => d.Document.Tiles).Single(t => t.Id == id);

        public void Catalog(int version, string id, string name, params (string Tail, string Name, SensorKind Kind)[] sensors) => Store.ApplyCatalog(new SensorCatalog(version,
            [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo(id, name, HardwareKind.Gpu, null, "lhm")],
            [
                new SensorInfo(Cpu + "/power/0", Cpu, "CPU Package", SensorKind.Power, "W", "lhm", null),
                .. sensors.Select(s => new SensorInfo($"{id}/{s.Tail}", id, s.Name, s.Kind, "", "lhm", null)),
            ]));

        public void NewAmdCard() => Catalog(2, Amd, "AMD Radeon RX 7800 XT", ("temperature/0", "GPU Core", SensorKind.Temperature), ("temperature/1", "GPU Memory", SensorKind.Temperature),
            ("temperature/2", "GPU Hot Spot", SensorKind.Temperature), ("load/0", "GPU Core", SensorKind.Load), ("power/3", "GPU Package", SensorKind.Power));

        public void Dispose()
        {
            _client.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    [Fact]
    public void ACalculatedSensor_IsRecordedAnew_FromTheNewCard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Customizations.Set(Nvidia + "/power/0", new SensorOverride { Scale = 2 });
        var sensor = pc.Settings.CalculatedSensors[0];
        var before = pc.Store.ColumnOf(sensor)!;
        pc.NewAmdCard();
        Assert.Equal(before.StoredId(), pc.Store.ColumnOf(sensor)!.StoredId()); // until the user decided

        pc.Linker.Relink(Nvidia + "/temperature/0", pc.Store.SensorsById[Amd + "/temperature/0"]);
        var after = pc.Store.ColumnOf(sensor)!;
        Assert.Equal([Cpu + "/power/0", Amd + "/power/3"], after.Inputs);
        Assert.Equal([1, 2], after.Scales); // the correction went along
        Assert.NotEqual(before.StoredId(), after.StoredId());
        Assert.Equal(after.StoredId(), HistoryLoader.SourcesOf(pc.Store, [pc.Store.SensorsById["calc:x"]])[0].StoredId);
    });

    /// <summary>"Remove its tiles…": one dashboard's, only those that show nothing else, and one Undo brings them back.</summary>
    [Fact]
    public void AGoneCardsTiles_AreRemovedTogether_AndComeBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var main = pc.Dashboards.Dashboards.Single(d => d.Id == "main");
        const string card = Nvidia + " RTX 3060 Ti";
        Assert.Empty(main.TilesOf(card));
        pc.NewAmdCard();
        var tiles = main.TilesOf(card);
        Assert.Equal(["a"], tiles.Select(t => t.Id)); // "b" shows the processor too
        Assert.Equal("Remove the tile of RTX 3060 Ti from the dashboard \"Main\"? Tiles that also show other sensors stay. Tiles on other dashboards stay."
            + " Undo can bring it back until you close SpaceDeck.", pc.Dashboards.RemoveQuestion(card, main));

        // The button in the status line asks for this card, first at a tile of its own.
        TileViewModel? asked = null;
        main.ChooseDeviceRequested += (t, _) => asked = t;
        main.AskForDevice(Nvidia + " GT 1030");
        Assert.Null(asked);
        main.AskForDevice(card);
        Assert.Equal("a", asked?.Id);

        main.RemoveTiles(tiles, SpaceDeck.Core.Dashboards.LayoutStepNames.RemoveDevice(1, "RTX 3060 Ti"));
        Assert.Equal(["b"], main.Document.Tiles.Select(t => t.Id));
        Assert.Equal("s", pc.Tile("s").Id);
        Assert.Equal(("Undo: remove 1 tile of RTX 3060 Ti", true), (pc.Dashboards.UndoText, pc.Dashboards.ShowLayoutSaved));
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(["a", "b"], main.Document.Tiles.Select(t => t.Id).Order(StringComparer.Ordinal));
        Assert.Empty(pc.Asked);
    });

    [Fact]
    public void OneReplacedSensor_TakesTheRestAlong_AsOneStep() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.NewAmdCard();
        pc.Linker.Relink(Nvidia + "/temperature/0", pc.Store.SensorsById[Amd + "/temperature/0"]);

        var rest = Assert.Single(pc.Asked);
        Assert.Equal(("RTX 3060 Ti", "RX 7800 XT"), (rest.OldDevice, rest.NewDevice));
        Assert.Empty(rest.Unmatched);
        Assert.Contains(rest.Rows, r => r is { Name: "Graphics card sections", Uses: "1 tile" });
        Assert.Contains(rest.Rows, r => r is { Name: "Hottest", NewName: "GPU Hot Spot", Uses: "Temperature: 1 tile, alert limits, name" });
        Assert.Contains(rest.Rows, r => r is { Name: "GPU Memory Junction", NewName: "GPU Memory", Uses: "Temperature: History" });
        Assert.Contains(rest.Rows, r => r is { Name: "GPU Core", Uses: "Load: 1 switching rule" });
        Assert.Contains(rest.Rows, r => r is { Name: "GPU Package", Uses: "Power: 1 calculated sensor" });
        Assert.Equal(5, rest.Rows.Count);

        Assert.Equal([Amd + "/temperature/0", Amd + "/temperature/2", Cpu + "/power/0"], pc.Tile("b").Sensors);
        Assert.Equal((Amd, "AMD Radeon RX 7800 XT"), (pc.Tile("s").Hardware, pc.Tile("s").HardwareName));
        Assert.Equal(97, Assert.Single(pc.Settings.AlertRules, r => r.SensorId == Amd + "/temperature/2").WarningAbove);
        Assert.Equal("Hottest", pc.Customizations.Get(Amd + "/temperature/2")?.Name);
        Assert.Equal(Amd + "/load/0", pc.Settings.Automation.Rules[0].SensorId);
        Assert.Equal([Cpu + "/power/0", Amd + "/power/3"], pc.Settings.CalculatedSensors[0].Inputs);
        Assert.Equal([Amd + "/temperature/1"], pc.Settings.HistorySensors);

        Assert.Equal("Undo: replace RTX 3060 Ti with RX 7800 XT", pc.Dashboards.UndoText);
        pc.Dashboards.UndoCommand.Execute(null); // the tiles of both dashboards; the limits stay with the new card
        Assert.Equal([Amd + "/temperature/0", Nvidia + "/temperature/2", Cpu + "/power/0"], pc.Tile("b").Sensors);
        Assert.Equal(Nvidia, pc.Tile("s").Hardware);
        Assert.Single(pc.Settings.AlertRules, r => r.SensorId == Amd + "/temperature/2");
        Assert.Equal("GPU Hot Spot", pc.Customizations.Known(Nvidia + "/temperature/2")?.Name); // the tile can still name it
    });

    [Fact]
    public void NotNow_ChangesNothing_AndIsNotAskedAgain() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc { Answer = RestAnswer.NotNow };
        pc.NewAmdCard();
        pc.Linker.Relink(Nvidia + "/temperature/0", pc.Store.SensorsById[Amd + "/temperature/0"]);
        Assert.Equal(Nvidia, pc.Tile("s").Hardware);
        Assert.Equal(Nvidia + "/load/0", pc.Settings.Automation.Rules[0].SensorId);

        pc.Linker.Relink(Nvidia + "/temperature/2", pc.Store.SensorsById[Amd + "/temperature/2"]);
        Assert.Single(pc.Asked);
    });

    [Fact]
    public void ChooseCard_TakesAlongWhatIsNoTileOfThisDashboard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.NewAmdCard();
        var main = pc.Dashboards.Dashboards.Single(d => d.Id == "main");
        main.SetDevice(main.Tiles.Single(t => t.Spec.Id == "a"), Amd);
        Assert.Empty(pc.Asked); // this tile alone, though the other could follow

        main.SetDevice(main.Tiles.Single(t => t.Spec.Id == "b"), Amd, all: true);
        Assert.Single(pc.Asked);
        Assert.Equal(Amd, pc.Tile("s").Hardware);
        Assert.Equal(Amd + "/temperature/2", Assert.Single(pc.Settings.AlertRules).SensorId);
    });

    /// <summary>A card of the same maker with the old one's ids: core and hot spot have changed places.</summary>
    private static void NewNvidiaCard(Pc pc, params (string Tail, string Name, SensorKind Kind)[] more) =>
        pc.Catalog(2, Nvidia, "NVIDIA GeForce RTX 4070", [("temperature/0", "GPU Hot Spot", SensorKind.Temperature), ("temperature/2", "GPU Core", SensorKind.Temperature), .. more]);

    [Fact]
    public void ANewCardWithTheOldIds_DoesNotMixThemUp() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        NewNvidiaCard(pc);
        var side = pc.Dashboards.Dashboards.Single(d => d.Id == "side");
        side.SetDevice(Assert.Single(side.Tiles), Nvidia);

        Assert.Equal(["GPU Core", "GPU Memory Junction", "GPU Package"], Assert.Single(pc.Asked).Unmatched); // GPU Core: the load
        Assert.Equal([Nvidia + "/temperature/2"], pc.Tile("a").Sensors);
        Assert.Equal([Nvidia + "/temperature/2", Nvidia + "/temperature/0", Cpu + "/power/0"], pc.Tile("b").Sensors);
        Assert.NotNull(TileDevices.SensorFor(pc.Tile("b"), Nvidia + "/temperature/0", pc.Store));
        Assert.Equal((Nvidia + "/temperature/0", 97), (Assert.Single(pc.Settings.AlertRules).SensorId, pc.Settings.AlertRules[0].WarningAbove)); // still the hot spot's
        Assert.Equal("Hottest", pc.Customizations.Get(Nvidia + "/temperature/0")?.Name);
        Assert.Null(pc.Customizations.Get(Nvidia + "/temperature/2"));
    });

    /// <summary>Nothing has to be missing for the limits to be wrong: it is said until the user decides.</summary>
    [Fact]
    public void LimitsThatWatchAnotherReading_AreSaid_UntilTheUserDecides() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc { Answer = RestAnswer.NotNow };
        Assert.Null(pc.Dashboards.SwapNotice);
        NewNvidiaCard(pc);
        const string Said = "RTX 4070 numbers its sensors differently than RTX 3060 Ti: 1 alert limit and 1 other setting now go by another reading.";
        Assert.Equal(Said, pc.Dashboards.SwapNotice);

        pc.Dashboards.CheckSwap();
        Assert.Equal(Said, pc.Dashboards.SwapNotice);
        Assert.Equal(Nvidia + "/temperature/2", Assert.Single(pc.Settings.AlertRules).SensorId);

        pc.Answer = RestAnswer.Replace;
        pc.Dashboards.CheckSwap();
        Assert.Null(pc.Dashboards.SwapNotice);
        Assert.Equal(Nvidia + "/temperature/0", Assert.Single(pc.Settings.AlertRules).SensorId);
        Assert.Equal(2, pc.Asked.Count);
    });

    [Fact]
    public void ALimitCorrectedForTheNewCard_StaysWhereItIs() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var tray = WpfApp.SilentTray();
        using var alerts = new AlertService(pc.Store, pc.Settings, tray, pc.Linker, new NtfyService(pc.Settings));
        NewNvidiaCard(pc);
        alerts.SetCustomRule(new AlertRule { SensorId = Nvidia + "/temperature/2", Enabled = false, WarningAbove = 97 });
        Assert.Contains("1 alert limit", pc.Dashboards.SwapNotice, StringComparison.Ordinal); // only switched off: still the old card's
        alerts.SetCustomRule(new AlertRule { SensorId = Nvidia + "/temperature/2", WarningAbove = 83 });
        Assert.EndsWith(": 1 other setting now goes by another reading.", pc.Dashboards.SwapNotice, StringComparison.Ordinal);
        pc.Dashboards.CheckSwap();
        Assert.Equal((Nvidia + "/temperature/2", 83), (Assert.Single(pc.Settings.AlertRules).SensorId, pc.Settings.AlertRules[0].WarningAbove));
        Assert.Equal("Hottest", pc.Customizations.Get(Nvidia + "/temperature/0")?.Name);
        Assert.Null(pc.Dashboards.SwapNotice);
    });

    /// <summary>The new card has no hot spot: its limits can't move anywhere, so "Replace all" is not the end of it.</summary>
    [Fact]
    public void WhatHasNoCounterpart_IsSaidUntilItIsChangedOrKept() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Settings.Automation.Rules.Add(new AutomationRule { Id = "hot", SensorId = Nvidia + "/temperature/2", Threshold = 90 });
        pc.Catalog(2, Nvidia, "NVIDIA GeForce RTX 5080", ("temperature/0", "GPU Core", SensorKind.Temperature), ("temperature/2", "GPU VRM", SensorKind.Temperature));
        const string Said = "RTX 5080 numbers its sensors differently than RTX 3060 Ti: 1 alert limit, 1 switching rule and 1 other setting now go by another reading.";
        Assert.Equal(Said, pc.Dashboards.SwapNotice);
        pc.Dashboards.CheckSwap();
        Assert.True(pc.Asked[0].CanReplace); // the tiles
        Assert.Equal(Said, pc.Dashboards.SwapNotice);

        pc.Answer = RestAnswer.Keep;
        pc.Dashboards.CheckSwap();
        Assert.Null(pc.Dashboards.SwapNotice);
        Assert.Equal(Nvidia + "/temperature/2", pc.Settings.Automation.Rules[1].SensorId);
    });

    [Fact]
    public void ReplacedByHand_WhileTheListWaits_TheRuleGoesAlong_AndTheLimitsAreOfferedAgain() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc { Answer = RestAnswer.NotNow };
        pc.Settings.AlertRules.Add(new AlertRule { SensorId = Nvidia + "/temperature/3", WarningAbove = 105 });
        pc.Settings.Automation.Rules.Add(new AutomationRule { Id = "memory", SensorId = Nvidia + "/temperature/3", Threshold = 100 });
        pc.Catalog(2, Nvidia, "NVIDIA GeForce RTX 4070", ("temperature/0", "GPU Hot Spot", SensorKind.Temperature), ("temperature/2", "GPU Memory", SensorKind.Temperature));
        pc.Linker.Relink(Nvidia + "/temperature/3", pc.Store.SensorsById[Nvidia + "/temperature/2"]);

        Assert.Equal(Nvidia + "/temperature/2", pc.Settings.Automation.Rules[1].SensorId); // at once, also after "Not now"
        Assert.Equal(Nvidia + "/temperature/3", pc.Settings.AlertRules[1].SensorId); // no room yet: the hot spot's are there
        Assert.NotNull(pc.Dashboards.SwapNotice);

        pc.Answer = RestAnswer.Replace;
        pc.Dashboards.CheckSwap();
        Assert.Equal([(Nvidia + "/temperature/0", 97), (Nvidia + "/temperature/2", 105)], pc.Settings.AlertRules.Select(r => (r.SensorId, r.WarningAbove!.Value)));
        Assert.Equal(Nvidia + "/temperature/2", pc.Settings.Automation.Rules[1].SensorId);
        Assert.Null(pc.Dashboards.SwapNotice);
    });

    /// <summary>"Keep as it is" is about the new card's numbers. What waits on a sensor that is gone is asked about after that.</summary>
    [Fact]
    public void KeepAsItIs_LeavesTheOfferForWhatWaits() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc { Answer = RestAnswer.NotNow };
        pc.Customizations.Set(Nvidia + "/temperature/3", new SensorOverride { Name = "Memory" });
        pc.Catalog(2, Nvidia, "NVIDIA GeForce RTX 4070", ("temperature/0", "GPU Hot Spot", SensorKind.Temperature), ("temperature/2", "GPU Memory", SensorKind.Temperature));
        pc.Linker.Relink(Nvidia + "/temperature/3", pc.Store.SensorsById[Nvidia + "/temperature/2"]);
        Assert.Equal("Memory", pc.Customizations.Get(Nvidia + "/temperature/3")?.Name); // "Hottest" has its place

        pc.Answer = RestAnswer.Keep;
        pc.Dashboards.CheckSwap();
        Assert.Equal("RTX 4070 replaced RTX 3060 Ti: 1 other setting still waits for your answer.", pc.Dashboards.SwapNotice);

        pc.Customizations.Set(Nvidia + "/temperature/2", null); // now there is room
        pc.Answer = RestAnswer.Replace;
        pc.Dashboards.CheckSwap();
        Assert.Equal("Memory", pc.Customizations.Get(Nvidia + "/temperature/2")?.Name);
        Assert.Null(pc.Dashboards.SwapNotice);
    });

    [Fact]
    public void TheProcessorsGraphicsWithTheCardsNumbers_IsNoticed() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        const string Radeon = "AMD Radeon RX 6800";
        pc.Catalog(2, Amd, Radeon, ("temperature/0", "GPU Hot Spot", SensorKind.Temperature), ("temperature/1", "GPU Core", SensorKind.Temperature));
        pc.Settings.AlertRules.Add(new AlertRule { SensorId = Amd + "/temperature/1", WarningAbove = 88 });
        pc.Catalog(3, Amd, "AMD Radeon(TM) Graphics", ("temperature/0", "GPU Core", SensorKind.Temperature), ("temperature/1", "GPU VR SoC", SensorKind.Temperature));
        Assert.Equal("Radeon Graphics numbers its sensors differently than RX 6800: 1 alert limit now goes by another reading.", pc.Dashboards.SwapNotice);
        pc.Dashboards.CheckSwap();
        Assert.Equal(88, Assert.Single(pc.Settings.AlertRules, r => r.SensorId == Amd + "/temperature/0").WarningAbove);
        Assert.Null(pc.Dashboards.SwapNotice);
    });

    [Fact]
    public void KeepAsItIs_ChangesNothing_AndIsTheEndOfIt() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc { Answer = RestAnswer.Keep };
        NewNvidiaCard(pc);
        pc.Dashboards.CheckSwap();
        Assert.Null(pc.Dashboards.SwapNotice);
        Assert.Equal(Nvidia + "/temperature/2", Assert.Single(pc.Settings.AlertRules).SensorId);
        NewNvidiaCard(pc); // the next start
        Assert.Null(pc.Dashboards.SwapNotice);
    });

    /// <summary>A sensor only the new card has was never the old one's: it is free to take over another maker's name.</summary>
    [Fact]
    public void TheNewCardsOwnSensors_AreCounterparts() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        NewNvidiaCard(pc, ("temperature/5", "GPU Memory", SensorKind.Temperature), ("load/4", "D3D 3D", SensorKind.Load));
        pc.Dashboards.CheckSwap();
        Assert.Equal(["GPU Package"], Assert.Single(pc.Asked).Unmatched);
        Assert.Equal([Nvidia + "/temperature/5"], pc.Settings.HistorySensors);
        Assert.Equal(Nvidia + "/load/4", pc.Settings.Automation.Rules[0].SensorId);
    });

    /// <summary>One id can't stand for two cards in a tile, so the list says which sensor goes.</summary>
    [Fact]
    public void ASensorPushedOutOfItsTile_IsNamedInTheList() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Catalog(2, Nvidia, "NVIDIA GeForce RTX 4070", ("temperature/2", "GPU Core", SensorKind.Temperature));
        pc.Dashboards.CheckSwap();
        var row = Assert.Single(Assert.Single(pc.Asked).Rows, r => r.NewName == "no match");
        Assert.Equal("GPU Hot Spot", row.Name);
        Assert.Contains("alert limits", row.Uses, StringComparison.Ordinal);
        Assert.EndsWith("It goes from 1 tile: GPU Core has its number now.", row.Uses, StringComparison.Ordinal);
        Assert.Equal([Nvidia + "/temperature/2", Cpu + "/power/0"], pc.Tile("b").Sensors);
    });

    [Fact]
    public void NothingIsOffered_ForOtherHardware_OrWhileTheCardIsThere() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var card = new TileDevice(Nvidia, Card, HardwareKind.Gpu);
        RestOfDevice? Find(string to) => RestOfDevice.Find(card, to, pc.Store, pc.Settings, [.. pc.Dashboards.Dashboards.Select(d => d.Document)]);
        Assert.Null(Find(Nvidia)); // nothing is missing
        pc.NewAmdCard();
        Assert.Null(Find(Cpu));
        Assert.NotNull(Find(Amd));
        pc.Store.ShowSettling(true);
        Assert.Null(Find(Amd));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheList_IsShownBefore(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc { Answer = RestAnswer.NotNow };
        pc.NewAmdCard();
        pc.Linker.Relink(Nvidia + "/temperature/0", pc.Store.SensorsById[Amd + "/temperature/0"]);
        var window = new ReplaceRestWindow(Assert.Single(pc.Asked)) { Left = -10000, Top = -10000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        using var errors = new BindingErrors();
        window.Show();
        WpfApp.Settle();
        Assert.Contains(All<TextBlock>(window), t => t.Text == "Also use RX 7800 XT wherever RTX 3060 Ti is missing?");
        Assert.Contains(All<TextBlock>(window), t => t.Text == "Temperature: 1 tile, alert limits, name");
        Assert.Single(All<Button>(window), b => Equals(b.Content, "Replace all"));
        Assert.DoesNotContain(All<Button>(window), b => Equals(b.Content, "Keep as it is") && b.IsVisible); // no id was reused
        window.Close();
        BindingErrors.AssertNone(errors.Found.Where(e => !BindingErrors.IsWpfsOwn(e)));
    });

    /// <summary>Many names that have no match, in the smallest window: the rows are there all the same.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALongListOfMissingNames_LeavesTheRowsTheirRoom(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc { Answer = RestAnswer.NotNow };
        pc.Catalog(2, Nvidia, Card, [("temperature/0", "GPU Core", SensorKind.Temperature), ("temperature/2", "GPU Hot Spot", SensorKind.Temperature),
            .. Enumerable.Range(10, 80).Select(i => ($"load/{i}", $"A load with a long name {i}", SensorKind.Load))]);
        pc.Settings.HistorySensors.AddRange(Enumerable.Range(10, 80).Select(i => $"{Nvidia}/load/{i}"));
        pc.NewAmdCard();
        pc.Linker.Relink(Nvidia + "/temperature/0", pc.Store.SensorsById[Amd + "/temperature/0"]);
        var rest = Assert.Single(pc.Asked);
        Assert.True(rest.Unmatched.Count >= 80);
        var window = new ReplaceRestWindow(rest) { Left = -10000, Top = -10000, Width = 400, Height = 320, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        WpfApp.Settle();
        Assert.True(Assert.Single(All<ScrollViewer>(window)).ViewportHeight > 40);
        window.Close();
    });

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in All<T>(child))
            {
                yield return inner;
            }
        }
    }
}
