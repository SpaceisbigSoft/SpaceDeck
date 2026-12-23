using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Tests;

public class MainShellTests
{
    [Fact]
    public void ATabbedPage_KeepsItsTab_WhenItsStripIsTakenDown()
    {
        var page = new TabbedPageViewModel(new PageTab("a", "A", 1), new PageTab("b", "B", 2));
        Assert.True(page.Show("b"));
        Assert.False(page.Show("c"));
        page.SelectedTab = null!;
        Assert.Equal("b", page.OpenPart);
    }

    [Fact]
    public void TheMenuPage_SaysItsWarnings()
    {
        var page = new MenuPage("alerts", "Alerts", MenuIcons.Bell, new object());
        Assert.Equal("Alerts", page.SpokenName);
        page.Badge = new StatusBadge(AlertLevel.Warning, "1 warning");
        Assert.Equal("Alerts, 1 warning", page.SpokenName);
    }

    /// <summary>Everything the shell binds to, without the services behind the real view model (its names must match).</summary>
    private sealed class Model
    {
        public Model()
        {
            Pages =
            [
                new("overview", "Dashboard", MenuIcons.Dashboard, new object()),
                new("sensors", "Sensors", MenuIcons.Thermometer, new TabbedPageViewModel(new PageTab("sensors", "All sensors", "one"), new PageTab("fans", "Fans and pump", "two"))) { IsOpen = true },
                new("alerts", "Alerts", MenuIcons.Bell, new object()) { Badge = new StatusBadge(AlertLevel.Critical, "2 critical") },
                new("profiles", "Fan profiles", MenuIcons.Fan, new object()) { StartsGroup = true },
                new("stability", "Stability", MenuIcons.Shield, new object()),
                new("history", "History", MenuIcons.Chart, new object()),
                new("screens", "Screens", MenuIcons.Screen, new object()),
                new("settings", "Settings", MenuIcons.Gear, new object()) { IsAtBottom = true },
            ];
            SelectedPage = Pages[1];
        }

        public List<MenuPage> Pages { get; }

        public MenuPage SelectedPage { get; set; }

        public object ShownPage { get; } = "page";

        public bool IsLive => true;

        public string LiveText => "Live";

        public string LiveTip => "Live. Opens Troubleshooting";

        public string FanProfileLabel => "Fan profile";

        public string? FanProfileProblem => null;

        public List<string> FanProfiles { get; } = ["Quiet", "Smooth Ramps"];

        public string? SelectedFanProfile { get; set; } = "Quiet";

        public bool FanControlAvailable => true;

        public System.Windows.Input.ICommand? RunStatusActionCommand => null;

        /// <summary>Its bindings are only checked in the running app: the real one needs every service.</summary>
        public DashboardViewModel? Dashboards => null;

        public StatusModel Status { get; } = new();
    }

    private sealed class StatusModel
    {
        public StatusLine Line { get; set; } = new(StatusSeverity.Critical, "No readings since 9:14 PM.", new StatusAction(StatusActionKind.StartService, "Start service"));
    }

    /// <summary>The stand-in above has the real one's names, so a rename can't slip through.</summary>
    [Fact]
    public void TheRealViewModel_HasEverythingTheShellBindsTo() =>
        Assert.All(typeof(Model).GetProperties(), p => Assert.NotNull(typeof(MainViewModel).GetProperty(p.Name)));

    [Theory]
    [InlineData(1320, 208)]
    [InlineData(768, 48)]
    public void TheShell_LoadsWithoutBindingErrors_WideAndNarrow(double width, double rowWidth) => OnStaThread(() =>
    {
        using var errors = new BindingErrors();
        var model = new Model();
        var shell = new MainShell { DataContext = model };
        AddNewLook(shell);
        Show(shell, width);

        Assert.Equal(width < MainShell.NarrowBelow, shell.IsNarrow);
        var menu = All<NavList>(shell).First(l => l.ItemsSource == model.Pages);
        var rows = model.Pages.Select(p => (ListBoxItem)menu.ItemContainerGenerator.ContainerFromItem(p)).ToList();
        Assert.All(rows, r => Assert.Equal(rowWidth, r.ActualWidth, 1));
        Assert.Equal("Alerts, 2 critical", AutomationProperties.GetName(rows[2]));
        Assert.Equal(shell.IsNarrow ? "Alerts, 2 critical" : null, rows[2].ToolTip);
        Assert.True(Top(rows[^1]) > Top(rows[^2]) + 100, "Settings stands at the bottom.");
        Assert.Equal(56, Top(rows[3]) - Top(rows[2]), 1);

        // The open page's strip has its tabs; choosing one reaches the page.
        var strip = All<NavList>(shell).First(l => l.ItemsSource == model.Pages[1].Tabs!.Tabs);
        Assert.True(strip.ActualHeight >= 32);
        strip.SelectedIndex = 1;
        Assert.Equal("fans", model.Pages[1].Tabs!.OpenPart);

        // One button in the status line, and it is the filled one.
        var button = Assert.Single(All<Button>(shell), b => b.IsVisible && b.Content as string == "Start service");
        Assert.Same(shell.FindResource("Ui.Button.Filled"), button.Style);
        errors.AssertNone();
        Window.GetWindow(shell)!.Close();

        double Top(FrameworkElement row) => row.TranslatePoint(new Point(0, 0), shell).Y;
    });

    [Fact]
    public void TheHeader_StacksOnlyWhenItMust_AndKeepsRoomForHiddenParts() => OnStaThread(() =>
    {
        var first = new Border { Width = 300, Height = 45 };
        var second = new Border { Width = 200, Height = 40, Visibility = Visibility.Hidden };
        var panel = new SideBySidePanel { Children = { first, second } };
        panel.Measure(new Size(600, 1000));
        Assert.Equal(new Size(524, 45), panel.DesiredSize);
        panel.Measure(new Size(500, 1000));
        Assert.Equal(new Size(300, 93), panel.DesiredSize);
        second.Visibility = Visibility.Collapsed;
        panel.Measure(new Size(500, 1000));
        Assert.Equal(new Size(300, 45), panel.DesiredSize);
    });

    [Fact]
    public void EveryMark_IsDrawn() => OnStaThread(() =>
    {
        foreach (var status in new object[] { StatusSeverity.Calm, StatusSeverity.Waiting, StatusSeverity.Info, StatusSeverity.Warning, StatusSeverity.Critical, AlertLevel.Warning, AlertLevel.Critical })
        {
            var mark = new StatusMark { Status = status };
            var panel = new Grid { Children = { mark } };
            AddNewLook(panel);
            panel.Measure(new Size(100, 100));
            panel.Arrange(new Rect(0, 0, 100, 100));
            panel.UpdateLayout();
            Assert.False(VisualTreeHelper.GetDrawing(mark)?.Bounds.IsEmpty ?? true, $"{status} draws nothing.");
        }
    });

    private static void AddNewLook(FrameworkElement element)
    {
        foreach (var file in new[] { "Skins/MonochromeDark", "NewLook/MonochromeDark", "NewLookControls" })
        {
            element.Resources.MergedDictionaries.Add(
                (ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/Themes/{file}.xaml", UriKind.Relative)));
        }
    }

    /// <summary>In a window off the screen: IsVisible and SizeChanged need one.</summary>
    private static void Show(FrameworkElement content, double width)
    {
        content.Width = width;
        content.Height = 700;
        var window = new Window
        {
            Content = content,
            SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            Left = -10000,
            Top = -10000,
        };
        window.Show();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in All<T>(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>Collects what WPF would only write to the debugger.</summary>
    private sealed class BindingErrors : TraceListener
    {
        private readonly List<string> _messages = [];

        public BindingErrors()
        {
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            PresentationTraceSources.DataBindingSource.Listeners.Add(this);
        }

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message) => _messages.Add(message ?? "");

        public void AssertNone() => Assert.Empty(_messages);

        protected override void Dispose(bool disposing)
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
            base.Dispose(disposing);
        }
    }

    private static void OnStaThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new InvalidOperationException("Failed on the STA thread.", error);
        }
    }
}
