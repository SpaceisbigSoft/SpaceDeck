using System.IO;
using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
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

    [Theory]
    [InlineData(1920, 480)]
    [InlineData(480, 480)]
    public void ResettingASmallScreensLayout_KeepsItsScreen(int width, int height) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var layout = width > height
            ? DefaultDashboard.CreateStarter(DashboardStarter.WideScreen, pc.Store.Sensors).Document
            : DefaultDashboard.CreateCoolerScreen(pc.Store.Sensors, null, width, height);
        var titles = layout.Tiles.Select(t => (t.Type, t.Col, t.Row, t.ColSpan, t.RowSpan)).ToList();
        pc.Dashboards.AddStarter(layout);
        var dashboard = pc.Dashboards.Selected!;
        dashboard.Document.Tiles.Clear();
        dashboard.Rebuild();

        pc.Dashboards.ResetSelected();
        Assert.Equal((width, height), (dashboard.Document.Screen!.Width, dashboard.Document.Screen.Height));
        Assert.Equal(titles, dashboard.Document.Tiles.Select(t => (t.Type, t.Col, t.Row, t.ColSpan, t.RowSpan)));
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

    private static string Unique(string name) => name == "Dashboard" ? "Dashboard 2" : name;

    [Fact]
    public void TheName_FollowsTheChoice_UntilOneIsTyped() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var model = new NewDashboardViewModel(pc.Store.Sensors, Unique);
        Assert.Equal([DashboardStarter.WideScreen, DashboardStarter.TallScreen, DashboardStarter.SquareScreen, DashboardStarter.Empty], model.Choices.Select(c => c.Starter));
        Assert.All(model.Choices, c => Assert.True(c.IsAvailable));
        Assert.Equal((DashboardStarter.Empty, "Dashboard 2", ""), (model.Selected.Starter, model.Name, model.NameHint));

        model.Selected = model.Choices[1];
        Assert.Equal("Tall small screen", model.Name);

        model.Name = "Dashboard";
        model.Selected = model.Choices[2];
        Assert.Equal("Dashboard", model.Name);
        Assert.Contains("Dashboard 2", model.NameHint, StringComparison.Ordinal);
        Assert.Equal("Dashboard 2", model.Create().Name);

        model.Name = " ";
        Assert.Equal("Square cooler screen", model.Create().Name);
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
        Assert.Equal(4, window.ChoiceList.Items.Count);
        Assert.True(window.ChoiceList.ActualHeight < 380); // it scrolls, and the buttons below it are inside the window
        window.ChoiceList.SelectedIndex = 0;
        WpfApp.Settle();
        Assert.Equal((DashboardStarter.WideScreen, "Wide small screen"), (model.Selected.Starter, window.NameBox.Text));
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
