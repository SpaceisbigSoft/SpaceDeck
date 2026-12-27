using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.Tests;

/// <summary>Whole stories on the owner's kind of PC: start, late cooler, drags, undo, restart. Run alone with -trait "Story=devices".</summary>
public sealed partial class DevicesTileTests
{
    private const string OldCoolerHours = Cooler + "/timespan/running-time";
    private const string MemoryClock = Gpu + "/clock/gpu-memory";
    private const string SecondDrive = "lhm:/nvme/1";

    /// <summary>The owner's PC with a few readings that no card shows by itself.</summary>
    private static Reading[] OwnerPc(bool cooler = true, bool drive = true, bool secondDrive = false) =>
    [
        .. IntelPc(drive).Where(r => cooler || r.Device != Cooler),
        .. Card(Gpu, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, (SensorKind.Clock, "GPU Memory", 7000)),
        .. cooler ? Card(Cooler, "Lian Li GA II LCD", HardwareKind.Cooler, (SensorKind.TimeSpan, "Running time", 5000)) : [],
        .. secondDrive ? Card(SecondDrive, "WD Black SN850X", HardwareKind.Storage, (SensorKind.Temperature, "Temperature", 38), (SensorKind.Load, "Used Space", 12)) : [],
    ];

    /// <summary>As 47dc525 wrote it: one tile for everything, two readings hidden, one added, a heading, colors.</summary>
    private const string OldFile = """
        {
          "version": 1, "id": "owner1", "name": "Devices", "order": 0,
          "tiles": [ {
            "id": "all1", "type": "Devices", "col": 0, "row": 0, "colSpan": 12, "rowSpan": 16, "sensors": [],
            "hiddenRows": [ "lhm:/gpu-nvidia/0/temperature/gpu-hot-spot", "lhm:/lpc/nct6687d/0/voltage/+5v" ],
            "rows": [ "lhm:/gpu-nvidia/0/clock/gpu-memory"MORE_ROWS ],
            "labels": { "lhm:/gpu-nvidia/0": "My card", "lianli:/LianLi/0": "Water" },
            "kindColours": { "Temperature": "#ff0000" }
          } ]
        }
        """;

    /// <summary>The app on a PC, which can be started again with the same files.</summary>
    private sealed class Machine : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private CollectorClient? _client;
        private FanProfileService? _fans;
        private Reading[] _readings = [];
        private int _version;
        private string? _shown;
        private long _time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        private long _nowMs = Environment.TickCount64;

        /// <param name="file">A saved dashboard; null = "All devices" made now.</param>
        public Machine(string? file, params Reading[] readings)
        {
            AppSettings.UseDirectory(_folder);
            if (file is not null)
            {
                new DashboardRepository(Dashes).Save(DashboardRepository.Deserialize(file)!);
            }

            Start(readings);
            if (file is null)
            {
                Dashboards.AddStarter(DefaultDashboard.CreateStarter(DashboardStarter.AllDevices, Store.Sensors).Document);
                Dashboards.IsEditing = false;
                _shown = Dashboard.Id;
            }
        }

        private string Dashes => Path.Combine(_folder, "dashboards");

        public SensorStore Store { get; private set; } = null!;

        public DashboardViewModel Dashboards { get; private set; } = null!;

        public DashboardDocumentViewModel Dashboard => Dashboards.Selected!;

        public string Saved => DashboardRepository.Serialize(new DashboardRepository(Dashes).LoadAll().Single(d => d.Id == Dashboard.Id));

        /// <summary>Started again, with the first half minute over.</summary>
        public void Start(params Reading[] readings)
        {
            Boot(readings);
            Settled();
        }

        public void Boot(params Reading[] readings)
        {
            Dashboards?.SaveNudges();
            _fans?.Dispose();
            _client?.Dispose();
            var settings = new AppSettings();
            _client = new CollectorClient("SpaceDeck.App.Tests.None");
            var names = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, names);
            _fans = new FanProfileService(settings);
            Dashboards = new DashboardViewModel(Store, _fans, new DashboardRepository(Dashes), new DialogService(Store, settings, _fans), settings, new SensorLinker(names, settings)) { ClockMs = () => _nowMs };
            Dashboards.Selected = Dashboards.Dashboards.FirstOrDefault(d => d.Id == _shown) ?? Dashboards.Selected;
            _version = 0;
            Find(readings);
        }

        public void Settled()
        {
            Store.ShowSettling(false);
            Read();
            AMinuteLater();
        }

        public void AMinuteLater()
        {
            _nowMs += 61_000;
            foreach (var tile in Dashboards.Dashboards.SelectMany(d => d.Tiles).Select(t => t.Devices).OfType<DevicesTile>())
            {
                tile.ClockMs = () => _nowMs;
            }

            Read();
        }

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

        public TileViewModel Tile(string key) => Assert.Single(Dashboard.Tiles, t => t.Spec.Hardware == key && t.Spec.Only is null);

        public string[] LabelsOf(string key) => Labels(Tile(key).Devices!);

        public IReadOnlyList<string?> Keys => [.. Dashboard.Tiles.Where(t => t.Devices is not null).Select(t => t.Spec.Hardware)];

        /// <summary>Every reading that is seen, with the tile's heading.</summary>
        public IReadOnlyList<string> Seen => [.. Dashboard.Tiles.SelectMany(t => t.Devices!.Entries.Where(e => e.Sensor is not null).Select(e => e.Id))];

        /// <summary>What the user sees: places, headings, readings in their order with their sizes.</summary>
        public string Picture => string.Join('\n', Dashboard.Tiles.OrderBy(t => t.Row).ThenBy(t => t.Col).ThenBy(t => t.Id, StringComparer.Ordinal).Select(t => $"{t.Cells} {Content(t)}"));

        /// <summary>The same without the places.</summary>
        public string Contents => string.Join('\n', Dashboard.Tiles.Select(Content).Order(StringComparer.Ordinal));

        private static string Content(TileViewModel t) => $"{t.Devices!.Title}: {string.Join(", ", t.Devices.Entries.Select(e => $"{e.Label} {e.Item.Size}"))} {t.Devices.StateText}";

        public void AssertNoOverlap()
        {
            foreach (var a in Dashboard.Tiles)
            {
                Assert.DoesNotContain(Dashboard.Tiles, b => a != b && a.Cells.Overlaps(b.Cells));
            }
        }

        public void Undo() => Dashboards.UndoCommand.Execute(null);

        public void Redo() => Dashboards.RedoCommand.Execute(null);

        /// <summary>"Add tile…" with its real window: the device chosen, Done.</summary>
        public void AddDevice(string? key)
        {
            Exception? error = null;
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<TileEditorWindow>().FirstOrDefault() is not { } window)
                {
                    return;
                }

                timer.Stop();
                try
                {
                    var editor = (TileEditorViewModel)window.DataContext;
                    editor.Widget = editor.Widgets.First(w => w.Type == WidgetType.Devices);
                    if (key is not null)
                    {
                        editor.Device = editor.Devices.First(d => d.Value == key);
                    }

                    editor.SaveCommand.Execute(null);
                }
                catch (Exception ex)
                {
                    error = ex;
                    window.Close();
                }
            };
            timer.Start();
            Dashboard.AddTileCommand.Execute(null);
            Assert.Null(error);
        }

        /// <summary>"Choose rows…" with these ticks changed, through the window's own model.</summary>
        public void ChooseRows(TileViewModel tile, Action<ChooseReadingsViewModel> change)
        {
            Dashboard.DeviceDialogs = NoDialogs with
            {
                ChooseReadings = (card, all, spec) =>
                {
                    using var model = new ChooseReadingsViewModel(Store, card, all, spec);
                    change(model);
                    model.ApplyTo(spec);
                    return true;
                },
            };
            Dashboard.ChooseReadings(tile);
        }

        public void Tick(TileViewModel tile, string id, bool shown) => ChooseRows(tile, m => m.Groups.SelectMany(g => g.Rows).Single(r => r.Id == id).IsShown = shown);

        public void Dispose()
        {
            _fans?.Dispose();
            _client?.Dispose();
            AppSettings.UseDirectory(_previous);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    /// <summary>The dashboard page while its layout is edited, with a pointer.</summary>
    private sealed class Hand(Machine pc, DashboardCanvas canvas)
    {
        public DashboardCanvas Canvas => canvas;

        public DashboardGridPanel Grid => All<DashboardGridPanel>(canvas)[0];

        public ReadingHandle Handle(TileViewModel tile, string id)
        {
            WpfApp.Settle();
            canvas.UpdateLayout();
            return canvas.HandlesOf(tile)!.HandleOf(id) ?? throw new InvalidOperationException($"No handle for {id} on {tile.Title}: {string.Join(", ", Labels(tile.Devices!))}");
        }

        public Point On(ReadingHandle handle, double x = 0.5, double y = 0.5) => handle.TranslatePoint(new Point(handle.ActualWidth * x, handle.ActualHeight * y), Grid);

        public Point Free(int col, int row) => new((col * Grid.ColumnPitch) + 5, (row * DashboardGridPanel.RowPitch) + 5);

        public int Bottom => pc.Dashboard.Tiles.Max(t => t.Cells.Bottom);

        public void Hold(TileViewModel tile, string id, Point to, bool onGrip = false)
        {
            var handle = Handle(tile, id);
            var from = On(handle, onGrip ? 1 : 0.5, onGrip ? 1 : 0.5);
            Assert.True(canvas.PressReading(handle, from, onGrip));
            canvas.DragReadingTo(from + ((to - from) / 2));
            canvas.DragReadingTo(to);
        }

        public void Drop()
        {
            canvas.DropReading();
            WpfApp.Settle();
            canvas.UpdateLayout();
        }

        public void Drag(TileViewModel tile, string id, Point to, bool onGrip = false)
        {
            Hold(tile, id, to, onGrip);
            Drop();
        }

        /// <summary>In front of another reading: its left or upper edge.</summary>
        public void DragBefore(TileViewModel tile, string id, TileViewModel target, string beforeId) => Drag(tile, id, On(Handle(target, beforeId), 0.1, 0.1));

        public Border DropPlace => (Border)canvas.FindName("DropPlace");
    }

    private static void EditLayout(Machine pc, Action<Hand> story, double width = 1090, double height = 900, double scale = 1)
    {
        pc.Dashboards.IsEditing = true;
        WpfApp.Show(() =>
        {
            var canvas = new DashboardCanvas { DataContext = pc.Dashboard };
            canvas.SetContentSize(false, scale);
            return canvas;
        }, width, height, view => story(new Hand(pc, (DashboardCanvas)view)));
        pc.Dashboards.IsEditing = false;
        WpfApp.Settle();
    }

    // ── 1. The saved dashboard of the first version. ──

    [Fact, Trait("Story", "devices")]
    public void Story1_TheOldDashboard_WithACoolerThatComesLate_ThroughRestarts() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(OldFile.Replace("MORE_ROWS", "", StringComparison.Ordinal), OwnerPc());
        var straight = pc.Contents;
        var picture = pc.Picture;
        Assert.Equal([Cpu, Gpu, DeviceCards.BoardKey, Cooler, DeviceCards.MemoryKey, Drive], pc.Keys);
        Assert.Equal(("My card", "Water"), (pc.Tile(Gpu).Devices!.Title, pc.Tile(Cooler).Devices!.Title));
        Assert.DoesNotContain(Gpu + "/temperature/gpu-hot-spot", pc.Seen);
        Assert.DoesNotContain(Chip + "/voltage/+5v", pc.Seen);
        Assert.Single(pc.Seen, id => id == MemoryClock);
        Assert.Equal(pc.Seen.Count, pc.Seen.Distinct().Count());
        Assert.All(pc.Dashboard.Tiles, t => Assert.Equal("#ff0000", t.Spec.KindColours!["Temperature"]));
        pc.AssertNoOverlap();

        using var late = new Machine(OldFile.Replace("MORE_ROWS", "", StringComparison.Ordinal));
        late.Boot(OwnerPc(cooler: false));
        late.AMinuteLater();
        Assert.Equal([null], late.Keys); // the first half minute
        late.Find(OwnerPc());
        late.Settled();
        Assert.Equal(straight, late.Contents);

        pc.Start(OwnerPc());
        Assert.Equal(picture, pc.Picture);
        var saved = pc.Saved;

        pc.Start(OwnerPc(cooler: false));
        Assert.Equal(6, pc.Keys.Count);
        Assert.Equal(("Water", "Not found"), (pc.Tile(Cooler).Devices!.Title, pc.Tile(Cooler).Devices!.StateText));
        pc.Find(OwnerPc());
        pc.AMinuteLater();
        Assert.Equal(picture, pc.Picture);
        Assert.Equal(saved, pc.Saved);
    });

    /// <summary>The cooler isn't there in the first half minute after the update (its service hangs), and comes with a later start.</summary>
    [Fact(Skip = "fault: heading and hidden readings of a device that is away when the old tile is replaced are lost"), Trait("Story", "devices")]
    public void Story1_ACoolerMissingAtTheChange_KeepsItsHeadingAndHiddenReadings() => WpfApp.Run(true, () =>
    {
        var file = OldFile.Replace("MORE_ROWS", "", StringComparison.Ordinal).Replace("lhm:/lpc/nct6687d/0/voltage/+5v", "lianli:/LianLi/0/fan/lian-li-ga-ii-lcd-pump-rpm", StringComparison.Ordinal);
        using var pc = new Machine(file, OwnerPc(cooler: false));
        Assert.Equal(5, pc.Keys.Count);
        pc.Start(OwnerPc());
        Assert.Contains(Cooler, pc.Keys);
        Assert.Equal("Water", pc.Tile(Cooler).Devices!.Title);
        Assert.DoesNotContain(Cooler + "/fan/lian-li-ga-ii-lcd-pump-rpm", pc.Seen);
    });

    [Fact(Skip = "fault: an added reading of a device that is away is given to every tile, and shows on all of them when the device is back"), Trait("Story", "devices")]
    public void Story1_AnAddedReadingOfAMissingCooler_ComesOnce() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(OldFile.Replace("MORE_ROWS", $", \"{OldCoolerHours}\"", StringComparison.Ordinal), OwnerPc(cooler: false));
        pc.Start(OwnerPc());
        var on = pc.Dashboard.Tiles.Where(t => t.Devices!.Entries.Any(e => e.Id == OldCoolerHours)).Select(t => t.Title).ToList();
        Assert.True(on.Count == 1 && on[0] == pc.Tile(Cooler).Title, "The cooler's reading is on: " + string.Join(", ", on));
    });

    /// <summary>A step from before the cooler came is undone while the layout is edited: nothing the user did concerns the cooler.</summary>
    [Fact(Skip = "fault: undo of a step from before a device came takes its tile away until editing ends"), Trait("Story", "devices")]
    public void Story1_UndoOfAnEarlierStep_KeepsTheTileThatCameMeanwhile() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc(cooler: false));
        pc.Dashboard.MoveItem(pc.Tile(Cpu), Cpu + "/load/cpu-total", null);
        pc.Find(OwnerPc());
        pc.AMinuteLater();
        Assert.Contains(Cooler, pc.Keys);
        pc.Dashboards.IsEditing = true;
        pc.Undo();
        pc.AMinuteLater();
        Assert.Contains(Cooler, pc.Keys);
    });

    // ── 2. Dragging, undo, redo, restart. ──

    [Fact, Trait("Story", "devices")]
    public void Story2_LoadGoesRound_AndACardIsEmptied_UndoRedoRestart() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        const string load = Cpu + "/load/cpu-total";
        var (start, contents, startSaved, count) = (pc.Picture, pc.Contents, pc.Saved, pc.Seen.Order().ToList());
        var steps = pc.Dashboards.UndoText;
        EditLayout(pc, h =>
        {
            var next = pc.Tile(Cpu).Devices!.Entries.SkipWhile(e => e.Id != load).Skip(1).First().Id;
            h.DragBefore(pc.Tile(Cpu), load, pc.Tile(Gpu), Gpu + "/power/gpu-package");
            Assert.Equal(count, pc.Seen.Order());
            pc.AssertNoOverlap();
            h.Drag(pc.Tile(Gpu), load, h.Free(5, h.Bottom + 1));
            var own = Assert.Single(pc.Dashboard.Tiles, t => t.Spec.Only is not null);
            Assert.Equal(load, Assert.Single(own.Devices!.Entries).Id);
            h.DragBefore(own, load, pc.Tile(Cpu), next);
            Assert.Equal(contents, pc.Contents);
            foreach (var id in pc.Tile(Gpu).Devices!.Entries.Select(e => e.Id).ToList())
            {
                h.DragBefore(pc.Tile(Gpu), id, pc.Tile(Cpu), load);
                Assert.Equal(count, pc.Seen.Order());
                pc.AssertNoOverlap();
            }

            Assert.DoesNotContain(Gpu, pc.Keys);
            var (end, endSaved) = (pc.Picture, pc.Saved);
            var undone = 0;
            while (pc.Dashboards.UndoText != steps && undone++ < 50)
            {
                pc.Undo();
            }

            Assert.Equal(3 + 5, undone);
            Assert.Equal((start, startSaved), (pc.Picture, pc.Saved));
            for (var i = 0; i < undone; i++)
            {
                pc.Redo();
            }

            Assert.Equal((end, endSaved), (pc.Picture, pc.Saved));
        });
        var last = pc.Picture;
        pc.Start(OwnerPc());
        Assert.Equal(last, pc.Picture);
        pc.Start(OwnerPc(cooler: false));
        pc.Find(OwnerPc());
        pc.AMinuteLater();
        Assert.Equal(last, pc.Picture);
        Assert.DoesNotContain(Gpu, pc.Keys);
    });

    /// <summary>There and back again leaves the dashboard as it was, also the places.</summary>
    [Fact, Trait("Story", "devices")]
    public void Story2_ThereAndBack_TheTilesLieAsBefore() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        const string temperature = Drive + "/temperature/temperature";
        var start = pc.Picture;
        EditLayout(pc, h =>
        {
            h.DragBefore(pc.Tile(Drive), temperature, pc.Tile(Gpu), Gpu + "/power/gpu-package");
            h.DragBefore(pc.Tile(Gpu), temperature, pc.Tile(Drive), Drive + "/load/used-space");
        });
        Assert.Equal(start, pc.Picture);
    });

    /// <summary>A reading on its own tile, whose sensor is away for a while: the tile says so.</summary>
    [Fact(Skip = "fault: a tile with one reading is empty, without a word, while its sensor is away"), Trait("Story", "devices")]
    public void Story2_AnOwnTileWhoseSensorIsGone_SaysSo() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        const string spot = Gpu + "/temperature/gpu-hot-spot";
        var made = pc.Dashboard.SeparateReading(pc.Tile(Gpu), spot, 0, 40)!;
        var title = made.Devices!.Title;
        pc.Find([.. OwnerPc().Where(r => r.Id != spot)]);
        pc.AMinuteLater();
        var now = pc.Dashboard.Tiles.Single(t => t.Spec.Only is not null).Devices!;
        Assert.Empty(now.Entries);
        Assert.NotEqual("", now.StateText);
        Assert.Equal(title, now.Title);
    });

    /// <summary>A reading that lives on another device's card is switched off there, and wanted again.</summary>
    [Theory(Skip = "fault: a reading of another device that is switched off on a card isn't offered there any more, also after Standard selection"), Trait("Story", "devices")]
    [InlineData(false)]
    [InlineData(true)]
    public void Story2_AReadingFromAnotherDevice_IsStillOffered_AfterItWasHidden(bool standard) => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        const string load = Cpu + "/load/cpu-total";
        pc.Dashboard.MoveReadingTo(pc.Tile(Cpu), load, pc.Tile(Gpu), null);
        if (standard)
        {
            pc.ChooseRows(pc.Tile(Gpu), m => m.SelectStandardCommand.Execute(null)); // only the other rows were meant
        }
        else
        {
            pc.Tick(pc.Tile(Gpu), load, false);
        }

        var offered = false;
        pc.ChooseRows(pc.Tile(Gpu), m => offered = m.Groups.SelectMany(g => g.Rows).Any(r => r.Id == load));
        Assert.True(offered || pc.Seen.Contains(load), "Load is on no card, and the card it was on doesn't offer it any more.");
    });

    // ── 3. Sizes and order. ──

    [Fact, Trait("Story", "devices")]
    public void Story3_SizesAndOrder_SurviveHidingAndASensorThatIsAway() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        const string spot = Gpu + "/temperature/gpu-hot-spot", load = Gpu + "/load/gpu-core", power = Gpu + "/power/gpu-package";
        EditLayout(pc, h =>
        {
            var corner = h.On(h.Handle(pc.Tile(Gpu), spot), 1, 1);
            h.Drag(pc.Tile(Gpu), spot, corner + new Vector(300, 80), onGrip: true);
            corner = h.On(h.Handle(pc.Tile(Gpu), load), 1, 1);
            h.Drag(pc.Tile(Gpu), load, corner + new Vector(-120, 0), onGrip: true);
            h.DragBefore(pc.Tile(Gpu), power, pc.Tile(Gpu), pc.Tile(Gpu).Devices!.Entries[0].Id);
        });
        Assert.Equal("12x2", pc.Tile(Gpu).Spec.ReadingSizes![spot]);
        Assert.True(pc.Tile(Gpu).Spec.ReadingSizes!.ContainsKey(load));
        var picture = pc.Picture;
        pc.Tick(pc.Tile(Gpu), spot, false);
        pc.Tick(pc.Tile(Gpu), spot, true);
        Assert.Equal(picture, pc.Picture);

        pc.Find([.. OwnerPc().Where(r => r.Id != spot)]);
        pc.AMinuteLater();
        Assert.DoesNotContain(spot, pc.Seen);
        pc.Tick(pc.Tile(Gpu), power, false);
        pc.Tick(pc.Tile(Gpu), power, true);
        pc.Find(OwnerPc());
        pc.AMinuteLater();
        Assert.Equal(picture.Split('\n').Select(Tail).Order(), pc.Picture.Split('\n').Select(Tail).Order());
        pc.Start(OwnerPc());
        Assert.Equal(picture.Split('\n').Select(Tail).Order(), pc.Picture.Split('\n').Select(Tail).Order());

        static string Tail(string line) => line[(line.IndexOf('}', StringComparison.Ordinal) + 1)..];
    });

    /// <summary>A reading made large and automatic again: the tiles below go back up.</summary>
    [Fact(Skip = "fault: tiles that gave way to a larger reading stay down when it is automatic again"), Trait("Story", "devices")]
    public void Story3_LargerAndBack_LeavesNoHole() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        const string load = Cpu + "/load/cpu-total", spot = Gpu + "/temperature/gpu-hot-spot";
        var picture = pc.Picture;
        foreach (var (key, id) in new[] { (Cpu, load), (Gpu, spot) })
        {
            pc.Dashboard.SetReadingSize(pc.Tile(key), id, new CardSize(12, 2));
            pc.Dashboard.SetReadingSize(pc.Tile(key), id, null);
        }

        Assert.Equal(picture, pc.Picture);
    });

    /// <summary>The user put a reading first; while it is hidden he moves others there and back. It comes back first.</summary>
    [Fact(Skip = "fault: the place of a hidden or missing reading is forgotten when the others are in the standard order"), Trait("Story", "devices")]
    public void Story3_AHiddenReadingsPlace_IsKept_WhenTheRestIsInStandardOrder() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        const string power = Gpu + "/power/gpu-package", load = Gpu + "/load/gpu-core";
        var first = pc.Tile(Gpu).Devices!.Entries[0].Id;
        var afterLoad = pc.Tile(Gpu).Devices!.Entries.Select(e => e.Id).Where(id => id != power).SkipWhile(id => id != load).Skip(1).FirstOrDefault();
        pc.Dashboard.MoveItem(pc.Tile(Gpu), power, first);
        pc.Tick(pc.Tile(Gpu), power, false);
        pc.Dashboard.MoveItem(pc.Tile(Gpu), load, first);
        pc.Dashboard.MoveItem(pc.Tile(Gpu), load, afterLoad);
        pc.Tick(pc.Tile(Gpu), power, true);
        Assert.Equal(power, pc.Tile(Gpu).Devices!.Entries[0].Id);
    });

    // ── 4. Removing, new hardware, adding, two tiles of one device. ──

    [Fact, Trait("Story", "devices")]
    public void Story4_RemoveRestartNewDriveAddAgainDuplicate() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        Choose(DeviceCardMenu.Items(pc.Dashboard, pc.Tile(Gpu), null), "Remove tile");
        pc.Start(OwnerPc());
        Assert.DoesNotContain(Gpu, pc.Keys);
        var before = pc.Picture.Split('\n');
        pc.Start(OwnerPc(secondDrive: true));
        Assert.Equal([Cpu, DeviceCards.BoardKey, Cooler, DeviceCards.MemoryKey, Drive, SecondDrive], pc.Keys);
        Assert.Empty(before.Except(pc.Picture.Split('\n')));
        pc.AssertNoOverlap();

        pc.AddDevice(null); // starts with the first one that has no tile
        Assert.Equal(Gpu, pc.Keys[^1]);
        Assert.Contains("add", pc.Dashboards.UndoText, StringComparison.Ordinal);
        pc.AssertNoOverlap();

        const string spot = Gpu + "/temperature/gpu-hot-spot";
        pc.Dashboard.DuplicateTileCommand.Execute(pc.Tile(Gpu));
        var (one, two) = (pc.Dashboard.Tiles[^2], pc.Dashboard.Tiles[^1]);
        EditLayout(pc, h =>
        {
            h.DragBefore(one, spot, two, two.Devices!.Entries[0].Id);
            Assert.DoesNotContain(spot, one.Devices!.Entries.Select(e => e.Id));
            Assert.Equal(spot, Assert.Single(two.Devices!.Entries, e => e.Id == spot).Id);
            Assert.Equal(spot, two.Devices.Entries[0].Id);
            h.DragBefore(two, spot, one, one.Devices.Entries[0].Id);
            Assert.Equal(spot, one.Devices.Entries[0].Id);
            Assert.DoesNotContain(spot, two.Devices.Entries.Select(e => e.Id));
            pc.AssertNoOverlap();
        });
        var picture = pc.Picture;
        pc.Start(OwnerPc(secondDrive: true));
        Assert.Equal(picture, pc.Picture);
    });

    /// <summary>Windows numbers the drives anew when one is put in: the old one is now number 1.</summary>
    [Fact(Skip = "fault: a device's tile goes by the id alone: another drive with that number gets its heading and choices"), Trait("Story", "devices")]
    public void Story4_ANewDriveThatTakesTheOldOnesNumber_DoesntTakeItsTile() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        pc.Dashboard.DeviceDialogs = NoDialogs with { Prompt = (_, _, _) => "Games (Samsung)" };
        pc.Dashboard.RenameCard(pc.Tile(Drive));
        pc.Start([.. OwnerPc(drive: false),
            .. Card(Drive, "WD Black SN850X", HardwareKind.Storage, (SensorKind.Temperature, "Temperature", 38), (SensorKind.Load, "Used Space", 12)),
            .. Card(SecondDrive, "Samsung SSD 980 1TB", HardwareKind.Storage, (SensorKind.Temperature, "Temperature", 44), (SensorKind.Load, "Used Space", 61))]);
        var games = pc.Dashboard.Tiles.Single(t => t.Devices!.Title == "Games (Samsung)").Devices!;
        Assert.Equal("Samsung SSD 980 1TB", games.Card!.Name);
    });

    // ── 5. Narrow, large, scrolled. ──

    /// <summary>The pointer is over what it drags, the drop lands where the pointer is, and a new tile where the frame was.</summary>
    [Theory, Trait("Story", "devices")]
    [InlineData(1090, 1, 0)]
    [InlineData(960, 1, 0)]
    [InlineData(960, 1, 300)]
    [InlineData(960, 1.5, 0)]
    [InlineData(1440, 1.5, 350)]
    public void Story5_TheDropLandsWhereThePointerIs(double width, double scale, double scrolled) => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        EditLayout(pc, h =>
        {
            var scroller = (ScrollViewer)h.Canvas.FindName("Scroller");
            scroller.ScrollToVerticalOffset(scrolled);
            WpfApp.Settle();
            h.Canvas.UpdateLayout();

            // Every place where a handle can be seen on the page belongs to it.
            var seen = 0;
            foreach (var tile in pc.Dashboard.Tiles)
            {
                var view = h.Canvas.HandlesOf(tile)!.Viewport;
                foreach (var handle in All<ReadingHandle>(h.Canvas.HandlesOf(tile)!))
                {
                    var middle = handle.TranslatePoint(new Point(handle.ActualWidth / 2, handle.ActualHeight / 2), h.Canvas);
                    var onPage = middle.Y > scroller.TranslatePoint(default, h.Canvas).Y + 5 && middle.Y < scroller.TranslatePoint(new Point(0, scroller.ActualHeight), h.Canvas).Y - 5 && middle.X < h.Canvas.ActualWidth - 20;
                    if (onPage && view.Contains(handle.TranslatePoint(new Point(handle.ActualWidth / 2, handle.ActualHeight / 2), h.Canvas.HandlesOf(tile)!)))
                    {
                        Assert.Same(handle, h.Canvas.InputHitTest(middle));
                        seen++;
                    }
                }
            }

            Assert.True(seen > 3, $"{seen} seen");
            const string load = Cpu + "/load/cpu-total", spot = Gpu + "/temperature/gpu-hot-spot";
            h.DragBefore(pc.Tile(Cpu), load, pc.Tile(Gpu), spot);
            var gpu = pc.Tile(Gpu).Devices!.Entries.Select(e => e.Id).ToList();
            Assert.Equal(gpu.IndexOf(spot) - 1, gpu.IndexOf(load));

            var to = h.Free(6, h.Bottom + 1);
            h.Hold(pc.Tile(Gpu), load, to);
            h.Canvas.UpdateLayout();
            var place = h.DropPlace;
            Assert.Equal(Visibility.Visible, place.Visibility);
            var shown = new Rect(place.TranslatePoint(default, h.Grid), place.RenderSize);
            h.Drop();
            var made = pc.Dashboard.Tiles.Single(t => t.Spec.Only is not null);
            var bounds = h.Grid.CellBounds(made.Cells);
            Assert.True(bounds.Contains(to), $"{to} isn't in {bounds}");
            Assert.True(Rect.Inflate(bounds, 7, 7).Contains(shown) && Rect.Inflate(shown, 1, 1).Contains(bounds), $"frame {shown}, tile {bounds}");
        }, width, 700, scale);
    });

    /// <summary>While editing nobody sees less of a card than before: what is cut off could neither be dragged nor dropped on.</summary>
    [Theory, Trait("Story", "devices")]
    [InlineData(1090, 1)]
    [InlineData(960, 1, Skip = "fault: while editing in a narrow window cards are cut off, and the wheel doesn't scroll them")]
    [InlineData(768, 1, Skip = "fault: while editing in a narrow window cards are cut off, and the wheel doesn't scroll them")]
    [InlineData(1440, 1.5)]
    public void Story5_InANarrowWindow_EveryReadingCanBeReached(double width, double scale) => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        EditLayout(pc, h =>
        {
            var cut = new List<string>();
            foreach (var card in All<DevicesView>(h.Canvas))
            {
                var tile = (TileViewModel)card.DataContext;
                if (card.Scroller.ScrollableHeight < 1)
                {
                    continue;
                }

                // The mouse is on a handle: does its wheel scroll the card?
                var handle = All<ReadingHandle>(h.Canvas.HandlesOf(tile)!)[0];
                handle.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
                handle.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
                WpfApp.Settle();
                if (card.Scroller.VerticalOffset < 1)
                {
                    var view = h.Canvas.HandlesOf(tile)!.Viewport;
                    var hidden = All<ReadingHandle>(h.Canvas.HandlesOf(tile)!).Where(x => x.Place.Top >= view.Bottom).Select(x => x.Entry.Label).ToList();
                    cut.Add($"{tile.Title}: {card.Scroller.ScrollableHeight:0} px, {hidden.Count} not to be seen");
                }
            }

            Assert.True(cut.Count == 0, string.Join("; ", cut));
        }, width, 700, scale);
    });

    /// <summary>The dashboard is open in its own window too, larger and not to be edited: it follows, and isn't in the way.</summary>
    [Fact, Trait("Story", "devices")]
    public void Story5_WithItsOwnWindowOpen_TheDropIsTheSameThere() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, OwnerPc());
        var window = new DashboardWindow(new DashboardWindowState { HasPosition = true, Width = 1500, Height = 800 }, () => { }, pc.Dashboard, () => [pc.Dashboard], pc.Store);
        Place(window);
        window.Show();
        WpfApp.Settle();
        try
        {
            EditLayout(pc, h =>
            {
                Assert.Empty(All<ReadingHandle>(window));
                const string load = Cpu + "/load/cpu-total";
                h.DragBefore(pc.Tile(Cpu), load, pc.Tile(Gpu), Gpu + "/temperature/gpu-hot-spot");
                h.Drag(pc.Tile(Gpu), load, h.Free(6, h.Bottom + 1));
                WpfApp.Settle();
                window.UpdateLayout();
                Assert.Equal(pc.Seen.Count, All<ReadingBox>(window).Count);
                Assert.Equal(pc.Dashboard.Tiles.Count, All<DevicesView>(window).Count);
            });
        }
        finally
        {
            window.Close();
        }
    });

    // ── 6. Very many cores. ──

    private const string BigCpu = "lhm:/amdcpu/0";

    private static Reading[] ManyCores() =>
    [
        .. Card(BigCpu, "AMD Ryzen Threadripper 7980X", HardwareKind.Cpu, (SensorKind.Temperature, "Core (Tctl/Tdie)", 50), (SensorKind.Load, "CPU Total", 5), (SensorKind.Power, "Package", 90)),
        .. Enumerable.Range(1, 64).Select(i => new Reading(BigCpu, "AMD Ryzen Threadripper 7980X", HardwareKind.Cpu, SensorKind.Clock, $"Core #{i}", 4000 + i)),
        .. Card(Ram, "Generic Memory", HardwareKind.Memory, (SensorKind.Load, "Memory", 54)),
    ];

    private static string Core(int number) => $"{BigCpu}/clock/core-#{number}";

    [Fact, Trait("Story", "devices")]
    public void Story6_ACoreGoesOut_IsResized_AndTheRestIsClosed() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, ManyCores());
        var tile = pc.Tile(BigCpu);
        Assert.Equal(4, tile.Devices!.Entries.Count); // three and the heading
        EditLayout(pc, h =>
        {
            Choose(DeviceCardMenu.Items(pc.Dashboard, tile, null), "Show 64 cores");
            Assert.Equal(68, tile.Devices!.Entries.Count);
            h.DragBefore(tile, Core(5), tile, BigCpu + "/load/cpu-total");
            var corner = h.On(h.Handle(tile, Core(5)), 1, 1);
            h.Drag(tile, Core(5), corner + new Vector(400, 200), onGrip: true);
            Assert.Equal("12x2", tile.Spec.ReadingSizes![Core(5)]);
            h.Drag(tile, Core(1), h.On(h.Handle(pc.Tile(DeviceCards.MemoryKey), Ram + "/load/memory"), 0.5, 0.1));
            Choose(DeviceCardMenu.Items(pc.Dashboard, tile, null), "Hide cores");
            Assert.Equal(5, tile.Devices.Entries.Count);
            Assert.Contains(Core(5), tile.Devices.Entries.Select(e => e.Id));
            Assert.Contains(Core(1), pc.Tile(DeviceCards.MemoryKey).Devices!.Entries.Select(e => e.Id));
            pc.AssertNoOverlap();
        });
        var picture = pc.Picture;
        pc.Start(ManyCores());
        Assert.Equal(picture, pc.Picture);
    });

    /// <summary>To drag a core out one has to see it.</summary>
    [Fact(Skip = "fault: cores opened while editing are cut off by the tile, and the wheel doesn't scroll them"), Trait("Story", "devices")]
    public void Story6_OpenedCores_CanBeReachedWhileEditing() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, ManyCores());
        var tile = pc.Tile(BigCpu);
        EditLayout(pc, h =>
        {
            Choose(DeviceCardMenu.Items(pc.Dashboard, tile, null), "Show 64 cores");
            var last = h.Handle(tile, Core(64));
            var handles = h.Canvas.HandlesOf(tile)!;
            last.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -1200) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            last.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -1200) { RoutedEvent = UIElement.MouseWheelEvent });
            WpfApp.Settle();
            var hidden = All<ReadingHandle>(handles).Count(x => x.Place.Top >= handles.Viewport.Bottom);
            Assert.True(hidden == 0, $"{hidden} of 64 cores are cut off and can't be scrolled to with the wheel");
        });
    });

    /// <summary>The heading of the closed cores is dragged to the top.</summary>
    [Fact(Skip = "fault: moving the heading of closed cores opens all of them, and the button doesn't close them"), Trait("Story", "devices")]
    public void Story6_TheClosedHeadingMoves_AndTheCoresStayClosed() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, ManyCores());
        var tile = pc.Tile(BigCpu);
        EditLayout(pc, h => h.DragBefore(tile, "#cores", tile, tile.Devices!.Entries[0].Id));
        Assert.Equal("#cores", tile.Devices!.Entries[0].Id);
        Assert.True(tile.Devices.Entries.Count == 4, $"{tile.Devices.Entries.Count} entries after the move, 4 before");
    });

    /// <summary>A reading is dropped between two open cores, and the cores are closed again.</summary>
    [Fact(Skip = "fault: cores behind a reading dropped among them can't be closed any more"), Trait("Story", "devices")]
    public void Story6_AReadingBetweenTheCores_DoesntKeepTheOthersOpen() => WpfApp.Run(true, () =>
    {
        using var pc = new Machine(null, ManyCores());
        var tile = pc.Tile(BigCpu);
        EditLayout(pc, h =>
        {
            tile.Devices!.Fold("#cores");
            pc.Dashboard.MoveItem(tile, BigCpu + "/load/cpu-total", Core(11));
            tile.Devices.Fold("#cores");
        });
        Assert.True(tile.Devices!.Entries.Count == 4, $"{tile.Devices.Entries.Count} entries after “Hide cores”, 4 expected");
    });
}
