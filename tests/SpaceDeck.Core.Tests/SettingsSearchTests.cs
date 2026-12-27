using System.Text.RegularExpressions;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Search;

namespace SpaceDeck.Core.Tests;

/// <summary>The search on the new look's Settings page, and that every setting of the classic pages has its place in the new ones.</summary>
public partial class SettingsSearchTests
{
    [Theory]
    [InlineData("tray", "Minimize to the tray")]
    [InlineData("FAHRENHEIT", "Temperature unit")]
    [InlineData("hotkey", "Show or hide dashboard windows")]
    [InlineData("dark theme", "Look")]
    [InlineData("restart sensors", "Restart sensors")]
    [InlineData("fancontrol", "FanControl location")]
    [InlineData("old layout", "Restore my old layout")]
    [InlineData("update", "Updates")]
    [InlineData("poll", "Read the sensors")]
    public void FindsASetting_ByTitleOrOtherWords(string typed, string title) =>
        Assert.Equal(title, SettingsSearch.Find(typed, SettingsIndex.All).First(e => !e.IsElsewhere).Title);

    [Theory]
    [InlineData("accent color", "accent colour", "accent")]
    [InlineData("license", "licence", "licence")]
    [InlineData("minimize", "minimise", "minimize-to-tray")]
    [InlineData("customize", "customise", "reset-names")]
    public void BothSpellings_FindTheSame(string american, string british, string key) =>
        Assert.All([american, british], typed => Assert.Equal(key, SettingsSearch.Find(typed, SettingsIndex.All)[0].Key));

    /// <summary>Texts are American. A binding's path ("{Binding Colours}") is code, and "tick" is also a mark on a scale.</summary>
    [Fact]
    public void NoTextInTheViewsIsBritish()
    {
        var files = Directory.GetFiles(Path.GetDirectoryName(Views)!, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")).ToList();
        Assert.NotEmpty(files);
        var british = from file in files
                      from text in TextPattern().Matches(CommentPattern().Replace(File.ReadAllText(file), ""))
                      where BritishPattern().IsMatch(text.Value)
                      select $"{Path.GetFileName(file)}: {text.Value}";
        Assert.Empty(british);
    }

    [Theory]
    [InlineData("sidebar", "screens", "sidebar")]
    [InlineData("voltages", "sensors", "voltages")]
    [InlineData("phone", "screens", "phone")]
    [InlineData("ntfy", "screens", "phone")]
    [InlineData("data.json", "screens", "programs")]
    [InlineData("second monitor", "screens", "monitors")]
    [InlineData("lcd", "screens", "cooler")]
    [InlineData("automation", "profiles", null)]
    [InlineData("quiet hours", "alerts", null)]
    [InlineData("devices", "overview", null)]
    [InlineData("device cards", "overview", null)]
    public void FindsWhatMoved_First(string typed, string page, string? tab)
    {
        var first = SettingsSearch.Find(typed, SettingsIndex.All)[0];
        Assert.Equal((page, tab), (first.Page, first.Tab));
        Assert.StartsWith("Open ", first.PlaceText, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryWordCounts_ButAWholeQuestionStillFindsSomething()
    {
        Assert.Contains(SettingsSearch.Find("how do I change the sidebar", SettingsIndex.All), e => e.Tab == "sidebar");
        Assert.DoesNotContain(SettingsSearch.Find("temperature unit", SettingsIndex.All), e => e.Key == "accent");
        Assert.Empty(SettingsSearch.Find("  ", SettingsIndex.All));
        Assert.Empty(SettingsSearch.Find("xyzzy", SettingsIndex.All));
    }

    /// <summary>A row the search doesn't know can't be found; an entry without a row leads nowhere.</summary>
    [Fact]
    public void TheIndexAndTheRowsAgree()
    {
        foreach (var (group, file) in new[]
        {
            (SettingsIndex.Look, "SettingsLookView"), (SettingsIndex.Startup, "SettingsStartupView"), (SettingsIndex.Shortcuts, "SettingsShortcutsView"),
            (SettingsIndex.Troubleshooting, "SettingsTroubleshootingView"), (SettingsIndex.Backup, "SettingsBackupView"), (SettingsIndex.About, "SettingsAboutView"),
        })
        {
            var rows = RowPattern().Matches(View(file)).Select(m => (m.Groups[1].Value, m.Groups[2].Value));
            var entries = SettingsIndex.All.Where(e => !e.IsElsewhere && e.Tab == group).Select(e => (e.Key, e.Title));
            Assert.Equal(entries.Order(), rows.Order());
        }

        var keys = SettingsIndex.All.Where(e => !e.IsElsewhere).Select(e => e.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());

        // The page picks a group's rows by its key; the first group is what it shows otherwise.
        var page = View("SettingsPageView");
        Assert.All(SettingsIndex.Groups.Skip(1), g => Assert.Contains($"SelectedGroup.Key}}\" Value=\"{g.Key}\"", page, StringComparison.Ordinal));
    }

    /// <summary>Everything the classic Settings, Diagnostics and About pages show or do is somewhere on the new pages.</summary>
    [Fact]
    public void NothingOfTheClassicPagesIsLost()
    {
        // Shown in other words, or by a command that does the same.
        string[] replaced =
        [
            "ConnectionState", "ServerVersion", "HardwareCount", "CollectorModeText", "CollectorSupportsSettings", // ServiceText, ServiceSettingsText, ServiceReason
            "PollIntervalMs", "ApplyPollIntervalCommand", // Interval: applied when picked
            "OpenLogsCommand", // OpenCollectorLogsCommand: the same folder
            "CanBackup", "CanCheckForUpdates", "IsReplay", // NotInReplay: greyed with the reason instead of missing
            "CanRestartSensors", // RestartSensorsReason, likewise
            "AppVersionText", // AppVersion
            "Sidebar", "CoolerScreens", // the sections themselves: tabs of the Screens page
            "Preview", // SentPicture: only what was really sent
            "CoolerRestart", "IsVisible", // the CoolerRestartPanel, which ScreensCoolerView has too
        ];
        string[] pages =
        [
            "ScreensSidebarView", "ScreensCoolerView", "ScreensPhoneView", "ScreensProgramsView", "PhoneAlertsView", "SettingsLookView", "SettingsStartupView",
            "SettingsShortcutsView", "SettingsTroubleshootingView", "SettingsBackupView", "SettingsAboutView",
        ];
        var now = pages.SelectMany(p => Bound(View(p))).ToHashSet();
        var before = new[] { "SettingsView", "DiagnosticsView", "AboutView" }.SelectMany(p => Bound(View(p))).Distinct();
        Assert.Empty(before.Except(now).Except(replaced));
    }

    /// <summary>The classic pages keep "collector"; the new ones never say it, nor "skin".</summary>
    [Fact]
    public void TheNewPages_UseTheAgreedWords()
    {
        foreach (var file in Directory.GetFiles(Views, "Settings*View.xaml").Concat(Directory.GetFiles(Views, "Screens*View.xaml"))
            .Where(f => Path.GetFileName(f) != "SettingsView.xaml"))
        {
            var words = ShownPattern().Matches(CommentPattern().Replace(File.ReadAllText(file), "")).Select(m => m.Groups[1].Value).Where(t => !t.StartsWith('{'));
            Assert.All(words, t => Assert.DoesNotMatch("(?i)\\b(skin|collector|automation)\\b", t));
        }
    }

    /// <summary>The other new views (pages, tiles, the windows behind "Change…" and "Rename…") use the same names of things and places.</summary>
    [Fact]
    public void TheNewViews_NameThingsAlike()
    {
        string[] views = ["NewTiles", "MainShell", "DashboardPage", "TileEditorView", "SensorEditView", "BarChoicesView", "RowBarsView", "ChooseRowsWindow", "FanProfilesView", "CoolerRestartPanel", "NewDashboardWindow", "PartView", "PeaksLine"];
        foreach (var file in Directory.GetFiles(Path.Combine(Views, "Pages"), "*.xaml").Concat(views.Select(v => Path.Combine(Views, v + ".xaml"))))
        {
            var words = ShownPattern().Matches(CommentPattern().Replace(File.ReadAllText(file), "")).Select(m => m.Groups[1].Value).Where(t => !t.StartsWith('{'));
            Assert.All(words, t => Assert.DoesNotMatch("(?i)\\b(collector|widgets?|min ?/ ?max|automation|network dashboard|configs?)\\b|in Settings\\b|Diagnostics\\b", t));
        }
    }

    [Theory]
    [InlineData("Couldn't reach the collector service.", "Couldn’t reach the background service.")]
    [InlineData("Collector service", "Background service")]
    [InlineData("Saved. The collector reopens the hardware.", "Saved. The background service reopens the hardware.")]
    [InlineData("The collector service isn't installed. Run scripts\\Install-Collector.ps1 as administrator.", "The background service isn’t installed. Install SpaceDeck again.")]
    [InlineData("C:\\x\\Install-Collector.ps1 is missing", "C:\\x\\Install-Collector.ps1 is missing")]
    [InlineData("Couldn't open C:\\Users\\Bob's PC\\SpaceDeck.", "Couldn’t open C:\\Users\\Bob's PC\\SpaceDeck.")]
    [InlineData("Exporting needs the updated collector: rebuild and restart it.", "Exporting needs a newer background service. Update SpaceDeck’s background service first.")]
    [InlineData("Resetting min/max needs the updated collector: rebuild and restart it.", "This needs a newer background service. Update SpaceDeck’s background service first.")]
    [InlineData("The collector hasn't sent a stability logbook. If this stays, the collector is older than this app: update it (run scripts\\Install-Collector.ps1 again, or reinstall SpaceDeck).",
        "The background service hasn’t sent a stability logbook. If this stays, it is older than this app: install SpaceDeck again.")]
    [InlineData("Connected, but the collector speaks protocol 3 and this app 4. Update (rebuild/reinstall) the collector and restart it.",
        "Connected, but the app and the background service have different versions. Install SpaceDeck again to update it.")]
    [InlineData("Try \"Restart sensors\" in Diagnostics; if that doesn't help, restart the PC.", "Try “Restart sensors” under Settings, Troubleshooting; if that doesn’t help, restart the PC.")]
    [InlineData("FanControl wasn't found. Set its location in Settings.", "FanControl wasn’t found. Set its location under Settings, Troubleshooting.")]
    [InlineData("C:\\FanControl\\FanControl.exe (3 configs)", "C:\\FanControl\\FanControl.exe (3 fan profiles)")]
    [InlineData("Min/max since the collector started, 9:14 PM", "Lowest and highest since the background service started, 9:14 PM")]
    [InlineData("Another program is answering on SpaceDeck's connection — not the SpaceDeck collector service. Data is not shown.",
        "Another program is answering on SpaceDeck’s connection — not SpaceDeck’s background service. Data is not shown.")]
    [InlineData("C:\\ProgramData\\SpaceDeck\\collector.json is broken", "C:\\ProgramData\\SpaceDeck\\collector.json is broken")]
    [InlineData(null, null)]
    public void MessagesOfBothLooks_GetTheNewWords(string? classic, string? expected) => Assert.Equal(expected, PlainWords.Of(classic));

    [Theory]
    [InlineData(true, null, false, "Open.")]
    [InlineData(false, null, false, "Closed.")]
    [InlineData(true, "DELL U2720Q", true, "Open on DELL U2720Q.")]
    [InlineData(false, "DELL U2720Q", true, "Closed. It opens on DELL U2720Q.")]
    [InlineData(true, "Display 2", false, "Display 2 is not connected. The window goes back there when it returns.")]
    [InlineData(false, "Display 2", false, "Closed. Display 2 is not connected.")]
    public void AWindowsState_InWords(bool open, string? monitor, bool connected, string expected) =>
        Assert.Equal(expected, PlacedWindows.StateText(new PlacedWindow("id", "Main", open, monitor, connected)));

    private static string Views => Path.Combine(SkinFilesTests.SkinDirectory(), "..", "..", "Views");

    private static string View(string name) => File.ReadAllText(Path.Combine(Views, name + ".xaml"));

    /// <summary>The last name of each binding: "Remote.Pin" and "Pin" are the same setting.</summary>
    private static IEnumerable<string> Bound(string xaml) => BindingPattern().Matches(xaml).Select(m => m.Groups[1].Value.Split('.')[^1]);

    [GeneratedRegex("""<controls:SettingRow Key="([^"]+)" Title="([^"]+)"[\s/>]""")]
    private static partial Regex RowPattern();

    [GeneratedRegex(@"\{Binding (?:Path=)?([A-Za-z][\w.]*)\s*[,}]")]
    private static partial Regex BindingPattern();

    [GeneratedRegex("""(?:Title|Help|Content|Text|ToolTip|Problem|AutomationProperties\.Name)="([^"]*)"|ConverterParameter='([^']*)'""")]
    private static partial Regex ShownPattern();

    [GeneratedRegex("""(?<=\s)(?:Title|Help|Content|Text|ToolTip|Problem|Reason|Status|Header|Tag|Value|AutomationProperties\.\w+)="[^"]*"|ConverterParameter='[^']*'|(?<=>)[^<]+""")]
    private static partial Regex TextPattern();

    [GeneratedRegex(@"(?<!Binding |[\w.])(?:\w*colour\w*|\w*grey\w*|licence\w*|un-?tick\w*|ticked|tick (?!=)|\w*centre\w*|cancell(?:ed|ing)|behaviour\w*|favour\w*|programmes?|catalogue\w*|\w+(?:nal|mal|cog|gan|tom|mim|nim|xim|tim|chron)is(?:e|ed|es|ing|ation))\b", RegexOptions.IgnoreCase)]
    private static partial Regex BritishPattern();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex CommentPattern();
}
