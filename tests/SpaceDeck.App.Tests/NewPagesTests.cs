using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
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
    public void EverySettingsGroup_Loads_WithoutBindingErrors(string skin, double width) => WpfApp.Run(() =>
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
        Assert.Equal("SpaceDeck’s background service is not connected.", drives.Reason);
        Assert.False(((UIElement)drives.Content).IsEnabled);

        // The note about the switch comes with the switch.
        var usb = All<SettingRow>(view).First(r => r.Key == "group-usb");
        Assert.Null(usb.Problem);
        Assert.False(((UIElement)usb.Content).IsVisible);
        pages.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, false, 3600, true, true, "x", null);
        Settle(window);
        Assert.StartsWith("Leave this off", usb.Problem, StringComparison.Ordinal);
        Assert.True(((UIElement)usb.Content).IsVisible);

        // A service of 0.3.0 can't switch these: no switch, and why. A newer one can.
        var memory = All<SettingRow>(view).First(r => r.Key == "group-memory");
        var graphics = All<SettingRow>(view).First(r => r.Key == "group-graphics");
        Assert.All(new[] { memory, graphics }, r => Assert.False(((UIElement)r.Content).IsVisible));
        Assert.NotNull(memory.Reason);
        pages.Store.ConnectionState = ConnectionState.Connected;
        pages.Store.CollectorStatus = pages.Store.CollectorStatus with { MemoryTemperaturesEnabled = false, GpuEnabled = true };
        Settle(window);
        Assert.Null(memory.Reason);
        Assert.All(new[] { memory, graphics }, r => Assert.True(((UIElement)r.Content).IsVisible));
        Assert.Equal((false, true), (pages.Settings.Settings.MemoryTemperaturesEnabled, pages.Settings.Settings.GpuEnabled));
        errors.AssertNone();
        window.Close();
    });

    [Fact]
    public void TheSearch_JumpsToTheRow_AndOffersWhatMoved() => WpfApp.Run(() =>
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
    public void EveryScreensTab_Loads_WithoutBindingErrors() => WpfApp.Run(() =>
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
    public void OtherPrograms_SayWhatTheyAreFor_AndNoSecondOff_WhileServingIsOff() => WpfApp.Run(() =>
    {
        var pages = new Pages();
        Assert.True(pages.Screens.Show(SettingsIndex.ProgramsTab));
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 900);
        var rows = All<SettingRow>(host).ToList();
        Assert.Null(rows[0].Status);
        foreach (var title in new[] { "/data.json", "/metrics", "Allow without pairing", "Extra port" })
        {
            var row = Assert.Single(rows, r => r.Title == title);
            Assert.False(string.IsNullOrEmpty(row.Reason));
            Assert.Contains(All<TextBlock>(row), t => t.IsVisible && t.Text == row.Help);
            Assert.Contains(All<TextBlock>(row), t => t.IsVisible && t.Text == row.Reason);
        }

        window.Close();
    });

    [Fact]
    public void FixOpensTheCoolerPanel_WithTheKeyboardOnThePanel_AndAsksBeforeItRestarts() => WpfApp.Run(() =>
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

    [Fact]
    public void TheClassicSettings_ShowThePanelOnlyForASilentCooler() => WpfApp.Run(() =>
    {
        var pages = new Pages();
        pages.Store.ConnectionState = ConnectionState.Connected;
        pages.Store.CollectorStatus = new CollectorStatusMessage(1000, false, true, false, 3600, true, true, "x", null);
        pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.Answering);
        var settings = pages.Settings.Settings;
        SettingsView? view = null;
        var errors = WpfApp.Show(() => view = new SettingsView { DataContext = settings }, 900, 700, _ =>
        {
            Assert.False(view!.RestartPanel.IsVisible);
            Assert.Equal(0, view.RestartPanel.ActualHeight); // takes no room: the page is as it was

            pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.None, SilentSinceUnixMs: 1_766_000_000_000, PumpRpm: 2910, PumpHeader: "Pump Fan");
            settings.CoolerRestart.RequestPanel();
            WpfApp.Settle();
            Assert.True(view.RestartPanel.ActualHeight > 0);
            Assert.Equal(CoolerRestartText.AskButton, view.RestartPanel.PrimaryButton.Content);
            Assert.False(settings.CoolerRestart.TakePanelRequest()); // the panel took it
        });
        Assert.DoesNotContain(errors, e => e.Contains("CoolerRestart", StringComparison.Ordinal));
    });

    [Fact]
    public void ThePageWithoutAScreen_WaitsForItAtFirst() => WpfApp.Run(() =>
    {
        var pages = new Pages();
        var screens = pages.CoolerScreens;
        var changed = new List<string?>();
        screens.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.StartsWith("Waiting for the cooler’s screen.", screens.EmptyText, StringComparison.Ordinal);

        pages.Store.ShowSettling(false);

        Assert.Contains(nameof(CoolerScreenService.EmptyText), changed);
        Assert.StartsWith("No cooler with a screen is connected.", screens.EmptyText, StringComparison.Ordinal);
        screens.Dispose();
    });

    [Fact]
    public void TheCoolersPicture_TakesTheNewSkinsBackground() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var screen = DrawnScreen(pages);
        Assert.Equal(SkinBackground(), Corner(screen.Preview!));

        foreach (var (skin, isNew) in new[] { ("Monochrome", true), ("Nord", true), ("Monochrome", false) })
        {
            SkinManager.Apply(skin, isNew);
            WaitFor(() => Corner(screen.Preview!) == SkinBackground());
        }

        pages.CoolerScreens.Dispose();

        static Color SkinBackground() => ((SolidColorBrush)SkinManager.Brush("Skin.Background")).Color;

        static Color Corner(BitmapSource picture)
        {
            var pixel = new byte[4];
            picture.CopyPixels(new Int32Rect(1, 1, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }
    });

    [Fact]
    public void TheCoolersLastPicture_ShowsDashes_NotWaiting() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var screen = DrawnScreen(pages);
        var tiles = screen.Dashboard!.Tiles;
        List<string>? drawn = null;
        screen.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CoolerScreenViewModel.Preview) && pages.Store.IsStale)
            {
                drawn ??= [.. tiles.Select(t => t.Screen.Message)];
            }
        };

        foreach (var sensor in pages.Store.Sensors)
        {
            sensor.Blank(); // as SensorStore does it, still in the first half minute
        }

        pages.Store.StaleText = "No readings since 9:14 PM";
        pages.Store.IsStale = true;
        WpfApp.Settle();

        Assert.NotNull(drawn);
        Assert.NotEmpty(drawn);
        Assert.All(drawn, message => Assert.Equal("", message));
        pages.CoolerScreens.Dispose();
    });

    [Fact]
    public void AboveTheShortcuts_NothingSaysThatTheyApplyAtOnce() => WpfApp.Run(true, () =>
    {
        var settings = new Pages().Settings;
        var told = new List<string?>();
        settings.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        Assert.Equal("Changes apply at once.", settings.ApplyText);
        Assert.True(settings.Show(SettingsIndex.Shortcuts));
        Assert.Equal("A shortcut applies with Enter or Apply, or when you leave its box.", settings.ApplyText);
        Assert.Contains(nameof(SettingsPageViewModel.ApplyText), told);
    });

    /// <summary>The same switch is on two tabs: what needs it says so on both.</summary>
    [Fact]
    public void WithoutTheHomeNetwork_ThePhoneTabsSettingsSayWhatTheyNeed() => WpfApp.Run(() =>
    {
        var pages = new Pages();
        Assert.True(pages.Screens.Show(SettingsIndex.PhoneTab));
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 900);
        foreach (var title in new[] { "Paired devices may switch the fan profile", "Port" })
        {
            Assert.Equal("Turn on “Serve on the home network” first.", Assert.Single(All<SettingRow>(host), r => r.Title == title).Reason);
        }

        window.Close();
    });

    [Fact]
    public void ACoolerThatDoesntAnswer_IsNotDrawnFor() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var screen = DrawnScreen(pages);

        pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.SilentTooShort, SilentSinceUnixMs: 1_766_000_000_000);
        Assert.Equal(CoolerSilence.Text, screen.Status);
        var last = screen.Preview;
        Thread.Sleep(2500); // longer than its interval
        WpfApp.Settle();
        Assert.Same(last, screen.Preview);

        pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.Answering);
        WaitFor(() => screen.Preview != last);
        pages.CoolerScreens.Dispose();
    });

    [Fact]
    public void ACoolerScreen_CanBeSetUpBeforeItIsTurnedOn_AndStandsStill() => WpfApp.Run(() =>
    {
        var pages = new Pages();
        var stored = new CoolerScreenSettings();
        var screen = new CoolerScreenViewModel(pages.CoolerScreens, stored, new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        pages.CoolerScreens.Screens.Add(screen);
        Assert.True(pages.Screens.Show(SettingsIndex.CoolerTab));
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 900);
        SettingRow Row(string title) => Assert.Single(All<SettingRow>(host), r => r.Title == title);

        screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Display);
        Settle(window);
        Assert.False(screen.Enabled);
        Assert.Equal(ScreenMotion.Off, screen.Motion!.Value);
        Assert.False(screen.Colours.Moves);
        foreach (var title in new[] { "What it shows", "Display", "Motion", "Rotation" })
        {
            Assert.True(Row(title).IsVisible);
            Assert.True(string.IsNullOrEmpty(Row(title).Reason));
        }

        Assert.True(All<PumpDisplayPicker>(host).Single().IsEnabled);
        Assert.Contains("Experimental", Row("Motion").Help, StringComparison.Ordinal);
        Assert.False(Row("Most frames a second").IsVisible);

        screen.Motion = screen.Motions.First(m => m.Value == ScreenMotion.Light);
        Assert.True(screen.Colours.Moves);
        screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Animation);
        Settle(window);
        Assert.True(Row("Most frames a second").IsVisible);
        Assert.True(screen.ShowsMotionWarning);
        window.Close();
        screen.Dispose();
    });

    /// <summary>An interval that never reached the service, or that it takes from nobody here: the list shows the one in use again.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Not from this account.")]
    public void AnIntervalThatWasNotTaken_GoesBack(string? refused) => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        if (refused is not null)
        {
            pages.Store.CollectorStatus = new CollectorStatusMessage(1000, true, true, false, 3600, true, true, "x", null, ChangesRefused: refused);
        }

        pages.Settings.Interval = pages.Settings.Intervals.Single(o => o.Value == 2000);
        WaitFor(() => pages.Settings.Interval?.Value == 1000);
        Assert.Equal(refused ?? "Couldn't reach the collector service.", pages.Settings.Settings.PollStatus);
    });

    /// <summary>A status about something else doesn't count as the answer; a refusal and a lost connection do.</summary>
    [Fact]
    public void ASentInterval_WaitsForItsOwnAnswer() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var settings = pages.Settings.Settings;
        var status = new CollectorStatusMessage(1000, true, true, false, 3600, true, true, "x", null);
        pages.Store.CollectorStatus = status;
        settings.PollIntervalMs = 2000;
        settings.RequestedIntervalMs = 2000;
        pages.Store.CollectorStatus = status with { StorageEnabled = false };
        Assert.Equal(2000, settings.PollIntervalMs);

        pages.Store.CollectorStatus = status with { ConfigError = "Not from this account.", ChangesRefused = "Not from this account." };
        Assert.Equal((1000, null, "Not from this account."), (settings.PollIntervalMs, settings.RequestedIntervalMs, settings.PollStatus));

        settings.PollIntervalMs = 3000;
        settings.RequestedIntervalMs = 3000;
        pages.Store.CollectorStatus = null;
        Assert.Equal((1000, null), (settings.PollIntervalMs, settings.RequestedIntervalMs));
    });

    /// <summary>A cooler's screen that is on, after its first picture; there is no collector to send it to.</summary>
    private static CoolerScreenViewModel DrawnScreen(Pages pages)
    {
        pages.Store.ApplyCatalog(new SensorCatalog(1,
            [new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo("lcd", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(480, 480))],
            [new SensorInfo("cpu/t", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null), new SensorInfo("lcd/t", "lcd", "Coolant", SensorKind.Temperature, "°C", "lianli", null)]));
        foreach (var sensor in pages.Store.Sensors)
        {
            sensor.Update(40, 30, 50, DateTimeOffset.Now.ToUnixTimeMilliseconds());
        }

        pages.Store.CollectorProtocolVersion = ProtocolInfo.Version;
        pages.Store.ConnectionState = ConnectionState.Connected;
        var screen = Assert.Single(pages.CoolerScreens.Screens);
        screen.Enabled = true;
        WaitFor(() => screen.Preview is not null && screen.Status == "Waiting for the collector…");
        return screen;
    }

    private static void WaitFor(Func<bool> isDone)
    {
        for (var i = 0; i < 200 && !isDone(); i++)
        {
            Thread.Sleep(50);
            WpfApp.Settle();
        }

        Assert.True(isDone(), "It took too long.");
    }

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
            var linker = new SensorLinker(customizations, settings);
            var dashboards = new DashboardViewModel(Store, fans, new DashboardRepository(Path.Combine(AppSettings.Directory, "dashboards")), dialogs, settings,
                linker);
            var phone = new NtfyService(settings);
            var tray = WpfApp.SilentTray();
            var alerts = new AlertService(Store, settings, tray, linker, phone);
            var recorder = new RecordingService(Store);
            var status = new StatusLineService(Store, alerts, new AutomationService(settings, fans, Store, alerts, recorder), recorder, dashboards);
            var remote = new RemoteSettingsViewModel(new RemoteServer(settings, Store, fans, dialogs, status), phone, settings);
            var sidebar = new SidebarSettingsViewModel(new SidebarService(settings, dashboards, Store, status), dashboards, dialogs);
            CoolerScreens = new CoolerScreenService(Store, dashboards, settings, dialogs);
            var restart = new CoolerRestartViewModel(Store);
            Screens = new ScreensPageViewModel(sidebar, CoolerScreens, restart, remote, dialogs, dashboards);
            Settings = new SettingsPageViewModel(
                new SettingsViewModel(Store, client, settings, fans, dialogs, new GlobalHotkeyService(settings, dialogs), remote, sidebar, CoolerScreens, restart),
                new DiagnosticsViewModel(Store, fans, settings, dialogs, new ReplayRecorder(client)),
                new AboutViewModel(Store, settings, new UpdateService(settings, tray)),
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
}
