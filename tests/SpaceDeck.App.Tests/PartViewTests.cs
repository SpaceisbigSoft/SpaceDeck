using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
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

/// <summary>A section as a dashboard group (<see cref="PartView"/>).</summary>
public sealed class PartViewTests : IDisposable
{
    private const string Card = "lhm:/gpu-nvidia/0";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;
    private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

    public void Dispose()
    {
        _client.Dispose();
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static string Id(string name, SensorKind kind) => $"{Card}/{kind}/{name}";

    /// <summary>A graphics card: hot at 83 °C, a fan that stands still, and a hot spot without a reading.</summary>
    private SensorStore Store()
    {
        AppSettings.UseDirectory(_folder);
        var store = new SensorStore(_client, new AppSettings(), new SensorCustomizationService());
        ReadingStates.Attach(store);
        static SensorInfo S(string name, SensorKind kind) => new(Id(name, kind), Card, name, kind, "", "lhm", null);
        store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo(Card, "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm")],
            [S("GPU Core", SensorKind.Temperature), S("GPU Hot Spot", SensorKind.Temperature), S("GPU Fan", SensorKind.Fan), S("GPU Fan", SensorKind.Control), S("GPU Core", SensorKind.Clock), S("GPU Package", SensorKind.Power)]));
        store.ShowSettling(false);

        // On a slow machine a test takes longer than the five seconds after which readings count as stopped: "–", not "No reading".
        var freshness = typeof(SensorStore).GetField("_freshnessTimer", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((DispatcherTimer)freshness.GetValue(store)!).Stop();
        Set(store, "GPU Core", SensorKind.Temperature, 60);
        Set(store, "GPU Core", SensorKind.Clock, 1155);
        Set(store, "GPU Package", SensorKind.Power, 95);
        Set(store, "GPU Fan", SensorKind.Control, 0); // driven at 0 %: it stopped on purpose
        Set(store, "GPU Fan", SensorKind.Fan, 0);
        store.SensorsById[Id("GPU Core", SensorKind.Temperature)].Rule = new AlertRule { SensorId = "x", WarningAbove = 85, CriticalAbove = 95 };
        return store;
    }

    private static void Set(SensorStore store, string name, SensorKind kind, float value) =>
        store.SensorsById[Id(name, kind)].Update(value, value, value, DateTimeOffset.Now.ToUnixTimeMilliseconds());

    /// <summary>Without room for bars a row that has only its bar shows its number.</summary>
    [Theory]
    [InlineData(190, true)]
    [InlineData(332, false)]
    public void ARowWithOnlyABar_ShowsItsNumber_WhereNoBarFits(double width, bool showsNumber) => WpfApp.Run(true, () =>
    {
        var store = Store();
        using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Section, Section = "gpu", Layout = SectionLayouts.Part, BigRows = [], BarNumberRows = [] }, store, null!);
        WpfApp.Show(() => new PartView { DataContext = tile }, width, 324, shown =>
        {
            Assert.Equal(!showsNumber, ((PartView)shown).Sizes.HasBars);
            Assert.Equal(showsNumber, Descendants<TextBlock>(shown).Any(t => t is { Text: "95 W", IsVisible: true }));
        });
    });

    /// <summary>A stop for Tab only while there is something to scroll.</summary>
    [Theory]
    [InlineData(120, true)]
    [InlineData(700, false)]
    public void AnOverflowingGroup_CanHaveTheFocus(double height, bool isStop) => WpfApp.Run(true, () =>
    {
        var store = Store();
        using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Section, Section = "gpu", Layout = SectionLayouts.Part }, store, null!);
        WpfApp.Show(() => new PartView { DataContext = tile }, 332, height, shown =>
            Assert.Equal(isStop, Descendants<ScrollStop>(shown).Single().Focusable));
    });

    /// <summary>Every template with every state: no wrong binding, and nothing moves when a state changes.</summary>
    [Theory]
    [InlineData("MonochromeDark", 504)]
    [InlineData("MonochromeDark", 332)]
    [InlineData("MonochromeDark", 246)]
    [InlineData("FluentDark", 504)]
    [InlineData("FluentDark", 332)]
    [InlineData("MonochromeDark", 1020)]
    public void EveryState_BindsAndKeepsItsPlace(string skin, double width) => WpfApp.Run(true, () =>
    {
        SkinManager.Apply(skin, newLook: true);
        var store = Store();
        using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Section, Section = "gpu", Layout = SectionLayouts.Part }, store, null!);
        var sensors = new[] { ("GPU Core", SensorKind.Temperature), ("GPU Hot Spot", SensorKind.Temperature), ("GPU Fan", SensorKind.Fan), ("GPU Core", SensorKind.Clock), ("GPU Package", SensorKind.Power) }
            .Select(s => new ReadingBar(store.SensorsById[Id(s.Item1, s.Item2)], tile.Spec, store.Display)).ToList();
        var errors = WpfApp.Show(() =>
        {
            var view = new PartView { DataContext = tile };
            var list = (StackPanel)view.Scroller.Content;
            foreach (var bar in sensors)
            {
                var row = new PartRow("Row", "A name that is much too long for its column", bar, ShowsBar: true, ShowsNumber: true, ShowsPeak: true);
                foreach (var (key, item) in new[] { ("Big", row), ("Row", row), ("Row", row with { ShowsBar = false, ShowsPeak = false }) })
                {
                    list.Children.Add(new ContentPresenter { Content = item, ContentTemplate = (DataTemplate)view.Resources[key] });
                }
            }

            var group = new PartCoreGroup
            {
                Title = "P-cores",
                ClockText = "up to 4,382 MHz",
                PeakText = "Peak 100 °C",
                Cores = [.. Enumerable.Range(1, 16).Select(i => new PartCore { Number = $"{i}", Temperature = sensors[0], IsHottest = i == 3 }), new PartCore { Number = "17", Clock = sensors[3] }],
            };
            list.Children.Add(new ContentPresenter { Content = group, ContentTemplate = (DataTemplate)view.Resources["CoreGroup"] });
            return view;
        }, width, 324, shown =>
        {
            var view = (PartView)shown;
            Assert.Equal(width > 440, view.Sizes.IsWide);
            var before = Places(view);
            sensors[0].State = BarState.Critical; // as a reading past its limit would
            (sensors[0].Number, sensors[0].ValueText, sensors[0].Position) = ("100", "100 °C", 1);
            WpfApp.Settle();
            view.UpdateLayout();
            Assert.Equal(before, Places(view));

            var texts = Descendants<TextBlock>(view).Where(t => t.IsVisible || t.ActualWidth > 0).Select(t => t.Text).ToList();
            Assert.Contains("0 RPM, stopped", texts);
            Assert.Contains(texts, t => t.StartsWith("No reading", StringComparison.Ordinal));

            // A core's symbol stands beside its own number, not the next core's.
            var core = Descendants<StateMark>(view).First(m => m.Size == 10);
            Assert.Equal("1", Assert.IsType<TextBlock>(((StackPanel)VisualTreeHelper.GetParent(core)).Children[1]).Text);

            // The cores past their limit have the symbol too, not only the bold number.
            Assert.True(Descendants<StateMark>(view).Count(m => m.Size == 10 && m.State is BarState.Critical) >= 16);

            var ruler = Descendants<PeakRuler>(view).First(r => r.State == BarState.Critical);
            Assert.StartsWith("100 % of the scale, past the limit at 85 %", UIElementAutomationPeer.CreatePeerForElement(ruler).GetName(), StringComparison.Ordinal);
        });
        BindingErrors.AssertNone(errors);
        foreach (var bar in sensors)
        {
            bar.Dispose();
        }
    });

    [Fact]
    public void ReadingsForARow_SplitTheMaximumFromTheValue() => WpfApp.Run(true, () =>
    {
        var store = Store();
        var spec = new TileSpec { Type = WidgetType.Section, Section = "gpu", Layout = SectionLayouts.Part };
        using var hot = new ReadingBar(store.SensorsById[Id("GPU Core", SensorKind.Temperature)], spec, store.Display);
        Assert.Equal(("60 °C", "100", "limits 85 and 95", null, "", false), (hot.ValueText, hot.WidestNumber, hot.ScaleText, hot.ScaleToolTip, hot.WordsText, hot.IsLost));
        using var spot = new ReadingBar(store.SensorsById[Id("GPU Hot Spot", SensorKind.Temperature)], spec, store.Display);
        Assert.False(spot.IsLost); // a card may be switched off to save power
        store.SourceStatuses = [new("gpu", SourceStatus.Error, "The driver stopped answering.")];
        Assert.True(spot.IsLost);
        store.SourceStatuses = [];
        Assert.False(spot.IsLost);
        Assert.StartsWith("No reading since", spot.WordsText, StringComparison.Ordinal);
        using var power = new ReadingBar(store.SensorsById[Id("GPU Package", SensorKind.Power)], spec, store.Display);
        Assert.Equal("95 W", power.ValueText);
        Assert.DoesNotContain(" of ", power.WidestValue, StringComparison.Ordinal);
    });

    /// <summary>Where every symbol and ruler stands.</summary>
    private static List<Rect> Places(PartView view) =>
        [.. Descendants<FrameworkElement>(view).Where(e => e is StateMark or RulerBase && e.ActualWidth > 0)
            .Select(e => e.TransformToAncestor(view).TransformBounds(new Rect(e.RenderSize)))];

    [Fact]
    public void AMissingDevice_OffersItsButton_ACardDoesNot() => WpfApp.Run(true, () =>
    {
        var spec = new TileSpec { Type = WidgetType.Section, Section = "gpu", Layout = SectionLayouts.Part, Hardware = "lhm:/gpu-nvidia/7", HardwareName = "NVIDIA GeForce GT 1030" };
        using var tile = new TileViewModel(spec, Store(), null!);
        Assert.Equal("Part.Tile.Section", TileTemplateSelector.KeysOf(tile, newLook: true).First());
        BindingErrors.AssertNone(WpfApp.Show(() => new PartView { DataContext = tile }, 504, 324, shown =>
        {
            Assert.Contains(Descendants<TextBlock>(shown), t => t.Text == "Not found: GT 1030");
            var button = Assert.Single(Descendants<Button>(shown), b => b.Command == DashboardCanvas.ChooseDeviceCommand);
            Assert.Equal(0, button.ActualHeight); // the status line has it, for the whole card
        }));

        var cpu = new TileSpec { Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part, Hardware = "lhm:/intelcpu/7", HardwareName = "Intel Core i5-9400" };
        using var processor = new TileViewModel(cpu, Store(), null!);
        BindingErrors.AssertNone(WpfApp.Show(() => new PartView { DataContext = processor }, 504, 324, shown =>
        {
            var button = Assert.Single(Descendants<Button>(shown), b => b.Command == DashboardCanvas.ChooseDeviceCommand);
            Assert.True(button.ActualHeight > 0);
            Assert.Same(processor, button.CommandParameter);
        }));
    });

    [Theory]
    [InlineData("Peak 1.242", null, "peak 1.242")]
    [InlineData("Peak 1.242", "bare", "1.242")]
    [InlineData("", "bare", "")]
    public void APeak_IsWrittenForItsPlace(string text, string? parameter, string shown) =>
        Assert.Equal(shown, new PeakWordsConverter().Convert(text, typeof(string), parameter, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(1000, 0)]
    [InlineData(60, 1)]
    public void WordsThatDontFit_GiveWayToShorterOnes(double width, int shown) => WpfApp.Run(true, () =>
        BindingErrors.AssertNone(WpfApp.Show(() =>
        {
            var panel = new FirstThatFits();
            panel.Children.Add(new Border { Width = 200, Height = 10 });
            panel.Children.Add(new Border { Width = 50, Height = 10 });
            return panel;
        }, width, 40, view =>
        {
            var panel = (FirstThatFits)view;
            for (var i = 0; i < 2; i++)
            {
                Assert.Equal(i == shown, panel.Children[i].TranslatePoint(default, panel).Y < panel.ActualHeight);
            }
        })));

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
