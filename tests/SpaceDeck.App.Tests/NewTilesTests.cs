using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Tests;

/// <summary>The new look's tiles: what they say, and that their templates load, fit and bind.</summary>
public sealed class NewTilesTests : IDisposable
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Board = "lhm:/lpc/nct6687d/0";
    private const string Package = Cpu + "/temperature/0";
    private const string Core = Cpu + "/temperature/1";
    private const string Power = Cpu + "/power/0";
    private const string Rail = Board + "/voltage/0";
    private const string Battery = Board + "/voltage/1";
    private const string Fan = Board + "/fan/0";
    private const string Duty = Board + "/control/0";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;

    public NewTilesTests()
    {
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        ReadingStates.Attach(_store); // the cores' limits
        _store.ApplyCatalog(new SensorCatalog(1,
            [
                new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
                new HardwareInfo(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm"),
            ],
            [
                new SensorInfo(Package, Cpu, "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo(Core, Cpu, "P-Core #1", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo(Power, Cpu, "CPU Package", SensorKind.Power, "W", "lhm", null),
                new SensorInfo(Rail, Board, "+12V", SensorKind.Voltage, "V", "lhm", 12),
                new SensorInfo(Battery, Board, "CMOS Battery", SensorKind.Voltage, "V", "lhm", 3),
                new SensorInfo(Fan, Board, "System Fan #1", SensorKind.Fan, "RPM", "lhm", null),
                new SensorInfo(Duty, Board, "System Fan #1", SensorKind.Control, "%", "lhm", null),
            ]));
        _store.ShowSettling(false);
        for (var second = 1; second <= 60; second++)
        {
            Read(Package, 69, second);
            Read(Core, 72, second);
            Read(Power, 95, second);
            Read(Rail, 12.1f, second);
            Read(Battery, 3.16f, second);
            Read(Fan, 1120, second);
            Read(Duty, 45, second);
        }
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

    private void Read(string id, float? value, int second) => _store.SensorsById[id].Update(value, value, value, second * 1000);

    private TileViewModel Tile(WidgetType type, int colSpan, int rowSpan, params string[] sensors) =>
        new(new TileSpec { Type = type, ColSpan = colSpan, RowSpan = rowSpan, Sensors = [.. sensors], Metric = "temperature" }, _store, null!);

    [Fact]
    public void ANumber_ShowsItsStateLimitAndPlace()
    {
        var sensor = _store.SensorsById[Package];
        sensor.Rule = new AlertRule { SensorId = Package, WarningAbove = 85, CriticalAbove = 95 };
        using var tile = Tile(WidgetType.BigNumber, 3, 4, Package);
        var bar = tile.Reading!.Bar;
        Assert.Equal((BarState.Normal, "", "69", " °C"), (bar.State, bar.StateText, bar.Number, bar.Unit));
        Assert.Equal((0.69, 0.85), (Math.Round(bar.Position, 4), Math.Round(bar.Mark, 4)));
        Assert.Equal([0.85, 0.95], bar.Marks.All.Select(m => Math.Round(m.At, 4)));
        const string Both = "warns at 85, critical from 95";
        Assert.Equal((Both, "limits 85 and 95", "warns at 85"), (bar.LimitText, bar.ShortLimitText, bar.FirstLimitText));

        Read(Package, 97, 61);
        Assert.Equal((BarState.Critical, "Critical", 0.85), (bar.State, bar.StateText, Math.Round(bar.Mark, 4)));
        Assert.Equal((Both, "limits 85 and 95", "warns at 85"), (bar.LimitText, bar.ShortLimitText, bar.FirstLimitText));
        Read(Package, 90, 62);
        Assert.Equal((Both, "limits 85 and 95", "warns at 85"), (bar.LimitText, bar.ShortLimitText, bar.FirstLimitText));
    }

    [Fact]
    public void AFanWithTwoLowLimits_HasTwoMarks()
    {
        _store.SensorsById[Fan].Rule = new AlertRule { SensorId = Fan, WarningBelow = 800, CriticalBelow = 600 };
        using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Bar, ColSpan = 3, RowSpan = 3, Sensors = [Fan], ScaleMin = 0, ScaleMax = 1000 }, _store, null!);
        var bar = tile.Reading!.Bar;
        Assert.Equal([new RulerMark(0.6, IsLow: true), new RulerMark(0.8, IsLow: true)], bar.Marks.All);
        Assert.Equal(("warns below 800, critical below 600", "below 800 and 600", "below 800 and 600"), (bar.LimitText, bar.ShortLimitText, bar.ScaleText));
        Assert.Equal((0.8, "warns below 800"), (bar.Mark, bar.MarkText)); // a graph's line
    }

    /// <summary>The highest seen passes the limit: the row's last column stays as it is.</summary>
    [Fact]
    public void ARowsLimit_StandsThere_BeforeALearnedScaleReachesIt() => WpfApp.Run(true, () =>
    {
        _store.SensorsById[Power].Rule = new AlertRule { SensorId = Power, WarningAbove = 150, CriticalAbove = 160 };
        try
        {
            foreach (var (highest, marks) in new[] { (100, 0), (172, 2) })
            {
                PowerScale.Initialize(new AppSettings { PowerMaxWatts = { [Power] = highest } });
                using var tile = Tile(WidgetType.Bar, 3, 3, Power);
                var bar = tile.Reading!.Bar;
                Assert.Equal((true, marks), (bar.HasRuler, bar.Marks.All.Count()));
                Assert.Equal(("limits 150 and 160", "150 and 160"), (bar.ScaleText, bar.ShortScaleText));
            }
        }
        finally
        {
            PowerScale.Initialize(new AppSettings()); // nothing learned, as before
        }
    });

    /// <summary>Between 100 px of scale texts: first a shorter form with both numbers, then one limit, which ends at its own mark.</summary>
    [Theory]
    [InlineData(200, 0)]
    [InlineData(120, 1)]
    [InlineData(80, 2)]
    [InlineData(50, 3)]
    public void WordsForTheLimits_GiveWayToShorterOnes(double width, int shown) => WpfApp.Run(true, () =>
        WpfApp.Show(() =>
        {
            var panel = new RulerLabels { Mark = 0.95 };
            foreach (var size in new double[] { 0, 0, 0, 150, 100, 60, 30 })
            {
                panel.Children.Add(new Border { Width = size, Height = 10 });
            }

            RulerLabels.SetEndsAt(panel.Children[6], 0.85);
            return panel;
        }, width, 40, view =>
        {
            var panel = (RulerLabels)view;
            var left = Enumerable.Range(3, 4).Select(i => panel.Children[i].TranslatePoint(default, panel).X).ToList();
            Assert.Equal(shown, Assert.Single(Enumerable.Range(0, 4), i => left[i] > -1000));
            if (shown == 3)
            {
                Assert.Equal((0.85 * panel.ActualWidth) - 3 - 30, left[3], 3);
            }
        }));

    /// <summary>The tick at the scale's end would close the gap of a limit that stands there.</summary>
    [Fact]
    public void AMarkAtTheVeryEnd_KeepsItsGap() => WpfApp.Run(true, () =>
    {
        var bar = new Ruler { Width = 100, Height = 20, Value = 1, Marks = RulerMarks.Of([new(0.8), new(1)]), State = BarState.Critical };
        bar.Measure(new Size(100, 20));
        bar.Arrange(new Rect(0, 0, 100, 20));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(100, 20, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(bar);
        var pixels = new byte[100 * 20 * 4];
        bitmap.CopyPixels(pixels, 400, 0);
        byte Alpha(int x) => pixels[(10 * 400) + (x * 4) + 3];
        Assert.Equal((255, 0, 255, 0), (Alpha(50), Alpha(79), Alpha(90), Alpha(99)));
    });

    /// <summary>Two marks on the bar, and the longest words that fit; a critical reading moves none of them.</summary>
    [Theory]
    [InlineData(400, "warns at 85, critical from 95")]
    [InlineData(165, "limits 85 and 95")]
    public void ABarWithTwoLimits_KeepsItsMarksAndWords(double width, string words) => WpfApp.Run(true, () =>
    {
        _store.SensorsById[Package].Rule = new AlertRule { SensorId = Package, WarningAbove = 85, CriticalAbove = 95 };
        using var tile = Tile(WidgetType.Bar, 3, 3, Package);
        var tiles = (ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/NewTiles.xaml", UriKind.Relative));
        var template = (DataTemplate)tiles["New.Tile.Bar"];
        BindingErrors.AssertNone(WpfApp.Show(() => new ContentPresenter { Content = tile, ContentTemplate = template }, width, 160, shown =>
        {
            List<(string Text, double Left, double Top)> Texts() =>
            [
                .. Within<RulerLabels>(shown).Single().Children.OfType<TextBlock>().Where(t => t is { IsVisible: true, ActualWidth: > 0 })
                    .Select(t => (t.Text, At: t.TransformToAncestor(shown).Transform(default))).Where(t => t.At.X > -1000).Select(t => (t.Text, t.At.X, t.At.Y)),
            ];
            var ruler = Within<Ruler>(shown).Single(r => r.IsVisible);
            Assert.Equal([0.85, 0.95], ruler.Marks.All.Select(m => Math.Round(m.At, 4)));
            var before = Texts();
            Assert.Equal(["0", "100", words], before.Select(t => t.Text));
            Read(Package, 97, 61);
            WpfApp.Settle();
            shown.UpdateLayout();
            Assert.Equal(BarState.Critical, ruler.State);
            Assert.Equal(before, Texts());
        }));
    });

    /// <summary>The hardware calls both "CPU Package"; a name the user gave is his.</summary>
    [Fact]
    public void AnAutomaticTitle_SaysWhichReadingItIs() => WpfApp.Run(true, () =>
    {
        string TitleOf(WidgetType type, string sensor)
        {
            using var tile = Tile(type, 3, 4, sensor);
            return tile.Title;
        }

        Assert.Equal("CPU package", TitleOf(WidgetType.BigNumber, Package));
        Assert.Equal("CPU power", TitleOf(WidgetType.Bar, Power));
        Assert.Equal("CPU power", TitleOf(WidgetType.Chart, Power));
        _store.Customizations.Set(Power, new SensorOverride { Name = "GPU Package" });
        Assert.Equal("GPU Package", TitleOf(WidgetType.BigNumber, Power));

        SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Equal("CPU Package", TitleOf(WidgetType.BigNumber, Package));
    });

    /// <summary>A tile says "Board pump" to leave room for the value; its tooltip has the full name. A name the user gave stays.</summary>
    [Fact]
    public void TheBoardPumpsTooltip_HasItsFullName() => WpfApp.Run(true, () =>
    {
        const string pump = Board + "/fan/pump";
        _store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm")],
            [new SensorInfo(pump, Board, "Pump Fan", SensorKind.Fan, "RPM", "lhm", null)]));
        (string, string) NamesOf(string? title)
        {
            using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Sparkline, Sensors = [pump], Title = title }, _store, null!);
            return (tile.Title, tile.FullTitle);
        }

        Assert.Equal(("Board pump", "Motherboard pump"), NamesOf(null));
        Assert.Equal(("Board pump", "Motherboard pump"), NamesOf("Motherboard pump"));
        Assert.Equal(("Loop", "Loop"), NamesOf("Loop"));
    });

    /// <summary>The status line has the buttons for the whole card, so its tiles have none, whether they still have other readings or not.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMissingCard_LeavesItsTilesQuiet(bool hasAnother) => WpfApp.Run(true, () =>
    {
        const string gone = "lhm:/gpu-nvidia/0/temperature/0";
        _store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo("lhm:/gpu-nvidia/0", "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")],
            [new SensorInfo(gone, "lhm:/gpu-nvidia/0", "GPU Core", SensorKind.Temperature, "°C", "lhm", null)]));
        List<HardwareInfo> hardware = [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")];
        List<SensorInfo> sensors = [new SensorInfo(Package, Cpu, "CPU Package", SensorKind.Temperature, "°C", "lhm", null)];
        if (hasAnother)
        {
            hardware.Add(new HardwareInfo("lhm:/gpu-amd/0", "AMD Radeon RX 7800 XT", HardwareKind.Gpu, null, "lhm"));
            sensors.Add(new SensorInfo("lhm:/gpu-amd/0/temperature/0", "lhm:/gpu-amd/0", "GPU Core", SensorKind.Temperature, "°C", "lhm", null));
        }

        _store.ApplyCatalog(new SensorCatalog(3, hardware, sensors));
        _store.ShowSettling(false);

        using var number = Tile(WidgetType.BigNumber, 3, 4, gone);
        using var all = Tile(WidgetType.List, 4, 4, gone);
        using var some = Tile(WidgetType.List, 4, 4, Package, gone);

        Assert.All([number, all], t => Assert.Equal((true, "RTX 3060 Ti", false, false), (t.IsQuiet, t.GoneCard?.ShortName, t.CanChooseDevice, t.CanReplace)));
        Assert.Equal(("Not found", "RTX 3060 Ti"), (number.StateWord, number.StateLine));
        AssertDrawnQuietly(number);
        Assert.Equal((false, null, false), (some.IsQuiet, some.GoneCard, some.NeedsRepair)); // it stays when the card's tiles are removed
        Assert.All([number, all, some], t => Assert.Equal(hasAnother, t.ReplaceableDevice is not null));
        Assert.Equal("GPU core", number.Title);

        using var fan = Tile(WidgetType.List, 4, 4, Package, "lhm:/lpc/other/fan/9");
        Assert.Equal((true, false), (fan.NeedsRepair, fan.RepairsDevice));
        using var fanAlone = Tile(WidgetType.BigNumber, 3, 4, "lhm:/lpc/other/fan/9");
        Assert.Equal((false, true), (fanAlone.IsQuiet, fanAlone.CanReplace)); // no card's: as before

        _store.ShowSettling(true); // it may only be late
        Assert.Equal((false, "Waiting"), (number.IsQuiet, number.StateWord));
        _store.ShowSettling(false);
        _store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "x", null, GpuEnabled: false);
        Assert.Equal((false, "Switched off"), (number.IsQuiet, number.StateWord));
    });

    /// <summary>A clock has no fixed top: any tile that shows one makes it learned, and shows it without waiting for another reading.</summary>
    [Theory]
    [InlineData(WidgetType.BigNumber)]
    [InlineData(WidgetType.Bar)]
    [InlineData(WidgetType.Gauge)]
    [InlineData(WidgetType.Chart)]
    public void AClockTile_LearnsItsScale(WidgetType type) => WpfApp.Run(true, () =>
    {
        var clock = $"{Cpu}/clock/{type}";
        _store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
            [new SensorInfo(clock, Cpu, "P-Core #1", SensorKind.Clock, "MHz", "lhm", null)]));
        Read(clock, 5400, 61);
        var settings = new AppSettings();
        BarPeakScale.Initialize(settings);
        Assert.False(BarLearning.IsWatched(clock));

        using var tile = Tile(type, 4, 4, clock);
        var bar = tile.Reading!.Bar;
        Assert.True(BarLearning.IsWatched(clock));
        Assert.True(double.IsNaN(bar.Position));

        HighestSeenScale.Store(settings, settings.BarPeaks, clock, 6000);
        Assert.Equal((0.9, 6000, true), (Math.Round(bar.Position, 4), bar.Maximum, bar.HasRuler));
    });

    /// <summary>A Vcore's bar runs from the lowest to the highest reading in both looks; a clock's still from 0.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AVcore_RunsFromItsLowestToItsHighest(bool newLook) => WpfApp.Run(newLook, () =>
    {
        const string vcore = Board + "/voltage/vcore", clock = Cpu + "/clock/range";
        _store.ApplyCatalog(new SensorCatalog(2,
            [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm")],
            [new SensorInfo(vcore, Board, "Vcore", SensorKind.Voltage, "V", "lhm", null), new SensorInfo(clock, Cpu, "P-Core #1", SensorKind.Clock, "MHz", "lhm", null)]));
        Read(vcore, 1.014f, 61);
        Read(clock, 2700, 61);
        var settings = new AppSettings();
        BarPeakScale.Initialize(settings);
        SectionValue Row(string id) => new(new TileReading(_store.SensorsById[id], new TileSpec { Type = WidgetType.Section }, _store.Display),
            SectionBars.Of(new TileSpec { Type = WidgetType.Section, BarStyle = SectionBars.Marker }), new SectionRowBar(SectionBars.HighestKey, true));
        using var volts = Row(vcore);
        using var speed = Row(clock);
        using var bar = new ReadingBar(_store.SensorsById[vcore], null, _store.Display);
        Assert.Equal(0, volts.Fraction); // nothing learned yet

        HighestSeenScale.Store(settings, settings.BarPeaks, clock, 5400);
        HighestSeenScale.Store(settings, settings.BarPeaks, vcore, 1.316f);
        HighestSeenScale.Store(settings, settings.BarLows, vcore, 0.712f);

        Assert.Equal((0.5, 0.5), (volts.Fraction, speed.Fraction));
        Assert.Equal((0.5, true, 0.712), (Math.Round(bar.Position, 4), bar.HasRuler, Math.Round(bar.Minimum, 4)));
        string Local(double v) => v.ToString("F3", System.Globalization.CultureInfo.CurrentCulture);
        Assert.Contains($"(the bar runs from {Local(0.712)} to {Local(1.316)} V, the lowest and highest seen)", volts.ToolTip, StringComparison.Ordinal);
        Assert.Equal(ValueLevel.Normal, volts.NearMaxLevel);

        Read(vcore, 0.712f, 62);
        Assert.Equal(SeenRange.LeastShare, volts.Fraction, 6);
        Read(vcore, 1.316f, 63);
        Assert.Equal((1, ValueLevel.Normal), (volts.Fraction, volts.NearMaxLevel));

        BarPeakScale.Reset([vcore]);
        Assert.Equal((0, 1), (settings.BarLows.Count, settings.BarPeaks.Count));

        // Every reading counts at once, so the bar ends at the peak shown beside it.
        foreach (var reading in new[] { 1.268f, 1.266f, 1.268f })
        {
            Read(vcore, reading, 64);
            BarPeakScale.Observe(_store.SensorsById[vcore]);
        }

        Assert.Equal((1.266f, 1.268f, 1), (settings.BarLows[vcore], settings.BarPeaks[vcore], volts.Fraction));
        Assert.Contains($"to {Local(1.268)} V, the highest seen; lowest seen: {Local(1.266)} V)", volts.ToolTip, StringComparison.Ordinal);
        Read(vcore, 1.302f, 65);
        BarPeakScale.Observe(_store.SensorsById[vcore]);
        Read(vcore, 1.052f, 66);
        BarPeakScale.Observe(_store.SensorsById[vcore]);
        Assert.Equal((1.052f, 1.302f), (settings.BarLows[vcore], settings.BarPeaks[vcore]));

        // What came while the app was closed: the collector's lowest and highest.
        _store.SensorsById[vcore].Update(1.25f, 1.042f, 1.34f, 67_000);
        BarPeakScale.Observe(_store.SensorsById[vcore]);
        Assert.Equal((1.042f, 1.34f), (settings.BarLows[vcore], settings.BarPeaks[vcore]));

        // A clock still has to hold it.
        Read(clock, 6000, 64);
        BarPeakScale.Observe(_store.SensorsById[clock]);
        Assert.Equal(5400, settings.BarPeaks[clock]);
    });

    /// <summary>The number on a cooler screen asks for itself.</summary>
    [Fact]
    public void AClockOnTheCoolerScreen_LearnsItsScaleToo() => WpfApp.Run(true, () =>
    {
        const string clock = Cpu + "/clock/screen";
        _store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
            [new SensorInfo(clock, Cpu, "P-Core #1", SensorKind.Clock, "MHz", "lhm", null)]));
        Read(clock, 5400, 61);
        var settings = new AppSettings();
        BarPeakScale.Initialize(settings);
        using var tile = new TileViewModel(new TileSpec { Type = WidgetType.BigNumber, ColSpan = 3, RowSpan = 4, Sensors = [clock] }, _store, null!, fillNumbers: true);
        Assert.False(tile.Screen.HasScale);
        Assert.True(BarLearning.IsWatched(clock));
        HighestSeenScale.Store(settings, settings.BarPeaks, clock, 6000);
        Assert.Equal((true, 0.9), (tile.Screen.HasScale, Math.Round(tile.Screen.Position, 4)));
    });

    [Fact]
    public void ACore_TakesItsProcessorsLimits_AlsoWhenTheyChange()
    {
        _store.SensorsById[Package].Rule = new AlertRule { SensorId = Package, WarningAbove = 85, CriticalAbove = 95 };
        using var tile = Tile(WidgetType.CoreMap, 6, 5);
        var bar = Assert.Single(tile.CoreGroups.SelectMany(g => g.Cells)).Bar;
        Read(Core, 96, 61);
        Assert.Equal(BarState.Critical, bar.State);
        _store.SensorsById[Package].Rule = new AlertRule { SensorId = Package, WarningAbove = 98 };
        Assert.Equal(BarState.Normal, bar.State);
    }

    /// <summary>An AMD processor: "found yet" would be waiting for nothing.</summary>
    [Fact]
    public void ACoreMapWithoutTemperatures_SaysSo()
    {
        using (var waiting = new TileViewModel(new TileSpec { Type = WidgetType.CoreMap, ColSpan = 6, RowSpan = 5, Metric = "load" }, _store, null!))
        {
            Assert.Equal((true, "No per-core sensors found yet."), (waiting.HasNoCores, waiting.NoCoresText));
        }

        const string amd = "lhm:/amdcpu/0";
        _store.ApplyCatalog(new SensorCatalog(2, [new HardwareInfo(amd, "AMD Ryzen 9 7950X", HardwareKind.Cpu, null, "lhm")],
            [new SensorInfo(amd + "/clock/3", amd, "Core #1", SensorKind.Clock, "MHz", "lhm", null)]));
        using var tile = Tile(WidgetType.CoreMap, 6, 5);
        Assert.Equal((true, "This processor has no temperature per core. Choose load or clock."), (tile.HasNoCores, tile.NoCoresText));

        // An Intel processor whose core temperatures the user hid has them all the same.
        _store.ApplyCatalog(new SensorCatalog(3, [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
            [new SensorInfo(Cpu + "/c", Cpu, "P-Core #1", SensorKind.Clock, "MHz", "lhm", null), new SensorInfo(Cpu + "/t", Cpu, "P-Core #1", SensorKind.Temperature, "°C", "lhm", null)]));
        _store.SensorsById[Cpu + "/t"].ApplyOverride(new global::SpaceDeck.Core.Customization.SensorOverride { Hidden = true });
        using var hidden = Tile(WidgetType.CoreMap, 6, 5);
        Assert.Equal((true, "No per-core sensors found yet."), (hidden.HasNoCores, hidden.NoCoresText));
    }

    [Fact]
    public void Voltages_AreSplit_AndTheBatteryHasNoScale()
    {
        using var tile = Tile(WidgetType.Rails, 4, 5, Rail, Battery);
        Assert.Equal(Rail, Assert.Single(tile.RailRows).Sensor.Id);
        var battery = Assert.Single(tile.OtherRailRows);
        Assert.Equal(Battery, battery.Sensor.Id);
        Assert.False(battery.Bar.HasRuler || battery.Bar.IsDeviation);
        Assert.False(double.IsNaN(tile.RailScale!.Position));
    }

    [Fact]
    public void AFanThatStandsStill_SaysWhetherThatIsMeant()
    {
        using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Fans, ColSpan = 4, RowSpan = 4, Sensors = [Fan], ScaleMax = 2000 }, _store, null!);
        var bar = tile.Readings[0].Bar;
        Read(Duty, 60, 61);
        Read(Fan, 0, 61);
        Assert.Equal((true, true), (bar.HasNotice, bar.HasRuler));
        Read(Duty, 0, 62);
        Read(Fan, 0, 62);
        Assert.Equal((false, false), (bar.HasNotice, bar.HasRuler));
        Assert.Equal("0 RPM, stopped", bar.RowText);
        for (var second = 63; second < 90; second++)
        {
            Read(Fan, null, second);
            Assert.False(bar.HasRuler); // neither while a reading is only late nor once it counts as gone
        }

        Assert.Equal("No reading", bar.RowText);
        Read(Fan, 900, 90);
        Assert.True(bar.HasRuler);
        Read(Fan, null, 91);
        Assert.True(bar.HasRuler);
    }

    [Fact]
    public void ASensorThatIsGone_KeepsItsPlaceInAListAndAText() => WpfApp.Run(true, () =>
    {
        using var list = Tile(WidgetType.List, 4, 5, Package, "gone", Fan);
        Assert.Equal([Package, "Not found", Fan], list.ListRows.Select(r => r is MissingRow m ? m.State.ShortText : ((TileReading)r).Sensor.Id));
        using var text = Tile(WidgetType.Text, 6, 2, Package, "gone");
        Assert.Contains("Not found", text.TextValue, StringComparison.Ordinal);
    });

    /// <summary>"Waiting", a ruler and "Waiting for sensors…" said it three times over a graph.</summary>
    [Fact]
    public void BeforeTheFirstReadings_AGraphHasOneLine_AndANumberKeepsItsPlace() => WpfApp.Run(true, () =>
    {
        var empty = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        using var chart = new TileViewModel(new TileSpec { Type = WidgetType.Chart, Sensors = [Package] }, empty, null!);
        using var number = new TileViewModel(new TileSpec { Type = WidgetType.BigNumber, Sensors = [Package] }, empty, null!);
        Assert.Equal((true, "Waiting for sensors…"), (chart.WaitsInOneLine, chart.StateLine));
        Assert.False(number.WaitsInOneLine);
    });

    [Fact]
    public void TheUptimeTile_WritesDatesAsEverywhere()
    {
        var text = ClockTile.SinceText(new DateTime(2026, 12, 23, 13, 51, 0), new DateTime(2026, 12, 24, 0, 7, 0));
        Assert.DoesNotContain("2026", text, StringComparison.Ordinal);
        Assert.StartsWith("since " + SpaceDeck.Core.Formatting.DateWords.Short(new DateTime(2026, 12, 23), System.Globalization.CultureInfo.CurrentCulture) + ", ", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ALostReading_SaysSinceWhen()
    {
        using var tile = Tile(WidgetType.BigNumber, 3, 4, Package);
        Assert.False(tile.HasNoValue);
        _store.SensorsById[Package].Blank();
        Assert.True(tile.HasNoValue);
        Assert.Equal("–", tile.StateWord);
        Assert.StartsWith("No reading since ", tile.StateLine, StringComparison.Ordinal);
        Assert.Equal("S" + tile.StateLine["No reading s".Length..], tile.SinceLine);
        Assert.False(tile.CanReplace); // the sensor is there
    }

    [Theory]
    [InlineData(300, "5 min ago")]
    [InlineData(3600, "1 h ago")]
    [InlineData(5400, "90 min ago")]
    [InlineData(45, "45 s ago")]
    [InlineData(172_800, "2 d ago")]
    public void TimesUnderAChart_AreWords(int seconds, string expected) => Assert.Equal(expected, TrendGraph.AgoText(seconds));

    /// <summary>What a template sets on an own control counts, not the control's own default; without it the skin's value does.</summary>
    [Fact]
    public void WhatATemplateSets_BeatsTheControlsOwnDefault() => WpfApp.Run(true, () =>
    {
        SkinManager.Apply("MonochromeDark", newLook: true);
        static T Made<T>(string xaml)
            where T : FrameworkElement
        {
            var template = (DataTemplate)XamlReader.Parse($"""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:c="clr-namespace:SpaceDeck.App.Controls;assembly=SpaceDeck">{xaml}</DataTemplate>
                """);
            var shown = new ContentPresenter { Content = "", ContentTemplate = template };
            shown.Measure(new Size(200, 200));
            return Assert.IsType<T>(VisualTreeHelper.GetChild(shown, 0));
        }

        Assert.Equal(Colors.Tomato, Assert.IsType<SolidColorBrush>(Made<Ruler>("<c:Ruler Fill='Tomato' />").Fill).Color);
        Assert.Same(SkinManager.Brush("Skin.Fill"), Made<Ruler>("<c:Ruler />").Fill);
        Assert.Equal(SkinManager.Double("Skin.Size.Small", 0), Made<SensorCell>("<c:SensorCell FontSize='{DynamicResource Skin.Size.Small}' />").FontSize);
        Assert.Equal(SkinManager.Double("Skin.Size.Body", 0), Made<SensorCell>("<c:SensorCell />").FontSize);
    });

    /// <summary>Each template with the owner's real tile sizes: it loads, binds without errors and isn't higher than its tile.</summary>
    /// <summary>A new peak and a fourth digit change neither the number's size nor the bar's place, in a narrow tile too.</summary>
    [Fact]
    public void ABigNumber_KeepsItsSizeAndItsBarsPlace() => WpfApp.Run(true, () =>
    {
        foreach (var (columns, rows, sensor, readings) in new[]
                 {
                     (2, 4, Fan, new[] { 999f, 1012, 998, 1139, 720 }), (2, 3, Fan, [999, 1012, 720]), (3, 3, Fan, [999, 1012, 720]),
                     (2, 4, Power, [99, 101, 9.5f, 172]), (2, 4, Power, [-10, -9.5f, 120]), (2, 4, Package, [99, 100, 9]),
                 })
        {
            using var tile = Tile(WidgetType.BigNumber, columns, rows, sensor);
            var root = Shown(tile, "MonochromeDark");
            var places = new List<(double Bar, double Digits)>(); // the bar by the texts below it, which are there without a scale too
            foreach (var reading in readings)
            {
                var seen = readings.Take(places.Count + 1).ToList();
                _store.SensorsById[sensor].Update(reading, seen.Min(), seen.Max(), (70 + places.Count) * 1000);
                Settle(root);
                var number = Within<TextBlock>(Assert.Single(Within<Viewbox>(root))).Single(t => t.Visibility == Visibility.Visible);
                Assert.Equal(reading.ToString(Math.Abs(reading) < 9.95f && sensor == Power ? "0.0" : "N0", System.Globalization.CultureInfo.CurrentCulture) + tile.Reading!.Bar.Unit,
                    string.Concat(number.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)));
                places.Add((Assert.Single(Within<RulerLabels>(root)).TransformToAncestor(root).Transform(default).Y,
                    number.TransformToAncestor(root).TransformBounds(new Rect(number.RenderSize)).Height));
            }

            Assert.All(places, p => Assert.Equal((Math.Round(places[0].Bar, 2), Math.Round(places[0].Digits, 2)), (Math.Round(p.Bar, 2), Math.Round(p.Digits, 2))));
        }
    });

    /// <summary>The default dashboard's first row: three rows hold the number of a tile with four, in every skin.</summary>
    [Fact]
    public void ThreeRows_HoldTheLargeNumber() => WpfApp.Run(true, () =>
    {
        foreach (var skin in new[] { "MonochromeDark", "Monochrome", "Fluent", "FrostedGlass", "DarkHud", "Synthwave", "Paper", "Gruvbox", "RedTeam", "AmberCrt", "HighContrast", "Nord", "OledBlack", "Cyberpunk", "Dracula" })
        {
            SkinManager.Apply(skin, newLook: true);
            using var tall = Tile(WidgetType.BigNumber, 3, 4, Package);
            Assert.Equal(default, tall.HeroMargin);
            foreach (var sensor in new[] { Package, "lhm:/gpu-nvidia/0/temperature/0" }) // the second one is gone
            {
                using var tile = Tile(WidgetType.BigNumber, 3, 3, sensor);
                var share = tile.HeroSize / tall.HeroSize; // not quite 1 with Wine's higher letters
                Assert.True(share >= 0.95, $"{skin}: {tile.HeroSize} of {tall.HeroSize}");
                var root = Shown(tile, skin == "Fluent" ? "FluentDark" : skin);
                Assert.True(root.DesiredSize.Height <= (3 * GridLayout.RowPitchPx) - GridLayout.GapPx + 0.5, $"{skin}: {root.DesiredSize.Height}");
            }
        }

        SkinManager.Apply("MonochromeDark", newLook: true);
        using var quiet = Tile(WidgetType.BigNumber, 3, 3, Package);
        Assert.InRange(quiet.HeroMargin.Top, -1, 0); // nothing has to move there
        SkinManager.Apply("MonochromeDark", newLook: false);
        Assert.Equal(37.5, quiet.HeroSize); // the classic look as before
    });

    /// <summary>Only a big number tile works out the room it keeps, and only when its peaks or scale change.</summary>
    [Fact]
    public void OnlyABigNumber_KeepsRoom()
    {
        using var list = Tile(WidgetType.List, 4, 5, Fan);
        using var tile = Tile(WidgetType.BigNumber, 3, 4, Fan);
        var (row, bar) = (list.Readings[0].Bar, tile.Reading!.Bar);
        Assert.Equal(("", "", "8,888", " RPM", "Peak 8,888"), (row.RoomNumber, row.RoomPeak, bar.RoomNumber, bar.RoomUnit, bar.RoomPeak));
        var room = bar.RoomPeak;
        _store.SensorsById[Fan].Update(1000, 1120, 1120, 61_000);
        Assert.Same(room, bar.RoomPeak);
        _store.SensorsById[Fan].Update(12_000, 1000, 12_000, 62_000);
        Assert.Equal("88,888", bar.RoomNumber);
    }

    private static ContentPresenter Shown(TileViewModel tile, string skin)
    {
        var root = new ContentPresenter { Content = tile, Width = (tile.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx };
        foreach (var file in new[] { $"Themes/Skins/{skin}", $"Themes/NewLook/{skin}", "Themes/NewLookControls", "Views/NewTiles" })
        {
            root.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/{file}.xaml", UriKind.Relative)));
        }

        root.ContentTemplate = Assert.IsType<DataTemplate>(root.TryFindResource("New." + Views.TileTemplateSelector.KeyOf(tile)));
        Settle(root);
        return root;
    }

    private static void Settle(ContentPresenter root)
    {
        WpfApp.Settle();
        root.Measure(new Size(root.Width, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
    }

    private static IEnumerable<T> Within<T>(DependencyObject root)
        where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root)).Select(i => VisualTreeHelper.GetChild(root, i))
            .SelectMany(child => child is T found ? Within<T>(child).Prepend(found) : Within<T>(child));

    [Fact]
    public void EveryTemplate_LoadsBindsAndFits()
    {
        var errors = new List<string>();
        WpfApp.Run(true, () =>
        {
            using var found = new BindingErrors();
            foreach (var skin in new[] { "MonochromeDark", "Monochrome", "FluentDark", "FrostedGlass" })
            {
                ShowAll(skin);
            }

            errors.AddRange(found.Found);
        });

        // The buttons ask the dashboard around them, which isn't there in this test.
        BindingErrors.AssertNone(errors.Where(e => !BindingErrors.IsMissingCanvas(e)));
    }

    /// <summary>Small faint words, and neither a button nor a ruler.</summary>
    private static void AssertDrawnQuietly(TileViewModel tile)
    {
        var views = (ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/NewTiles.xaml", UriKind.Relative));
        var skins = new[] { "Themes/Skins/MonochromeDark", "Themes/NewLook/MonochromeDark", "Themes/NewLookControls" }
            .Select(f => (ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/{f}.xaml", UriKind.Relative)));
        var panel = new StackPanel();
        foreach (var resources in skins.Append(views))
        {
            panel.Resources.MergedDictionaries.Add(resources);
        }

        panel.Children.Add(new ContentPresenter { Content = tile, ContentTemplate = (DataTemplate)panel.FindResource("New.Tile.Missing") });
        panel.Measure(new Size(246, 180));
        panel.Arrange(new Rect(0, 0, 246, 180));
        panel.UpdateLayout();
        static IEnumerable<DependencyObject> Within(DependencyObject root) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root))
            .Select(i => VisualTreeHelper.GetChild(root, i)).SelectMany(c => Within(c).Prepend(c));
        var all = Within(panel).ToList();
        Assert.All(all.OfType<Button>(), b => Assert.Equal(0, b.ActualHeight));
        Assert.All(all.OfType<Ruler>(), r => Assert.Equal(Visibility.Collapsed, r.Visibility));
        Assert.Contains(all.OfType<TextBlock>(), t => t is { Text: "Not found", ActualHeight: > 0 } && t.FontSize == (double)panel.FindResource("Skin.Size.Heading"));
        Assert.Contains(all.OfType<TextBlock>(), t => t is { Text: "RTX 3060 Ti", ActualHeight: > 0 });
    }

    private void ShowAll(string skin)
    {
        SkinManager.Apply(skin, newLook: true);
        static ResourceDictionary Load(string file) =>
            (ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/{file}.xaml", UriKind.Relative));

        var panel = new StackPanel();
        foreach (var file in new[] { $"Themes/Skins/{skin}", $"Themes/NewLook/{skin}", "Themes/NewLookControls", "Views/NewTiles" })
        {
            panel.Resources.MergedDictionaries.Add(Load(file));
        }

        var tiles = new[]
        {
            Tile(WidgetType.BigNumber, 3, 4, Package),
            Tile(WidgetType.BigNumber, 2, 4, Fan),
            Tile(WidgetType.BigNumber, 2, 3, Package),
            Tile(WidgetType.BigNumber, 3, 4, "lhm:/gpu-nvidia/0/temperature/0"),
            Tile(WidgetType.BigNumber, 2, 4, "lhm:/gpu-nvidia/0/temperature/0"),
            Tile(WidgetType.Sparkline, 2, 4, Power),
            new TileViewModel(new TileSpec { Type = WidgetType.Sparkline, ColSpan = 2, RowSpan = 4, Sensors = [Fan], Title = "Front radiator fan" }, _store, null!),
            Tile(WidgetType.Bar, 3, 2, Power),
            Tile(WidgetType.Gauge, 3, 5, Package),
            Tile(WidgetType.Rails, 4, 5, Rail, Battery),
            Tile(WidgetType.Fans, 4, 5, Fan),
            Tile(WidgetType.List, 4, 5, Package, Power, Rail, Fan),
            Tile(WidgetType.List, 4, 5, Package, "gone", Fan),
            Tile(WidgetType.Rails, 4, 5, Rail, "gone"),
            Tile(WidgetType.Chart, 4, 6, Package, "gone"),
            Tile(WidgetType.Text, 6, 3, Package, "gone"),
            Tile(WidgetType.Chart, 4, 6, Package, Core),
            Tile(WidgetType.CoreMap, 6, 5),
            Tile(WidgetType.Text, 6, 1, Package, Fan),
            Tile(WidgetType.Clock, 3, 3),
            Tile(WidgetType.Uptime, 3, 2),
            Tile(WidgetType.Throughput, 4, 5),
        };
        try
        {
            foreach (var tile in tiles)
            {
                var width = (tile.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx;
                var height = (tile.RowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx;
                var template = Assert.IsType<DataTemplate>(panel.TryFindResource("New." + Views.TileTemplateSelector.KeyOf(tile)));
                var shown = new ContentPresenter { Content = tile, ContentTemplate = template, Width = width };
                panel.Children.Add(shown);
                shown.Measure(new Size(width, double.PositiveInfinity));
                Assert.True(shown.DesiredSize.Height <= height + 0.5 || tile.Type == WidgetType.Uptime, // its number shrinks
                    $"{tile.Type} {tile.ColSpan}x{tile.RowSpan} in {skin}: {shown.DesiredSize.Height} > {height}");
                shown.Height = height;
            }

            panel.Measure(new Size(1032, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));
            panel.UpdateLayout();
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            AssertNarrowTilesShowTheirWords(panel, skin);
        }
        finally
        {
            foreach (var tile in tiles)
            {
                tile.Dispose();
            }
        }
    }

    /// <summary>In every skin, also with High contrast's large text: "Replace sensor…" is whole, and a graph's long name leaves the value its line.</summary>
    private static void AssertNarrowTilesShowTheirWords(StackPanel panel, string skin)
    {
        var narrow = panel.Children.OfType<ContentPresenter>().Where(c => ((TileViewModel)c.Content).IsNarrow).ToList();
        var button = Assert.Single(narrow.SelectMany(Within<Button>), b => b.Visibility == Visibility.Visible && b.Content is "Replace sensor…" && b.ActualWidth > 0);
        var room = ((FrameworkElement)VisualTreeHelper.GetParent(button)).ActualWidth;
        button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(button.DesiredSize.Width <= room, $"The button in {skin}: {button.DesiredSize.Width} > {room}");

        var graphs = narrow.Where(c => ((TileViewModel)c.Content).Type == WidgetType.Sparkline).SelectMany(Within<TrendGraph>).ToList();
        Assert.Equal(2, graphs.Count);
        var tops = graphs.Select(g => g.TranslatePoint(default, narrow.Single(g.IsDescendantOf)).Y).ToList();
        Assert.Equal(tops[0], tops[1], 3); // "CPU power" and "Front radiator fan"
        var title = Assert.Single(narrow.SelectMany(Within<TextBlock>), t => t.Text == "Front radiator fan");
        Assert.Equal((TextTrimming.CharacterEllipsis, "Front radiator fan"), (title.TextTrimming, title.ToolTip));
    }

    [Theory]
    [InlineData("warns at 95", "95")]
    [InlineData("warns at 85, critical from 95", "85")] // the line is the first one's, also once it is critical
    [InlineData("warns below 500 or above 1,500", "1,500")]
    [InlineData("warns below 500, critical from 2,000", "2,000")]
    [InlineData("warns at 80 %", "80 %")]
    [InlineData("critical from 500 KB/s", "500 KB/s")]
    [InlineData("warns below 11.4 or above 12.6", "12.6")]
    [InlineData("warns below 500", "500")]
    [InlineData("warns below 500, critical below 300", "500")]
    [InlineData("no limit set", "")]
    [InlineData(null, "")]
    public void AGraphsLimit_HasTheNumberOfItsLine(string? words, string number) => Assert.Equal(number, TrendGraph.NumberOf(words));

    /// <summary>A graph from 0 to 119 px with numbers 16 px high in 12 px type.</summary>
    [Theory]
    [InlineData(null, 7, 21, -2.0, 105.0)]
    [InlineData(24.0, 7, 21, -2.0, 105.0)] // 80 of 100
    [InlineData(16.0, 7, 21, -8.0, 105.0)] // 95 of 110: the top number moves up to its line
    [InlineData(16.0, 5, 21, null, 105.0)] // no room above
    [InlineData(6.0, 7, 21, null, 105.0)] // closer still: it goes
    [InlineData(0.0, 7, 21, null, 105.0)]
    [InlineData(104.0, 7, 21, -2.0, 111.0)] // the times' line is below, so there is room
    [InlineData(104.0, 7, 0, -2.0, null)]
    [InlineData(115.0, 7, 21, -2.0, null)]
    public void AGraphsEndNumbers_MakeRoomForTheLimits(double? limit, double above, double below, double? maximum, double? minimum) =>
        Assert.Equal((maximum, minimum), TrendGraph.EndTexts(0, 119, limit, 16, 12, above, below));

    /// <summary>A second line that didn't fit is not tried again with every reading, only when there is more room.</summary>
    [Fact]
    public void ASecondLineThatDoesNotFit_IsTriedOnce() => WpfApp.Run(true, () =>
    {
        var name = new TileName { Text = "NVIDIA GeForce RTX 3060 Ti hot spot temperature", Child = new TextBlock { FontSize = 40 } };
        var probe = new MeasureCounter();
        var stack = new TileStack { Children = { name, probe } };
        stack.Measure(new Size(300, double.PositiveInfinity));
        var room = new Size(300, stack.DesiredSize.Height + 30); // more than a line of a tile's text, less than one of these
        double Tried()
        {
            stack.InvalidateMeasure();
            stack.Measure(room);
            return (double)stack.GetValue(TileStack.NameWidthProperty);
        }

        Assert.Equal(0, Tried());
        var count = probe.Count;
        Assert.Equal((0, count), (Tried(), probe.Count));
        name.Text = "Another long name with a hot spot temperature";
        Assert.Equal((0, count), (Tried(), probe.Count));
        room.Height += 60;
        Assert.Equal(300, Tried());
    });

    /// <summary>Without limits no warning's word can come beside the name any more, so it has its room back.</summary>
    [Fact]
    public void ANameGetsItsLineBack_WhenItsWordsGo() => WpfApp.Run(true, () =>
    {
        var name = new TileName { Text = "Front", Words = "Warning\nCritical", Beside = 27, Child = new TextBlock { FontSize = 14 } };
        var stack = new TileStack { Children = { name } };
        double Height()
        {
            stack.InvalidateMeasure();
            stack.Measure(new Size(300, 200));
            return name.DesiredSize.Height;
        }

        var one = Height();
        while (name.Text.Length < 200 && Height() < one * 1.5)
        {
            name.Text += " i";
        }

        Assert.Equal(one * 2, Height(), 1);
        name.Words = "";
        Assert.Equal(one, Height(), 1);
    });

    private sealed class MeasureCounter : FrameworkElement
    {
        public int Count { get; private set; }

        protected override Size MeasureOverride(Size availableSize)
        {
            Count++;
            return default;
        }
    }

    [Theory]
    [InlineData("GPU hot spot", 12, "GPU hot spot")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti hot spot temperature", 24, "… hot spot temperature")]
    [InlineData("Front temperature", 6, "…ature")]
    [InlineData("Temperature", 6, "…ature")]
    [InlineData("GPU Fan", 4, "…Fan")]
    [InlineData("Fan", 0, "…")]
    public void ALongName_IsCutAtTheFront(string name, int room, string shown) => Assert.Equal(shown, TileName.CutFront(name, words => words.Length <= room));

    /// <summary>A long name: two lines where the tile has room below its bar, else one that keeps its end.</summary>
    [Fact]
    public void ALongNamesEnd_IsAlwaysShown() => WpfApp.Run(true, () =>
    {
        const string name = "NVIDIA GeForce RTX 3060 Ti hot spot temperature";
        var tall = Shown(WidgetType.BigNumber, 4, name);
        Assert.Equal((name, true), (tall.Text, tall.Lines > 1.5));
        Assert.True(Shown(WidgetType.Bar, 4, name).Lines > 1.5);
        foreach (var (type, rows) in new[] { (WidgetType.BigNumber, 2), (WidgetType.Bar, 2), (WidgetType.Gauge, 5) })
        {
            // Two rows have room for a second line in some fonts (Segoe UI) and not in others; a gauge never has one.
            var flat = Shown(type, rows, name);
            Assert.EndsWith("temperature", flat.Text, StringComparison.Ordinal);
            Assert.Equal(flat.Lines > 1.5, flat.Text == name);
            Assert.True(flat.Lines > 1.5 || flat.Text.StartsWith('…'), $"{type}: {flat}");
            Assert.True(type != WidgetType.Gauge || flat.Lines < 1.5, $"{type}: {flat}");
        }

        var brief = Shown(WidgetType.BigNumber, 4, "Hot spot");
        Assert.Equal(("Hot spot", true), (brief.Text, brief.Lines < 1.5));

        (string Text, double Lines) Shown(WidgetType type, int rows, string title)
        {
            using var tile = new TileViewModel(new TileSpec { Type = type, ColSpan = 3, RowSpan = rows, Sensors = [Package], Title = title }, _store, null!);
            (string, double) found = default;
            BindingErrors.AssertNone(WpfApp.Show(
                () =>
                {
                    var resources = (ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/NewTiles.xaml", UriKind.Relative));
                    var shown = new ContentControl { Content = tile, ContentTemplate = (DataTemplate)resources["New.Tile." + type] };
                    shown.Resources.MergedDictionaries.Add(resources);
                    return shown;
                },
                (3 * GridLayout.ColumnPitchPx) - GridLayout.GapPx,
                (rows * GridLayout.RowPitchPx) - GridLayout.GapPx,
                view =>
                {
                    var text = Assert.IsType<TextBlock>(Assert.Single(Within<TileName>(view)).Child);
                    Assert.Equal(title, text.ToolTip);
                    found = (text.Text, text.ActualHeight / (text.FontSize * text.FontFamily.LineSpacing));
                }));
            return found;
        }
    });

    /// <summary>
    /// The shortest name that takes a second line while the value beside it is long, or while a warning's word is there: it is
    /// whole, and stays on two lines without them, so the bar below doesn't move.
    /// </summary>
    [Theory]
    [InlineData(WidgetType.Bar, Fan, 1120, 999)]
    [InlineData(WidgetType.BigNumber, Package, 69, 50)]
    public void ANameOnTwoLines_StaysThere(WidgetType type, string sensor, int withMore, int withLess) => WpfApp.Run(true, () =>
    {
        _store.SensorsById[Package].Rule = new AlertRule { SensorId = Package, WarningAbove = 60 };
        using var tile = Tile(type, 3, 4, sensor);
        BindingErrors.AssertNone(WpfApp.Show(
            () =>
            {
                var resources = (ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/NewTiles.xaml", UriKind.Relative));
                var shown = new ContentControl { Content = tile, ContentTemplate = (DataTemplate)resources["New.Tile." + type] };
                shown.Resources.MergedDictionaries.Add(resources);
                return shown;
            },
            (3 * GridLayout.ColumnPitchPx) - GridLayout.GapPx,
            (4 * GridLayout.RowPitchPx) - GridLayout.GapPx,
            view =>
            {
                var name = Assert.Single(Within<TileName>(view));
                var text = Assert.IsType<TextBlock>(name.Child);
                var ruler = Within<Ruler>(view).First();
                var second = 61;
                (string Text, bool IsOnTwo, double Bar, BarState State) With(int value)
                {
                    Read(sensor, value, second++);
                    view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    view.UpdateLayout();
                    return (text.Text, text.ActualHeight > text.FontSize * text.FontFamily.LineSpacing * 1.5, ruler.TranslatePoint(default, view).Y, tile.Reading!.Bar.State);
                }

                var words = "Front ";
                var before = With(withMore);
                while (words.Length < 200 && !before.IsOnTwo && !before.Text.StartsWith('…'))
                {
                    name.Text = words += "i";
                    before = With(withMore);
                }

                Assert.Equal((words, true), (before.Text, before.IsOnTwo));
                var between = With(withLess);
                Assert.Equal((words, true, before.Bar), (between.Text, between.IsOnTwo, between.Bar));
                Assert.Equal(before, With(withMore));
                Assert.Equal(type == WidgetType.Bar ? (BarState.Normal, BarState.Normal) : (BarState.Warning, BarState.Normal), (before.State, between.State));
            }));
    });

    /// <summary>A graph's name has the room of a symbol that isn't there; when the symbol comes, the value stays where it was.</summary>
    [Fact]
    public void AGraphsValue_StaysWhenItsSymbolComes() => WpfApp.Run(true, () =>
    {
        using var tile = Tile(WidgetType.Sparkline, 2, 4, Package);
        BindingErrors.AssertNone(WpfApp.Show(
            () =>
            {
                var resources = (ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/NewTiles.xaml", UriKind.Relative));
                var shown = new ContentControl { Content = tile, ContentTemplate = (DataTemplate)resources["New.Tile.Sparkline"] };
                shown.Resources.MergedDictionaries.Add(resources);
                return shown;
            },
            (2 * GridLayout.ColumnPitchPx) - GridLayout.GapPx,
            (4 * GridLayout.RowPitchPx) - GridLayout.GapPx,
            view =>
            {
                (double Name, double Value) Places() => (Within<TextBlock>(view).Single(t => t.Text == tile.Title).ActualWidth,
                    Within<TextBlock>(view).Single(t => t.Text == tile.Reading!.Bar.Text).TranslatePoint(default, view).X);
                var before = Places();
                _store.SensorsById[Package].Rule = new AlertRule { SensorId = Package, WarningAbove = 60 };
                view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                view.UpdateLayout();
                var after = Places();
                Assert.Equal(BarState.Warning, tile.Reading!.Bar.State);
                Assert.Equal((before.Name - 18, before.Value), (after.Name, after.Value));
            }));
    });
}
