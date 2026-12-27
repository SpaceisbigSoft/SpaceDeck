using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>The devices' tiles: what they show, the changes the user makes on them, how they come and go, and their view.</summary>
public sealed partial class DevicesTileTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Amd = "lhm:/amdcpu/0";
    private const string Gpu = "lhm:/gpu-nvidia/0";
    private const string Radeon = "lhm:/gpu-amd/0";
    private const string Chip = "lhm:/lpc/nct6687d/0";
    private const string Ram = "lhm:/ram";
    private const string Drive = "lhm:/nvme/0";
    private const string Cooler = "lianli:/LianLi/0";
    private const string Battery = "lhm:/battery/0";

    private sealed record Reading(string Device, string DeviceName, HardwareKind Hardware, SensorKind Kind, string Name, float? Value, double? Nominal = null)
    {
        public string Id => $"{Device}/{Kind.ToString().ToLowerInvariant()}/{Name.Replace(' ', '-').ToLowerInvariant()}";
    }

    private static IEnumerable<Reading> Card(string id, string name, HardwareKind hardware, params (SensorKind Kind, string Name, float Value)[] readings) =>
        readings.Select(r => new Reading(id, name, hardware, r.Kind, r.Name, r.Value));

    /// <summary>Like the owner's: a Core i9-14900K with 24 cores.</summary>
    private static Reading[] IntelPc(bool drive = true) =>
    [
        .. Card(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu,
            (SensorKind.Temperature, "CPU Package", 44), (SensorKind.Temperature, "Core Max", 46), (SensorKind.Load, "CPU Total", 6), (SensorKind.Power, "CPU Package", 16)),
        .. Enumerable.Range(1, 24).Select(i => new Reading(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, SensorKind.Temperature, i <= 8 ? $"P-Core #{i}" : $"E-Core #{i}", 30 + i)),
        .. Card(Gpu, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu,
            (SensorKind.Temperature, "GPU Core", 35), (SensorKind.Temperature, "GPU Hot Spot", 48), (SensorKind.Load, "GPU Core", 9), (SensorKind.Power, "GPU Package", 22), (SensorKind.Fan, "GPU Fan 1", 0)),
        .. Card(Chip, "Nuvoton NCT6687D", HardwareKind.SuperIo,
            (SensorKind.Temperature, "System", 39), (SensorKind.Fan, "Pump Fan", 2068), (SensorKind.Fan, "System Fan #1", 639), (SensorKind.Fan, "System Fan #2", 650), (SensorKind.Fan, "System Fan #3", 0)),
        new(Chip, "Nuvoton NCT6687D", HardwareKind.SuperIo, SensorKind.Voltage, "+12V", 12.31f, 12),
        new(Chip, "Nuvoton NCT6687D", HardwareKind.SuperIo, SensorKind.Voltage, "+5V", 5.02f, 5),
        .. Card(Cooler, "Lian Li GA II LCD", HardwareKind.Cooler, (SensorKind.Temperature, "Lian Li GA II LCD Coolant", 27.2f), (SensorKind.Fan, "Lian Li GA II LCD Pump RPM", 2068)),
        .. Card(Ram, "Generic Memory", HardwareKind.Memory, (SensorKind.Load, "Memory", 54)),
        .. drive ? Card(Drive, "Samsung SSD 980 1TB", HardwareKind.Storage, (SensorKind.Temperature, "Temperature", 44), (SensorKind.Load, "Used Space", 61)) : [],
    ];

    private static Reading[] AmdPc() =>
    [
        .. Card(Amd, "AMD Ryzen 7 9800X3D", HardwareKind.Cpu,
            (SensorKind.Temperature, "Core (Tctl/Tdie)", 61), (SensorKind.Temperature, "CCD1 (Tdie)", 55), (SensorKind.Load, "CPU Total", 30), (SensorKind.Power, "Package", 80)),
        .. Enumerable.Range(1, 8).SelectMany(i => Enumerable.Range(1, 2).Select(t => new Reading(Amd, "AMD Ryzen 7 9800X3D", HardwareKind.Cpu, SensorKind.Load, $"CPU Core #{i} Thread #{t}", 10 + i))),
        .. Enumerable.Range(1, 8).Select(i => new Reading(Amd, "AMD Ryzen 7 9800X3D", HardwareKind.Cpu, SensorKind.Clock, $"Core #{i}", 5000 + i)),
        .. Card(Radeon, "AMD Radeon RX 9070 XT", HardwareKind.Gpu, (SensorKind.Temperature, "GPU Core", 55), (SensorKind.Temperature, "GPU Hot Spot", 70), (SensorKind.Load, "GPU Core", 90)),
        .. Card(Chip, "Nuvoton NCT6687D", HardwareKind.SuperIo, (SensorKind.Temperature, "System", 39), (SensorKind.Fan, "CPU Fan", 1200)),
        .. Card(Ram, "Generic Memory", HardwareKind.Memory, (SensorKind.Load, "Memory", 54)),
    ];

    private static Reading[] Laptop() =>
    [
        .. Card(Amd, "AMD Ryzen AI 9 HX 370", HardwareKind.Cpu, (SensorKind.Temperature, "Core (Tctl/Tdie)", 70), (SensorKind.Load, "CPU Total", 30)),
        .. Enumerable.Range(1, 12).Select(i => new Reading(Amd, "AMD Ryzen AI 9 HX 370", HardwareKind.Cpu, SensorKind.Load, $"CPU Core #{i} Thread #1", 10 + i)),
        .. Card(Radeon, "AMD Radeon 890M", HardwareKind.Gpu, (SensorKind.Temperature, "GPU Core", 55), (SensorKind.Load, "GPU Core", 90)),
        .. Card(Ram, "Generic Memory", HardwareKind.Memory, (SensorKind.Load, "Memory", 54)),
        .. Card(Battery, "BASE-BAT", HardwareKind.Battery, (SensorKind.Load, "Charge Level", 80), (SensorKind.Power, "Discharge Rate", 12)),
    ];

    /// <summary>The dashboard page with an "All devices" dashboard, without a collector or the real settings.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
        private readonly FanProfileService _fans;
        private Reading[] _readings = [];
        private int _version;
        private long _time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public Pc(params Reading[] readings)
        {
            AppSettings.UseDirectory(_folder);
            var settings = new AppSettings();
            Customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, Customizations);
            _fans = new FanProfileService(settings);
            Repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            Dashboards = new DashboardViewModel(Store, _fans, Repository, new DialogService(Store, settings, _fans), settings, new SensorLinker(Customizations, settings));
            Dashboards.ClockMs = () => _nowMs;
            Find(readings);
            Store.ShowSettling(false);
            Dashboards.AddStarter(DefaultDashboard.CreateStarter(DashboardStarter.AllDevices, Store.Sensors).Document);
            Dashboards.IsEditing = false;
        }

        public SensorCustomizationService Customizations { get; }

        public SensorStore Store { get; }

        public DashboardRepository Repository { get; }

        public DashboardViewModel Dashboards { get; }

        public DashboardDocumentViewModel Dashboard => Dashboards.Selected!;

        /// <summary>A device's own tile, not one with a single reading of it.</summary>
        public TileViewModel Tile(string key) => Assert.Single(Dashboard.Tiles, t => t.Spec.Hardware == key && t.Spec.Only is null);

        public DevicesTile Of(string key) => Tile(key).Devices!;

        public IReadOnlyList<DevicesTile> All => [.. Dashboard.Tiles.Select(t => t.Devices).OfType<DevicesTile>()];

        public IReadOnlyList<string?> Keys => [.. Dashboard.Tiles.Where(t => t.Devices is not null).Select(t => t.Spec.Hardware)];

        public DeviceCardEntry Reading(string key, string label) => Assert.Single(Of(key).Entries, e => e.Label == label);

        /// <summary>The devices are looked at once a minute.</summary>
        public void AMinuteLater()
        {
            _nowMs += 60_000;
            foreach (var tile in All)
            {
                tile.ClockMs = () => _nowMs;
            }

            Read();
        }

        private long _nowMs = Environment.TickCount64;

        public string Saved => DashboardRepository.Serialize(Repository.LoadAll().Single(d => d.Id == Dashboard.Id));

        public void Find(params Reading[] readings)
        {
            _readings = readings;
            Store.ApplyCatalog(new SensorCatalog(++_version,
                [new HardwareInfo("lhm:/motherboard", "MSI PRO Z790-A WIFI", HardwareKind.Motherboard, null, "lhm"),
                    .. readings.DistinctBy(r => r.Device).Select(r => new HardwareInfo(r.Device, r.DeviceName, r.Hardware, null, "lhm"))],
                [.. readings.Select(r => new SensorInfo(r.Id, r.Device, r.Name, r.Kind, "", "lhm", r.Nominal))]));
            Read();
        }

        public void Read()
        {
            float?[] values = [.. _readings.Select(r => r.Value)];
            Store.OnValues(new ValuesMessage(_version, 0, _time += 1000, values, values, values, null));
            WpfApp.Settle();
        }

        public void Change(string id, float? value)
        {
            _readings = [.. _readings.Select(r => r.Id == id ? r with { Value = value } : r)];
            Read();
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

    private static List<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                found.Add(t);
            }

            found.AddRange(All<T>(child));
        }

        return found;
    }

    private static MenuItem Item(IEnumerable<Control> menu, string text) => Assert.Single(menu.OfType<MenuItem>(), i => (string)i.Header == text);

    private static IReadOnlyList<Control> Menu(Pc pc, string key, DeviceCardEntry? entry = null) => DeviceCardMenu.Items(pc.Dashboard, pc.Tile(key), entry);

    private static string[] Labels(DevicesTile card) => [.. card.Entries.Select(e => e.Label)];

    private static readonly DeviceDialogs NoDialogs = new((_, _, _) => false, (_, _) => false, (_, _) => { }, (_, _, _) => null);

    private static void Choose(IEnumerable<Control> menu, string text) => Item(menu, text).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    // ── What the tiles show. ──

    [Fact]
    public void AllDevices_IsATileForEach_WithEveryCore() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Assert.Equal("Devices", pc.Dashboard.Name);
        Assert.Equal([Cpu, Gpu, DeviceCards.BoardKey, Cooler, DeviceCards.MemoryKey, Drive], pc.Keys);
        Assert.Equal(pc.Keys.Order(), pc.Dashboard.Document.DeviceKeys!.Order());
        Assert.All(pc.Dashboard.Tiles, t => Assert.Equal((4, 0), (t.ColSpan, t.Col % 4)));

        Assert.Contains("Temperature", Labels(pc.Of(Cpu)));
        var cores = pc.Of(Cpu).Entries.Where(e => e.Item.IsCore).ToList();
        Assert.Equal((24, "P-core 1", "E-core 24"), (cores.Count, cores[0].Label, cores[^1].Label));
        Assert.Contains(pc.Of(Cpu).Entries, e => e is { Sensor: null, Id: "#cores", Label: "Cores" });
        Assert.Equal(["System", "System", "Voltages"], Labels(pc.Of(DeviceCards.BoardKey))[..3]); // the heading, then the reading
        Assert.True(pc.Dashboard.HasDevices);
        Assert.True(pc.Dashboard.Legend.Count >= 5);
        Assert.Equal(pc.Dashboard.Legend.Count, pc.Dashboard.Legend.Select(l => l.Name).Distinct().Count());
        Assert.Equal(pc.All.SelectMany(d => d.Shown).Select(s => s.Id).Order(), pc.Dashboard.SensorIds().Order()); // for lows and peaks
        Assert.Contains("add dashboard", pc.Dashboards.UndoText, StringComparison.Ordinal); // one step, tiles and all
    });

    [Theory]
    [InlineData("amd", 8)]
    [InlineData("laptop", 12)]
    public void OnAnAmdPc_TheCoresAreThereToo(string which, int count) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(which == "amd" ? AmdPc() : Laptop());
        var cores = pc.Of(Amd).Entries.Where(e => e.Item.IsCore).ToList();
        Assert.Equal(count, cores.Count);
        Assert.All(cores, r => Assert.Same(pc.Store.SensorsById[r.Id].CoreLoad ?? pc.Store.SensorsById[r.Id], r.Sensor));
        Assert.Contains(Radeon, pc.Keys);
        Assert.Equal(which == "laptop", pc.Keys.Contains(Battery));
    });

    /// <summary>The device goes: its tile stays, says so, and has nothing to choose from.</summary>
    [Fact]
    public void ADeviceThatIsGone_KeepsItsTile() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var before = pc.Saved;
        pc.Find(IntelPc(drive: false));
        var gone = pc.Of(Drive);
        Assert.Equal(("Samsung SSD 980 1TB", "Not found", false, 0), (gone.Title, gone.StateText, gone.HasDevice, gone.Entries.Count));
        Assert.Equal(["Rename heading…", "Colors…", "Remove tile"], Menu(pc, Drive).OfType<MenuItem>().Select(i => i.Header));
        Assert.Empty(pc.Tile(Drive).MissingNames);
        pc.AMinuteLater();
        pc.Find(IntelPc());
        Assert.Equal("", pc.Of(Drive).StateText);
        Assert.NotEmpty(pc.Of(Drive).Entries);
        pc.AMinuteLater();
        Assert.Equal(before, pc.Saved);
    });

    [Fact]
    public void ADriveThatIsSwitchedOff_SaysSo() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Store.CollectorStatus = new CollectorStatusMessage(1000, false, true, true, 3600, true, true, "x", null, MemoryTemperaturesEnabled: true, GpuEnabled: true);
        pc.Find(IntelPc(drive: false));
        Assert.Equal(("Samsung SSD 980 1TB", "Switched off"), (pc.Of(Drive).Title, pc.Of(Drive).StateText));
    });

    /// <summary>A tile whose device is gone goes through the sensors as rarely as the others.</summary>
    [Fact]
    public void ADeviceThatIsGone_IsLookedForOnceAMinute() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Find(IntelPc(drive: false));
        pc.AMinuteLater();
        pc.AMinuteLater();
        var gone = pc.Of(Drive);
        var before = gone.LookCount;
        for (var i = 0; i < 5; i++)
        {
            pc.Read();
        }

        Assert.Equal(before, gone.LookCount);
        pc.AMinuteLater();
        Assert.Equal(before + 1, gone.LookCount);

        // Another list of sensors without it is looked at once, not every second after it.
        pc.Find(IntelPc(drive: false));
        before = gone.LookCount;
        pc.Read();
        pc.Read();
        Assert.Equal(before, gone.LookCount);
    });

    [Fact]
    public void ADeviceWithoutAReadingYet_ShowsItsFirstAtOnce() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc([.. IntelPc().Select(r => r.Device == Drive ? r with { Value = null } : r)]);
        using var tile = new DevicesTile(new TileSpec { Type = WidgetType.Devices, Hardware = Drive }, pc.Store);
        Assert.Empty(tile.Entries);
        var before = tile.LookCount;
        pc.Read();
        Assert.Equal(before, tile.LookCount);
        pc.Change(IntelPc().First(r => r.Device == Drive).Id, 44);
        Assert.Equal("Temperature", Assert.Single(tile.Entries).Label);
    });

    [Fact]
    public void TheCoresButton_GoesWhenThereAreTooFewForIt() => WpfApp.Run(true, () =>
    {
        var heading = new CardHeading();
        using var pc = new Pc(IntelPc());
        var cores = pc.Of(Cpu).Entries.First(e => e.Item.Heading is not null);
        heading.Show(cores with { Item = cores.Item with { FoldedCount = 96 } }, pc.Of(Cpu));
        Assert.Equal("Show 96 cores", heading.Button!.Content);
        heading.Show(cores, pc.Of(Cpu));
        Assert.Null(heading.Button);
        Assert.Equal("Cores", Assert.IsType<TextBlock>(heading.Child).Text);
        heading.Show(cores with { Item = cores.Item with { FoldedCount = 97 } }, pc.Of(Cpu));
        Assert.Equal("Show 97 cores", heading.Button!.Content);
    });

    /// <summary>Without "Edit layout" the menu changes nothing about the layout.</summary>
    [Fact]
    public void LayoutCommands_AreThereOnlyWhileEditing() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var tile = pc.Tile(Gpu);
        pc.Dashboard.SetReadingSize(tile, pc.Reading(Gpu, "Hot spot").Id, new CardSize(12, 2));
        pc.Dashboard.MoveItem(tile, pc.Reading(Gpu, "Hot spot").Id, pc.Of(Gpu).Entries[0].Id);
        string[] Texts(bool isEditing) => [.. DeviceCardMenu.Items(pc.Dashboard, pc.Tile(Gpu), pc.Reading(Gpu, "Hot spot"), isEditing).OfType<MenuItem>().Select(i => (string)i.Header)];
        Assert.Equal(["Open graph", "Hide “Hot spot”", "Choose rows…", "Rename heading…", "Colors…"], Texts(false));
        Assert.Equal(["Automatic size", "Make a separate tile", "Standard order", "Remove tile"], Texts(true).Except(Texts(false)));
    });

    /// <summary>The heading says the reading's name: not a second time below it, and nothing about what other tiles show.</summary>
    [Fact]
    public void ATileWithOneReading_SaysItsNameOnce() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var made = pc.Dashboard.SeparateReading(pc.Tile(Cpu), pc.Reading(Cpu, "Load").Id)!;
        Assert.Equal(("Load", "Core i9-14900K", ""), (made.Devices!.Title, made.Devices.KindText, made.Devices.HiddenText));
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            ReadingBox Box() => Assert.Single(All<ReadingBox>(Assert.Single(All<DeviceCardFrame>(view), f => ((TileViewModel)f.DataContext).Spec.Only is not null)));
            Assert.True(Box().HidesName);
            Assert.StartsWith("Load, 6", UIElementAutomationPeer.CreatePeerForElement(Box()).GetName(), StringComparison.Ordinal);
            Assert.False(All<ReadingBox>(view)[0].HidesName);

            pc.Dashboard.DeviceDialogs = NoDialogs with { Prompt = (_, _, _) => "Mine" };
            pc.Dashboard.RenameCard(pc.Dashboard.Tiles.Single(t => t.Spec.Only is not null));
            view.UpdateLayout();
            Assert.False(Box().HidesName); // the heading says something else now
        });
    });

    [Fact]
    public void WhatShowsUpLater_ComesOnceAMinute_AndTheRestStays() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var fan = new Reading(Chip, "", HardwareKind.SuperIo, SensorKind.Fan, "System Fan #3", 0).Id;
        pc.AMinuteLater();
        var board = pc.Of(DeviceCards.BoardKey);
        var cpu = pc.Of(Cpu).Entries;
        Assert.DoesNotContain(fan, board.Shown.Select(s => s.Id));
        pc.Change(fan, 700); // it turns for the first time
        Assert.DoesNotContain(fan, board.Shown.Select(s => s.Id));
        pc.AMinuteLater();
        Assert.Contains(fan, board.Shown.Select(s => s.Id));
        Assert.Same(cpu, pc.Of(Cpu).Entries);
    });

    /// <summary>A Threadripper's 96 cores stand behind a button, which the menu has too, and stay open when the card changes.</summary>
    [Fact]
    public void VeryManyCores_AreClosedUntilAskedFor() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc([.. Card(Amd, "AMD Ryzen Threadripper 7995WX", HardwareKind.Cpu, (SensorKind.Load, "CPU Total", 5)),
            .. Enumerable.Range(1, 96).Select(i => new Reading(Amd, "AMD Ryzen Threadripper 7995WX", HardwareKind.Cpu, SensorKind.Clock, $"Core #{i}", 4000))]);
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            Assert.Single(All<ReadingBox>(view));
            var heading = Assert.Single(All<CardHeading>(view));
            Assert.Equal("Show 96 cores", heading.Button!.Content);
            Assert.True(heading.Button.Focusable && heading.Button.IsTabStop);
            Assert.Equal(KeyboardNavigationMode.Local, KeyboardNavigation.GetTabNavigation(All<CardItemsPanel>(view)[0])); // else the readings' stop is the only one
            heading.Button.Command.Execute(heading.Button.CommandParameter);
            view.UpdateLayout();
            Assert.Equal((97, "Hide cores"), (All<ReadingBox>(view).Count, heading.Button.Content));
            pc.Dashboard.HideReading(pc.Tile(Amd), pc.Reading(Amd, "Core 6"));
            view.UpdateLayout();
            Assert.Equal(96, All<ReadingBox>(view).Count);
            Choose(Menu(pc, Amd), "Hide cores");
            view.UpdateLayout();
            Assert.Single(All<ReadingBox>(view));
        });
    });

    // ── What the user changes. ──

    [Fact]
    public void EveryChange_IsOneStep_AndUndoTakesItBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        void Check(string step, Action change, Action look)
        {
            change();
            look();
            Assert.Contains(step, pc.Dashboards.UndoText, StringComparison.Ordinal);
            Assert.NotEqual(start, pc.Saved);
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(start, pc.Saved);
        }

        Check("hide Hot spot", () => Choose(Menu(pc, Gpu, pc.Reading(Gpu, "Hot spot")), "Hide “Hot spot”"), () => Assert.DoesNotContain("Hot spot", Labels(pc.Of(Gpu))));
        pc.Dashboard.DeviceDialogs = NoDialogs with { Prompt = (_, _, _) => "My card" };
        Check("rename RTX 3060 Ti", () => Choose(Menu(pc, Gpu), "Rename heading…"), () => Assert.Equal(("My card", "My card"), (pc.Of(Gpu).Title, pc.Tile(Gpu).Title)));

        var spot = pc.Reading(Gpu, "Hot spot").Id;
        var first = pc.Of(Gpu).Entries[0].Id;
        Check("move Hot spot", () => Assert.True(pc.Dashboard.MoveItem(pc.Tile(Gpu), spot, first)), () =>
        {
            Assert.Equal(["Hot spot", "Temperature"], Labels(pc.Of(Gpu))[..2]);
            Choose(Menu(pc, Gpu), "Standard order");
            Assert.Equal(first, pc.Of(Gpu).Entries[0].Id);
            pc.Dashboards.UndoCommand.Execute(null);
        });
        Check("move Voltages", () => pc.Dashboard.MoveItem(pc.Tile(DeviceCards.BoardKey), "#voltages", null), () => Assert.Equal(["Voltages", "+12V", "+5V"], Labels(pc.Of(DeviceCards.BoardKey))[^3..]));
        Check("resize Hot spot", () => pc.Dashboard.SetReadingSize(pc.Tile(Gpu), spot, new CardSize(12, 2)), () =>
        {
            Assert.Equal(new CardSize(12, 2), pc.Reading(Gpu, "Hot spot").Item.Size);
            Choose(Menu(pc, Gpu, pc.Reading(Gpu, "Hot spot")), "Automatic size");
            Assert.Null(pc.Reading(Gpu, "Hot spot").Item.Size);
            pc.Dashboards.UndoCommand.Execute(null);
        });
        Check("remove ", () => Choose(Menu(pc, Drive), "Remove tile"), () => Assert.DoesNotContain(Drive, pc.Keys));

        var saved = pc.Saved;
        Assert.False(pc.Dashboard.MoveItem(pc.Tile(Gpu), first, first));
        Assert.False(pc.Dashboard.SetReadingSize(pc.Tile(Gpu), first, null));
        Assert.Equal(saved, pc.Saved);
    });

    /// <summary>It lives on the other card then, and is not on its own any more; the last one takes the card with it.</summary>
    [Fact]
    public void AReading_MovesToAnotherCard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        var load = pc.Reading(Gpu, "Load").Id;
        Assert.True(pc.Dashboard.MoveReadingTo(pc.Tile(Gpu), load, pc.Tile(Cpu), pc.Of(Cpu).Entries[0].Id));
        Assert.DoesNotContain(load, pc.Of(Gpu).Entries.Select(e => e.Id));
        Assert.Equal((load, "Load, RTX 3060 Ti"), (pc.Of(Cpu).Entries[0].Id, pc.Of(Cpu).Entries[0].Label));
        Assert.Contains("move Load", pc.Dashboards.UndoText, StringComparison.Ordinal);
        pc.Find(IntelPc());
        Assert.Equal(load, pc.Of(Cpu).Entries[0].Id);
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(start, pc.Saved);

        foreach (var id in pc.Of(DeviceCards.MemoryKey).Entries.Select(e => e.Id).ToList())
        {
            pc.Dashboard.MoveReadingTo(pc.Tile(DeviceCards.MemoryKey), id, pc.Tile(Cpu), null);
        }

        Assert.DoesNotContain(DeviceCards.MemoryKey, pc.Keys);
        pc.AMinuteLater();
        Assert.DoesNotContain(DeviceCards.MemoryKey, pc.Keys);
    });

    [Fact]
    public void AReading_GetsATileOfItsOwn() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        var count = pc.Dashboard.Tiles.Count;
        var bottom = pc.Dashboard.Tiles.Max(t => t.Cells.Bottom);
        var core = pc.Reading(Cpu, "P-core 3").Id;
        var made = pc.Dashboard.SeparateReading(pc.Tile(Cpu), core, 5, bottom + 2)!;
        Assert.Equal((count + 1, pc.Dashboard.Tiles.Where(t => t != made && t.Col == 4).Max(t => t.Cells.Bottom)), (pc.Dashboard.Tiles.Count, made.Row)); // closed up
        Assert.Equal(("P-core 3", "Core i9-14900K", core), (made.Devices!.Title, made.Devices.KindText, Assert.Single(made.Devices.Entries).Id));
        Assert.DoesNotContain(core, pc.Of(Cpu).Entries.Select(e => e.Id));
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(start, pc.Saved);

        // The only reading of a tile: the tile itself moves.
        made = pc.Dashboard.SeparateReading(pc.Tile(Cpu), core, 0, bottom)!;
        Assert.Null(pc.Dashboard.SeparateReading(made, core, 4, bottom + 1));
        Assert.Equal((count + 1, 4), (pc.Dashboard.Tiles.Count, pc.Dashboard.Tiles[^1].Col));
        AssertClosed(pc);
    });

    private static void AssertClosed(Pc pc)
    {
        foreach (var tile in pc.Dashboard.Tiles)
        {
            Assert.DoesNotContain(pc.Dashboard.Tiles, t => t != tile && t.Cells.Overlaps(tile.Cells));
            Assert.True(tile.Row == 0 || pc.Dashboard.Tiles.Any(t => t.Cells.Bottom == tile.Row && t.Col < tile.Cells.Right && tile.Col < t.Cells.Right), $"{tile.Title} {tile.Cells}");
        }
    }

    /// <summary>With a tile per device no column has a hole, whatever was moved, resized or removed; undo brings all of it back.</summary>
    [Fact]
    public void TheTiles_CloseUp_AndWhatWasTakenIsGivenBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        AssertClosed(pc);
        var (id, start) = (pc.Dashboard.Id, pc.Saved);
        var voltages = pc.Dashboard.SeparateReading(pc.Tile(DeviceCards.BoardKey), "#voltages", 0, 60)!;
        Assert.Equal(("Voltages", 2), (voltages.Devices!.Title, voltages.Devices.Entries.Count));
        Assert.DoesNotContain("Voltages", Labels(pc.Of(DeviceCards.BoardKey)));
        AssertClosed(pc);

        pc.Dashboard.CommitLayout(pc.Tile(Drive), pc.Tile(Drive).Cells with { Row = 80 });
        AssertClosed(pc);
        var separated = pc.Saved;
        pc.Dashboard.DeleteTileCommand.Execute(voltages);
        Assert.Contains("Voltages", Labels(pc.Of(DeviceCards.BoardKey)));
        AssertClosed(pc);
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(separated, pc.Saved);
        for (var i = 0; i < 5 && pc.Dashboard.Id == id && pc.Saved != start; i++)
        {
            pc.Dashboards.UndoCommand.Execute(null);
        }

        Assert.Equal(start, pc.Saved);

        // By the arrow keys it changes places with the one below, and back.
        var top = pc.Dashboard.Tiles.First(t => t.Row == 0 && pc.Dashboard.Tiles.Any(b => b.Row == t.RowSpan && b.Col == t.Col));
        var below = pc.Dashboard.Tiles.Single(b => b.Row == top.RowSpan && b.Col == top.Col);
        pc.Dashboard.Nudge(top, top.Cells with { Row = 1 });
        Assert.Equal((0, below.RowSpan), (below.Row, top.Row));
        AssertClosed(pc);
        pc.Dashboard.Nudge(top, top.Cells with { Row = top.Row - 1 });
        Assert.Equal((0, top.RowSpan), (top.Row, below.Row));
        pc.Dashboard.SaveNudges();
    });

    /// <summary>A gap there was before (the tiles of the first version began lower) isn't closed by a new name or order.</summary>
    [Fact]
    public void ANewHeading_MovesNoTile() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Dashboard.Tiles.ToList().ForEach(t => t.Row += 3);
        pc.Dashboard.Save();
        var places = pc.Dashboard.Tiles.Select(t => t.Cells).ToList();
        pc.Dashboard.DeviceDialogs = NoDialogs with { Prompt = (_, _, _) => "Mine" };
        pc.Dashboard.RenameCard(pc.Tile(Cpu));
        pc.Dashboard.MoveItem(pc.Tile(Gpu), pc.Of(Gpu).Entries[1].Id, pc.Of(Gpu).Entries[0].Id);
        Assert.Equal(places, pc.Dashboard.Tiles.Select(t => t.Cells));
        pc.Dashboard.SetReadingSize(pc.Tile(Gpu), pc.Of(Gpu).Entries[0].Id, new CardSize(12, 2));
        AssertClosed(pc);
    });

    /// <summary>On a dashboard without its own tiles for all devices free places stay.</summary>
    [Fact]
    public void OnAnotherDashboard_AMovedTileStaysWhereItWasPut() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Dashboard.ForgetDevices();
        pc.Dashboard.CommitLayout(pc.Tile(Drive), pc.Tile(Drive).Cells with { Row = 80 });
        Assert.Equal(80, pc.Tile(Drive).Row);
    });

    /// <summary>A size that is still being dragged gets into the file neither by the arrow keys' timer nor by another save.</summary>
    [Fact]
    public void ASizeThatIsBeingDragged_IsNotSaved() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var spot = pc.Reading(Gpu, "Hot spot").Id;
        var places = pc.Dashboard.Tiles.Select(t => t.Cells).ToList();
        pc.Dashboard.NudgeItem(pc.Tile(Gpu), spot, pc.Of(Gpu).Entries[0].Id);
        pc.Dashboard.PreviewReadingSize(pc.Tile(Gpu), spot, new CardSize(12, 2));
        Assert.False(pc.Dashboard.HasUnsavedNudges);
        Assert.NotEqual(places, pc.Dashboard.Tiles.Select(t => t.Cells));
        pc.Dashboard.Save();
        Assert.Equal(places, pc.Dashboard.Document.Tiles.Select(CellRect.Of));
        pc.Dashboard.EndPreview(pc.Tile(Gpu));
        Assert.Equal(places, pc.Dashboard.Tiles.Select(t => t.Cells));
    });

    [Fact]
    public void AnotherLayout_GetsNoTilesByItself_AndTheOnlyReadingOfACardBecomesATile() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var used = Assert.Single(pc.Of(DeviceCards.MemoryKey).Entries).Id;
        var made = pc.Dashboard.SeparateReading(pc.Tile(DeviceCards.MemoryKey), used, 0, 70)!;
        Assert.Equal([used], made.Spec.Only!);
        Assert.DoesNotContain(pc.Dashboard.Tiles, t => t.Spec.Hardware == DeviceCards.MemoryKey && t.Spec.Only is null);

        pc.Dashboards.ResetSelected();
        Assert.Null(pc.Dashboard.Document.DeviceKeys);
        Assert.False(pc.Dashboard.AwaitsDevices);
    });

    /// <summary>One device, noted before: the counts are the same, the tile isn't.</summary>
    [Fact]
    public void TheOneTileForAll_IsReplaced_AlsoWhenThereIsOneDevice() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc([.. IntelPc().Where(r => r.Device == Gpu)]);
        pc.Dashboards.Selected = pc.Dashboards.AddDashboard(new DashboardDocument { DeviceKeys = [Gpu], Tiles = [new TileSpec { Type = WidgetType.Devices, ColSpan = 12, RowSpan = 16 }] });
        pc.AMinuteLater();
        Assert.Equal([Gpu], pc.Keys);
    });

    /// <summary>While something is dragged the card shows it, and nothing is saved.</summary>
    [Fact]
    public void APreview_IsNotSaved() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        var card = pc.Of(Gpu);
        var before = card.Entries;
        var trial = pc.Tile(Gpu).Spec.Clone();
        CardFlow.Resize(trial, before[1].Id, new CardSize(12, 2));
        card.Preview(trial);
        Assert.Equal(new CardSize(12, 2), card.Entries[1].Item.Size);
        card.Preview(null);
        Assert.Equal(before, card.Entries);
        Assert.Equal(start, pc.Saved);
    });

    /// <summary>The tile is as high as its card, so that editing shows the same picture; a size the user gave it stays.</summary>
    [Fact]
    public void TheTilesHeight_FollowsItsRows() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var rows = pc.Tile(Gpu).RowSpan;
        pc.Dashboard.SetReadingSize(pc.Tile(Gpu), pc.Reading(Gpu, "Hot spot").Id, new CardSize(12, 2));
        Assert.True(pc.Tile(Gpu).RowSpan > rows);
        foreach (var a in pc.Dashboard.Tiles)
        {
            Assert.DoesNotContain(pc.Dashboard.Tiles, b => a != b && a.Cells.Overlaps(b.Cells));
        }

        pc.Dashboard.SetReadingSize(pc.Tile(Gpu), pc.Reading(Gpu, "Hot spot").Id, null);
        Assert.Equal(rows, pc.Tile(Gpu).RowSpan);
    });

    [Fact]
    public void ChooseRows_SavesOnlyWhatWasChosen() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        var offered = new List<string>();
        var answer = false;
        pc.Dashboard.DeviceDialogs = NoDialogs with
        {
            ChooseReadings = (card, all, spec) =>
            {
                offered = [.. all.Select(s => s.Id)];
                spec.HiddenRows = [all[0].Id];
                pc.Find(IntelPc()); // a new sensor list while the window is open
                return answer;
            },
        };

        pc.Dashboard.ChooseReadings(pc.Tile(Gpu));
        Assert.Equal(start, pc.Saved); // cancelled
        Assert.Equal(5, offered.Count);
        answer = true;
        pc.Dashboard.ChooseReadings(pc.Tile(Gpu));
        Assert.Equal([offered[0]], pc.Tile(Gpu).Spec.HiddenRows!);
        Assert.DoesNotContain(offered[0], pc.Of(Gpu).Shown.Select(s => s.Id));
    });

    [Fact]
    public void Colors_ShowAtOnceOnAllTiles_AndAreSavedOnlyWithDone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        Color Ink(string key) => ((SolidColorBrush)pc.Of(key).Inks.Of(SensorKind.Temperature)).Color;
        var before = Ink(Drive);
        var answer = false;
        pc.Dashboard.DeviceDialogs = NoDialogs with
        {
            ChooseColours = (spec, preview) =>
            {
                spec.OneColour = "#70baff";
                preview();
                Assert.Equal((Color.FromRgb(0x70, 0xBA, 0xFF), Color.FromRgb(0x70, 0xBA, 0xFF)), (Ink(Cpu), Ink(Drive)));
                Assert.Empty(pc.Dashboard.Legend);
                Assert.Equal(start, pc.Saved);
                return answer;
            },
        };

        pc.Dashboard.ChooseReadingColoursCommand.Execute(null);
        Assert.Equal(before, Ink(Drive));
        Assert.NotEmpty(pc.Dashboard.Legend);
        answer = true;
        pc.Dashboard.ChooseReadingColoursCommand.Execute(null);
        Assert.All(pc.Dashboard.Tiles, t => Assert.Equal("#70baff", t.Spec.OneColour));
        Assert.Contains("change colors", pc.Dashboards.UndoText, StringComparison.Ordinal);
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(start, pc.Saved);
        Assert.Equal(before, Ink(Drive));
    });

    [Fact]
    public void TheTileEditor_KeepsWhatWasChosenOnTheCard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var spec = pc.Tile(Cpu).Spec;
        (spec.HiddenRows, spec.RowOrder, spec.Labels) = (["a"], ["#cores"], new() { [Cpu] = "Mine" });
        (spec.KindColours, spec.OneColour, spec.Only, spec.ReadingSizes) = (new() { ["Load"] = "#112233" }, "#445566", ["b"], new() { ["b"] = "4x1" });
        var editor = new TileEditorViewModel(pc.Store, spec);
        editor.SaveCommand.Execute(null);
        var saved = editor.Result!;
        saved.Id = spec.Id;
        (saved.Col, saved.Row, saved.ColSpan, saved.RowSpan) = (spec.Col, spec.Row, spec.ColSpan, spec.RowSpan);
        Assert.Equal(DashboardRepository.Serialize(new DashboardDocument { Id = "x", Tiles = [spec] }), DashboardRepository.Serialize(new DashboardDocument { Id = "x", Tiles = [saved] }));
    });

    /// <summary>A menu stays open while the sensor list is made anew, and with it all tiles.</summary>
    [Fact]
    public void AMenuOfATileThatWasReplaced_ChangesTheOneThatIsShown() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var old = pc.Tile(Gpu);
        var menu = Menu(pc, Gpu, pc.Reading(Gpu, "Hot spot"));
        pc.Find(IntelPc());
        Assert.NotSame(old, pc.Tile(Gpu));
        Choose(menu, "Hide “Hot spot”");
        Assert.DoesNotContain("Hot spot", Labels(pc.Of(Gpu)));
        Choose(menu, "Remove tile");
        Assert.DoesNotContain(Gpu, pc.Keys);
        var gone = pc.Saved;
        Choose(menu, "Remove tile"); // nothing left to change
        Choose(menu, "Hide “Hot spot”");
        Assert.Equal(gone, pc.Saved);
    });

    // ── Tiles that come by themselves. ──

    /// <summary>As 0.3.1 first saved it: one tile for all devices, here with choices, beside another tile.</summary>
    private static DashboardDocument OldForm(bool withChoices) => new()
    {
        Name = "Devices",
        Tiles =
        [
            new() { Type = WidgetType.Clock, Row = 0, ColSpan = 3, RowSpan = 2 },
            withChoices
                ? new()
                {
                    Type = WidgetType.Devices, Row = 2, ColSpan = 12, RowSpan = 16, RowOrder = [Gpu, Cpu, DeviceCards.BoardKey, Cooler, DeviceCards.MemoryKey, Drive], HiddenRows = [Drive, Gpu + "/temperature/gpu-hot-spot"],
                    Rows = [Cpu + "/load/cpu-total"], Labels = new() { [Gpu] = "My card" }, OneColour = "#70baff",
                }
                : new() { Type = WidgetType.Devices, Row = 2, ColSpan = 12, RowSpan = 16 },
        ],
    };

    private static DashboardDocumentViewModel AddOld(Pc pc, bool withChoices = true)
    {
        pc.Dashboards.Selected = pc.Dashboards.AddDashboard(OldForm(withChoices));
        return pc.Dashboard;
    }

    [Fact]
    public void TheOneTileForAll_BecomesATileForEach_WithItsChoices() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var clock = AddOld(pc).Tiles[0];
        Assert.Equal([null], pc.Keys);
        pc.AMinuteLater();
        Assert.Same(clock, pc.Dashboard.Tiles[0]);
        Assert.Equal((0, 0), (clock.Col, clock.Row));
        Assert.Equal([Gpu, Cpu], pc.Keys.Take(2));
        Assert.DoesNotContain(Drive, pc.Keys); // hidden before: no tile, and none by itself later
        Assert.Contains(Drive, pc.Dashboard.Document.DeviceKeys!);
        Assert.Equal("My card", pc.Of(Gpu).Title);
        Assert.DoesNotContain("Hot spot", Labels(pc.Of(Gpu)));
        Assert.All(pc.Dashboard.Tiles.Skip(1), t => Assert.True(t.Spec.OneColour == "#70baff" && t.Row >= 2));
        Assert.DoesNotContain("evice", pc.Dashboards.UndoText.Replace("add dashboard", "", StringComparison.Ordinal).Replace("Devices", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain(pc.Repository.LoadAll().Single(d => d.Id == pc.Dashboard.Id).Tiles, DeviceTiles.IsForAll);
        var saved = pc.Saved;
        pc.AMinuteLater();
        Assert.Equal(saved, pc.Saved);
    });

    /// <summary>The start: nothing before all had their time, and a device that comes later still gets its tile.</summary>
    [Fact]
    public void AtTheStart_ItWaits_AndALateDeviceStillComes() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var late = IntelPc().Where(r => r.Device != Cooler).ToArray();
        pc.Find(late);
        AddOld(pc, withChoices: false);
        pc.Store.ShowSettling(true);
        pc.AMinuteLater();
        Assert.Equal([null], pc.Keys);
        Assert.NotEmpty(pc.All[0].StateText);
        pc.Store.ShowSettling(false);
        pc.Read(); // at once, not a minute later
        pc.AMinuteLater();
        Assert.Equal([Cpu, Gpu, DeviceCards.BoardKey, DeviceCards.MemoryKey, Drive], pc.Keys);
        var tiles = pc.Dashboard.Tiles.Select(t => t.Spec).ToList();
        var places = tiles.Select(CellRect.Of).ToList();

        pc.Find(IntelPc());
        pc.AMinuteLater();
        Assert.Equal(Cooler, pc.Keys[^1]);
        Assert.Equal(tiles, pc.Dashboard.Tiles.Select(t => t.Spec).Take(tiles.Count)); // the others stay where they are
        Assert.Equal(places, tiles.Select(CellRect.Of));

        Choose(Menu(pc, Cooler), "Remove tile");
        pc.AMinuteLater();
        Assert.DoesNotContain(Cooler, pc.Keys); // removed is removed
    });

    [Fact]
    public void WhileTheLayoutIsEdited_NothingComes_AndUndoDoesntBringTheOldFormBackForLong() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        AddOld(pc, withChoices: false);
        var name = pc.Dashboard.Name;
        pc.Dashboards.IsEditing = true;
        pc.Dashboard.Name = "Mine";
        pc.AMinuteLater();
        Assert.Equal([null], pc.Keys);
        Assert.Contains("edited", pc.All[0].StateText, StringComparison.Ordinal);
        pc.Dashboards.IsEditing = false;
        pc.Read();
        Assert.Equal(6, pc.Keys.Count);

        pc.Dashboards.UndoCommand.Execute(null); // the name: from before the tiles
        Assert.Equal(name, pc.Dashboard.Name);
        pc.Read();
        Assert.Equal(6, pc.Keys.Count);
        Assert.DoesNotContain(null, pc.Keys);
    });

    [Fact]
    public void TwoWindows_ShowTheNewTiles() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        AddOld(pc, withChoices: false);
        var window = OwnWindow(pc);
        try
        {
            WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
            {
                Assert.Empty(All<ReadingBox>(view));
                pc.AMinuteLater();
                view.UpdateLayout();
                Assert.Equal(6, All<DevicesView>(view).Count);
                Assert.Equal(All<ReadingBox>(view).Count, All<ReadingBox>(window).Count);
                Assert.Equal(pc.All.Sum(d => d.Shown.Count()), All<ReadingBox>(view).Count);
            });
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void AnyOtherDashboard_GetsNoTiles() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var doc = OldForm(withChoices: false);
        doc.Tiles[1].Hardware = Gpu;
        pc.Dashboards.Selected = pc.Dashboards.AddDashboard(doc);
        var saved = pc.Saved;
        pc.AMinuteLater();
        pc.AMinuteLater();
        Assert.Equal(saved, pc.Saved);
    });

    // ── The view. ──

    [Theory]
    [InlineData(1624, 3)]
    [InlineData(1057, 3)]
    [InlineData(836, 2)]
    [InlineData(440, 1)]
    public void ThePage_ShowsAllOfEveryCard(double width, int columns) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var errors = WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, width + 16, 500, view =>
        {
            var cards = All<DevicesView>(view);
            Assert.Equal(6, cards.Count);
            Assert.Equal(columns, cards.Select(c => Math.Round(c.TranslatePoint(default, view).X)).Distinct().Count());
            Assert.All(cards, c => Assert.Equal(0, c.Scroller.ScrollableHeight, 1)); // the page scrolls, not the tile
            Assert.True(((ScrollViewer)view.FindName("Scroller")).ScrollableHeight > 0);
            var places = cards.Select(c => new Rect(c.TranslatePoint(default, view), c.RenderSize)).ToList();
            Assert.All(places, a => Assert.DoesNotContain(places, b => a != b && Rect.Intersect(a, b) is { IsEmpty: false, Width: > 0.5, Height: > 0.5 }));
            Assert.All(All<ReadingBox>(view), b => Assert.True(b.ActualWidth >= 60 && b.ActualHeight >= ReadingBox.HeightOf(b.Look) - 0.5 && b.Ink is not null));
        });
        Assert.Empty(errors);
    });

    /// <summary>Editing, where a tile doesn't grow, shows the same picture: Core's height for a card is the real one.</summary>
    [Fact]
    public void WhileEditing_EveryTileIsAsHighAsItsCard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Dashboard.IsEditing = true;
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            foreach (var card in All<DevicesView>(view))
            {
                var tile = (TileViewModel)card.DataContext;
                var needed = ((FrameworkElement)card.Scroller.Content).DesiredSize.Height;
                Assert.True(card.Scroller.ScrollableHeight < 0.5, $"{tile.Title}: {needed}");
                Assert.True(card.ActualHeight - needed < GridLayout.RowPitchPx, $"{tile.Title}: {card.ActualHeight} for {needed}");
            }
        });
    });

    /// <summary>Where an item is: what dragging goes by.</summary>
    [Fact]
    public void TheCard_KnowsWhereItsItemsAre() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var card = All<DevicesView>(view).Single(c => ((TileViewModel)c.DataContext).Spec.Hardware == DeviceCards.BoardKey).Items;
            foreach (var entry in card.Entries!)
            {
                var bounds = card.BoundsOf(entry.Id)!.Value;
                Assert.Equal(entry.Id, card.CellAt(new Point(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2)))!.Item.Id);
                var element = card.ElementOf(entry.Id)!;
                Assert.Equal((bounds.X, bounds.Width, bounds.Height), (element.TranslatePoint(default, card).X, element.ActualWidth, element.ActualHeight));
                Assert.Equal(bounds.Y, element.TranslatePoint(default, card).Y, 3);
                Assert.Same(entry, card.EntryOf(element));
            }

            Assert.Null(card.CellAt(new Point(-5, 5)));
            Assert.Null(card.CellAt(new Point(5, card.ActualHeight + 5)));
        });
    });

    [Theory]
    [InlineData(3, 0, 66)]
    [InlineData(6, 1, 128)]
    [InlineData(12, 1, 92)]
    [InlineData(4, 2, 200)]
    public void ASize_IsDrawnAsCoreSays(int units, int step, double height) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var id = pc.Reading(Gpu, "Hot spot").Id;
            var card = All<DevicesView>(view).Single(c => ((TileViewModel)c.DataContext).Spec.Hardware == Gpu).Items;
            var box = card.ElementOf(id);
            pc.Dashboard.SetReadingSize(pc.Tile(Gpu), id, new CardSize(units, step));
            view.UpdateLayout();
            Assert.Same(box, card.ElementOf(id));
            Assert.Equal(((card.ActualWidth + 12) * units / 12) - 12, box!.ActualWidth, 1.01);
            Assert.Equal((height, height), (box.ActualHeight, box.DesiredSize.Height));
        });
    });

    [Fact]
    public void ForKeyboardAndScreenReader_ACardIsOneGroup() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var card = All<DeviceCardFrame>(view)[0];
            var peer = UIElementAutomationPeer.CreatePeerForElement(card);
            Assert.Equal((AutomationControlType.Group, "Core i9-14900K, Processor"), (peer.GetAutomationControlType(), peer.GetName()));
            Assert.Equal(["Menu for Core i9-14900K", "Choose rows for Core i9-14900K"], All<Button>(card).Select(b => UIElementAutomationPeer.CreatePeerForElement(b).GetName()));
            Assert.StartsWith("Core i9-14900K", UIElementAutomationPeer.CreatePeerForElement(All<ReadingBox>(card)[0]).GetName(), StringComparison.Ordinal);

            // One Tab stop for the readings, which the arrows move among: the last one that had the focus.
            var boxes = All<ReadingBox>(card);
            Assert.All(boxes, b => Assert.True(b.Focusable));
            Assert.Same(boxes[0], Assert.Single(boxes, KeyboardNavigation.GetIsTabStop));
            void Press(Key key) => boxes[0].RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Press(Key.Right);
            Assert.Same(boxes[1], boxes[0].PredictFocus(FocusNavigationDirection.Right));
            Press(Key.Tab);
            Assert.Same(boxes[0], Assert.Single(boxes, KeyboardNavigation.GetIsTabStop));
            boxes[1].RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, boxes[0], boxes[1]) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            Assert.Same(boxes[1], Assert.Single(boxes, KeyboardNavigation.GetIsTabStop));
            pc.Dashboard.HideReading(pc.Tile(Cpu), Assert.Single(All<CardItemsPanel>(card)).EntryOf(boxes[1])!);
            view.UpdateLayout();
            Assert.Single(All<ReadingBox>(All<DeviceCardFrame>(view)[0]), KeyboardNavigation.GetIsTabStop);
        });
    });

    [Fact]
    public void AClick_OpensTheReading_WithTheColourOfItsKind() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var opened = new List<(SensorItem Sensor, Brush Ink)>();
        pc.Dashboard.DeviceDialogs = NoDialogs with { ShowReading = (s, b) => opened.Add((s, b)) };
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var box = All<ReadingBox>(view)[1];
            box.RaiseEvent(new RoutedEventArgs(ReadingBox.OpenedEvent, box));
            Assert.Equal((box.Sensor!, box.Ink!), Assert.Single(opened));
        });
    });

    /// <summary>In the classic look, which can't grow, a card scrolls inside.</summary>
    [Fact]
    public void InTheClassicLook_ItIsShownToo() => WpfApp.Run(false, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Tile(Cpu).RowSpan = 8;
        var errors = WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
            Assert.Contains(All<DevicesView>(view), c => c.Scroller.ScrollableHeight > 0));
        Assert.Empty(errors);
        Assert.False(pc.Dashboard.HasDevices);
    });

    /// <summary>The tile is as high as its card, so the wheel over it belongs to the page.</summary>
    [Fact]
    public void TheWheelOverACard_ScrollsThePage() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 500, view =>
        {
            All<ReadingBox>(view)[0].RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            view.UpdateLayout();
            Assert.True(((ScrollViewer)view.FindName("Scroller")).VerticalOffset > 0);
        });
    });

    private static Reading[] RadeonWithMemory(float used, float? total, string name = "AMD Radeon RX 9070 XT") =>
    [
        .. Card(Radeon, name, HardwareKind.Gpu, (SensorKind.Temperature, "GPU Core", 55), (SensorKind.SmallData, "GPU Memory Used", used)),
        .. total is null ? [] : new[] { new Reading(Radeon, name, HardwareKind.Gpu, SensorKind.SmallData, "GPU Memory Total", total) },
    ];

    /// <summary>"80 %" like an NVIDIA card's, in the colour of a load, with the limits of the reading in MB.</summary>
    [Fact]
    public void ARadeonsMemory_IsAShareOfItsTotal() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(RadeonWithMemory(8000, 16000));
        ReadingStates.Attach(pc.Store);
        pc.Find(RadeonWithMemory(8000, 16000));
        DeviceCardEntry Memory() => pc.Of(Radeon).Entries.Single(r => r.Label == "Memory used");
        var used = pc.Store.SensorsById[Memory().Id];
        Assert.Equal((SensorKind.Load, 50f, SensorKind.SmallData), (Memory().Sensor!.Kind, Memory().Sensor!.Value, used.Kind));
        Assert.Contains(used, pc.Of(Radeon).Shown); // the status line and the reset know this one
        Assert.DoesNotContain(pc.Dashboard.Legend, l => l.Name.StartsWith("Data", StringComparison.Ordinal));
        Assert.Equal(used.History.Count, Memory().Sensor!.History.Count);
        Assert.Equal((80d, 90d), (Memory().Sensor!.Rule!.WarningAbove, Memory().Sensor!.Rule!.CriticalAbove));

        // Later readings, and earlier ones the service sends afterwards.
        var first = used.History.FirstTime;
        used.History.Backfill([first - 2000, first - 1000], [4000f, null]);
        pc.Change(used.Id, 13600);
        Assert.Equal((85f, ValueLevel.Warning), (Memory().Sensor!.Value, Memory().Sensor!.Level));
        List<float> seen = [];
        Memory().Sensor!.History.ForEach((_, v) => seen.Add(v));
        Assert.Equal((25f, true, 85f), (seen[0], float.IsNaN(seen[1]), seen[^1]));

        var opened = new List<SensorItem>();
        pc.Dashboard.DeviceDialogs = NoDialogs with { ShowReading = (s, _) => opened.Add(s) };
        pc.Dashboard.ShowReading(pc.Tile(Radeon), Memory());
        Assert.Same(used, Assert.Single(opened));
        pc.Change(used.Id, null);
        Assert.Null(Memory().Sensor!.Value);
    });

    [Theory]
    [InlineData("AMD Radeon RX 9070 XT", null)]
    [InlineData("AMD Radeon 890M", 512f)] // a part of the RAM, nearly always full
    public void WithoutATotal_TheMemoryStaysInMB(string name, float? total) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(RadeonWithMemory(400, total, name));
        ReadingStates.Attach(pc.Store);
        pc.Find(RadeonWithMemory(400, total, name));
        Assert.Contains(pc.Of(Radeon).Entries, r => r.Label == "Memory used" && r.Sensor!.Kind == SensorKind.SmallData && r.Sensor.Value == 400);
    });

    [Fact]
    public void TheShareOfTheMemory_FollowsItsSource() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(RadeonWithMemory(8000, 16000));
        ReadingStates.Attach(pc.Store);
        pc.Find(RadeonWithMemory(8000, 16000));
        pc.Read();
        pc.Read();
        SensorItem Share() => pc.Of(Radeon).Entries.Single(r => r.Label == "Memory used").Sensor!;
        var used = pc.Of(Radeon).Shown.Single(s => s.Kind == SensorKind.SmallData);
        List<float> Seen()
        {
            List<float> seen = [];
            Share().History.ForEach((_, v) => seen.Add(v));
            return seen;
        }

        // The service corrects a reading in the middle.
        List<long> times = [];
        used.History.ForEach((t, _) => times.Add(t));
        Assert.True(times.Count >= 3);
        used.History.Backfill([.. times], [.. times.Select((_, i) => (float?)(i == 1 ? 4000 : 8000))]);
        pc.Read();
        Assert.Equal((50f, 25f, 50f), (Seen()[0], Seen()[1], Seen()[^1]));

        // Limits count at once, without another reading.
        used.Rule = new AlertRule { SensorId = used.Id, WarningAbove = 4000 };
        Assert.Equal((25d, ValueLevel.Warning), (Share().Rule!.WarningAbove, Share().Level));

        // A correction by the user: also for what was read before.
        pc.Customizations.Set(used.Id, new SensorOverride { Scale = 0.5 });
        Assert.Equal((25f, 12.5f), (Share().Value, Seen()[1]));

        // Every new sensor list has new objects.
        pc.Find(RadeonWithMemory(8000, 16000));
        pc.Find(RadeonWithMemory(8000, 16000));
        Assert.Equal(1, pc.Of(Radeon).ShareCount);
        pc.Dashboard.HideReading(pc.Tile(Radeon), pc.Reading(Radeon, "Memory used"));
        Assert.Equal(0, pc.Of(Radeon).ShareCount);
    });
}
