using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>The ready-made dashboards with the views that draw them, over a whole PC: nothing scrolls, and every row can be hidden and chosen.</summary>
public sealed class StarterFitTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Card = "lhm:/gpu-nvidia/0";
    private const string Ram = "lhm:/ram";
    private const string Board = "lhm:/lpc/nct6687d/0";
    private const string Cooler = "lianli:/LianLi/0";

    /// <summary>24 cores, a card, two sticks, a liquid cooler, four driven fans beside an empty header, five rails and the battery.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

        public Pc()
        {
            AppSettings.UseDirectory(_folder);
            Store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
            ReadingStates.Attach(Store);
            (string Hardware, string Name, SensorKind Kind, float Value, double? Nominal)[] sensors =
            [
                (Cpu, "CPU Package", SensorKind.Temperature, 30, null), (Cpu, "CPU Total", SensorKind.Load, 6, null), (Cpu, "CPU Package", SensorKind.Power, 7, null),
                .. Enumerable.Range(1, 8).SelectMany(n => Core($"P-Core #{n}")), .. Enumerable.Range(1, 16).SelectMany(n => Core($"E-Core #{n}")),
                (Card, "GPU Core", SensorKind.Temperature, 45, null), (Card, "GPU Hot Spot", SensorKind.Temperature, 66, null), (Card, "GPU Core", SensorKind.Load, 51, null),
                (Card, "GPU Memory Total", SensorKind.SmallData, 8192, null), (Card, "GPU Memory Used", SensorKind.SmallData, 7270, null), (Card, "GPU Package", SensorKind.Power, 95, null),
                (Card, "GPU Fan", SensorKind.Fan, 858, null), (Card, "GPU Core", SensorKind.Clock, 1155, null), (Card, "GPU Memory", SensorKind.Clock, 9502, null),
                (Ram, "Memory Used", SensorKind.Data, 33.5f, null), (Ram, "Memory Available", SensorKind.Data, 14.2f, null),
                ("lhm:/memory/dimm/1", "DIMM #1", SensorKind.Temperature, 37, null), ("lhm:/memory/dimm/3", "DIMM #3", SensorKind.Temperature, 37, null),
                (Cooler, "Coolant", SensorKind.Temperature, 26, null), (Cooler, "Pump", SensorKind.Fan, 2127, null),
                .. new[] { 1, 2, 3, 5, 6 }.SelectMany(n => new (string, string, SensorKind, float, double?)[]
                {
                    (Board, $"System Fan #{n}", SensorKind.Fan, n == 1 ? 0 : 900, null), (Board, $"System Fan #{n}", SensorKind.Control, 60, null),
                }),
                (Board, "+12V", SensorKind.Voltage, 12.264f, 12), (Board, "+5V", SensorKind.Voltage, 5.01f, 5), (Board, "AVCC3", SensorKind.Voltage, 3.388f, 3.3), (Board, "VSB", SensorKind.Voltage, 3.332f, 3.3),
                (Board, "AVSB", SensorKind.Voltage, 3.332f, 3.3), (Board, "CMOS Battery", SensorKind.Voltage, 3.152f, 3), (Board, "Vcore", SensorKind.Voltage, 1.068f, null),
            ];
            Store.ApplyCatalog(new SensorCatalog(1,
                [
                    new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo(Card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
                    new HardwareInfo(Ram, "Total Memory", HardwareKind.Memory, null, "lhm"), new HardwareInfo("lhm:/memory/dimm/1", "Memory module 1", HardwareKind.Memory, null, "lhm"),
                    new HardwareInfo("lhm:/memory/dimm/3", "Memory module 3", HardwareKind.Memory, null, "lhm"), new HardwareInfo(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm"),
                    new HardwareInfo(Cooler, "Lian Li Liquid Cooler", HardwareKind.Cooler, null, "lianli"),
                ],
                [.. sensors.Select(s => new SensorInfo(Id(s.Hardware, s.Name, s.Kind), s.Hardware, s.Name, s.Kind, "", "lhm", s.Nominal))]));
            Store.ShowSettling(false);
            foreach (var (hardware, name, kind, value, _) in sensors)
            {
                Set(hardware, name, kind, value);
            }

            static IEnumerable<(string, string, SensorKind, float, double?)> Core(string name) => [(Cpu, name, SensorKind.Temperature, 27, null), (Cpu, name, SensorKind.Clock, 5677, null)];
        }

        public SensorStore Store { get; }

        public void Set(string hardware, string name, SensorKind kind, float value) =>
            Store.SensorsById[Id(hardware, name, kind)].Update(value, value, value, DateTimeOffset.Now.ToUnixTimeMilliseconds());

        private static string Id(string hardware, string name, SensorKind kind) => $"{hardware}/{kind}/{name}";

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

    /// <summary>PartHeight's numbers against the real views.</summary>
    [Theory]
    [InlineData(DashboardStarter.ByPart, null, "MonochromeDark")]
    [InlineData(DashboardStarter.ByPart, null, "Nord")] // cards
    [InlineData(DashboardStarter.Headroom, null, "MonochromeDark")]
    [InlineData(DashboardStarter.QuietRuler, null, "MonochromeDark")]
    [InlineData(DashboardStarter.WideScreen, null, "MonochromeDark")]
    [InlineData(DashboardStarter.WideScreen, null, "Nord")]
    [InlineData(DashboardStarter.WideScreen, DashboardStyles.Headroom, "MonochromeDark")]
    [InlineData(DashboardStarter.WideScreen, DashboardStyles.QuietRuler, "MonochromeDark")]
    [InlineData(DashboardStarter.TallScreen, null, "MonochromeDark")]
    [InlineData(DashboardStarter.TallScreen, DashboardStyles.Headroom, "MonochromeDark")]
    [InlineData(DashboardStarter.TallScreen, DashboardStyles.QuietRuler, "MonochromeDark")]
    public void NothingScrolls_InAFreshDashboard(DashboardStarter starter, string? style, string skin) => WpfApp.Run(true, () =>
    {
        SkinManager.Apply(skin, newLook: true);
        using var pc = new Pc();
        var document = DefaultDashboard.CreateStarter(starter, pc.Store.Sensors, style).Document;
        var tiles = document.Tiles.Where(t => t.Type == WidgetType.Section).Select(t => Tile(pc, t, document.Style)).ToList();
        Show(tiles, shown =>
        {
            var scrolling = Descendants<ScrollViewer>(shown).Where(s => s.ScrollableHeight > 0)
                .Select(s => $"{((s.DataContext as TileViewModel) ?? TileOf(s))?.Spec.Section}: {s.ScrollableHeight:0.#} px").ToList();
            Assert.Empty(scrolling);
        });
    });

    [Theory]
    [InlineData(null)]
    [InlineData(DashboardStyles.Headroom)]
    [InlineData(DashboardStyles.QuietRuler)]
    public void ARightClick_FindsTheRow_InEveryStyle(string? style) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        TileSpec Section(string section, params string[] rows) => new()
        {
            Type = WidgetType.Section, Section = section, Layout = SectionLayouts.Part, ColSpan = 6, RowSpan = 12, Rows = rows.Length == 0 ? null : [.. rows],
        };
        List<TileViewModel> tiles = [Tile(pc, Section("cooling"), style), Tile(pc, Section("cpu", "core_clock", "core_temp"), style)];
        Show(tiles, shown =>
        {
            pc.Set(Board, "System Fan #1", SensorKind.Fan, 700); // it wasn't there when the tile was made
            tiles[0].Section!.Part.CheckHeaders();
            WpfApp.Settle();
            shown.UpdateLayout();
            Assert.Equal(("cooling", "System Fan #1"), Found("System Fan #1"));
            Assert.Equal(("cooling", "Pump"), Found("Pump"));
            Assert.Equal(("cpu", "E-cores"), Found(style is null ? "E-cores" : "E16"));

            (string?, string?) Found(string text)
            {
                var (tile, row) = SectionRowMenu.Find(Descendants<TextBlock>(shown).First(t => t.Text == text));
                return (tile?.Spec.Section, row?.Key);
            }
        });
    });

    [Fact]
    public void TheHeight_FollowsTheStyle() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var spec = new TileSpec { Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part, ColSpan = 6 };
        var plan = Sections.Plan(spec, pc.Store.Sensors);
        Assert.Equal((7, 10), (Sections.FitRowSpan(plan, spec), Sections.FitRowSpan(plan, spec, DashboardStyles.QuietRuler)));
        spec.HiddenRows = ["E-cores"];
        Assert.True(Sections.FitRowSpan(Sections.Plan(spec, pc.Store.Sensors), spec, DashboardStyles.QuietRuler) < 10);
    });

    [Fact]
    public void ChooseRows_KnowsRenamedCores_AndFansThatComeLater() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var cpu = new TileSpec
        {
            Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part, ColSpan = 6, Labels = new(StringComparer.Ordinal) { ["P-cores"] = "Fast ones" },
        };
        var model = new ChooseRowsViewModel(pc.Store, cpu, "CPU");
        Assert.Equal(["Temperature", "Load", "Power", "P-cores", "E-cores", "Vcore"], model.Rows.Select(r => r.Automatic));
        Assert.Equal("Fast ones", model.Rows[3].Name);
        Assert.False(model.IsChanged);
        model.Rows[3].HasPeak = false;
        Assert.DoesNotContain("P-cores", model.Result().PeakRows!);
        Assert.Contains("E-cores", model.Result().PeakRows!);

        // The empty header has no line here, but a bar and a peak once something turns there.
        var cooling = new TileSpec { Type = WidgetType.Section, Section = "cooling", Layout = SectionLayouts.Part, ColSpan = 4 };
        var fans = new ChooseRowsViewModel(pc.Store, cooling, "Cooling");
        Assert.DoesNotContain(fans.Rows, r => r.Automatic == "System Fan #1");
        var pump = fans.Rows.First(r => r.Automatic == "Pump");
        (pump.IsBar, pump.HasPeak) = (false, false);
        var saved = fans.Result();
        Assert.All(new[] { saved.BarRows!, saved.BarNumberRows!, saved.PeakRows! }, rows => Assert.Contains("System Fan #1", rows));

        // It turns while the window is open: that changes nothing in the tile's choices.
        (pump.IsBar, pump.HasPeak) = (true, true);
        pc.Set(Board, "System Fan #1", SensorKind.Fan, 700);
        Assert.Null(fans.Result().RowOrder);
        Assert.False(fans.IsChanged);
    });

    private static TileViewModel Tile(Pc pc, TileSpec spec, string? style)
    {
        spec.ShownStyle = style;
        return new(spec, pc.Store, null!) { DashboardStyle = style };
    }

    private static void Show(List<TileViewModel> tiles, Action<FrameworkElement> look)
    {
        var canvas = new DashboardCanvas();
        var errors = WpfApp.Show(() =>
        {
            var panel = new StackPanel { Resources = canvas.Resources };
            foreach (var tile in tiles)
            {
                panel.Children.Add(new ContentPresenter
                {
                    Content = tile,
                    ContentTemplate = new TileTemplateSelector().SelectTemplate(tile, canvas),
                    Width = (tile.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx,
                    Height = PartHeight.PixelsOf(tile.RowSpan),
                });
            }

            return panel;
        }, 1100, 5000, shown =>
        {
            shown.UpdateLayout();
            look(shown);
        });
        BindingErrors.AssertNone(errors.Where(e => !e.Contains("DashboardCanvas", StringComparison.Ordinal))); // the buttons ask the dashboard around them
        tiles.ForEach(t => t.Dispose());
    }

    private static TileViewModel? TileOf(DependencyObject element)
    {
        for (var at = VisualTreeHelper.GetParent(element); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is FrameworkElement { DataContext: TileViewModel tile })
            {
                return tile;
            }
        }

        return null;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var inner in Descendants<T>(child))
            {
                yield return inner;
            }
        }
    }
}
