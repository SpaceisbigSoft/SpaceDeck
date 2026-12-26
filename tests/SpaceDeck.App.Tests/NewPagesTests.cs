using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Remote;
using SpaceDeck.App.Services;
using SpaceDeck.App.Services.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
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

    [Fact]
    public void TheDisplays_ShowOneGroupAtATime_AndLookingAroundChoosesNothing() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var stored = new CoolerScreenSettings { Content = ScreenContentMode.Display, DisplayId = "astra-vortex" };
        var screen = new CoolerScreenViewModel(pages.CoolerScreens, stored, new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        pages.CoolerScreens.Screens.Add(screen);
        screen.DisplayGroup = PumpDisplayUses.Everything; // looked at when the page was open before
        Assert.True(pages.Screens.Show(SettingsIndex.CoolerTab));
        using var errors = new BindingErrors();
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 960);
        var groups = All<ListBox>(host).Single(l => AutomationProperties.GetName(l) == "Group of displays");
        var picker = All<PumpDisplayPicker>(host).Single();
        var list = (ListBox)picker.Content;

        Assert.Equal(PumpDisplays.All.Select(d => d.Group).Distinct(), groups.Items.Cast<string>());
        Assert.Equal(PumpDisplayUses.Loop, groups.SelectedItem);
        Assert.Same(screen.Display, list.SelectedItem);
        Assert.Empty(All<ScrollViewer>(picker)); // only the page scrolls

        var told = new List<string?>();
        screen.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        foreach (var group in screen.DisplayGroups.Concat(screen.DisplayGroups.Reverse()))
        {
            groups.SelectedItem = group;
            Settle(window);
            Assert.Equal(PumpDisplays.All.Where(d => d.Group == group).Select(d => d.Name), All<ListBoxItem>(list).Select(AutomationProperties.GetName));
            Assert.Equal("astra-vortex", stored.DisplayId);
            Assert.Same(group == PumpDisplayUses.Loop ? screen.Display : null, list.SelectedItem);
            Assert.Equal(group == PumpDisplayUses.Loop ? 1 : 0, All<ListBoxItem>(list).Count(i => i.IsSelected));
        }

        Assert.DoesNotContain(nameof(CoolerScreenViewModel.Display), told);
        Assert.DoesNotContain(nameof(CoolerScreenViewModel.Status), told); // not started again

        // One of another group, as a click chooses it, and then the arrow keys from there.
        groups.SelectedItem = PumpDisplayUses.Everything;
        Settle(window);
        All<ListBoxItem>(list).First().IsSelected = true;
        Assert.Equal(screen.ShownDisplays[0].Id, stored.DisplayId);
        Assert.Equal(PumpDisplayUses.Everything, groups.SelectedItem);
        Press(All<ListBoxItem>(list).First(), Key.Right);
        Assert.Equal(screen.ShownDisplays[1].Id, stored.DisplayId);
        errors.AssertNone();
        window.Close();
        screen.Dispose();
    });

    [Fact]
    public void ThePreview_StaysInViewBesideTheDisplays() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var stored = new CoolerScreenSettings { Content = ScreenContentMode.Display, DisplayId = "opus-silk" };
        var screen = new CoolerScreenViewModel(pages.CoolerScreens, stored, new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        pages.CoolerScreens.Screens.Add(screen);
        Assert.True(pages.Screens.Show(SettingsIndex.CoolerTab));
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 960);
        var preview = Assert.Single(All<StaysInView>(host), p => p.IsVisible);
        var page = All<ScrollViewer>(host).First();
        double Top() => ((UIElement)preview.Child!).TranslatePoint(default, page).Y;
        Assert.True(preview.IsVisible);
        Assert.True(preview.ActualHeight > 500);

        var before = Top();
        Assert.Equal(preview.TranslatePoint(default, page).Y, before, 0); // at the top of the displays
        page.ScrollToVerticalOffset(before + 100);
        Settle(window);
        Assert.True(preview.TranslatePoint(default, page).Y < 0);
        Assert.Equal(8, Top(), 0);

        page.ScrollToEnd();
        Settle(window);
        var bottom = Top() + ((FrameworkElement)preview.Child!).ActualHeight;
        Assert.True(bottom <= preview.TranslatePoint(new Point(0, preview.ActualHeight), page).Y + 1); // not over what comes below

        window.Close();
        screen.Dispose();
    });

    /// <summary>No room beside the displays: a small one stays in view over their list, and never covers the one the keyboard goes to.</summary>
    [Fact]
    public void OnANarrowPage_ASmallPreviewStaysInViewAboveTheDisplays() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var stored = new CoolerScreenSettings { Content = ScreenContentMode.Display, DisplayId = "opus-silk" };
        var screen = new CoolerScreenViewModel(pages.CoolerScreens, stored, new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        pages.CoolerScreens.Screens.Add(screen);
        Assert.True(pages.Screens.Show(SettingsIndex.CoolerTab));
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 640);
        var preview = Assert.Single(All<StaysInView>(host), p => p.IsVisible);
        var band = (FrameworkElement)preview.Child!;
        var page = All<ScrollViewer>(host).First();
        var items = All<ListBoxItem>(All<PumpDisplayPicker>(host).Single()).ToList();
        double Top(FrameworkElement of) => of.TranslatePoint(default, page).Y;
        double Bottom(FrameworkElement of) => of.TranslatePoint(new Point(0, of.ActualHeight), page).Y;
        Assert.True(Top(items[0]) >= Bottom(band)); // the list starts below it

        page.ScrollToVerticalOffset(Top(items[^1]) - 200);
        Settle(window);
        Assert.Equal(0, Top(band), 0);
        Assert.True(page.ViewportHeight - band.ActualHeight > 2 * items[0].ActualHeight); // room for the list

        items[0].BringIntoView(); // as the arrow keys do
        Settle(window);
        Assert.True(Top(items[0]) >= Bottom(band) - 1, $"{Top(items[0])} under {Bottom(band)}");

        window.Height = 380; // too low for both
        Settle(window);
        Assert.DoesNotContain(All<StaysInView>(host), p => p.IsVisible);
        window.Close();
        screen.Dispose();
    });

    [Fact]
    public void ThePreview_ShowsOnlyWhatWasSent_AndDimsItWithItsTime() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var screen = DrawnScreen(pages); // drawn, but there is no collector to send it to
        Assert.True(pages.Screens.Show(SettingsIndex.CoolerTab));
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 900);
        var picture = All<Image>(host).First(i => AutomationProperties.GetName(i) == "Cooler screen preview");
        bool Says(string text) => All<TextBlock>(host).Any(t => t.IsVisible && t.Text == text);
        Assert.NotNull(screen.Preview);
        Assert.Null(picture.Source);
        Assert.True(Says("No picture sent yet"));
        Assert.DoesNotContain(All<TextBlock>(host), t => t.IsVisible && t.Text.StartsWith("Last sent", StringComparison.Ordinal));
        Assert.True(Says("At the right: the last picture sent, upright."));

        pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.SilentTooShort, SilentSinceUnixMs: 1_766_000_000_000);
        Settle(window);
        Assert.True(Says("No picture sent yet"));
        pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.Answering);

        screen.Interval = screen.Intervals[^1]; // the next try, which nobody takes, is seconds away
        WaitFor(() => screen.Status == "Waiting for the collector…");
        var sent = screen.Preview!;
        screen.ShowSent(sent, isLast: false);
        Settle(window);
        Assert.Same(sent, picture.Source);
        Assert.Equal(1, picture.Opacity);
        Assert.False(Says("No picture sent yet"));
        Assert.Null(screen.PictureNote);

        try
        {
            Appearance.Set(1, "24");
            pages.Store.CoolerRestart = new CoolerRestartMessage(CoolerRestartBlock.SilentTooShort, SilentSinceUnixMs: 1_766_000_000_000);
            Settle(window);
            Assert.Same(sent, picture.Source);
            Assert.True(picture.Opacity < 1);
            Assert.True(Says($"Last sent {screen.LastSent!.At:HH:mm}"));
        }
        finally
        {
            Appearance.Set(1, "system");
        }

        window.Close();
        pages.CoolerScreens.Dispose();
    });

    /// <summary>With a collector that takes the pictures: a dashboard's and a ready-made display's are shown once they are sent.</summary>
    [Theory]
    [InlineData(ScreenContentMode.Dashboard)]
    [InlineData(ScreenContentMode.Display)]
    public void APictureThatWasSent_IsShown(ScreenContentMode content) => WpfApp.Run(true, () =>
    {
        using var cooler = new TakingCooler();
        var screen = cooler.Screen;
        screen.ContentMode = screen.ContentModes.First(m => m.Value == content);
        Assert.Null(screen.SentPicture);
        screen.Enabled = true;
        WaitFor(() => screen.SentPicture is not null && cooler.Taken > 0);
        Assert.False(screen.IsPictureOld);
        Assert.Equal("Your cooler now", screen.PictureTitle);

        screen.Enabled = false; // off: still the last one sent, and no longer the cooler's
        Assert.NotNull(screen.SentPicture);
        Assert.True(screen.IsPictureOld);
    });

    /// <summary>Another group is only looked at: a screen that is on gets no picture for it, and goes on with its own.</summary>
    [Fact]
    public void LookingThroughTheGroups_SendsNothing() => WpfApp.Run(true, () =>
    {
        using var cooler = new TakingCooler();
        var screen = cooler.Screen;
        screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Display);
        Assert.True(cooler.Pages.Screens.Show(SettingsIndex.CoolerTab));
        var window = Show(new ContentControl { Content = cooler.Pages.Screens.SelectedTab.Page }, "MonochromeDark", 960);
        screen.Enabled = true;
        WaitFor(() => screen.SentPicture is not null && cooler.Taken > 0);
        var groups = All<ListBox>(window).Single(l => AutomationProperties.GetName(l) == "Group of displays");
        var (chosen, statuses) = (screen.Display, new List<string>());
        screen.PropertyChanged += (_, e) => statuses.Add(e.PropertyName == nameof(screen.Status) ? screen.Status : "");
        var (before, clock) = (cooler.Taken, System.Diagnostics.Stopwatch.StartNew());
        for (var round = 0; round < 3; round++)
        {
            foreach (var group in screen.DisplayGroups)
            {
                groups.SelectedItem = group;
                Settle(window);
                Assert.Equal(group, screen.DisplayGroup);
            }
        }

        // Its own go on meanwhile: one every 5 seconds, or for a new minute on its clock.
        WaitFor(() => clock.Elapsed > TimeSpan.FromSeconds(1));
        Assert.InRange(cooler.Taken - before, 0, (int)(clock.Elapsed.TotalSeconds / 5) + 2);
        Assert.DoesNotContain("Starting…", statuses);
        Assert.Same(chosen, screen.Display);
        window.Close();
    });

    /// <summary>A picture too large to send leaves the cooler dark: the last one sent isn't what it shows any more.</summary>
    [Theory]
    [InlineData(ScreenContentMode.Dashboard)]
    [InlineData(ScreenContentMode.Picture)]
    public void APictureTooLargeToSend_LeavesTheLastOneOld(ScreenContentMode content) => WpfApp.Run(true, () =>
    {
        using var cooler = new TakingCooler(1024);
        var screen = cooler.Screen;
        screen.ContentMode = screen.ContentModes.First(m => m.Value == content);
        if (content == ScreenContentMode.Picture)
        {
            _ = screen.UseFileAsync(Bitmap("plain.bmp", 8, noise: false));
        }

        screen.Enabled = true;
        WaitFor(() => screen.SentPicture is not null && !screen.IsPictureOld);
        if (content == ScreenContentMode.Picture)
        {
            _ = screen.UseFileAsync(Bitmap("noise.bmp", 1024, noise: true));
        }
        else
        {
            screen.Dashboard!.Document.Background = new DashboardBackground { Path = Bitmap("noise.bmp", 1024, noise: true) };
            screen.Dashboard.BackgroundFits = true; // it hears of the picture with this
        }

        WaitFor(() => screen.Status.Contains("256 KiB", StringComparison.Ordinal));
        var last = screen.SentPicture;
        Assert.True(screen.IsPictureOld);
        Assert.StartsWith("Last sent", screen.PictureNote, StringComparison.Ordinal);
        Assert.Same(last, screen.SentPicture);
    });

    [Fact]
    public void WhileANewFileIsCopied_TheLastPictureIsOld() => WpfApp.Run(true, () =>
    {
        using var cooler = new TakingCooler();
        var screen = cooler.Screen;
        screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Picture);
        _ = screen.UseFileAsync(Bitmap("one.bmp", 8, noise: false));
        screen.Enabled = true;
        WaitFor(() => screen.SentPicture is not null && !screen.IsPictureOld);
        var one = screen.SentPicture;

        _ = screen.UseFileAsync(Bitmap("two.bmp", 16, noise: true));
        Assert.Equal("Copying the file…", screen.Status);
        Assert.True(screen.IsPictureOld);
        WaitFor(() => screen.SentPicture != one);
        Assert.False(screen.IsPictureOld);
    });

    /// <summary>A slideshow goes on without a file it can't show; a picture that wasn't sent leaves the last one old until the next.</summary>
    [Fact]
    public void WhatAPlayerReports_MakesThePictureOldOnlyWhenNothingWasSent() => WpfApp.Run(true, () =>
    {
        using var cooler = new TakingCooler();
        var screen = cooler.Screen;
        screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Picture);
        _ = screen.UseFileAsync(Bitmap("one.bmp", 8, noise: false));
        screen.Enabled = true;
        WaitFor(() => screen.SentPicture is not null && !screen.IsPictureOld);

        var player = (ScreenMediaPlayer)typeof(CoolerScreenViewModel).GetField("_player", Own)!.GetValue(screen)!;
        IScreenPlayerHost host = screen;
        host.OnSkipped(player, "Skipped broken.png");
        Assert.Equal(("Skipped broken.png", false), (screen.Status, screen.IsPictureOld));
        host.OnProblem(player, "Waiting for the collector…", null);
        Assert.True(screen.IsPictureOld);
        host.OnFrameSent(player, screen.SentPicture, 1000, 1);
        Assert.False(screen.IsPictureOld);

        typeof(CoolerScreenViewModel).GetMethod("OnDisplayProblem", Own)!.Invoke(screen, ["This display doesn't fit", null]);
        Assert.True(screen.IsPictureOld);
    });

    /// <summary>Another choice while a dashboard's picture is still being made: what comes of it is no news about the new choice.</summary>
    [Fact]
    public void ADashboardLeftBehind_SaysNothingAboutWhatRunsNow() => WpfApp.Run(true, () =>
    {
        using var cooler = new TakingCooler(1024);
        var screen = cooler.Screen;
        _ = screen.UseFileAsync(Bitmap("plain.bmp", 8, noise: false));
        screen.Enabled = true;
        WaitFor(() => screen.SentPicture is not null && screen.FileText == "plain.bmp");
        screen.Dashboard!.Document.Background = new DashboardBackground { Path = Bitmap("noise.bmp", 1024, noise: true) };
        screen.Dashboard.BackgroundFits = true;
        WaitFor(() => screen.Status.Contains("256 KiB", StringComparison.Ordinal));

        var busy = typeof(CoolerScreenViewModel).GetField("_busy", Own)!;
        WaitFor(() => !(bool)busy.GetValue(screen)!);
        typeof(CoolerScreenViewModel).GetMethod("SendFrameAsync", Own)!.Invoke(screen, null);
        Assert.True((bool)busy.GetValue(screen)!); // being made
        screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Picture);
        var told = new List<string>();
        screen.PropertyChanged += (_, _) => told.Add(screen.Status);
        WaitFor(() => !(bool)busy.GetValue(screen)! && !screen.IsPictureOld);
        Assert.DoesNotContain(told, t => t.Contains("dashboard", StringComparison.Ordinal));
    });

    /// <summary>The words follow the picture once a second at most, but not when pictures go out again.</summary>
    [Fact]
    public void AMovingDisplayThatIsBack_SaysSoAtOnce() => WpfApp.Run(true, () =>
    {
        var screen = new CoolerScreenViewModel(new Pages().CoolerScreens, new CoolerScreenSettings(), new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        var frame = new PumpDisplayFrame(new WriteableBitmap(1, 1, 96, 96, PixelFormats.Bgr32, null), 38_000, 30, IsStopped: false);
        void Call(string name, params object?[] with) => typeof(CoolerScreenViewModel).GetMethod(name, Own)!.Invoke(screen, with);
        Call("OnDisplayFrame", frame);
        Call("OnDisplayProblem", "Waiting for the collector…", null);
        Call("OnDisplayFrame", frame);
        Assert.StartsWith("On · 30.0 fps", screen.Status, StringComparison.Ordinal);
        Assert.False(screen.IsPictureOld);
        screen.Dispose();
    });

    /// <summary>The colors under another group's displays are still those of the display chosen: they say so.</summary>
    [Fact]
    public void TheChosenDisplaysOwnSettings_CarryItsName() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var growing = PumpDisplays.All.First(d => d.IsGrowing);
        var screen = new CoolerScreenViewModel(pages.CoolerScreens, new CoolerScreenSettings { Content = ScreenContentMode.Display, DisplayId = growing.Id }, new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        pages.CoolerScreens.Screens.Add(screen);
        Assert.True(pages.Screens.Show(SettingsIndex.CoolerTab));
        var host = new ContentControl { Content = pages.Screens.SelectedTab.Page };
        var window = Show(host, "MonochromeDark", 960);
        screen.DisplayGroup = PumpDisplayUses.Cooling;
        Settle(window);
        string?[] Titles() => [.. All<SettingRow>(host).Where(r => r.IsVisible).Select(r => r.Title)];
        Assert.Contains($"{growing.Name} grows with", Titles());
        Assert.Contains($"Colors of {growing.Name}", Titles());

        screen.Display = screen.Displays[0];
        Settle(window);
        Assert.Contains("Colors of Color ring", Titles());
        window.Close();
        screen.Dispose();
    });

    /// <summary>Up to 30 pictures a second: only the picture itself is news.</summary>
    [Fact]
    public void EveryPictureSent_SaysOnlyThatThePictureChanged() => WpfApp.Run(true, () =>
    {
        var screen = new CoolerScreenViewModel(new Pages().CoolerScreens, new CoolerScreenSettings(), new ScreenTarget("lcd", "Lian Li GA II LCD", 480, 480));
        var picture = new WriteableBitmap(1, 1, 96, 96, PixelFormats.Bgr32, null);
        var told = new List<string?>();
        screen.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        screen.ShowSent(picture, isLast: false);
        Assert.Contains(nameof(screen.PictureTitle), told); // "Your cooler now", from "Your cooler"

        told.Clear();
        screen.ShowSent(picture, isLast: false);
        Assert.Equal([nameof(screen.SentPicture)], told);

        told.Clear();
        screen.ShowSent(picture, isLast: true);
        Assert.Contains(nameof(screen.PictureNote), told);
        Assert.Contains(nameof(screen.PictureTitle), told);
        screen.Dispose();
    });

    /// <summary>A 24-bit BMP: one colour, or noise that no JPEG makes small.</summary>
    private string Bitmap(string name, int side, bool noise)
    {
        var pixels = new byte[side * side * 3]; // rows of whole 4 bytes: the sides are multiples of 4
        if (noise)
        {
            new Random(1).NextBytes(pixels);
        }

        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, name);
        using var file = new BinaryWriter(File.Create(path));
        file.Write("BM"u8);
        foreach (var number in new[] { 54 + pixels.Length, 0, 54, 40, side, side, 1 | (24 << 16), 0, pixels.Length, 2835, 2835, 0, 0 })
        {
            file.Write(number);
        }

        file.Write(pixels);
        return path;
    }

    /// <summary>A cooler's screen, off and a dashboard at first, with a collector that takes every picture.</summary>
    private sealed class TakingCooler : IDisposable
    {
        private readonly NamedPipeServerStream _server;
        private readonly Task _serving;
        private int _taken;

        public TakingCooler(int side = 480)
        {
            var name = $"SpaceDeck.App.Tests.{Guid.NewGuid():N}";
            _server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            _serving = Task.Run(ServeAsync);
            Pages = new Pages(name);
            Pages.Client.TrustServerProcess(Environment.ProcessId);
            Pages.Client.Start();
            WaitFor(() => Pages.Store.SupportsScreens);
            Pages.Store.ApplyCatalog(new SensorCatalog(1,
                [new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm"), new HardwareInfo("lcd", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(side, side))],
                [new SensorInfo("cpu/t", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null)]));
            Pages.Store.Sensors[0].Update(40, 30, 50, DateTimeOffset.Now.ToUnixTimeMilliseconds());
            Screen = Assert.Single(Pages.CoolerScreens.Screens);
        }

        public Pages Pages { get; }

        public CoolerScreenViewModel Screen { get; }

        /// <summary>How many pictures came.</summary>
        public int Taken => Volatile.Read(ref _taken);

        public void Dispose()
        {
            Pages.CoolerScreens.Dispose();
            Pages.Client.Dispose();
            _serving.ContinueWith(_ => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(5)); // however the connection ended
            _server.Dispose();
        }

        private async Task ServeAsync()
        {
            await _server.WaitForConnectionAsync();
            await FrameCodec.WriteAsync(_server, new HelloMessage(ProtocolInfo.Version, "test", 1000));
            while (await FrameCodec.ReadAsync(_server) is { } message)
            {
                if (message is ScreenFrameRequest)
                {
                    Interlocked.Increment(ref _taken);
                }
            }
        }
    }

    /// <summary>A screen that comes back (FanControl was started again) still knows what it was sent.</summary>
    [Fact]
    public void AScreenThatWasAway_KeepsItsLastPicture() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var screen = DrawnScreen(pages);
        var sent = screen.Preview!;
        screen.ShowSent(sent, isLast: false);
        var lcd = new HardwareInfo("lcd", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(480, 480));
        var cpu = new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm");
        var load = new SensorInfo("cpu/l", "cpu", "CPU Total", SensorKind.Load, "%", "lhm", null);
        pages.Store.ApplyCatalog(new SensorCatalog(2, [cpu], [load]));
        Assert.Empty(pages.CoolerScreens.Screens);
        pages.Store.ApplyCatalog(new SensorCatalog(3, [cpu, lcd], [load]));

        var back = Assert.Single(pages.CoolerScreens.Screens);
        Assert.NotSame(screen, back);
        Assert.Same(sent, back.SentPicture);
        Assert.StartsWith("Last sent", back.PictureNote, StringComparison.Ordinal);
        pages.CoolerScreens.Dispose();
    });

    /// <summary>Each picture is kept in memory: only of the last few that went away.</summary>
    [Fact]
    public void OfScreensThatWentAway_OnlyTheLastFewPicturesAreKept() => WpfApp.Run(true, () =>
    {
        var pages = new Pages();
        var cpu = new HardwareInfo("cpu", "Intel Core i9-14900K", HardwareKind.Cpu, null, "lhm");
        var load = new SensorInfo("cpu/l", "cpu", "CPU Total", SensorKind.Load, "%", "lhm", null);
        HardwareInfo Lcd(int i) => new($"lcd{i}", "LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(480, 480));
        for (var i = 0; i < 7; i++)
        {
            pages.Store.ApplyCatalog(new SensorCatalog(2 * i, [cpu, Lcd(i)], [load]));
            if (i != 5) // that one was sent nothing: it takes nobody's place
            {
                Assert.Single(pages.CoolerScreens.Screens).ShowSent(new WriteableBitmap(1, 1, 96, 96, PixelFormats.Bgr32, null), isLast: false);
            }

            pages.Store.ApplyCatalog(new SensorCatalog((2 * i) + 1, [cpu], [load]));
        }

        pages.Store.ApplyCatalog(new SensorCatalog(20, [cpu, .. Enumerable.Range(0, 7).Select(Lcd)], [load]));
        Assert.Equal(["lcd2", "lcd3", "lcd4", "lcd6"], pages.CoolerScreens.Screens.Where(s => s.SentPicture is not null).Select(s => s.HardwareId));
        pages.CoolerScreens.Dispose();
    });

    private const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

    private static void Press(UIElement on, Key key)
    {
        on.Focus();
        Keyboard.Focus(on);
        on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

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
        public Pages(string pipe = "SpaceDeck.App.Tests.None")
        {
            var settings = new AppSettings();
            var customizations = new SensorCustomizationService();
            var client = Client = new CollectorClient(pipe);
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

        public CollectorClient Client { get; }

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
