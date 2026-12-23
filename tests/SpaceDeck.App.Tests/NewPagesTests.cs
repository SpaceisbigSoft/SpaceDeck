using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Search;

namespace SpaceDeck.App.Tests;

/// <summary>The Screens and Settings pages of the new look, with their real view models and no collector.</summary>
public sealed class NewPagesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.App.Tests." + Guid.NewGuid().ToString("N"));
    private readonly string _previous = AppSettings.Directory;

    public NewPagesTests() => AppSettings.UseDirectory(_folder); // nothing may touch the real settings

    public void Dispose()
    {
        AppSettings.UseDirectory(_previous);
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("MonochromeDark", 1100)]
    [InlineData("FluentLight", 640)]
    public void EverySettingsGroup_Loads_WithoutBindingErrors(string skin, double width) => OnStaThread(() =>
    {
        var pages = new Pages();
        using var errors = new BindingErrors();
        var view = new SettingsPageView { DataContext = pages.Settings };
        var window = Show(view, skin, width);
        foreach (var group in pages.Settings.Groups)
        {
            Assert.True(pages.Settings.Show(group.Key));
            Settle(window);
            var rows = All<SettingRow>(view).Where(r => r.Key is not null).Select(r => r.Key!).ToList();
            Assert.Equal(SettingsIndex.All.Where(e => !e.IsElsewhere && e.Tab == group.Key).Select(e => e.Key).Order(), rows.Order());
            EveryControlHasAName(view);
        }

        // Narrow: tabs above, no list at the side.
        Assert.Equal(width < 900, view.GroupTabs.IsVisible);
        Assert.Equal(width >= 900, view.GroupList.IsVisible);

        // No service: greyed, with the reason in place of the explanation.
        pages.Settings.Show(SettingsIndex.Troubleshooting);
        Settle(window);
        var drives = All<SettingRow>(view).First(r => r.Key == "group-drives");
        Assert.Equal("SpaceDeck's background service is not connected.", drives.Reason);
        Assert.False(((UIElement)drives.Content).IsEnabled);
        errors.AssertNone();
        window.Close();
    });

    [Fact]
    public void TheSearch_JumpsToTheRow_AndOffersWhatMoved() => OnStaThread(() =>
    {
        var pages = new Pages();
        using var errors = new BindingErrors();
        var view = new SettingsPageView { DataContext = pages.Settings };
        var window = Show(view, "MonochromeDark", 1100);
        SettingEntry? elsewhere = null;
        pages.Settings.ElsewhereRequested += e => elsewhere = e;

        pages.Settings.SearchText = "fahrenheit";
        Settle(window);
        pages.Settings.OpenFirstResultCommand.Execute(null);
        Settle(window);
        Assert.Equal("", pages.Settings.SearchText);
        Assert.Equal("units", Assert.Single(All<SettingRow>(view), r => r.IsFound).Key);

        pages.Settings.SearchText = "minimize";
        pages.Settings.OpenFirstResultCommand.Execute(null);
        Settle(window);
        Assert.Equal(SettingsIndex.Startup, pages.Settings.OpenPart);
        Assert.Equal("minimize-to-tray", Assert.Single(All<SettingRow>(view), r => r.IsFound).Key);

        pages.Settings.SearchText = "voltages";
        pages.Settings.OpenFirstResultCommand.Execute(null);
        Assert.Equal(("sensors", "voltages"), (elsewhere?.Page, elsewhere?.Tab));

        pages.Settings.SearchText = "xyzzy";
        Settle(window);
        Assert.True(pages.Settings.HasNoResults);
        errors.AssertNone();
        window.Close();
    });

    [Fact]
    public void EveryScreensTab_Loads_WithoutBindingErrors() => OnStaThread(() =>
    {
        var pages = new Pages();
        var screen = new CoolerScreenViewModel(pages.CoolerScreens, new CoolerScreenSettings(), new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        pages.CoolerScreens.Screens.Add(screen);
        using var errors = new BindingErrors();
        var host = new ContentControl();
        var window = Show(host, "MonochromeDark", 900);
        foreach (var tab in pages.Screens.Tabs)
        {
            Assert.True(pages.Screens.Show(tab.Key));
            host.Content = pages.Screens.SelectedTab.Page;
            Settle(window);
            Assert.NotEmpty(All<SettingRow>(host));
            EveryControlHasAName(host);
            if (tab.Key == SettingsIndex.CoolerTab)
            {
                foreach (var mode in screen.ContentModes)
                {
                    screen.ContentMode = mode;
                    Settle(window);
                }
            }
        }

        errors.AssertNone();
        window.Close();
        screen.Dispose();
    });

    [Fact]
    public void FixOpensTheCoolerPanel_WithTheKeyboardOnThePanel_AndAsksBeforeItRestarts() => OnStaThread(() =>
    {
        var pages = new Pages();
        pages.Store.ConnectionState = ConnectionState.Connected;
        pages.Store.CollectorStatus = new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null);
        pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.None, SilentSinceUnixMs: 1_766_000_000_000, PumpRpm: 2910);

        pages.Screens.ShowCoolerRestart();
        Assert.Equal(SettingsIndex.CoolerTab, pages.Screens.OpenPart);
        var view = new ScreensCoolerView { DataContext = pages.Screens.SelectedTab.Page };
        var window = Show(view, "MonochromeDark", 900);
        Assert.Same(view.RestartPanel, FocusManager(window));
        Assert.Equal(CoolerRestartText.AskButton, view.RestartPanel.PrimaryButton.Content);
        Assert.True(view.RestartPanel.PrimaryButton.IsVisible);
        Assert.False(view.RestartPanel.SecondaryButton.IsVisible);

        view.RestartPanel.PrimaryButton.Command.Execute(null);
        Settle(window);
        Assert.Equal(CoolerRestartText.RestartButton, view.RestartPanel.PrimaryButton.Content);
        Assert.False(view.RestartPanel.PrimaryButton.IsHitTestVisible); // a double click must not confirm
        Assert.True(view.RestartPanel.SecondaryButton.IsVisible);
        window.Close();

        static object? FocusManager(Window w) => System.Windows.Input.FocusManager.GetFocusedElement(w);
    });

    /// <summary>The view models as the app makes them, without a tray icon.</summary>
    private sealed class Pages
    {
        public Pages()
        {
            var settings = new AppSettings();
            var customizations = new SensorCustomizationService();
            var client = new CollectorClient("SpaceDeck.App.Tests.None");
            Store = new SensorStore(client, settings, customizations);
            var fans = new FanProfileService(settings);
            var dialogs = new DialogService(Store, settings, fans);
            var dashboards = new DashboardViewModel(Store, fans, new DashboardRepository(Path.Combine(AppSettings.Directory, "dashboards")), dialogs, settings,
                new SensorLinker(customizations, settings));
            var remote = new RemoteSettingsViewModel(new RemoteServer(settings, Store, fans, dialogs, null!), new NtfyService(settings), settings);
            var sidebar = new SidebarSettingsViewModel(new SidebarService(settings, dashboards, Store, null!), dashboards, dialogs);
            CoolerScreens = new CoolerScreenService(Store, dashboards, settings, dialogs);
            Screens = new ScreensPageViewModel(sidebar, CoolerScreens, new CoolerRestartViewModel(Store), remote, dialogs, dashboards);
            Settings = new SettingsPageViewModel(
                new SettingsViewModel(Store, client, settings, fans, dialogs, new GlobalHotkeyService(settings, dialogs), remote, sidebar, CoolerScreens),
                new DiagnosticsViewModel(Store, fans, settings, dialogs, new ReplayRecorder(client)),
                new AboutViewModel(Store, settings, new UpdateService(settings, null!)),
                dashboards);
        }

        public SensorStore Store { get; }

        public CoolerScreenService CoolerScreens { get; }

        public ScreensPageViewModel Screens { get; }

        public SettingsPageViewModel Settings { get; }
    }

    private static void EveryControlHasAName(DependencyObject root) =>
        Assert.All(
            All<Control>(root).Where(c => c is CheckBox or ComboBox or TextBox or PasswordBox && c.TemplatedParent is null),
            c => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(c)), $"{c.GetType().Name} in {(c.Parent as SettingRow)?.Title} has no name."));

    /// <summary>In a window off the screen: loading, focus and IsVisible need one.</summary>
    private static Window Show(FrameworkElement content, string skin, double width)
    {
        var window = new Window
        {
            Width = width,
            Height = 700,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            Left = -10000,
            Top = -10000,
        };
        foreach (var file in new[] { $"Themes/Skins/{skin}", $"Themes/NewLook/{skin}", "Themes/NewLookControls", "Views/NewPages" })
        {
            window.Resources.MergedDictionaries.Add(
                (ResourceDictionary)Application.LoadComponent(new Uri($"/SpaceDeck;component/{file}.xaml", UriKind.Relative)));
        }

        window.Content = content;
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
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
