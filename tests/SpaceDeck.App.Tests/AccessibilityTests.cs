using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Tests;

/// <summary>What screen readers and Windows' contrast themes get from the app (the rules themselves: Core's AccessibilityTests).</summary>
public sealed class AccessibilityTests : IDisposable
{
    private readonly string _previous = AppSettings.Directory;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-access-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Func<(bool IsOn, bool IsLight)> _windows = ChosenLook.AskWindows;

    public AccessibilityTests()
    {
        Directory.CreateDirectory(_dir);
        AppSettings.UseDirectory(_dir);
    }

    public void Dispose()
    {
        ChosenLook.AskWindows = _windows;
        AppSettings.UseDirectory(_previous);
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void AContrastTheme_ShowsHighContrast_AndAfterwardsTheOwnLookAgain() => WpfApp.Run(() =>
    {
        var settings = new AppSettings { Skin = "Nord", NewLook = true, AccentColor = "#2563EB", FollowContrastTheme = true };
        try
        {
            ChosenLook.AskWindows = () => (false, false);
            ChosenLook.Show(settings);
            Assert.Equal(("Nord", false), (SkinManager.Current, ChosenLook.IsStandIn));
            Assert.NotNull(SkinManager.AccentOverride);

            ChosenLook.AskWindows = () => (true, false);
            ChosenLook.Show(settings);
            Assert.Equal(("HighContrast", true), (SkinManager.Current, ChosenLook.IsStandIn));
            Assert.Null(SkinManager.AccentOverride); // it was picked for another skin
            Assert.Equal(("Nord", "#2563EB"), (settings.Skin, settings.AccentColor));

            settings.FollowContrastTheme = false;
            ChosenLook.Show(settings);
            Assert.Equal(("Nord", false), (SkinManager.Current, ChosenLook.IsStandIn));

            settings.FollowContrastTheme = true;
            ChosenLook.AskWindows = () => (false, false);
            ChosenLook.Show(settings);
            Assert.Equal("Nord", SkinManager.Current);
            Assert.NotNull(SkinManager.AccentOverride);
        }
        finally
        {
            SkinManager.SetAccent(null);
        }
    });

    [Fact]
    public void AnUpdateBesideAContrastTheme_ChangesNoLook()
    {
        ChosenLook.AskWindows = () => (true, false);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{ "Skin": "Nord" }"""); // from an older version
        var settings = AppSettings.Load();
        Assert.Null(settings.FollowContrastTheme);
        ChosenLook.Decide(settings);
        Assert.False(settings.FollowContrastTheme);
        Assert.False(AppSettings.Load().FollowContrastTheme); // for good, not only this time

        File.Delete(path);
        File.Delete(path + ".bak");
        Assert.True(AppSettings.Load().FollowContrastTheme); // a new installation

        File.WriteAllText(path, "{ nope");
        ChosenLook.Decide(AppSettings.Load());
        Assert.False(File.Exists(path) && File.ReadAllText(path) != "{ nope"); // no defaults written at the start
    }

    [Fact]
    public void ALiveRegion_SaysNewWords_ButNotItsFirstOnes_NorANumber() => WpfApp.Run(() =>
    {
        var said = new List<string>();
        void Hear(TextBlock text) => said.Add(text.Text);
        LiveRegion.Said += Hear;
        try
        {
            var text = new TextBlock { Text = "CPU is 90 °C." };
            LiveRegion.SetSays(text, AutomationLiveSetting.Assertive);
            Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(text));
            Shown(new Border { Child = text }, () =>
            {
                Assert.Empty(said);
                Change(() => text.Text = "CPU is 91 °C.");
                Assert.Empty(said);
                Change(() => text.Text = "Pump is 0 RPM.");
                Assert.Equal(["Pump is 0 RPM."], said);

                // A message that comes and goes by its visibility ("Layout saved.").
                Change(() => text.Visibility = Visibility.Collapsed);
                Change(() => text.Visibility = Visibility.Visible);
                Assert.Equal(["Pump is 0 RPM.", "Pump is 0 RPM."], said);
            });
        }
        finally
        {
            LiveRegion.Said -= Hear;
        }
    });

    /// <summary>WPF leaves a TextBlock of a control's template out of what a screen reader finds.</summary>
    [Fact]
    public void ARowsStatus_IsFoundAndSaid() => WpfApp.Run(newLook: true, () =>
    {
        var said = new List<string>();
        void Hear(TextBlock text) => said.Add(text.Text);
        LiveRegion.Said += Hear;
        try
        {
            var row = new SettingRow { Title = "Port" };
            row.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/SpaceDeck;component/Views/NewPages.xaml", UriKind.Relative)));
            Shown(row, () =>
            {
                Change(() => row.Status = "That port is in use.");
                Assert.Equal(["That port is in use."], said);
                var words = Find<LiveText>(row).Single(t => t.Text == row.Status);
                Assert.True(UIElementAutomationPeer.CreatePeerForElement(words).IsControlElement());
                Assert.Equal(row.Status, UIElementAutomationPeer.CreatePeerForElement(words).GetName());
            });
        }
        finally
        {
            LiveRegion.Said -= Hear;
        }
    });

    private static void Change(Action change)
    {
        change();
        WpfApp.Settle();
    }

    /// <summary>In a window that is never seen: Loaded and IsVisible as in a real one.</summary>
    private static void Shown(FrameworkElement view, Action test)
    {
        const int popup = unchecked((int)0x80000000);
        using var source = new HwndSource(new HwndSourceParameters("SpaceDeck test") { WindowStyle = popup, PositionX = -32000, PositionY = -32000, Width = 400, Height = 200 })
        {
            RootVisual = view,
        };
        view.UpdateLayout();
        WpfApp.Settle();
        test();
        source.RootVisual = null;
    }

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var below in Find<T>(child))
            {
                yield return below;
            }
        }
    }
}
