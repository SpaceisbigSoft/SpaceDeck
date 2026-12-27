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

        public StatusAction? StatusLineAction => Status.Line.Action;

        public StatusAction? StatusLineSecondAction => Status.Line.Second;

        public string StatusLineShortText => Status.Line.ShortText ?? "";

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
    public void TheShell_LoadsWithoutBindingErrors_WideAndNarrow(double width, double rowWidth) => WpfApp.Run(() =>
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

    /// <summary>A dashboard can be renamed, copied and deleted without editing it: from the three dots and from its tab.</summary>
    [Fact]
    public void TheDashboardMenu_IsOnTheThreeDotsAndTheTabs() => WpfApp.Run(() =>
    {
        using var errors = new BindingErrors();
        var shell = new MainShell { DataContext = new Model() };
        AddNewLook(shell);
        Show(shell, 1320);
        var button = Assert.IsType<Button>(shell.FindName("DashboardMore"));
        var tabs = Assert.Single(All<NavList>(shell), l => AutomationProperties.GetName(l) == "Dashboards");
        Assert.NotNull(tabs.ContextMenu);
        Assert.NotSame(button.ContextMenu, tabs.ContextMenu);
        Assert.All(new[] { button.ContextMenu, tabs.ContextMenu }, menu =>
        {
            var items = menu!.Items.OfType<MenuItem>().ToList();
            Assert.Equal(["Rename dashboard…", "Duplicate dashboard", "Export…", "Delete dashboard…"], items.Select(i => (string)i.Header));
            Assert.All(items, i =>
            {
                var path = System.Windows.Data.BindingOperations.GetBinding(i, MenuItem.CommandProperty)!.Path.Path;
                Assert.StartsWith("Dashboards.", path, StringComparison.Ordinal);
                Assert.NotNull(typeof(DashboardViewModel).GetProperty(path["Dashboards.".Length..]));
            });
        });

        // A right-click on another tab opens that dashboard first, so the menu is never about one that isn't shown.
        var strip = All<NavList>(shell).First(l => l.Items.Count == 2);
        strip.SelectedIndex = 0;
        var second = (ListBoxItem)strip.ItemContainerGenerator.ContainerFromIndex(1);
        Assert.True(MainShell.OpenTabOf(strip, All<TextBlock>(second).First()));
        Assert.Equal(1, strip.SelectedIndex);
        Assert.False(MainShell.OpenTabOf(strip, strip));
        errors.AssertNone();
        Window.GetWindow(shell)!.Close();
    });

    /// <summary>
    /// The card's name and the count of tiles are never cut off (what is "also" there may be), down to the room there is beside the lows and peaks at 1,080 px, also with
    /// High contrast's large text: the buttons and the words give way, never the height.
    /// </summary>
    [Theory]
    [InlineData("MonochromeDark", 1320)]
    [InlineData("MonochromeDark", 768)]
    [InlineData("MonochromeDark", 560)]
    [InlineData("HighContrast", 768)]
    [InlineData("HighContrast", 560)]
    public void TheLongestStatusLine_IsWholeBesideItsTwoButtons(string skin, double width) => WpfApp.Run(() =>
    {
        using var errors = new BindingErrors();
        var model = new Model();
        const string card = "Radeon RX 7900 GRE";
        model.Status.Line = new(StatusSeverity.Warning, $"Graphics card not found: {card}. 12 tiles have no readings. Also 2 alerts.",
            new(StatusActionKind.ChooseDevice, "Choose card…"), new(StatusActionKind.RemoveTiles, "Remove its tiles…")) { ShortText = $"{card} not found. 12 tiles empty. Also 2 alerts." };
        var shell = new MainShell { DataContext = model };
        AddNewLook(shell, skin);
        Show(shell, width);

        var row = Assert.Single(All<StatusLineRow>(shell));
        var words = Assert.Single(All<TextBlock>(row), t => t is { IsVisible: true, Opacity: > 0 } && t.Text.Contains(card, StringComparison.Ordinal));
        var room = row.ActualWidth - All<Button>(row).Where(b => b.IsVisible).Sum(b => b.ActualWidth + b.Margin.Left);
        var copy = new TextBlock { Text = words.Text[..words.Text.IndexOf(" Also", StringComparison.Ordinal)], FontSize = words.FontSize, FontFamily = words.FontFamily, TextWrapping = TextWrapping.Wrap };
        copy.Measure(new Size(room, double.PositiveInfinity));
        var line = new TextBlock { Text = "X", FontSize = words.FontSize, FontFamily = words.FontFamily };
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var twoLines = Math.Max(row.ActualHeight, 2 * line.DesiredSize.Height); // a font without Windows' measures may be higher
        Assert.True(copy.DesiredSize.Height <= twoLines, $"{copy.DesiredSize.Height} > {twoLines} for “{words.Text}” in {room}");
        Assert.Equal(44, row.ActualHeight);
        Assert.Equal(2, All<Button>(row).Count(b => b.IsVisible && b.ActualWidth > 0));
        Assert.True(width == 768 || width > 1000 == (row.Fit == 0));
        errors.AssertNone();
        Window.GetWindow(shell)!.Close();
    });

    /// <summary>Whichever words are shown, a screen reader is told the whole sentence, once, and not again when the window gets another width.</summary>
    [Fact]
    public void AScreenReader_HearsTheStatusLineOnce() => WpfApp.Run(() =>
    {
        const string text = "Graphics card not found: RTX 3060 Ti. 12 tiles have no readings. Also 2 alerts.";
        var said = new List<string>();
        void Hear(TextBlock block) => said.Add(block.Text);
        var shell = new MainShell { DataContext = new Model() };
        AddNewLook(shell);
        Show(shell, 560);
        LiveRegion.Said += Hear;
        try
        {
            var model = new Model();
            model.Status.Line = new(StatusSeverity.Warning, text, new(StatusActionKind.ChooseDevice, "Choose card…"), new(StatusActionKind.RemoveTiles, "Remove its tiles…"))
            {
                ShortText = "RTX 3060 Ti not found. 12 tiles empty. Also 2 alerts.",
            };
            shell.DataContext = model;
            WaitForWords(); // the first line may have been told a moment ago
            var row = Assert.Single(All<StatusLineRow>(shell));
            Assert.NotEqual(0, row.Fit);
            Assert.Equal([text], said.Where(s => s.Contains("3060", StringComparison.Ordinal)));
            Assert.Equal([text], All<TextBlock>(row).Where(t => t.Text.Contains("3060", StringComparison.Ordinal))
                .Select(t => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(t)?.GetName()).OfType<string>());

            shell.Width = 1320;
            WaitForWords();
            Assert.Equal(0, row.Fit);
            Assert.Single(said, s => s.Contains("3060", StringComparison.Ordinal));
        }
        finally
        {
            LiveRegion.Said -= Hear;
            Window.GetWindow(shell)!.Close();
        }

        static void WaitForWords()
        {
            var until = DateTime.UtcNow + SpaceDeck.Core.Accessibility.SpokenChanges.Gap + TimeSpan.FromSeconds(1);
            while (DateTime.UtcNow < until)
            {
                WpfApp.Settle();
                Thread.Sleep(20);
            }
        }
    });

    [Fact]
    public void TheHeader_StacksOnlyWhenItMust_AndKeepsRoomForHiddenParts() => WpfApp.Run(() =>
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
    public void EveryMark_IsDrawn() => WpfApp.Run(() =>
    {
        foreach (var status in new object[] { StatusSeverity.Calm, StatusSeverity.Waiting, StatusSeverity.Info, StatusSeverity.Warning, StatusSeverity.Critical, AlertLevel.Warning, AlertLevel.Critical })
        {
            var mark = new StateMark { State = status };
            var panel = new Grid { Children = { mark } };
            AddNewLook(panel);
            panel.Measure(new Size(100, 100));
            panel.Arrange(new Rect(0, 0, 100, 100));
            panel.UpdateLayout();
            Assert.False(VisualTreeHelper.GetDrawing(mark)?.Bounds.IsEmpty ?? true, $"{status} draws nothing.");
        }
    });

    private static void AddNewLook(FrameworkElement element, string skin = "MonochromeDark")
    {
        foreach (var file in new[] { $"Skins/{skin}", $"NewLook/{skin}", "NewLookControls" })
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
}
