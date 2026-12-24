using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Tests;

/// <summary>What is around a dashboard's tiles: its style's colours, the lows and peaks line, the status line's button.</summary>
public sealed class DashboardFrameTests
{
    private const string Cpu = "lhm:/intelcpu/0";
    private const string Package = Cpu + "/temperature/0";
    private const string Load = Cpu + "/load/0";

    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

        public Pc(params DashboardDocument[] dashboards)
        {
            AppSettings.UseDirectory(_folder);
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, Settings, customizations);
            Store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
                [
                    new SensorInfo(Package, Cpu, "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                    new SensorInfo(Load, Cpu, "CPU Total", SensorKind.Load, "%", "lhm", null),
                ]));
            Store.ShowSettling(false);
            Store.SensorsById[Package].Update(69, 40, 80, 1000);
            var repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            foreach (var dashboard in dashboards)
            {
                repository.Save(dashboard);
            }

            var fans = new FanProfileService(Settings);
            Dashboards = new DashboardViewModel(Store, fans, repository, new DialogService(Store, Settings, fans), Settings, new SensorLinker(customizations, Settings));
        }

        public AppSettings Settings { get; } = new();

        public SensorStore Store { get; }

        public DashboardViewModel Dashboards { get; }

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

    private static DashboardDocument Document(string? style, params TileSpec[] tiles) => new() { Name = "Test", Style = style, Tiles = [.. tiles] };

    private static TileSpec Tile(WidgetType type, int row, params string[] sensors) => new() { Type = type, Row = row, ColSpan = 6, RowSpan = 4, Sensors = [.. sensors] };

    /// <summary>A brush the style forgot would come from a light skin, dark on dark.</summary>
    [Theory]
    [InlineData(DashboardStyles.Headroom)]
    [InlineData(DashboardStyles.QuietRuler)]
    public void AStyle_HasAColourForEveryBrushOfTheSkins(string style) => WpfApp.Run(true, () =>
    {
        var overlay = StyleSkin.Overlay(style)!;
        var brushes = Application.Current.Resources.MergedDictionaries.SelectMany(d => d.Keys.OfType<string>().Where(k => k.StartsWith("Skin.", StringComparison.Ordinal) && d[k] is Brush));
        Assert.Empty(brushes.Except(overlay.Keys.OfType<string>()));

        Color Of(string key) => ((SolidColorBrush)overlay["Skin." + key]).Color;
        var ground = Of("Background");
        double Contrast(string key) => ColorContrast.Ratio(Of(key).R, Of(key).G, Of(key).B, ground.R, ground.G, ground.B);
        Assert.All(["Text", "TextMuted", "TextFaint", "Warning", "Critical"], key => Assert.True(Contrast(key) >= 4.5, key));
        Assert.All(["Series.1", "Series.2", "Series.3", "Series.4", "Series.5", "Control.Edge"], key => Assert.True(Contrast(key) >= 3, key));
    });

    [Fact]
    public void AStyle_ColoursItsOwnDashboardOnly() => WpfApp.Run(true, () =>
    {
        SkinManager.Apply("Monochrome", newLook: true); // light
        using var pc = new Pc(Document(DashboardStyles.Headroom, Tile(WidgetType.Bar, 0, Package), Tile(WidgetType.Chart, 4, Package, Load), Tile(WidgetType.List, 8, Package)));
        var dashboard = pc.Dashboards.Dashboards[0];
        var ink = StyleSkin.Brush(DashboardStyles.Headroom, "Skin.Fill");
        Assert.NotSame(ink, SkinManager.Brush("Skin.Fill"));
        Assert.Same(ink, dashboard.Tiles[0].Reading!.Bar.Fill);
        Assert.Same(StyleSkin.Brush(DashboardStyles.Headroom, "Skin.Line"), dashboard.Tiles[1].TrendLines[0].Brush);

        var errors = WpfApp.Show(() => new DashboardCanvas { DataContext = dashboard }, 1100, 700, canvas =>
        {
            Assert.Same(ink, canvas.FindResource("Skin.Fill"));
            Assert.Equal(DashboardStyles.Headroom, StyleSkin.GetKey(canvas));
            Assert.Same(StyleSkin.Brush(DashboardStyles.Headroom, "Skin.Text"), ((DashboardCanvas)canvas).Foreground);

            dashboard.Style = DashboardDocumentViewModel.Styles[0];
            WpfApp.Settle();
            Assert.Same(SkinManager.Brush("Skin.Fill"), canvas.FindResource("Skin.Fill"));
        });
        BindingErrors.AssertNone(errors);
        Assert.Same(SkinManager.Brush("Skin.Fill"), dashboard.Tiles[0].Reading!.Bar.Fill);
    });

    [Fact]
    public void ChangingTheStyle_RebuildsTheTiles_AndCanBeUndone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(null, Tile(WidgetType.BigNumber, 0, Package)));
        var dashboard = pc.Dashboards.Dashboards[0];
        var before = dashboard.Tiles[0];
        Assert.DoesNotContain("Quiet.Tile.BigNumber", TileTemplateSelector.KeysOf(before, newLook: true));

        dashboard.Style = DashboardDocumentViewModel.Styles.First(s => s.Value == DashboardStyles.QuietRuler);
        Assert.NotSame(before, dashboard.Tiles[0]);
        Assert.Equal("Quiet.Tile.BigNumber", TileTemplateSelector.KeysOf(dashboard.Tiles[0], newLook: true).First());
        Assert.Equal((DashboardStyles.QuietRuler, true), (dashboard.ShownStyle, dashboard.HasShownStyle));
        Assert.Equal("Undo: style Quiet Ruler", pc.Dashboards.UndoText);

        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal((null, "As the app"), (dashboard.Document.Style, dashboard.Style!.Label));
        Assert.DoesNotContain("Quiet.Tile.BigNumber", TileTemplateSelector.KeysOf(dashboard.Tiles[0], newLook: true));
    });

    [Fact]
    public void TheClassicLook_AndAnUnknownStyle_ShowNoStyle()
    {
        WpfApp.Run(false, () =>
        {
            using var pc = new Pc(Document(DashboardStyles.Headroom, Tile(WidgetType.BigNumber, 0, Package)));
            var dashboard = pc.Dashboards.Dashboards[0];
            Assert.Null(dashboard.ShownStyle);
            Assert.Null(dashboard.Tiles[0].Spec.ShownStyle);
            SkinManager.Apply("MonochromeDark", newLook: true);
            Assert.Equal(DashboardStyles.Headroom, dashboard.ShownStyle);
        });
        WpfApp.Run(true, () =>
        {
            using var pc = new Pc(Document("from-a-newer-version", Tile(WidgetType.BigNumber, 0, Package)));
            var dashboard = pc.Dashboards.Dashboards[0];
            Assert.Null(dashboard.ShownStyle);
            dashboard.Style = DashboardDocumentViewModel.Styles[0];
            Assert.Equal("from-a-newer-version", dashboard.Document.Style); // "As the app" was shown already
        });
    }

    [Fact]
    public void Reset_IsForEverySensorOfTheDashboard_AlsoASectionsOwn() => WpfApp.Run(true, () =>
    {
        var section = Tile(WidgetType.Section, 0);
        section.Section = "cpu";
        using var pc = new Pc(Document(null, section));
        Assert.Equal([Load, Package], pc.Dashboards.Dashboards[0].SensorIds().Order(StringComparer.Ordinal));
    });

    [Fact]
    public void TheLowsAndPeaksLine_FollowsTheService() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(null, Tile(WidgetType.BigNumber, 0, Package)));
        var dashboard = pc.Dashboards.Dashboards[0];
        Assert.Equal(("", true), (dashboard.PeaksSinceText, dashboard.CanEverResetPeaks)); // not connected yet: keeps its room
        var errors = WpfApp.Show(() => new PeaksLine { DataContext = dashboard }, 400, 40, view =>
        {
            var line = (DockPanel)((PeaksLine)view).Content;
            Assert.Equal(Visibility.Hidden, line.Visibility);

            var start = DateTimeOffset.Now.AddSeconds(-5).ToUnixTimeMilliseconds();
            pc.Store.CollectorProtocolVersion = ProtocolInfo.Version;
            pc.Store.ConnectionState = ConnectionState.Connected;
            pc.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, true, 3600, true, true, "", null, StartedUnixMs: start);
            WpfApp.Settle();
            Assert.Equal(Visibility.Visible, line.Visibility);
            Assert.StartsWith("Lows and peaks since ", dashboard.PeaksSinceText, StringComparison.Ordinal);
            Assert.True(dashboard.ResetPeaksCommand.CanExecute(null));

            pc.Store.CollectorProtocolVersion = ProtocolInfo.LongHistoryVersion - 1;
            WpfApp.Settle();
            Assert.Equal(Visibility.Collapsed, line.Visibility);
        });
        BindingErrors.AssertNone(errors);
    });

    [Fact]
    public void ShowDashboard_IsNotOfferedOnIt() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(null, Tile(WidgetType.BigNumber, 0, Package)), Document(null, Tile(WidgetType.BigNumber, 0, "lhm:/gpu-nvidia/0/temperature/0")));
        var (whole, broken) = (pc.Dashboards.Dashboards.First(d => d.Tiles[0].MissingCount == 0), pc.Dashboards.Dashboards.First(d => d.Tiles[0].MissingCount == 1));
        var action = new StatusAction(StatusActionKind.ShowDashboard, "Show dashboard", DashboardId: broken.Id);
        pc.Dashboards.Selected = broken;
        Assert.True(pc.Dashboards.IsShowing(action));
        Assert.True(pc.Dashboards.IsShowing(action with { DashboardId = whole.Id })); // it has a tile to repair itself
        pc.Dashboards.Selected = whole;
        Assert.False(pc.Dashboards.IsShowing(action));
        Assert.False(pc.Dashboards.IsShowing(new StatusAction(StatusActionKind.ShowGraph, "Show graph", Package)));
    });

    /// <summary>Every binding of the page and of the own window, plain and with a style.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(null, false)]
    [InlineData(DashboardStyles.Headroom, true)]
    [InlineData(DashboardStyles.QuietRuler, true)]
    public void ThePageAndTheWindow_LoadWithoutBindingErrors(string? style, bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc(Document(style, Tile(WidgetType.Clock, 0)));
        pc.Dashboards.Selected = pc.Dashboards.Dashboards[0];
        if (newLook)
        {
            pc.Dashboards.IsEditing = true;
            BindingErrors.AssertNone(WpfApp.Show(() => new DashboardPage { DataContext = pc.Dashboards }, 1100, 700));
        }

        using var errors = new BindingErrors();
        var state = new DashboardWindowState();
        var window = new DashboardWindow(state, () => { }, pc.Dashboards.Dashboards[0], () => pc.Dashboards.Dashboards, pc.Store);
        window.Measure(new Size(1200, 800));
        WpfApp.Settle();
        Assert.Equal(style is not null, window.Height != 800 || window.Width != 1280); // the first time, a style's window fits its tiles
        window.Close();
        errors.AssertNone();
    });

    /// <summary>Until the sensors are known a section has no rows; the sidebar keeps its shape.</summary>
    [Fact]
    public void WhileStarting_ASidebarSectionKeepsItsHeight()
    {
        foreach (var newLook in new[] { true, false })
        {
            WpfApp.Run(newLook, () =>
            {
                using var client = new CollectorClient("SpaceDeck.App.Tests.None");
                var store = new SensorStore(client, new AppSettings(), new SensorCustomizationService());
                using var tile = new TileViewModel(new TileSpec { Type = WidgetType.Section, Section = "cpu", RowSpan = 9 }, store, null!);
                Assert.Equal(!newLook, tile.FitsContent);
            });
        }
    }
}
