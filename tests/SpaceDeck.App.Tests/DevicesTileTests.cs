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

/// <summary>The "All devices" tile: its cards, the changes the user makes on them, and its view.</summary>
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

        public TileViewModel Tile => Assert.Single(Dashboard.Tiles);

        public DevicesTile Devices => Tile.Devices!;

        public IReadOnlyList<string> Keys => [.. Devices.Cards.Select(c => c.Key)];

        public DeviceCardItem Of(string key) => Assert.Single(Devices.Cards, c => c.Key == key);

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

    private static void Choose(IEnumerable<Control> menu, string text) => Item(menu, text).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    [Fact]
    public void OnTheOwnersPc_EveryCoreIsItsOwnEntry() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Assert.Equal("Devices", pc.Dashboard.Name);
        Assert.Contains(Cpu, pc.Keys);
        Assert.Contains(Gpu, pc.Keys);
        Assert.Contains(DeviceCards.BoardKey, pc.Keys);
        Assert.Contains(DeviceCards.MemoryKey, pc.Keys);
        Assert.Contains(Cooler, pc.Keys);
        Assert.Contains(Drive, pc.Keys);

        var cores = Assert.Single(pc.Of(Cpu).Groups, g => g.IsCores);
        Assert.Equal(24, cores.Readings.Count);
        Assert.Equal("P-core 1", cores.Readings[0].Label);
        Assert.Equal("E-core 24", cores.Readings[^1].Label);
        Assert.Contains(pc.Of(Cpu).Groups[0].Readings, r => r.Label == "Temperature");
        Assert.All(pc.Devices.Cards.SelectMany(c => c.Groups), g => Assert.Equal(g.Readings.Count, g.Readings.Select(r => r.Label).Distinct().Count()));
        Assert.All(pc.Devices.Legend, l => Assert.NotEmpty(l.Name));
        Assert.Equal(pc.Devices.Legend.Count, pc.Devices.Legend.Select(l => l.Name).Distinct().Count());
        Assert.True(pc.Devices.Legend.Count >= 5);
    });

    [Theory]
    [InlineData("amd", 8)]
    [InlineData("laptop", 12)]
    public void OnAnAmdPc_TheCoresAreThereToo(string which, int count) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(which == "amd" ? AmdPc() : Laptop());
        Assert.Equal(count, Assert.Single(pc.Of(Amd).Groups, g => g.IsCores).Readings.Count);
        Assert.Contains(Radeon, pc.Keys);
        Assert.All(pc.Of(Amd).Groups.Single(g => g.IsCores).Readings, r => Assert.Same(pc.Store.SensorsById[r.Id].CoreLoad ?? pc.Store.SensorsById[r.Id], r.Sensor));
        Assert.Equal(which == "laptop", pc.Keys.Contains(Battery));
    });

    /// <summary>What is found is never saved: the file stays as it is while hardware comes and goes.</summary>
    [Fact]
    public void Hardware_ComesAndGoes_AndTheFileStays() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var before = pc.Saved;
        pc.Find(IntelPc(drive: false));
        Assert.DoesNotContain(Drive, pc.Keys);
        Assert.Empty(pc.Tile.MissingNames);
        pc.Find(IntelPc());
        Assert.Contains(Drive, pc.Keys);
        Assert.Equal(before, pc.Saved);

        var fan = new Reading(Chip, "", HardwareKind.SuperIo, SensorKind.Fan, "System Fan #3", 0).Id;
        Assert.DoesNotContain(fan, pc.Devices.Shown.Select(s => s.Id));
        var now = Environment.TickCount64;
        pc.Devices.ClockMs = () => now;
        pc.Devices.Refresh();
        var gpu = pc.Of(Gpu).Groups[0];
        pc.Change(fan, 700); // it turns for the first time
        now += 59_000;
        pc.Read();
        Assert.DoesNotContain(fan, pc.Devices.Shown.Select(s => s.Id)); // looked for once a minute
        now += 1_000;
        pc.Read();
        Assert.Contains(fan, pc.Devices.Shown.Select(s => s.Id));
        Assert.Same(gpu, pc.Of(Gpu).Groups[0]); // a card that shows the same isn't drawn anew

        // During the start what comes later waits until it is over.
        var stick = IntelPc().Select(r => r.Device == Ram ? r with { Value = null } : r).ToArray();
        pc.Store.ShowSettling(true);
        pc.Find([.. stick.Select(r => r with { Device = r.Device + "b" })]);
        Assert.DoesNotContain(DeviceCards.MemoryKey, pc.Keys);
        pc.Change(Ram + "b/load/memory", 54);
        Assert.DoesNotContain(DeviceCards.MemoryKey, pc.Keys);
        pc.Store.ShowSettling(false);
        Assert.Contains(DeviceCards.MemoryKey, pc.Keys);
    });

    [Fact]
    public void EveryChange_IsOneStep_AndUndoTakesItBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var dashboard = pc.Dashboard;
        var start = pc.Saved;
        var keys = pc.Keys;
        IReadOnlyList<Control> Menu(string key, DeviceCardReading? reading = null) => DeviceCardMenu.Items(dashboard, pc.Tile, pc.Of(key), reading);

        void Check(string step, Action change, Action look)
        {
            change();
            look();
            Assert.Contains(step, pc.Dashboards.UndoText, StringComparison.Ordinal);
            Assert.NotEqual(start, pc.Saved);
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(start, pc.Saved);
            Assert.Equal(keys, pc.Keys);
        }

        Assert.False(Item(Menu(keys[0]), "Move up").IsEnabled);
        Assert.False(Item(Menu(keys[^1]), "Move down").IsEnabled);
        Check("move ", () => Choose(Menu(keys[1]), "Move up"), () => Assert.Equal([keys[1], keys[0], .. keys.Skip(2)], pc.Keys));
        Check("move ", () => Choose(Menu(keys[1]), "Move down"), () => Assert.Equal([keys[0], keys[2], keys[1], .. keys.Skip(3)], pc.Keys));
        Check("hide ", () => Choose(Menu(Drive), "Hide this device"), () =>
        {
            Assert.DoesNotContain(Drive, pc.Keys);
            Assert.Contains("SSD 980", pc.Devices.HiddenText, StringComparison.Ordinal);
            var show = Item(Menu(Cpu), "Show hidden device");
            Assert.Single(show.Items);
        });

        var hotSpot = pc.Of(Gpu).Groups.SelectMany(g => g.Readings).Single(r => r.Label == "Hot spot");
        var hidden = pc.Of(Gpu).HiddenText;
        Check("hide Hot spot", () => Choose(Menu(Gpu, hotSpot), "Hide “Hot spot”"), () =>
        {
            Assert.DoesNotContain(hotSpot.Sensor, pc.Devices.Shown);
            Assert.NotEqual(hidden, pc.Of(Gpu).HiddenText);
        });

        dashboard.DeviceDialogs = new((_, _, _) => false, (_, _) => false, (_, _) => { }, (_, _, _) => "My card");
        Check("rename ", () => Choose(Menu(Gpu), "Rename heading…"), () =>
        {
            Assert.Equal("My card", pc.Of(Gpu).Title);
            Choose(Menu(Gpu), "Use the device’s own name");
            Assert.NotEqual("My card", pc.Of(Gpu).Title);
            pc.Dashboards.UndoCommand.Execute(null);
        });
    });

    [Fact]
    public void AHiddenDevice_CanAlwaysBeShownAgain() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var keys = pc.Keys;
        foreach (var key in keys)
        {
            Choose(DeviceCardMenu.Items(pc.Dashboard, pc.Tile, pc.Of(key), null), "Hide this device");
        }

        Assert.Empty(pc.Keys);
        Assert.Equal("All devices are hidden.", pc.Devices.EmptyText);
        Choose(DeviceCardMenu.HiddenDevices(pc.Dashboard, pc.Tile), "Show all");
        Assert.Equal(keys, pc.Keys);
        Assert.Null(pc.Tile.Spec.HiddenRows);
        Assert.Equal("", pc.Devices.HiddenText);
    });

    [Fact]
    public void ChooseRows_SavesOnlyWhatWasChosen() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        var offered = new List<string>();
        var answer = false;
        pc.Dashboard.DeviceDialogs = new((card, all, spec) =>
        {
            offered = [.. all.Select(s => s.Id)];
            spec.HiddenRows = [all[0].Id];
            pc.Find(IntelPc()); // a new sensor list while the window is open
            return answer;
        }, (_, _) => false, (_, _) => { }, (_, _, _) => null);

        pc.Dashboard.ChooseReadings(pc.Tile, pc.Of(Gpu));
        Assert.Equal(start, pc.Saved); // cancelled
        Assert.Equal(5, offered.Count);
        answer = true;
        pc.Dashboard.ChooseReadings(pc.Tile, pc.Of(Gpu));
        Assert.Equal([offered[0]], pc.Tile.Spec.HiddenRows!);
        Assert.DoesNotContain(offered[0], pc.Devices.Shown.Select(s => s.Id));
    });

    [Fact]
    public void Colors_ShowAtOnce_AndAreSavedOnlyWithDone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        Color Ink() => ((SolidColorBrush)pc.Devices.Inks.Of(SensorKind.Temperature)).Color;
        var before = Ink();
        var answer = false;
        pc.Dashboard.DeviceDialogs = new((_, _, _) => false, (spec, preview) =>
        {
            spec.OneColour = "#70baff";
            preview();
            Assert.Equal(Color.FromRgb(0x70, 0xBA, 0xFF), Ink());
            Assert.Empty(pc.Devices.Legend);
            Assert.Equal(start, pc.Saved);
            return answer;
        }, (_, _) => { }, (_, _, _) => null);

        Assert.True(pc.Dashboard.HasDevices);
        pc.Dashboard.ChooseReadingColoursCommand.Execute(null);
        Assert.Equal(before, Ink());
        Assert.NotEmpty(pc.Devices.Legend);
        answer = true;
        pc.Dashboard.ChooseReadingColoursCommand.Execute(null);
        Assert.Contains("70baff", pc.Saved, StringComparison.Ordinal);
        Assert.Contains("change colors", pc.Dashboards.UndoText, StringComparison.Ordinal);
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(start, pc.Saved);
        Assert.Equal(before, Ink());
    });

    [Fact]
    public void LowsAndPeaks_AreThoseOfAllCards() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Assert.Equal(pc.Devices.Shown.Select(s => s.Id).Order(), pc.Dashboard.SensorIds().Order());
        Assert.True(pc.Dashboard.SensorIds().Count > 40);
    });

    [Fact]
    public void TheTileEditor_KeepsWhatWasChosenOnTheCards() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var spec = pc.Tile.Spec;
        (spec.HiddenRows, spec.RowOrder, spec.Labels) = ([Drive], [Gpu, Cpu], new() { [Cpu] = "Mine" });
        (spec.KindColours, spec.OneColour) = (new() { ["Load"] = "#112233" }, "#445566");
        var editor = new TileEditorViewModel(pc.Store, spec);
        editor.SaveCommand.Execute(null);
        var saved = editor.Result!;
        Assert.Equal(WidgetType.Devices, saved.Type);
        Assert.Equal([Drive], saved.HiddenRows!);
        Assert.Equal([Gpu, Cpu], saved.RowOrder!);
        Assert.Equal("Mine", saved.Labels![Cpu]);
        Assert.Equal("#112233", saved.KindColours!["Load"]);
        Assert.Equal("#445566", saved.OneColour);
    });

    [Theory]
    [InlineData(1624, 4)]
    [InlineData(1057, 3)]
    [InlineData(836, 2)]
    [InlineData(440, 1)]
    public void ThePage_IsAsHighAsTheCards_AndNothingIsCutOff(double width, int columns) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Tile.Spec.HiddenRows = [Cooler];
        pc.Devices.Refresh();
        var errors = WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, width + 16, 500, view =>
        {
            var panel = Assert.Single(All<CardColumnsPanel>(view));
            Assert.Equal(columns, panel.Columns);
            var boxes = All<ReadingBox>(view);
            Assert.Equal(pc.Devices.Shown.Count(), boxes.Count);
            Assert.All(boxes, b => Assert.True(b.ActualWidth >= 66 && b.ActualHeight >= ReadingBox.HeightOf(b.Look) - 0.5 && b.Ink is not null));
            Assert.All(boxes, b => Assert.True(b.TranslatePoint(new Point(b.ActualWidth, 0), panel).X <= panel.ActualWidth + 0.5));
            var inside = (ScrollViewer)Assert.Single(All<DevicesView>(view)).FindName("Scroller");
            Assert.Equal(0, inside.ScrollableHeight, 1); // the page scrolls, not the tile
            Assert.True(((ScrollViewer)view.FindName("Scroller")).ScrollableHeight > 0);

            // Cards in the same column don't overlap.
            var places = panel.Children.OfType<UIElement>().Select(c => new Rect(c.TranslatePoint(default, panel), c.RenderSize)).ToList();
            Assert.All(places, a => Assert.DoesNotContain(places, b => a != b && Rect.Intersect(a, b) is { IsEmpty: false, Width: > 0.5, Height: > 0.5 }));

            // A core takes a quarter, also in a row that isn't full; a reading alone in its row is wide.
            var cores = boxes.Where(b => b.Look == ReadingBoxLook.Core).ToList();
            Assert.Equal(24, cores.Count);
            Assert.True(cores.Max(b => b.ActualWidth) - cores.Min(b => b.ActualWidth) <= 1.01);
            Assert.Contains(boxes, b => b.Look == ReadingBoxLook.Wide);
        });
        Assert.Empty(errors);
    });

    [Fact]
    public void ForKeyboardAndScreenReader_ACardIsOneGroup() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var card = All<DeviceCardFrame>(view)[0];
            var peer = UIElementAutomationPeer.CreatePeerForElement(card);
            Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            Assert.Equal(pc.Devices.Cards[0].FullName, peer.GetName());
            Assert.Equal([$"Menu for {pc.Devices.Cards[0].Title}", $"Choose rows for {pc.Devices.Cards[0].Title}"],
                All<Button>(card).Where(b => b.Visibility == Visibility.Visible).Select(b => UIElementAutomationPeer.CreatePeerForElement(b).GetName()));

            Assert.StartsWith("Core i9-14900K", UIElementAutomationPeer.CreatePeerForElement(All<ReadingBox>(card)[0]).GetName(), StringComparison.Ordinal);

            // All of the readings are one Tab stop.
            var stops = 0;
            for (DependencyObject at = All<Button>(card)[0]; stops < 10; stops++)
            {
                ((UIElement)at).Focus();
                if (((UIElement)at).PredictFocus(FocusNavigationDirection.Down) is null || Keyboard.FocusedElement is not UIElement now || !now.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))
                    || Keyboard.FocusedElement is not DependencyObject next || !card.IsAncestorOf(next) || next == All<Button>(card)[^1])
                {
                    break;
                }

                at = next;
            }

            Assert.InRange(stops, 0, 1);
        });
    });

    [Fact]
    public void AClick_OpensTheReading_WithTheColourOfItsKind() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var opened = new List<(SensorItem Sensor, Brush Ink)>();
        pc.Dashboard.DeviceDialogs = new((_, _, _) => false, (_, _) => false, (s, b) => opened.Add((s, b)), (_, _, _) => null);
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var box = All<ReadingBox>(view)[1];
            box.RaiseEvent(new RoutedEventArgs(ReadingBox.OpenedEvent, box));
            Assert.Equal((box.Sensor!, box.Ink!), Assert.Single(opened));
        });
    });

    /// <summary>While editing the tile has its saved height; the classic look, which can't grow, shows it too.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhereItCantGrow_ItScrollsInside(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Dashboard.IsEditing = newLook;
        var errors = WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var devices = Assert.Single(All<DevicesView>(view));
            Assert.Equal((pc.Tile.RowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx, devices.ActualHeight, 1);
            Assert.True(((ScrollViewer)devices.FindName("Scroller")).ScrollableHeight > 0);
        });
        Assert.Empty(errors);
        Assert.Equal(newLook, pc.Dashboard.HasDevices);
    });

    /// <summary>A Threadripper's 96 cores stand behind a button, and stay open when the card changes elsewhere.</summary>
    [Fact]
    public void VeryManyCores_AreClosedUntilAskedFor() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc([.. Card(Amd, "AMD Ryzen Threadripper 7995WX", HardwareKind.Cpu, (SensorKind.Load, "CPU Total", 5)),
            .. Enumerable.Range(1, 96).Select(i => new Reading(Amd, "AMD Ryzen Threadripper 7995WX", HardwareKind.Cpu, SensorKind.Clock, $"Core #{i}", 4000))]);
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var cores = Assert.Single(pc.Of(Amd).Groups, g => g.IsCores);
            var panel = Assert.Single(All<ReadingRowsPanel>(view), p => p.Group == cores);
            Assert.Equal("Show 96 cores", cores.FoldText);
            Assert.False(panel.IsVisible || panel.ActualHeight > 0);

            // The button is reached with Tab, between the readings and the cores.
            var card = All<DeviceCardFrame>(view)[0];
            var button = Assert.Single(All<Button>(card), b => b.Command == cores.FoldCommand);
            var first = All<ReadingBox>(card)[0];
            Assert.Equal(KeyboardNavigationMode.Continue, KeyboardNavigation.GetTabNavigation(Assert.Single(All<ItemsControl>(card))));
            Assert.All(All<ReadingRowsPanel>(card), p => Assert.Equal(KeyboardNavigationMode.Once, KeyboardNavigation.GetTabNavigation(p)));
            Assert.True(button.IsTabStop && first.Focusable);

            cores.FoldCommand.Execute(null);
            view.UpdateLayout();
            Assert.Equal("Hide cores", cores.FoldText);
            Assert.True(panel.ActualHeight > 1000);

            // Another reading of the card goes: the cores stay open and are not drawn anew.
            var other = pc.Of(Amd).Groups[0];
            pc.Dashboard.HideReading(pc.Tile, pc.Of(Amd), pc.Of(Amd).Groups[0].Readings[0]);
            Assert.Same(cores, Assert.Single(pc.Of(Amd).Groups));
            Assert.False(cores.IsFolded);
            Assert.DoesNotContain(other, pc.Of(Amd).Groups);

            // One of the cores goes: another group, and still open.
            pc.Dashboard.HideReading(pc.Tile, pc.Of(Amd), cores.Readings[5]);
            Assert.NotSame(cores, Assert.Single(pc.Of(Amd).Groups));
            Assert.Equal(95, pc.Of(Amd).Groups[0].Readings.Count);
            Assert.False(pc.Of(Amd).Groups[0].IsFolded);
        });
    });

    [Fact]
    public void BeforeTheFirstSensors_ItSaysWhatItWaitsFor() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Store.ShowSettling(true);
        pc.Find([.. IntelPc().Select(r => r with { Device = r.Device + "x", Value = null })]);
        Assert.Empty(pc.Keys);
        Assert.NotEmpty(pc.Devices.EmptyText);
        Assert.NotEqual("No device has a reading.", pc.Devices.EmptyText);
        pc.Find(IntelPc());
        Assert.NotEmpty(pc.Keys);
        Assert.Equal("", pc.Devices.EmptyText);
    });

    /// <summary>A menu stays open while the sensor list is made anew, and with it all tiles.</summary>
    [Fact]
    public void AMenuOfATileThatWasReplaced_ChangesTheOneThatIsShown() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var old = pc.Tile;
        var menu = DeviceCardMenu.Items(pc.Dashboard, old, pc.Of(Gpu), null);
        pc.Find(IntelPc());
        Assert.NotSame(old, pc.Tile);
        Choose(menu, "Move up");
        Assert.Equal(Gpu, pc.Keys[0]);
        Choose(menu, "Hide this device");
        Assert.DoesNotContain(Gpu, pc.Keys);
        Assert.Contains(Gpu, pc.Saved, StringComparison.Ordinal);

        pc.Dashboard.DeleteTileCommand.Execute(pc.Tile);
        var gone = pc.Saved;
        Choose(menu, "Move down"); // nothing left to change
        Choose(menu, "Hide this device");
        Assert.Equal(gone, pc.Saved);
    });

    [Fact]
    public void Colors_AreTheSameOnASecondTile() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Tile.Spec.OneColour = "#70baff";
        pc.Dashboard.DuplicateTileCommand.Execute(pc.Tile);
        pc.Dashboard.Tiles[1].Spec.OneColour = null;
        pc.Dashboard.DeviceDialogs = new((_, _, _) => false, (_, _) => true, (_, _) => { }, (_, _, _) => null);
        pc.Dashboard.ChooseReadingColoursCommand.Execute(null);
        Assert.All(pc.Dashboard.Tiles, t => Assert.Equal("#70baff", t.Spec.OneColour));
        Assert.All(pc.Dashboard.Tiles, t => Assert.Empty(t.Devices!.Legend));

        pc.Dashboard.Tiles[0].Spec.OneColour = "blue"; // a damaged file: each kind has its colour, and the legend says so
        pc.Dashboard.Tiles[0].Devices!.RefreshInks();
        Assert.NotEmpty(pc.Dashboard.Tiles[0].Devices!.Legend);
    });

    /// <summary>The tile is as high as its cards, so the wheel over it belongs to the page.</summary>
    [Fact]
    public void TheWheelOverACard_ScrollsThePage() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 500, view =>
        {
            var page = (ScrollViewer)view.FindName("Scroller");
            All<ReadingBox>(view)[0].RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            view.UpdateLayout();
            Assert.True(page.VerticalOffset > 0);
        });
    });

    /// <summary>Until a card is moved they stand where they fit best; then in the user's order.</summary>
    [Fact]
    public void Columns_AreEven_UntilACardIsMoved() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(AmdPc());
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var panel = Assert.Single(All<CardColumnsPanel>(view));
            Assert.False(panel.IsOrdered);
            var before = panel.ActualHeight;
            pc.Dashboard.MoveCard(pc.Tile, pc.Keys[1], 1);
            WpfApp.Settle();
            Assert.True(panel.IsOrdered);
            Assert.True(before <= panel.ActualHeight);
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
        DeviceCardReading Memory() => pc.Of(Radeon).Groups.SelectMany(g => g.Readings).Single(r => r.Label == "Memory used");
        var used = pc.Store.SensorsById[Memory().Id];
        Assert.Equal((SensorKind.Load, 50f, SensorKind.SmallData), (Memory().Sensor.Kind, Memory().Sensor.Value, used.Kind));
        Assert.Contains(used, pc.Devices.Shown); // the status line and the reset know this one
        Assert.DoesNotContain(pc.Devices.Legend, l => l.Name.StartsWith("Data", StringComparison.Ordinal));
        Assert.Equal(used.History.Count, Memory().Sensor.History.Count);
        Assert.Equal((80d, 90d), (Memory().Sensor.Rule!.WarningAbove, Memory().Sensor.Rule!.CriticalAbove));

        // Later readings, and earlier ones the service sends afterwards.
        var first = used.History.FirstTime;
        used.History.Backfill([first - 2000, first - 1000], [4000f, null]);
        pc.Change(used.Id, 13600);
        Assert.Equal((85f, ValueLevel.Warning), (Memory().Sensor.Value, Memory().Sensor.Level));
        List<float> seen = [];
        Memory().Sensor.History.ForEach((_, v) => seen.Add(v));
        Assert.Equal((25f, true, 85f), (seen[0], float.IsNaN(seen[1]), seen[^1]));

        var opened = new List<SensorItem>();
        pc.Dashboard.DeviceDialogs = new((_, _, _) => false, (_, _) => false, (s, _) => opened.Add(s), (_, _, _) => null);
        pc.Dashboard.ShowReading(pc.Tile, Memory());
        Assert.Same(used, Assert.Single(opened));
        pc.Change(used.Id, null);
        Assert.Null(Memory().Sensor.Value);
    });

    [Theory]
    [InlineData("AMD Radeon RX 9070 XT", null)]
    [InlineData("AMD Radeon 890M", 512f)] // a part of the RAM, nearly always full
    public void WithoutATotal_TheMemoryStaysInMB(string name, float? total) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(RadeonWithMemory(400, total, name));
        ReadingStates.Attach(pc.Store);
        pc.Find(RadeonWithMemory(400, total, name));
        Assert.Contains(pc.Of(Radeon).Groups.SelectMany(g => g.Readings), r => r.Label == "Memory used" && r.Sensor.Kind == SensorKind.SmallData && r.Sensor.Value == 400);
    });

    [Fact]
    public void TheShareOfTheMemory_FollowsItsSource() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(RadeonWithMemory(8000, 16000));
        ReadingStates.Attach(pc.Store);
        pc.Find(RadeonWithMemory(8000, 16000));
        pc.Read();
        pc.Read();
        SensorItem Share() => pc.Of(Radeon).Groups.SelectMany(g => g.Readings).Single(r => r.Label == "Memory used").Sensor;
        var used = pc.Devices.Shown.Single(s => s.Kind == SensorKind.SmallData);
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
        Assert.Equal(1, pc.Devices.ShareCount);
        pc.Dashboard.SetCardHidden(pc.Tile, pc.Of(Radeon).Card, hidden: true);
        Assert.Equal(0, pc.Devices.ShareCount);
    });
}
