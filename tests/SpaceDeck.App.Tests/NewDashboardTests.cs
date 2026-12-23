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

    private static string Unique(string name) => name == "By part" ? "By part 2" : name;

    [Fact]
    public void TheName_FollowsTheChoice_UntilOneIsTyped() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var model = new NewDashboardViewModel(pc.Store.Sensors, Unique);
        Assert.Equal((DashboardStarter.ByPart, "By part 2", ""), (model.Selected.Starter, model.Name, model.NameHint));

        model.Selected = model.Choices[1];
        Assert.Equal("Headroom", model.Name);

        model.Name = "By part";
        model.Selected = model.Choices[2];
        Assert.Equal("By part", model.Name);
        Assert.Contains("By part 2", model.NameHint, StringComparison.Ordinal);
        Assert.Equal(("By part 2", DashboardStyles.QuietRuler), (model.Create().Name, model.Create().Style));

        model.Name = " ";
        Assert.Equal("Quiet Ruler", model.Create().Name);
    });

    [Fact]
    public void AStyleIsAsked_OnlyForAScreen() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc();
        var model = new NewDashboardViewModel(pc.Store.Sensors, Unique);
        Assert.False(model.ShowsStyles);
        model.Selected = model.Choices.Single(c => c.Starter == DashboardStarter.WideScreen);
        Assert.True(model.ShowsStyles);
        model.IsHeadroom = true;
        Assert.Equal((false, DashboardStyles.Headroom), (model.IsPlain, model.Create().Style));
        model.Selected = model.Choices[0];
        Assert.Null(model.Create().Style); // By part has none, whatever was chosen for the screen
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

        pc.Dashboards.AddStarter(DefaultDashboard.CreateStarter(DashboardStarter.ByPart, pc.Store.Sensors).Document);
        Assert.Equal((2, "By part", false), (pc.Dashboards.Dashboards.Count, pc.Dashboards.Selected!.Name, pc.Dashboards.IsEditing));
        Assert.True(pc.Dashboards.Selected.MoveGroups);
        Assert.Equal(before, DashboardRepository.Serialize(first.Document));
        Assert.Equal(["Intel Core i9-14900K", "NVIDIA GeForce RTX 3060 Ti"], pc.Dashboards.Selected.Document.Tiles.Single(t => t.Type == WidgetType.Chart).SensorDevices!.Values.Order());

        pc.Dashboards.UndoCommand.Execute(null);
        Assert.Same(first, Assert.Single(pc.Dashboards.Dashboards));
        Assert.Single(pc.Repository.LoadAll());

        pc.Dashboards.AddStarter(new DashboardDocument { Name = first.Name });
        Assert.Equal(($"{first.Name} 2", true), (pc.Dashboards.Selected!.Name, pc.Dashboards.IsEditing)); // empty: opened for editing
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
        window.MaxHeight = 600;
        WpfApp.Settle();
        Assert.True(window.ActualHeight <= 600);
        Assert.Equal(7, window.ChoiceList.Items.Count);
        Assert.True(window.ChoiceList.ActualHeight < 560); // it scrolls, and the buttons below it are inside the window
        window.ChoiceList.SelectedIndex = 6;
        WpfApp.Settle();
        Assert.Equal((DashboardStarter.Empty, "Dashboard"), (model.Selected.Starter, window.NameBox.Text));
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
    [InlineData(DashboardStarter.ByPart, 1920, 480, 1)]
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
