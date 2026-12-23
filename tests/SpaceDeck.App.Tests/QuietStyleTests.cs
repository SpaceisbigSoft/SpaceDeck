using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Tests;

/// <summary>The Quiet Ruler style: how a group is sorted, what its readings say, and that its templates load and bind.</summary>
public sealed class QuietStyleTests : IDisposable
{
    private const string Cpu = "lhm:/amdcpu/0";
    private const string Card = "lhm:/gpu-amd/0";
    private const string Board = "lhm:/lpc/it8689e/0";
    private const string Package = Cpu + "/temperature/0";
    private const string Core = Cpu + "/temperature/1";
    private const string CoreClock = Cpu + "/clock/1";
    private const string Used = Card + "/smalldata/0";
    private const string Total = Card + "/smalldata/1";
    private const string CardClock = Card + "/clock/0";
    private const string CardFan = Card + "/fan/0";
    private const string Fan1 = Board + "/fan/0";
    private const string Fan2 = Board + "/fan/1";
    private const string Pump = Board + "/fan/2";
    private const string Duty = Board + "/control/0";
    private const string Rail = Board + "/voltage/0";
    private const string Vcore = Board + "/voltage/1";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;

    public QuietStyleTests()
    {
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        ReadingStates.Attach(_store);
        static SensorInfo S(string id, string hardware, string name, SensorKind kind, double? nominal = null) => new(id, hardware, name, kind, "", "lhm", nominal);
        _store.ApplyCatalog(new SensorCatalog(1,
            [
                new HardwareInfo(Cpu, "AMD Ryzen 5 7600", HardwareKind.Cpu, null, "lhm"),
                new HardwareInfo(Card, "AMD Radeon RX 7800 XT", HardwareKind.Gpu, null, "lhm"),
                new HardwareInfo(Board, "ITE IT8689E", HardwareKind.SuperIo, null, "lhm"),
            ],
            [
                S(Package, Cpu, "Core (Tctl/Tdie)", SensorKind.Temperature), S(Core, Cpu, "Core #1", SensorKind.Temperature), S(CoreClock, Cpu, "Core #1", SensorKind.Clock),
                S(Used, Card, "GPU Memory Used", SensorKind.SmallData), S(Total, Card, "GPU Memory Total", SensorKind.SmallData),
                S(CardClock, Card, "GPU Core", SensorKind.Clock), S(CardFan, Card, "GPU Fan", SensorKind.Fan),
                S(Fan1, Board, "System Fan #1", SensorKind.Fan), S(Fan2, Board, "System Fan #2", SensorKind.Fan), S(Pump, Board, "Pump Fan #1", SensorKind.Fan),
                S(Duty, Board, "System Fan #1", SensorKind.Control), S(Rail, Board, "+12V", SensorKind.Voltage, 12), S(Vcore, Board, "Vcore", SensorKind.Voltage),
            ]));
        _store.ShowSettling(false);
        for (var second = 1; second <= 60; second++)
        {
            foreach (var (id, value) in new[]
            {
                (Package, 60f), (Core, 58), (CoreClock, 5200), (Used, 4096), (Total, 8192), (CardClock, 2100), (CardFan, 900), (Fan1, 800), (Fan2, 700), (Pump, 2400), (Duty, 45), (Rail, 12.1f), (Vcore, 1.1f),
            })
            {
                Read(id, value, second);
            }
        }

        Sensor(Package).Rule = new AlertRule { SensorId = Package, WarningAbove = 85, CriticalAbove = 95 };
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

    private SensorItem Sensor(string id) => _store.SensorsById[id];

    private void Read(string id, float value, int second, float? min = null, float? max = null) => Sensor(id).Update(value, min ?? value, max ?? value, second * 1000L);

    private QuietReading Reading(string id, string? label = null) => new(label ?? Sensor(id).Name, label ?? Sensor(id).Name, new ReadingBar(Sensor(id), null, _store.Display), null);

    private PartRow Row(string id) => new(Sensor(id).Name, Sensor(id).Name, new ReadingBar(Sensor(id), null, _store.Display), ShowsBar: true, ShowsNumber: true, ShowsPeak: true);

    private TileViewModel Tile(WidgetType type, int columns, int rows, params string[] sensors) =>
        new(new TileSpec { Type = type, ColSpan = columns, RowSpan = rows, Sensors = [.. sensors] }, _store, null!) { DashboardStyle = DashboardStyles.QuietRuler };

    private QuietPart Part(TileViewModel tile, string[] big, string[] rows, params PartCore[] cores) =>
        new(tile, "Part", "Device", "", [.. big.Select(Row)], [.. rows.Select(Row)], cores.Length == 0 ? [] : [new PartCoreGroup { Title = "Cores", Cores = cores }]);

    private PartCore OneCore(int number) => new()
    {
        Number = $"{number}", ShortName = $"{number}", Temperature = new ReadingBar(Sensor(Core), null, _store.Display), Clock = new ReadingBar(Sensor(CoreClock), null, _store.Display),
    };

    private TileViewModel SectionTile(string? layout, int columns = 6) =>
        new(new TileSpec { Type = WidgetType.Section, Section = "cpu", Layout = layout, ColSpan = columns, RowSpan = 9 }, _store, null!) { DashboardStyle = DashboardStyles.QuietRuler };

    [Fact]
    public void AReadingWithALimit_HasABarWithItsMarks()
    {
        Read(Package, 60, 61, 40, 90);
        var reading = Reading(Package);
        Assert.Equal((true, false), (reading.HasBar, reading.HasRange));
        Assert.Equal(("warns 85", "85", "95", "0", "100"), (reading.WarningText, reading.ShortWarningText, reading.CriticalText, reading.StartText, reading.EndText));
        Assert.Equal((0.85, 0.95, 0.4, 0.9), (Math.Round(reading.WarningMark, 6), Math.Round(reading.CriticalMark, 6), Math.Round(reading.Low, 6), Math.Round(reading.High, 6)));
        Assert.Equal(("low 40 · peak 90", "60°", ""), (reading.Extremes, reading.ShortText, reading.Words));
    }

    [Fact]
    public void OnlyACriticalLimit_IsTheCriticalMark()
    {
        Sensor(Package).Rule = new AlertRule { SensorId = Package, CriticalAbove = 95 };
        var reading = Reading(Package);
        Assert.True(double.IsNaN(reading.WarningMark));
        Assert.Equal((0.95, "", "95"), (Math.Round(reading.CriticalMark, 6), reading.WarningText, reading.CriticalText));
    }

    [Fact]
    public void WithoutALimitOrAnEnd_TheRangeSeenIsShown()
    {
        Sensor(Package).Rule = null;
        Read(Package, 60, 61, 50, 70);
        var temperature = Reading(Package);
        Assert.Equal((false, true, 0.5, "50", "70", "range seen, no limit"), (temperature.HasBar, temperature.HasRange, temperature.Position, temperature.StartText, temperature.EndText, temperature.RangeText));
        Assert.Equal("peak 70° · no limit set", temperature.Note);

        // The same place for a reading that never moved, and a limit set later gives it its bar.
        Assert.Equal(0.5, Reading(Vcore).Position);
        Sensor(Package).Rule = new AlertRule { SensorId = Package, WarningAbove = 80 };
        Assert.True(temperature is { HasBar: true, HasRange: false, WarningText: "warns 80" });
    }

    [Fact]
    public void MemoryInUse_IsAPercentageAndAnAmount()
    {
        Read(Used, 7168, 61);
        var reading = Reading(Used);
        Assert.True(reading.IsMemory);
        Assert.Equal(("88", " %"), (reading.Number, reading.Unit));
        Assert.Matches("^7[.,]0 of 8 GB$", reading.Amount);
        Assert.Equal(("8 GB", "warns 80 %", "90 %"), (reading.EndText, reading.WarningText, reading.CriticalText));
        Assert.StartsWith("Warning since ", reading.Words, StringComparison.Ordinal); // it was within its limit before
        Assert.Equal((true, ""), (reading.HasMark, reading.Extremes));
    }

    [Fact]
    public void ALostReading_IsADashWithWords_NeverTheLastNumber()
    {
        var reading = Reading(Package);
        var fan = Reading(Fan1);
        Sensor(Package).Blank();
        Assert.Equal(("—", "–", "No reading"), (reading.Number, reading.ShortText, reading.ShortWords));
        Assert.StartsWith("No reading since ", reading.Note, StringComparison.Ordinal);
        Assert.True(double.IsNaN(reading.Position));

        Read(Duty, 0, 61);
        Read(Fan1, 0, 61);
        Assert.Equal(("0", "Stopped", false), (fan.Number, fan.ShortWords, fan.HasMark));
    }

    [Fact]
    public void AGroup_IsSortedByWhatItsReadingsAre()
    {
        using var tile = SectionTile(SectionLayouts.Part);
        var card = Part(tile, [Package], [Used, CardFan, CardClock]);
        Assert.Equal([Used], card.Wide.Select(r => r.Bar.Sensor.Id));
        Assert.Equal([Package, CardFan], card.Boxes.Select(r => r.Bar.Sensor.Id)); // one fan is a box
        Assert.Equal([CardClock], card.Foot.Select(r => r.Bar.Sensor.Id)); // the odd one out without a scale

        var cooling = Part(tile, [], [Package, Pump, Fan1, Fan2]);
        Assert.Equal([Package, Pump], cooling.Boxes.Select(r => r.Bar.Sensor.Id));
        Assert.Equal([Fan1, Fan2], cooling.Fans.Select(r => r.Bar.Sensor.Id));

        var voltages = Part(tile, [], [Rail]);
        Assert.Equal("All within limits", voltages.Note);
        Sensor(Rail).Blank();
        Assert.StartsWith("No reading", voltages.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void ACorePastItsLimit_IsNamedInTheHeading()
    {
        using var tile = SectionTile(SectionLayouts.Part);
        var part = Part(tile, [Package], [Vcore], [.. Enumerable.Range(1, 6).Select(OneCore)]);
        Assert.Equal((3, "6 cores", ""), (part.CoreColumns.Count, part.Note, part.Badge));
        Read(Core, 96, 61);
        Assert.Equal((BarState.Critical, "CORE 1 CRITICAL", "96°"), (part.State, part.Badge, part.CoreGroups[0][0].Now));
        Assert.Equal(BarState.Critical, part.CoreGroups[0][0].State);
        Sensor(Core).Blank();
        Assert.Equal(("–", BarState.Normal), (part.CoreGroups[0][0].Now, part.State));
    }

    [Fact]
    public void TheForm_FollowsTheLayoutAndTheWidth()
    {
        using var sidebar = SectionTile(null, 3);
        using var narrow = SectionTile(SectionLayouts.Part, 4);
        using var wide = SectionTile(SectionLayouts.Part, 6);
        Assert.Equal([QuietForm.Sidebar, QuietForm.Column, QuietForm.Group], new[] { sidebar, narrow, wide }.Select(t => Part(t, [Package], []).Form));
    }

    /// <summary>A wrong path, or a missing resource only shows when the template is used.</summary>
    [Theory]
    [InlineData("MonochromeDark")]
    [InlineData("Monochrome")]
    public void EveryTile_LoadsWithoutBindingErrors(string skin) => WpfApp.Run(true, () =>
    {
        SkinManager.Apply(skin, newLook: true);
        Read(Used, 7800, 61);
        Read(Core, 96, 61);
        Sensor(Fan2).Blank();
        TileViewModel Screen(int columns, int rows, string sensor) =>
            new(new TileSpec { Type = WidgetType.BigNumber, ColSpan = columns, RowSpan = rows, Sensors = [sensor] }, _store, null!, fillNumbers: true) { DashboardStyle = DashboardStyles.QuietRuler };

        TileViewModel[] tiles =
        [
            Tile(WidgetType.BigNumber, 3, 4, Package), Tile(WidgetType.BigNumber, 2, 3, Vcore), Tile(WidgetType.BigNumber, 3, 2, Used), Tile(WidgetType.BigNumber, 3, 3, Fan2), Tile(WidgetType.BigNumber, 3, 4, "gone"),
            Tile(WidgetType.Bar, 3, 2, Package), Tile(WidgetType.Sparkline, 3, 4, Package), Tile(WidgetType.Gauge, 3, 5, Package), Tile(WidgetType.Gauge, 2, 4, Vcore),
            Tile(WidgetType.Chart, 5, 6, Package, Core), Tile(WidgetType.CoreMap, 6, 5), Tile(WidgetType.Fans, 4, 5, Fan1, Fan2, Pump), Tile(WidgetType.List, 4, 5, Package, "gone", Vcore),
            Tile(WidgetType.Rails, 4, 4, Rail, Vcore), Tile(WidgetType.Clock, 3, 3), Tile(WidgetType.Uptime, 3, 3), Tile(WidgetType.Text, 6, 3, Package), Tile(WidgetType.Throughput, 4, 5), Tile(WidgetType.Label, 4, 2),
            Tile(WidgetType.ClosestToLimit, 7, 2), Tile(WidgetType.ActiveWarnings, 5, 2),
            Screen(6, 5, Package), Screen(3, 2, Vcore), Screen(3, 3, Fan1), Screen(6, 2, Package), Screen(6, 2, Fan2), Screen(6, 5, "gone"),
            SectionTile(null, 3), SectionTile(SectionLayouts.Part),
        ];
        var canvas = new DashboardCanvas();
        var errors = WpfApp.Show(() => Host(canvas, tiles.Select(tile =>
        {
            var template = Assert.IsType<DataTemplate>(canvas.TryFindResource("Quiet." + TileTemplateSelector.KeyOf(tile)));
            Assert.Same(template, new TileTemplateSelector().SelectTemplate(tile, canvas));
            return (FrameworkElement)new ContentPresenter { Content = tile, ContentTemplate = template, Width = WidthOf(tile), Height = (tile.RowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx };
        })), 1100, 6000, shown =>
        {
            Assert.All(Descendants<QuietTile>(shown), t => Assert.NotNull(t.Content));
            Assert.Contains(Descendants<QuietDial>(shown), d => d.ActualWidth > 0);

            // In a light skin too: the shared symbols and texts take the style's colours.
            var tile = Descendants<QuietTile>(shown).First();
            Assert.Same(canvas.TryFindResource("Quiet.Text"), tile.TryFindResource("Skin.Text"));
        });
        Assert.DoesNotContain(errors, e => !e.Contains("DashboardCanvas", StringComparison.Ordinal)); // they ask the dashboard around them
        foreach (var tile in tiles)
        {
            tile.Dispose();
        }
    });

    /// <summary>A whole group in each of its forms, with a warning, a stopped fan and a lost reading in it.</summary>
    [Theory]
    [InlineData(SectionLayouts.Part, 7)]
    [InlineData(SectionLayouts.Part, 6)]
    [InlineData(SectionLayouts.Part, 3)]
    [InlineData(null, 3)]
    public void AGroup_LoadsWithoutBindingErrors_AndNothingMovesWithAState(string? layout, int columns) => WpfApp.Run(true, () =>
    {
        using var tile = SectionTile(layout, columns);
        var part = Part(tile, [Package, Vcore], [Used, Pump, Fan1, Fan2, CardClock, Rail], [.. Enumerable.Range(1, 8).Select(OneCore)]);
        var canvas = new DashboardCanvas();
        var errors = WpfApp.Show(() => Host(canvas, [new ContentPresenter
        {
            Content = new QuietLook(tile, part), ContentTemplate = (DataTemplate)canvas.TryFindResource("Quiet.Part"), Width = WidthOf(tile),
        }]), 1100, 3000, shown =>
        {
            var bars = Descendants<QuietBar>(shown).ToList();
            Assert.NotEmpty(bars);
            var places = bars.Select(b => b.TransformToAncestor(shown).Transform(default)).ToList();
            var height = ((FrameworkElement)VisualTreeHelper.GetChild(shown, 0)).ActualHeight;

            Read(Used, 7800, 61);
            Read(Package, 97, 61, 60, 97);
            Read(Core, 96, 61, 58, 96);
            Read(Duty, 0, 61);
            Read(Fan1, 0, 61);
            Sensor(Fan2).Blank();
            shown.UpdateLayout();
            WpfApp.Settle();
            shown.UpdateLayout();
            Assert.Equal(BarState.Critical, part.State);
            Assert.Equal(places.Select(p => Math.Round(p.Y, 1)), bars.Select(b => Math.Round(b.TransformToAncestor(shown).Transform(default).Y, 1)));
            Assert.Equal(height, ((FrameworkElement)VisualTreeHelper.GetChild(shown, 0)).ActualHeight, 1);
            Assert.Contains(Descendants<StateMark>(shown), m => m.State is BarState.Critical && m.ActualWidth > 0);
        });
        Assert.DoesNotContain(errors, e => !e.Contains("DashboardCanvas", StringComparison.Ordinal));
    });

    [Fact]
    public void AGridOfWholeItems_SaysHowManyFit() => WpfApp.Run(true, () =>
    {
        var grid = new QuietGrid { MinItemWidth = 100, MaxColumns = 4, Gap = 10, RowGap = 10, OnlyWhole = true };
        for (var i = 0; i < 6; i++)
        {
            grid.Children.Add(new Border { Height = 40 });
        }

        WpfApp.Show(() => grid, 210, 95, _ =>
        {
            Assert.Equal(4, grid.Fits);
            Assert.True(grid.Children[4].TransformToAncestor(grid).Transform(default).X < 0); // not cut in half
        });
    });

    private static double WidthOf(TileViewModel tile) => (tile.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx;

    /// <summary>The canvas's own resources around some views, without its dashboard.</summary>
    private static StackPanel Host(DashboardCanvas canvas, IEnumerable<FrameworkElement> views)
    {
        var panel = new StackPanel { Resources = canvas.Resources };
        foreach (var view in views)
        {
            panel.Children.Add(view);
        }

        return panel;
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
