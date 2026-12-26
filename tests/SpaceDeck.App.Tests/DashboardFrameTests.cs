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

/// <summary>What is around a dashboard's tiles: the lows and peaks line, the status line's button.</summary>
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
            : this(true, dashboards)
        {
        }

        public Pc(bool hasSensors, DashboardDocument[] dashboards)
        {
            AppSettings.UseDirectory(_folder);
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, Settings, customizations);
            if (hasSensors)
            {
                Store.ApplyCatalog(new SensorCatalog(1, [new HardwareInfo(Cpu, "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm")],
                    [
                        new SensorInfo(Package, Cpu, "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                        new SensorInfo(Load, Cpu, "CPU Total", SensorKind.Load, "%", "lhm", null),
                    ]));
                Store.ShowSettling(false);
                Store.SensorsById[Package].Update(69, 40, 80, 1000);
            }

            var repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            foreach (var dashboard in dashboards)
            {
                repository.Save(dashboard);
            }

            var fans = new FanProfileService(Settings);
            Dashboards = new DashboardViewModel(Store, fans, repository, Dialogs = new DialogService(Store, Settings, fans), Settings, new SensorLinker(customizations, Settings));
        }

        public AppSettings Settings { get; } = new();

        public SensorStore Store { get; }

        public DashboardViewModel Dashboards { get; }

        public DialogService Dialogs { get; }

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

    private static DashboardDocument Document(params TileSpec[] tiles) => new() { Name = "Test", Tiles = [.. tiles] };

    private static TileSpec Tile(WidgetType type, int row, params string[] sensors) => new() { Type = type, Row = row, ColSpan = 6, RowSpan = 4, Sensors = [.. sensors] };

    [Fact]
    public void ATabAtTheEnd_CannotMoveOn() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(Tile(WidgetType.Clock, 0)), Document(Tile(WidgetType.Clock, 0)));
        var tabs = pc.Dashboards;
        tabs.Selected = tabs.Dashboards[0];
        Assert.Equal((false, true), Can());
        tabs.MoveRightCommand.Execute(null);
        Assert.Equal((true, false), Can());
        tabs.Selected = tabs.Dashboards[0];
        Assert.Equal((false, true), Can());

        (bool, bool) Can() => (tabs.MoveLeftCommand.CanExecute(null), tabs.MoveRightCommand.CanExecute(null));
    });

    [Fact]
    public void Reset_IsForEverySensorOfTheDashboard_AlsoASectionsOwn() => WpfApp.Run(true, () =>
    {
        var section = Tile(WidgetType.Section, 0);
        section.Section = "cpu";
        using var pc = new Pc(Document(section));
        Assert.Equal([Load, Package], pc.Dashboards.Dashboards[0].SensorIds().Order(StringComparer.Ordinal));
    });

    [Fact]
    public void TheLowsAndPeaksLine_FollowsTheService() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(Tile(WidgetType.BigNumber, 0, Package)));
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
        using var pc = new Pc(Document(Tile(WidgetType.BigNumber, 0, Package)), Document(Tile(WidgetType.BigNumber, 0, "lhm:/gpu-nvidia/0/temperature/0")));
        var (whole, broken) = (pc.Dashboards.Dashboards.First(d => d.Tiles[0].MissingCount == 0), pc.Dashboards.Dashboards.First(d => d.Tiles[0].MissingCount == 1));
        var action = new StatusAction(StatusActionKind.ShowDashboard, "Show dashboard", DashboardId: broken.Id);
        pc.Dashboards.Selected = broken;
        Assert.True(pc.Dashboards.IsShowing(action));
        Assert.True(pc.Dashboards.IsShowing(action with { DashboardId = whole.Id })); // it has a tile to repair itself
        Assert.False(pc.Dashboards.IsShowing(action with { DashboardId = whole.Id, Device = "RTX 3060 Ti" })); // that card's tiles are elsewhere
        pc.Dashboards.Selected = whole;
        Assert.False(pc.Dashboards.IsShowing(action));
        Assert.False(pc.Dashboards.IsShowing(new StatusAction(StatusActionKind.ShowGraph, "Show graph", Package)));
    });

    /// <summary>Every binding of the page and of the own window.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePageAndTheWindow_LoadWithoutBindingErrors(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc(Document(Tile(WidgetType.Clock, 0)));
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
        window.Close();
        errors.AssertNone();
    });

    [Fact]
    public void AMinimizedWindow_ComesBack_AsItWas() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(Tile(WidgetType.Clock, 0)));
        var dashboard = pc.Dashboards.Dashboards[0];
        pc.Dialogs.OpenDashboardWindow(dashboard);
        var window = Application.Current.Windows.OfType<DashboardWindow>().Single(w => ReferenceEquals(w.Home, dashboard));
        try
        {
            window.WindowState = WindowState.Maximized;
            WpfApp.Settle();
            window.WindowState = WindowState.Minimized;
            WpfApp.Settle();
            Assert.False(window.IsOnScreen);
            pc.Dialogs.ToggleDashboardWindows(); // minimized counts as hidden
            Assert.Equal((true, WindowState.Maximized), (window.IsOnScreen, window.WindowState));
            pc.Dialogs.ToggleDashboardWindows();
            Assert.False(window.IsVisible);

            pc.Dialogs.ToggleDashboardWindows();
            window.WindowState = WindowState.Minimized;
            WpfApp.Settle();
            pc.Dialogs.OpenDashboardWindow(dashboard);
            Assert.Equal((true, WindowState.Maximized), (window.IsOnScreen, window.WindowState));

            window.WindowState = WindowState.Minimized;
            window.Hide(); // hidden while minimized
            WpfApp.Settle();
            pc.Dialogs.ToggleDashboardWindows();
            Assert.Equal((true, WindowState.Maximized), (window.IsOnScreen, window.WindowState));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>"Restore my old layout" doesn't say that windows open, so none do.</summary>
    [Fact]
    public void ARestoredDashboard_HasItsWindowsPlace_ButNoOpenWindow() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(Tile(WidgetType.Clock, 0)));
        var dashboard = pc.Dashboards.Dashboards[0];
        pc.Dialogs.OpenDashboardWindow(dashboard);
        var state = pc.Settings.DashboardWindows[dashboard.Id];
        pc.Dialogs.CloseDashboardWindow(dashboard);
        Assert.Empty(pc.Settings.DashboardWindows);

        pc.Dialogs.ReturnDashboardWindow(dashboard, reopen: false);
        Assert.Same(state, pc.Settings.DashboardWindows[dashboard.Id]);
        Assert.False(state.Open);
        Assert.DoesNotContain(Application.Current.Windows.OfType<DashboardWindow>(), w => ReferenceEquals(w.Home, dashboard));
    });

    /// <summary>Redo of "add" goes the way of undoing "delete", without its question.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADashboardThatComesBack_HasItsWindowAgain(bool isOpen) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(Document(Tile(WidgetType.Clock, 0)));
        pc.Dashboards.AddStarter(Document(Tile(WidgetType.Clock, 0)));
        var added = pc.Dashboards.Selected!;
        pc.Dialogs.OpenDashboardWindow(added);
        var state = pc.Settings.DashboardWindows[added.Id];
        state.RotateSeconds = 60;
        DashboardWindow? Window() => Application.Current.Windows.OfType<DashboardWindow>().SingleOrDefault(w => w.Home.Id == added.Id);
        if (!isOpen)
        {
            Window()!.Close();
        }

        try
        {
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Null(Window());
            Assert.Empty(pc.Settings.DashboardWindows);

            pc.Dashboards.RedoCommand.Execute(null);
            Assert.Same(state, pc.Settings.DashboardWindows[added.Id]);
            Assert.Equal((isOpen, isOpen), (Window() is not null, state.Open));
            Assert.Equal(isOpen, Assert.Single(pc.Dialogs.DashboardWindowList()).IsOpen);
        }
        finally
        {
            Window()?.Close();
        }
    });

    /// <summary>"Doesn't fit — hide some rows" is for rows that are there, not for the room kept while waiting for them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSidebarsHint_WaitsForTheRows(bool hasSensors) => WpfApp.Run(true, () =>
    {
        var section = Tile(WidgetType.Section, 0);
        (section.Section, section.RowSpan) = ("cpu", 12);
        using var pc = new Pc(hasSensors, [Document(section)]);
        WpfApp.Show(() => new DashboardCanvas { Stacked = true, IsEditable = false, DataContext = pc.Dashboards.Dashboards[0] }, 270, 50, shown =>
        {
            var canvas = (DashboardCanvas)shown;
            canvas.SetContentSize(fitToHeight: true, 1);
            Assert.True(canvas.EffectiveScale < 1);
            Assert.Equal(hasSensors ? Visibility.Visible : Visibility.Collapsed, ((TextBlock)canvas.FindName("FitHint")).Visibility);
        });
    });

    /// <summary>Room kept for rows still to come is never more than the window has: no scroll bar, every section in sight.</summary>
    [Fact]
    public void WhileStarting_TheSidebarDoesNotScroll() => WpfApp.Run(true, () =>
    {
        var (cpu, gpu) = (Tile(WidgetType.Section, 0), Tile(WidgetType.Section, 12));
        (cpu.Section, cpu.RowSpan, gpu.Section, gpu.RowSpan) = ("cpu", 12, "gpu", 6);
        using var pc = new Pc(false, [Document(cpu, gpu)]);
        WpfApp.Show(() => new DashboardCanvas { Stacked = true, IsEditable = false, DataContext = pc.Dashboards.Dashboards[0] }, 270, 600, shown =>
        {
            var canvas = (DashboardCanvas)shown;
            var scroller = (ScrollViewer)canvas.FindName("Scroller");
            WpfApp.Settle();
            canvas.UpdateLayout();
            Assert.True(scroller.ScrollableHeight > 0); // 18 rows
            for (var i = 0; i < 2; i++)
            {
                canvas.SetContentSize(fitToHeight: true, 1); // the second time it measures what the first one made
                canvas.UpdateLayout();
                WpfApp.Settle();
                Assert.Equal(0, scroller.ScrollableHeight);
                Assert.InRange(scroller.ExtentHeight, 500, 600); // and the shape stays: the sections still fill the window
            }
        });
    });

    /// <summary>The frame of a tile in the first column isn't cut off, and no tile moves for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhileEditing_TheFirstColumnsFramesHaveRoom(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc(Document(Tile(WidgetType.Clock, 0)));
        var dashboard = pc.Dashboards.Dashboards[0];
        WpfApp.Show(() => new DashboardCanvas { DataContext = dashboard }, 1100, 700, shown =>
        {
            var scroller = (ScrollViewer)((DashboardCanvas)shown).FindName("Scroller");
            var tiles = (ItemsControl)((DashboardCanvas)shown).FindName("TilesHost");
            foreach (var isEditing in new[] { false, true, false })
            {
                dashboard.IsEditing = isEditing;
                WpfApp.Settle();
                shown.UpdateLayout();
                Assert.Equal(0, tiles.TranslatePoint(default, shown).X);
                Assert.Equal(isEditing ? 8 : 0, tiles.TranslatePoint(default, scroller).X);
            }
        });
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
