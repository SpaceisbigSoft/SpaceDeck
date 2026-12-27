using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Tests;

/// <summary>"New dashboard" in the new look, and layouts made for a small monitor.</summary>
public sealed class NewDashboardTests
{
    /// <summary>The dashboard page with a processor and a graphics card, without a collector or the real settings.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
        private readonly string _previous = AppSettings.Directory;
        private readonly CollectorClient _client = new("SpaceDeck.App.Tests.None");

        public Pc()
        {
            AppSettings.UseDirectory(_folder);
            var settings = new AppSettings();
            var customizations = new SensorCustomizationService();
            Store = new SensorStore(_client, settings, customizations);
            var fans = new FanProfileService(settings);
            Repository = new DashboardRepository(Path.Combine(_folder, "dashboards"));
            Dashboards = new DashboardViewModel(Store, fans, Repository, new DialogService(Store, settings, fans), settings, new SensorLinker(customizations, settings));
            Store.ApplyCatalog(new SensorCatalog(1,
                [
                    new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
                    new HardwareInfo("gpu", "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
                ],
                [
                    new SensorInfo("cpu/t", "cpu", "CPU Package", SensorKind.Temperature, "", "lhm", null),
                    new SensorInfo("gpu/t", "gpu", "GPU Core", SensorKind.Temperature, "", "lhm", null),
                ]));
        }

        public SensorStore Store { get; }

        public DashboardRepository Repository { get; }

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

    private static SensorCatalog WithTheDriver(int version, bool board = true) => new(version,
        [
            new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"),
            new HardwareInfo("gpu", "NVIDIA GeForce RTX 3060 Ti", HardwareKind.Gpu, null, "lhm"),
            new HardwareInfo("chip", "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm"),
        ],
        [
            new SensorInfo("cpu/t", "cpu", "CPU Package", SensorKind.Temperature, "", "lhm", null),
            new SensorInfo("gpu/t", "gpu", "GPU Core", SensorKind.Temperature, "", "lhm", null),
            .. board
                ? new[]
                {
                    new SensorInfo("cpu/p", "cpu", "CPU Package", SensorKind.Power, "W", "lhm", null),
                    new SensorInfo("chip/v", "chip", "+12V", SensorKind.Voltage, "V", "lhm", 12f),
                }
                : [],
        ]);

    /// <summary>The first start came before the PawnIO driver: what it brings joins the dashboard, without a step for undo.</summary>
    [Fact]
    public void TheFirstDashboard_IsCompleted_WhenTheRestArrives() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var first = Assert.Single(pc.Dashboards.Dashboards);
        Assert.DoesNotContain(first.Document.Tiles, t => t.Title == "CPU power");

        pc.Store.ApplyCatalog(WithTheDriver(2));
        Assert.Contains(first.Document.Tiles, t => t.Title == "CPU power");
        Assert.Contains(first.Tiles, t => t.Spec.Type == WidgetType.Rails);
        Assert.Contains(Assert.Single(pc.Repository.LoadAll()).Tiles, t => t.Type == WidgetType.Rails);
        Assert.False(pc.Dashboards.UndoCommand.CanExecute(null));

        pc.Store.ApplyCatalog(WithTheDriver(3, board: false)); // gone for a while: its tiles wait
        Assert.Contains(first.Document.Tiles, t => t.Type == WidgetType.Rails);
    });

    [Fact]
    public void AFirstDashboardSomebodyChanged_StaysAsItIs() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var first = Assert.Single(pc.Dashboards.Dashboards);
        first.Name = "Mine";
        var before = DashboardRepository.Serialize(first.Document);
        pc.Store.ApplyCatalog(WithTheDriver(2));
        Assert.Equal(before, DashboardRepository.Serialize(first.Document));
    });

    [Fact]
    public void WhileTheLayoutIsEdited_NothingMoves_AndDoneCompletesIt() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var first = Assert.Single(pc.Dashboards.Dashboards);
        pc.Dashboards.IsEditing = true;
        pc.Store.ApplyCatalog(WithTheDriver(2));
        Assert.DoesNotContain(first.Document.Tiles, t => t.Type == WidgetType.Rails);
        pc.Dashboards.IsEditing = false;
        Assert.Contains(first.Document.Tiles, t => t.Type == WidgetType.Rails);
    });

    /// <summary>In the new look the first row is one step lower and the rest follows; a dashboard that is saved keeps its rows until it is reset.</summary>
    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 4)]
    public void TheDefaultDashboard_StartsWithARowAsHighAsItsNumbers(bool newLook, int rows) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc();
        var dashboard = Assert.Single(pc.Dashboards.Dashboards);
        pc.Store.ApplyCatalog(WithTheDriver(2));
        void AssertRows(int first)
        {
            var tiles = dashboard.Document.Tiles;
            Assert.All(tiles.Where(t => t.Type == WidgetType.BigNumber), t => Assert.Equal((0, first), (t.Row, t.RowSpan)));
            Assert.All(tiles.Where(t => t.Type == WidgetType.Sparkline), t => Assert.Equal((first, 4), (t.Row, t.RowSpan)));
            Assert.Equal((first + 4, 6), Assert.Single(tiles.Where(t => t.Type == WidgetType.Chart).Select(t => (t.Row, t.RowSpan))));
        }

        AssertRows(rows);
        foreach (var tile in dashboard.Document.Tiles)
        {
            (tile.Row, tile.RowSpan) = tile.Row == 0 ? (0, 5) : (tile.Row + 5 - rows, tile.RowSpan);
        }

        dashboard.Rebuild();
        pc.Store.ApplyCatalog(WithTheDriver(3));
        AssertRows(5);
        pc.Dashboards.ResetSelected();
        AssertRows(rows);
    });

    /// <summary>Made with a first row of four (an older version, or the classic look): it is completed as it is, twice too, and only a reset gives it the new one.</summary>
    [Fact]
    public void CompletingADashboard_KeepsItsFirstRowsHeight() => WpfApp.Run(false, () =>
    {
        using var pc = new Pc();
        var dashboard = Assert.Single(pc.Dashboards.Dashboards);
        SkinManager.Apply("MonochromeDark", newLook: true);
        int[] Rows() => [.. dashboard.Document.Tiles.Select(t => t.Row).Distinct().Order()];
        int[] Heights() => [.. dashboard.Document.Tiles.Where(t => t.Type == WidgetType.BigNumber).Select(t => t.RowSpan).Distinct()];
        Assert.Equal([4], Heights());
        Assert.True(AutomaticLayout.IsUntouched(dashboard.Document));

        pc.Store.ApplyCatalog(WithTheDriver(2));
        Assert.Contains(dashboard.Document.Tiles, t => t.Type == WidgetType.Rails);
        Assert.Equal([4], Heights());
        Assert.Equal([0, 4, 8], Rows());
        Assert.True(AutomaticLayout.IsUntouched(dashboard.Document));

        var more = WithTheDriver(3);
        pc.Store.ApplyCatalog(more with { Sensors = [.. more.Sensors, new SensorInfo("chip/f", "chip", "System Fan #1", SensorKind.Fan, "RPM", "lhm", null)] });
        Assert.Contains(dashboard.Document.Tiles, t => t.Type == WidgetType.Fans);
        Assert.Equal([0, 4, 8], Rows());

        pc.Dashboards.ResetSelected();
        Assert.Equal([3], Heights());
        Assert.Equal([0, 3, 7], Rows());
        Assert.True(AutomaticLayout.IsUntouched(dashboard.Document));
    });

    [Theory]
    [InlineData(1, 0, 0, 3)]
    [InlineData(1, 0, 0, 4)]
    [InlineData(0, 1, 0, 3)]
    [InlineData(0, 1, 0, 4)]
    [InlineData(0, 0, 1, 3)]
    [InlineData(0, 0, 1, 4)]
    public void TheFirstRowsHeight_IsReadFromWhatThereIs(int temperatures, int powers, int rails, int rows)
    {
        SensorItem Item(string id, HardwareKind hardware, SensorKind kind, string name, double? nominal = null) =>
            new(new SensorInfo(id, "h", name, kind, "", "lhm", nominal), "Hardware", hardware, new DisplayOptions());
        SensorItem[] sensors =
        [
            .. Enumerable.Repeat(Item("t", HardwareKind.Cpu, SensorKind.Temperature, "CPU Package"), temperatures),
            .. Enumerable.Repeat(Item("p", HardwareKind.Cpu, SensorKind.Power, "CPU Package"), powers),
            .. Enumerable.Repeat(Item("v", HardwareKind.SuperIo, SensorKind.Voltage, "+12V", 12), rails),
        ];
        Assert.Equal(rows, DefaultDashboard.TopRowsOf(DefaultDashboard.Create(sensors, topRows: rows)));
        Assert.Null(DefaultDashboard.TopRowsOf(DefaultDashboard.Create([])));
    }

    [Theory]
    [InlineData(1920, 480)]
    [InlineData(480, 480)]
    public void ResettingASmallScreensLayout_KeepsItsScreen(int width, int height) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var layout = width > height
            ? DefaultDashboard.CreateStarter(DashboardStarter.WideScreen, pc.Store.Sensors).Document
            : DefaultDashboard.CreateCoolerScreen(pc.Store.Sensors, null, width, height);
        pc.Dashboards.AddStarter(layout);
        var dashboard = pc.Dashboards.Selected!;
        dashboard.Document.Tiles.Clear();
        dashboard.Rebuild();

        pc.Dashboards.ResetSelected();
        Assert.Equal((width, height), (dashboard.Document.Screen!.Width, dashboard.Document.Screen.Height));
        var expected = DefaultDashboard.CreateStarter(DashboardStarters.For(dashboard.EffectiveScreen!), pc.Store.Sensors, dashboard.EffectiveScreen).Document.Tiles;
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Select(t => (t.Type, t.Col, t.Row, t.ColSpan, t.RowSpan)), dashboard.Document.Tiles.Select(t => (t.Type, t.Col, t.Row, t.ColSpan, t.RowSpan)));
    });

    [Fact]
    public void DiscardedChanges_AreSaid_WithTheirUndo() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var first = Assert.Single(pc.Dashboards.Dashboards);
        pc.Dashboards.IsEditing = true;
        first.Name = "Mine";
        pc.Dashboards.DiscardChangesCommand.Execute(null);
        Assert.Equal(("Main", false, true, "Changes discarded."),
            (first.Name, pc.Dashboards.IsEditing, pc.Dashboards.ShowLayoutSaved, pc.Dashboards.LayoutSavedText));
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal("Mine", first.Name);
    });

    [Fact]
    public void DiscardingChanges_BringsNoNewTiles_TheyComeWithTheNextSensors() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var first = Assert.Single(pc.Dashboards.Dashboards);
        pc.Dashboards.IsEditing = true;
        first.Name = "Mine";
        pc.Store.ApplyCatalog(WithTheDriver(2));
        pc.Dashboards.DiscardChangesCommand.Execute(null);
        Assert.Equal("Main", first.Name);
        Assert.DoesNotContain(first.Document.Tiles, t => t.Type == WidgetType.Rails);

        pc.Store.ApplyCatalog(WithTheDriver(3));
        Assert.Contains(first.Document.Tiles, t => t.Type == WidgetType.Rails);
    });

    private static string Unique(string name) => name == "Dashboard" ? "Dashboard 2" : name;

    [Fact]
    public void TheName_FollowsTheChoice_UntilOneIsTyped() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var model = new NewDashboardViewModel(pc.Store.Sensors, Unique);
        Assert.Equal([DashboardStarter.AllDevices, DashboardStarter.WideScreen, DashboardStarter.TallScreen, DashboardStarter.SquareScreen, DashboardStarter.Empty], model.Choices.Select(c => c.Starter));
        Assert.All(model.Choices, c => Assert.True(c.IsAvailable));
        Assert.Equal((DashboardStarter.Empty, "Dashboard 2", ""), (model.Selected.Starter, model.Name, model.NameHint));

        model.Selected = model.Choices[2];
        Assert.Equal("Tall small screen", model.Name);

        model.Name = "Dashboard";
        model.Selected = model.Choices[3];
        Assert.Equal("Dashboard", model.Name);
        Assert.Contains("Dashboard 2", model.NameHint, StringComparison.Ordinal);
        Assert.Equal("Dashboard 2", model.Create().Name);

        model.Name = " ";
        Assert.Equal("Square cooler screen", model.Create().Name);
    });

    [Fact]
    public void ForASmallScreen_TheConnectedKindIsChosen_AndCanBeShownThere() => WpfApp.Run(true, () =>
    {
        static ConnectedMonitor Monitor(double width, double height, bool isPrimary) =>
            new($@"\\.\DISPLAY{(isPrimary ? 1 : 2)}", [], null, null, new(0, 0, width, height), new(0, 0, width, height), 1, isPrimary);
        ConnectedMonitor[] monitors = [Monitor(2560, 1440, true), Monitor(480, 1920, false)];
        Assert.Equal(DashboardStarter.TallScreen, NewDashboardViewModel.SmallScreenFor(monitors));
        Assert.Equal(DashboardStarter.WideScreen, NewDashboardViewModel.SmallScreenFor([]));

        using var pc = new Pc();
        var model = new NewDashboardViewModel(pc.Store.Sensors, Unique, DashboardStarter.TallScreen, monitors);
        Assert.Equal((DashboardStarter.TallScreen, "Tall small screen", true, true), (model.Selected.Starter, model.Name, model.HasMonitor, model.ShowsAtOnce));
        model.OpensWindow = false;
        Assert.False(model.ShowsAtOnce);
        model.OpensWindow = true;
        model.Selected = model.Choices[0]; // no such monitor
        Assert.Equal((false, false), (model.HasMonitor, model.ShowsAtOnce));
    });

    [Fact]
    public void ALayoutSwitchedOffAndOn_KeepsItsSize() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var ordinary = pc.Dashboards.Dashboards[0];
        Assert.Equal(("Square layout", ""), (ordinary.ScreenLayoutLabel, ordinary.ScreenLayoutSize));
        pc.Dashboards.AddStarter(DefaultDashboard.CreateStarter(DashboardStarter.WideScreen, pc.Store.Sensors).Document);
        var wide = pc.Dashboards.Selected!;
        Assert.Equal(("Screen layout", "1920 × 480"), (wide.ScreenLayoutLabel, wide.ScreenLayoutSize));
        wide.IsMarkedScreenLayout = false;
        Assert.Null(wide.Document.Screen);
        wide.IsMarkedScreenLayout = true;
        Assert.Equal((1920, 480), (wide.Document.Screen!.Width, wide.Document.Screen.Height));
        ordinary.IsMarkedScreenLayout = true;
        Assert.Equal(("Square layout", "480 × 480"), (ordinary.ScreenLayoutLabel, ordinary.ScreenLayoutSize));
    });

    /// <summary>Also in a narrow window, where the rows wrap.</summary>
    [Theory]
    [InlineData(1100)]
    [InlineData(700)]
    [InlineData(420)]
    public void WhileEditing_EveryButtonStandsAtTheSamePlace_OnEveryDashboard(double width) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Dashboards.AddStarter(DefaultDashboard.CreateCoolerScreen(pc.Store.Sensors, null, 480, 480));
        pc.Dashboards.AddStarter(DefaultDashboard.CreateStarter(DashboardStarter.WideScreen, pc.Store.Sensors).Document);
        pc.Dashboards.IsEditing = true;
        BindingErrors.AssertNone(WpfApp.Show(() => new DashboardPage { DataContext = pc.Dashboards }, width, 900, page =>
        {
            string[] sizes = ["", "480 × 480", "1920 × 480"];
            var places = pc.Dashboards.Dashboards.Select((dashboard, i) =>
            {
                pc.Dashboards.Selected = dashboard;
                WpfApp.Settle();
                page.UpdateLayout();
                var note = Assert.Single(Texts(page), t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == "Selected.ScreenLayoutSize");
                Assert.Equal((sizes[i], true), (note.Text, note.IsVisible));
                return Places(page);
            }).ToList();
            Assert.Equal(3, places.Count);
            Assert.All(places, p => Assert.Equal(places[0], p));

            string[] commands = ["Add tile…", "Rename dashboard…", "Duplicate dashboard", "Background…", "Import…", "Export…", "Move tab left", "Move tab right"];
            string[] settings = ["Square layout", "Move groups to fill a wide window"];
            string[] last = ["Reset to default layout…", "Delete dashboard…"];
            pc.Dashboards.Selected = pc.Dashboards.Dashboards[0];
            WpfApp.Settle();
            page.UpdateLayout();
            var y = Controls(page).ToDictionary(c => (string)c.Content, c => Place(c, page).Y);
            Assert.True(commands.Max(c => y[c]) < settings.Min(c => y[c]));
            Assert.True(settings.Max(c => y[c]) < last.Min(c => y[c]));
            Assert.False(Controls(page).Single(c => Equals(c.Content, "Move tab left")).IsEnabled);
            Assert.True(Controls(page).Single(c => Equals(c.Content, "Move tab right")).IsEnabled);
            if (width > 1000)
            {
                Assert.Single(commands.Select(c => y[c]).Distinct());
            }
        }));

        static List<(double, double)> Places(FrameworkElement page) => [.. Controls(page).Select(c => Place(c, page)).Select(p => (Math.Round(p.X, 2), Math.Round(p.Y, 2)))];

        static Point Place(ContentControl control, FrameworkElement page) => control.TranslatePoint(default, page);
    });

    /// <summary>The page's own visible buttons and check boxes, in order, without those of the tiles.</summary>
    private static IEnumerable<ContentControl> Controls(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ContentControl { IsVisible: true } control and (Button or CheckBox))
            {
                yield return control;
            }
            else if (child is not DashboardCanvas)
            {
                foreach (var below in Controls(child))
                {
                    yield return below;
                }
            }
        }
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject root) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root))
        .Select(i => VisualTreeHelper.GetChild(root, i)).Where(c => c is not DashboardCanvas).SelectMany(c => c is TextBlock text ? [text] : Texts(c));

    /// <summary>Shown by a cooler without being marked: the box is not ticked, and names the screen whose frame is there and that ticking keeps.</summary>
    [Theory]
    [InlineData(480, 480, "Square layout", "480 × 480")]
    [InlineData(1920, 480, "Screen layout", "1920 × 480")]
    public void ADashboardACoolerShows_NamesThatScreen_WithoutBeingMarked(int width, int height, string label, string size) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var dashboard = pc.Dashboards.Dashboards[0];
        dashboard.ScreenUse = new DashboardScreen { Width = width, Height = height };
        Assert.Equal((false, label, size), (dashboard.IsMarkedScreenLayout, dashboard.ScreenLayoutLabel, dashboard.ScreenLayoutSize));
        Assert.Equal($"Not for a {label.ToLowerInvariant()}: its tiles stay inside.", dashboard.MoveGroupsNote);

        dashboard.IsMarkedScreenLayout = true;
        Assert.Equal((width, height), (dashboard.Document.Screen!.Width, dashboard.Document.Screen.Height));
        Assert.Equal((label, size), (dashboard.ScreenLayoutLabel, dashboard.ScreenLayoutSize));

        dashboard.IsMarkedScreenLayout = false;
        dashboard.ScreenUse = null;
        Assert.Equal((label, size), (dashboard.ScreenLayoutLabel, dashboard.ScreenLayoutSize)); // ticked again it is the same
    });

    [Fact]
    public void TheNoteBesideMoveGroups_SaysWhyItCannotBeUsed() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var dashboard = pc.Dashboards.Dashboards[0];
        Assert.Equal(DashboardDocumentViewModel.MoveGroupsHelp, dashboard.MoveGroupsNote);
        var told = new List<string?>();
        dashboard.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        dashboard.IsMarkedScreenLayout = true;
        Assert.Equal("Not for a square layout: its tiles stay inside.", dashboard.MoveGroupsNote);
        Assert.Contains(nameof(dashboard.MoveGroupsNote), told);
        Assert.Contains(nameof(dashboard.ScreenLayoutSize), told);
    });

    [Fact]
    public void WithoutSensors_OnlyEmptyCanBeChosen_AndTheOthersSayWhy()
    {
        var model = new NewDashboardViewModel([], n => n);
        Assert.Equal(DashboardStarter.Empty, model.Selected.Starter);
        Assert.All(model.Choices.SkipLast(1), c => Assert.True(!c.IsAvailable && c.LeftOut.StartsWith("SpaceDeck has no readings yet", StringComparison.Ordinal)));
    }

    [Fact]
    public void AStarter_IsOneStep_AndLeavesTheOthersAlone() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var first = Assert.Single(pc.Dashboards.Dashboards);
        var before = DashboardRepository.Serialize(first.Document);

        pc.Dashboards.AddStarter(DefaultDashboard.CreateStarter(DashboardStarter.WideScreen, pc.Store.Sensors).Document);
        Assert.Equal((2, "Wide small screen", false), (pc.Dashboards.Dashboards.Count, pc.Dashboards.Selected!.Name, pc.Dashboards.IsEditing));
        Assert.False(pc.Dashboards.Selected.MoveGroups);
        Assert.Equal(before, DashboardRepository.Serialize(first.Document));
        Assert.Equal(["cpu", "gpu"], pc.Dashboards.Selected.Document.Tiles.Select(t => t.Section));

        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Same(first, Assert.Single(pc.Dashboards.Dashboards));
        Assert.Single(pc.Repository.LoadAll());

        pc.Dashboards.AddStarter(new DashboardDocument { Name = first.Name });
        Assert.Equal(($"{first.Name} 2", true), (pc.Dashboards.Selected!.Name, pc.Dashboards.IsEditing)); // empty: opened for editing
        Assert.True(pc.Dashboards.Selected.MoveGroups);
    });

    [Fact]
    public void DiscardedChanges_CanBeUndone_WithoutEditingAgain() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var dashboard = Assert.Single(pc.Dashboards.Dashboards);
        var before = dashboard.Name;
        pc.Dashboards.IsEditing = true;
        dashboard.Name = "Changed";

        pc.Dashboards.DiscardChangesCommand.Execute(null);
        Assert.Equal((before, false, true, "Changes discarded."),
            (dashboard.Name, pc.Dashboards.IsEditing, pc.Dashboards.ShowLayoutSaved, pc.Dashboards.LayoutSavedText));
        Assert.Equal(before, Assert.Single(pc.Repository.LoadAll()).Name);

        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(("Changed", false), (dashboard.Name, pc.Dashboards.ShowLayoutSaved));
        Assert.Equal("Changed", Assert.Single(pc.Repository.LoadAll()).Name);

        pc.Dashboards.IsEditing = true;
        dashboard.Name = "Again";
        pc.Dashboards.IsEditing = false;
        Assert.Equal("Layout saved.", pc.Dashboards.LayoutSavedText);
    });

    [Fact]
    public void AnArrowKeysMove_AndTheNextChange_AreTwoSteps() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var dashboard = Assert.Single(pc.Dashboards.Dashboards);
        var tile = dashboard.Tiles[0];
        var (id, row) = (tile.Id, tile.Spec.Row);
        dashboard.Nudge(tile, CellRect.Of(tile.Spec) with { Row = row + 1 });
        dashboard.Name = "Changed";

        pc.Dashboards.UndoCommand.Execute(null);
        Assert.NotEqual("Changed", dashboard.Name);
        Assert.Equal(row + 1, dashboard.Document.Tiles.Single(t => t.Id == id).Row);
        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Equal(row, dashboard.Document.Tiles.Single(t => t.Id == id).Row);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDialog_Loads_AndFitsTheScreen(bool newLook) => WpfApp.Run(newLook, () =>
    {
        using var pc = new Pc();
        using var errors = new BindingErrors();
        var model = new NewDashboardViewModel(pc.Store.Sensors, Unique);
        var window = new NewDashboardWindow(model) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, ShowActivated = false };
        window.Show();
        window.MaxHeight = 420;
        WpfApp.Settle();
        Assert.True(window.ActualHeight <= 420);
        Assert.Equal(5, window.ChoiceList.Items.Count);
        Assert.True(window.ChoiceList.ActualHeight < 380); // it scrolls, and the buttons below it are inside the window
        window.ChoiceList.SelectedIndex = 0;
        WpfApp.Settle();
        Assert.Equal((DashboardStarter.AllDevices, "Devices"), (model.Selected.Starter, window.NameBox.Text));
        window.Close();
        if (newLook)
        {
            errors.AssertNone();
        }
    });

    [Theory]
    [InlineData(DashboardStarter.WideScreen, 1920, 480, 1.88)]
    [InlineData(DashboardStarter.TallScreen, 480, 1920, 1.925)]
    [InlineData(DashboardStarter.SquareScreen, 480, 480, 1)] // a cooler's layout keeps its size in a window
    [InlineData(DashboardStarter.Empty, 1920, 480, 1)]
    public void AMonitorsLayout_FillsItsWindow(DashboardStarter starter, double width, double height, double scale) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        pc.Dashboards.AddStarter(DefaultDashboard.CreateStarter(starter, pc.Store.Sensors).Document);
        DashboardCanvas? canvas = null;
        WpfApp.Show(() => canvas = new DashboardCanvas { FillsMonitor = true, IsEditable = false, DataContext = pc.Dashboards.Selected }, width, height,
            _ =>
            {
                Assert.Equal(scale, canvas!.EffectiveScale, 3);
                if (scale > 1)
                {
                    Assert.True(((ScrollViewer)canvas.FindName("Scroller")).ComputedVerticalScrollBarVisibility != Visibility.Visible);
                    canvas.DataContext = pc.Dashboards.Dashboards[0]; // an ordinary one after it is as large as ever
                    Assert.Equal(1, canvas.EffectiveScale, 3);
                }
            });
    });
}
