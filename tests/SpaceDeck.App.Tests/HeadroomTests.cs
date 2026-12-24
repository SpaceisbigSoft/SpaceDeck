using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

/// <summary>The Headroom dashboard style: what its tracks say, and that its templates load and bind in dark and light skins.</summary>
public sealed class HeadroomTests : IDisposable
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Card = "lhm:/gpu-nvidia/0";
    private const string Board = "lhm:/lpc/nct6687d/0";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");
    private readonly SensorStore _store;

    public HeadroomTests()
    {
        AppSettings.UseDirectory(_folder); // nothing may touch the real settings
        _store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        ReadingStates.Attach(_store);
        SensorInfo S(string hardware, string name, SensorKind kind, double? nominal = null) => new(Id(hardware, name, kind), hardware, name, kind, "", "lhm", nominal);
        _store.ApplyCatalog(new SensorCatalog(1,
            [
                new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
                new HardwareInfo(Card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
                new HardwareInfo(Board, "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm"),
            ],
            [
                S(Cpu, "CPU Package", SensorKind.Temperature), S(Cpu, "CPU Total", SensorKind.Load), S(Cpu, "CPU Package", SensorKind.Power),
                S(Cpu, "P-Core #1", SensorKind.Temperature), S(Cpu, "P-Core #1", SensorKind.Clock), S(Cpu, "E-Core #1", SensorKind.Temperature), S(Cpu, "E-Core #1", SensorKind.Clock),
                S(Card, "GPU Core", SensorKind.Temperature), S(Card, "GPU Core", SensorKind.Clock), S(Card, "GPU Memory Used", SensorKind.SmallData), S(Card, "GPU Memory Total", SensorKind.SmallData),
                S(Board, "+12V", SensorKind.Voltage, 12), S(Board, "System Fan #1", SensorKind.Fan),
            ]));
        _store.ShowSettling(false);
        Set(Cpu, "CPU Package", SensorKind.Temperature, 30);
        Set(Cpu, "CPU Total", SensorKind.Load, 6);
        Set(Cpu, "CPU Package", SensorKind.Power, 7);
        Set(Cpu, "P-Core #1", SensorKind.Temperature, 27);
        Set(Cpu, "P-Core #1", SensorKind.Clock, 5677);
        Set(Cpu, "E-Core #1", SensorKind.Temperature, 28);
        Set(Cpu, "E-Core #1", SensorKind.Clock, 4382);
        Set(Card, "GPU Core", SensorKind.Temperature, 45);
        Set(Card, "GPU Core", SensorKind.Clock, 1155);
        Set(Card, "GPU Memory Total", SensorKind.SmallData, 8192);
        Set(Card, "GPU Memory Used", SensorKind.SmallData, 7270);
        Set(Board, "+12V", SensorKind.Voltage, 12.264f);
        Set(Board, "System Fan #1", SensorKind.Fan, 0);
        this[Cpu, "CPU Package", SensorKind.Temperature].Rule = new AlertRule { SensorId = "x", WarningAbove = 85, CriticalAbove = 95 };
    }

    private SensorItem this[string hardware, string name, SensorKind kind] => _store.SensorsById[Id(hardware, name, kind)];

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static string Id(string hardware, string name, SensorKind kind) => $"{hardware}/{kind}/{name}";

    private void Set(string hardware, string name, SensorKind kind, float value) => this[hardware, name, kind].Update(value, value, value, DateTimeOffset.Now.ToUnixTimeMilliseconds());

    private ReadingBar Bar(string hardware, string name, SensorKind kind) => new(this[hardware, name, kind], null, _store.Display);

    [Fact]
    public void ATrack_NamesItsScaleAndLimits() => WpfApp.Run(true, () =>
    {
        using var temperature = Bar(Cpu, "CPU Package", SensorKind.Temperature);
        Assert.Equal(new EnvelopeWords("0°C", "50°C", "100°C", "100°C", "warn 85°", "95°", false), EnvelopeWords.Of(temperature));
        using var load = Bar(Cpu, "CPU Total", SensorKind.Load);
        Assert.Equal(("0 %", "50 %", "100 %", ""), (EnvelopeWords.Of(load).Start, EnvelopeWords.Of(load).Middle, EnvelopeWords.Of(load).End, EnvelopeWords.Of(load).Warning));

        this[Cpu, "CPU Package", SensorKind.Temperature].Rule = new AlertRule { SensorId = "x", CriticalAbove = 95 };
        Assert.Equal(("critical 95°", "", true), (EnvelopeWords.Of(temperature).Warning, EnvelopeWords.Of(temperature).Critical, EnvelopeWords.Of(temperature).IsCriticalOnly));
        using var fan = Bar(Board, "System Fan #1", SensorKind.Fan);
        Assert.Equal(EnvelopeWords.None, EnvelopeWords.Of(fan)); // it never turned: no scale yet
    });

    [Fact]
    public void ATrack_FollowsItsReading_UntilItGetsAnother() => WpfApp.Run(true, () =>
    {
        using var bar = Bar(Cpu, "CPU Package", SensorKind.Temperature);
        var track = new EnvelopeTrack { Reading = bar };
        Assert.Equal((0.3, 0.85, 0.95, BarState.Normal), (Math.Round(track.Value, 4), Math.Round(track.Mark, 4), Math.Round(track.CriticalMark, 4), track.State));
        Set(Cpu, "CPU Package", SensorKind.Temperature, 97);
        Assert.Equal((0.97, BarState.Critical), (Math.Round(track.Value, 4), track.State));
        track.Reading = null;
        Assert.True(double.IsNaN(track.Value) && double.IsNaN(track.Mark));
        Set(Cpu, "CPU Package", SensorKind.Temperature, 50);
        Assert.True(double.IsNaN(track.Value));
    });

    /// <summary>A layout made for a monitor, in a small window: an exception while drawing would take the app down.</summary>
    [Fact]
    public void ARail_DrawsAlsoWhenItIsVeryLow() => WpfApp.Run(true, () =>
    {
        using var rail = Bar(Board, "+12V", SensorKind.Voltage);
        Assert.True(rail.IsDeviation);
        foreach (var height in new[] { 1, 2, 3, 4, 9 })
        {
            WpfApp.Show(() => new EnvelopeTrack { Reading = rail, BarHeight = height }, 100, 20);
        }
    });

    [Theory]
    [InlineData("cpu", "Headroom.Cpu")]
    [InlineData("gpu", "Headroom.Gpu")]
    [InlineData("memory", "Headroom.Cooling")]
    public void APart_HasItsColour(string section, string key) => WpfApp.Run(true, () =>
    {
        using var tile = Tile(new TileSpec { Type = WidgetType.Section, Section = section });
        Assert.Equal(key, HeadroomScope.HueKeyOf(tile));
    });

    [Theory]
    [InlineData(404, 66, 6, 0, 5)]
    [InlineData(642, 66, 6, 8, 8)]
    [InlineData(642, 66, 6, 4, 4)]
    [InlineData(30, 66, 6, 0, 1)]
    public void Cells_FillTheWidth(double width, double least, double gap, int most, int columns) => Assert.Equal(columns, HeadroomCells.ColumnsFor(width, least, gap, most));

    [Fact]
    public void AnUnitGoes_WhereTheScaleSaysIt()
    {
        Assert.Equal("30°", HeadroomConverter.Short("30 °C"));
        Assert.Equal("No reading", HeadroomConverter.Short("No reading"));
        Assert.Equal("5,677 MHz", HeadroomConverter.Short("5,677 MHz"));
    }

    [Fact]
    public void OneLostReading_IsCounted_AndAllOfThemAreSaidOnce() => WpfApp.Run(true, () =>
    {
        using var tile = Tile(new TileSpec { Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part });
        var look = new HeadroomSection(tile);
        if (look.IsEmpty)
        {
            return; // no rows to lose
        }

        Assert.Equal((true, "OK", false), (look.IsOk, look.Badge, look.IsStopped));
        this[Cpu, "CPU Package", SensorKind.Temperature].Blank();
        Assert.False(look.IsOk);
        Assert.EndsWith(" missing", look.Badge, StringComparison.Ordinal);
        foreach (var sensor in _store.Sensors)
        {
            sensor.Blank();
        }

        WpfApp.Settle();
        Assert.True(look.IsStopped);
        Assert.StartsWith("No reading", look.Badge, StringComparison.Ordinal);
        Assert.Equal(look.Badge, look.Subtitle);
    });

    [Fact]
    public void ACorePastTheLimit_IsSaidInWords() => WpfApp.Run(true, () =>
    {
        using var tile = Tile(new TileSpec { Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part });
        var look = new HeadroomSection(tile);
        if (look.Cores.Count == 0)
        {
            return;
        }

        Assert.Equal("", look.CoresPast);
        Set(Cpu, "P-Core #1", SensorKind.Temperature, 97);
        Assert.Equal((BarState.Critical, "1 core past the limit"), (look.State, look.CoresPast));
    });

    /// <summary>A wrong path or key only shows when the template is used, and the style's colours must hold in a light skin too.</summary>
    [Theory]
    [InlineData("MonochromeDark", false)]
    [InlineData("Monochrome", false)]
    [InlineData("MonochromeDark", true)]
    public void EveryTile_LoadsWithoutBindingErrors(string skin, bool isStopped) => WpfApp.Run(true, () =>
    {
        SkinManager.Apply(skin, newLook: true);
        this[Card, "GPU Core", SensorKind.Temperature].Rule = new AlertRule { SensorId = "x", WarningAbove = 40 };
        var package = Id(Cpu, "CPU Package", SensorKind.Temperature);
        var gpu = Id(Card, "GPU Core", SensorKind.Temperature);
        var fan = Id(Board, "System Fan #1", SensorKind.Fan);
        TileSpec Of(WidgetType type, int columns, int rows, params string[] sensors) => new() { Type = type, ColSpan = columns, RowSpan = rows, Sensors = [.. sensors], Metric = "temperature" };
        TileSpec Part(string section, string? layout) => new() { Type = WidgetType.Section, Section = section, Layout = layout, ColSpan = 5, RowSpan = 9 };
        var gone = Part("gpu", SectionLayouts.Part);
        (gone.Hardware, gone.HardwareName) = ("lhm:/gpu-nvidia/7", "NVIDIA GeForce GT 1030");
        TileViewModel[] tiles =
        [
            .. new[]
            {
                Part("cpu", SectionLayouts.Part), Part("gpu", SectionLayouts.Part), Part("motherboard", SectionLayouts.Part), Part("cpu", null), Part("gpu", null), gone,
                Of(WidgetType.BigNumber, 3, 4, package), Of(WidgetType.BigNumber, 2, 2, gpu), Of(WidgetType.BigNumber, 3, 4, "gone"), Of(WidgetType.Bar, 3, 2, fan),
                Of(WidgetType.Gauge, 3, 5, package), Of(WidgetType.Sparkline, 3, 4, gpu), Of(WidgetType.Chart, 4, 6, package, gpu, "gone"), Of(WidgetType.CoreMap, 6, 5),
                Of(WidgetType.List, 4, 5, package, "gone", fan), Of(WidgetType.Fans, 4, 5, fan), Of(WidgetType.Rails, 4, 5, Id(Board, "+12V", SensorKind.Voltage)),
                Of(WidgetType.Clock, 3, 3), Of(WidgetType.Uptime, 3, 3), Of(WidgetType.Throughput, 3, 4), Of(WidgetType.Text, 4, 2, package), Of(WidgetType.Label, 4, 2),
            }.Select(Tile),
            new(Of(WidgetType.BigNumber, 6, 5, package), _store, null!, fillNumbers: true) { DashboardStyle = DashboardStyles.Headroom },
            new(Of(WidgetType.BigNumber, 3, 3, gpu), _store, null!, fillNumbers: true) { DashboardStyle = DashboardStyles.Headroom },
        ];
        foreach (var sensor in isStopped ? _store.Sensors : [])
        {
            sensor.Blank();
        }

        var canvas = new DashboardCanvas();
        try
        {
            var panel = new StackPanel();
            foreach (var key in canvas.Resources.MergedDictionaries)
            {
                panel.Resources.MergedDictionaries.Add(key);
            }

            foreach (var key in canvas.Resources.Keys)
            {
                panel.Resources[key] = canvas.Resources[key];
            }

            foreach (var tile in tiles)
            {
                var name = TileTemplateSelector.KeysOf(tile, newLook: true).First();
                Assert.StartsWith("Headroom.", name, StringComparison.Ordinal);
                panel.Children.Add(new ContentPresenter
                {
                    Content = tile,
                    ContentTemplate = Assert.IsType<DataTemplate>(panel.TryFindResource(name)),
                    Height = (tile.RowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx,
                    Width = (tile.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx,
                });
            }

            var errors = WpfApp.Show(() => panel, 900, 6000, shown =>
            {
                var text = (Brush)shown.FindResource("Headroom.Text");
                Assert.All(Descendants<HeadroomScope>(shown), s => Assert.Equal(((SolidColorBrush)text).Color, ((SolidColorBrush)s.FindResource("Skin.Text")).Color));
                Assert.Equal(!isStopped, Descendants<EnvelopeTrack>(shown).Any(t => t.State == BarState.Warning));
                Assert.Equal(isStopped, Descendants<TextBlock>(shown).Any(t => t.ActualWidth > 0 && t.Text.StartsWith("No reading since", StringComparison.Ordinal)));

                // Everything draws: an exception in OnRender would stop the picture.
                var picture = new RenderTargetBitmap(900, 6000, 96, 96, PixelFormats.Pbgra32);
                picture.Render(shown);
            });
            BindingErrors.AssertNone(errors.Where(e => !e.Contains("DashboardCanvas", StringComparison.Ordinal))); // the buttons ask the dashboard around them
        }
        finally
        {
            foreach (var tile in tiles)
            {
                tile.Dispose();
            }
        }
    });

    private TileViewModel Tile(TileSpec spec) => new(spec, _store, null!) { DashboardStyle = DashboardStyles.Headroom };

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

            foreach (var below in Descendants<T>(child))
            {
                yield return below;
            }
        }
    }
}
