using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.Tests;

/// <summary>Settings, backup and shortcuts against a folder of their own (one class: the folder is app-wide).</summary>
public sealed class SettingsFilesTests : IDisposable
{
    private readonly string _previous = AppSettings.Directory;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-app-tests-" + Guid.NewGuid().ToString("N"));

    public SettingsFilesTests()
    {
        Directory.CreateDirectory(_dir);
        AppSettings.UseDirectory(_dir);
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        AppSettings.UseDirectory(_previous);
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void FirstRun_ShowsSetup_AndAnUnreadableFileDoesNot()
    {
        Assert.False(AppSettings.Load().SetupCompleted);

        File.WriteAllText(SettingsPath, "{ nope");
        Assert.True(AppSettings.Load().SetupCompleted);
        Assert.Equal("{ nope", File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "settings.json.unreadable-*"))));
    }

    [Fact]
    public void OnlyANewInstallStartsOnTheNewLook()
    {
        Assert.True(AppSettings.Load().NewLook);

        File.WriteAllText(SettingsPath, """{ "Skin": "MonochromeDark" }"""); // from before 0.3
        var settings = AppSettings.Load();
        Assert.False(settings.NewLook);
        Assert.Equal("MonochromeDark", settings.Skin);

        settings.NewLook = true; // chosen in the Look list
        settings.Save();
        Assert.True(AppSettings.Load().NewLook);

        File.WriteAllText(SettingsPath, "{ nope");
        File.Delete(SettingsPath + ".bak");
        Assert.False(AppSettings.Load().NewLook);
    }

    [Fact]
    public void OnlyANewInstallIsLightOrDarkLikeWindows()
    {
        Assert.Equal(SkinManager.WindowsUsesLightTheme() ? "Monochrome" : "MonochromeDark", AppSettings.Load().Skin);

        File.WriteAllText(SettingsPath, "{}"); // an update without a choice of its own keeps what it showed
        Assert.Equal("Monochrome", AppSettings.Load().Skin);
    }

    [Fact]
    public void NewLimits_AreToldAfterAnUpdateOnly()
    {
        Assert.Equal(false, AppSettings.Load().NewLimitsPending);

        File.WriteAllText(SettingsPath, """{ "Skin": "Nord" }"""); // from before 0.3
        var settings = AppSettings.Load();
        Assert.Equal(true, settings.NewLimitsPending);
        settings.NewLimitsPending = false;
        settings.Save();
        Assert.Equal(false, AppSettings.Load().NewLimitsPending);
    }

    /// <summary>Both belong to this PC, whatever a backup says.</summary>
    [Fact]
    public void ARestore_LeavesTheStartWithWindowsAndTheNoticeAlone()
    {
        var root = JsonNode.Parse(RestoredSettings.From("""{ "StartWithWindows": true, "NewLimitsPending": true }""", """{ "NewLimitsPending": false }""", true, NtfySettings.NewTopic).Json)!;
        Assert.Null(root["StartWithWindows"]);
        Assert.False((bool?)root["NewLimitsPending"]);
    }

    [Theory]
    [InlineData(null, true, true, true, true, false)] // on since 0.2.3: remembered
    [InlineData(false, true, true, true, true, false)] // turned on in 0.2.3
    [InlineData(true, false, false, true, true, true)] // an uninstall took it away
    [InlineData(true, false, true, true, true, false)] // another copy of SpaceDeck starts: left alone
    [InlineData(true, false, false, false, true, false)] // a build somewhere else
    [InlineData(false, false, false, true, false, false)]
    [InlineData(null, false, false, true, null, false)]
    public void StartWithWindows_ComesBackAfterInstallingAgain(bool? choice, bool isOn, bool hasEntry, bool isInstalled, bool? kept, bool putBack) =>
        Assert.Equal((kept, putBack), AppLifetime.StartupChoice(choice, isOn, hasEntry, isInstalled));

    [Fact]
    public void Installed_IsUnderProgramFiles()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.True(AppLifetime.IsInstalled(Path.Combine(programs, "SpaceDeck", "SpaceDeck.exe")));
        Assert.False(AppLifetime.IsInstalled(Path.Combine(_dir, "SpaceDeck.exe")));
        Assert.False(AppLifetime.IsInstalled(null));
    }

    [Fact]
    public void LockedSettings_AreNotReplacedByDefaults()
    {
        const string text = """{ "Skin": "Nord" }""";
        File.WriteAllText(SettingsPath, text);
        AppSettings settings;
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            settings = AppSettings.Load();
        }

        settings.Save();
        Assert.Equal(text, File.ReadAllText(SettingsPath));
        Assert.Equal("Nord", AppSettings.Load().Skin);
    }

    [Fact]
    public void LockedSettings_KeepTheLastGoodCopy_EvenWithAnOldPlainToken()
    {
        const string copy = """{ "Skin": "Nord", "Remote": { "Devices": [ { "Name": "Phone", "Token": "0123456789abcdef0123456789abcdef" } ] } }""";
        File.WriteAllText(SettingsPath, "{ nope");
        File.WriteAllText(SettingsPath + ".bak", copy);
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal("Nord", AppSettings.Load().Skin);
        }

        Assert.Equal(copy, File.ReadAllText(SettingsPath + ".bak"));
    }

    [Fact]
    public void SettingsFromALayoutCopy_AreRepairedLikeAtStartup()
    {
        var settings = AppSettings.ParseRepaired("""{ "Sidebar": { "Enabled": true, "Columns": 40, "Opacity": 0 } }""")!;
        Assert.True(settings.Sidebar.Enabled);
        Assert.Equal(SidebarSettings.MaxColumns, settings.Sidebar.Columns);
        Assert.Equal(SidebarSettings.MinOpacity, settings.Sidebar.Opacity);
        Assert.NotNull(AppSettings.ParseRepaired("""{ "Sidebar": null }""")!.Sidebar);
    }

    [Fact]
    public void KeysOfANewerVersion_SurviveASave()
    {
        File.WriteAllText(SettingsPath, """
            { "Skin": "Nord", "NewKey": { "a": 1 }, "Remote": { "NewRemote": true }, "Sidebar": { "NewSidebar": 2 },
              "AlertRules": [ { "SensorId": "/a", "NewRule": "x" } ] }
            """);

        AppSettings.Load().Save();
        AppSettings.Load().Save();

        var root = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        Assert.Equal(1, (int)root["NewKey"]!["a"]!);
        Assert.True((bool)root["Remote"]!["NewRemote"]!);
        Assert.Equal(2, (int)root["Sidebar"]!["NewSidebar"]!);
        Assert.Equal("x", (string)root["AlertRules"]![0]!["NewRule"]!);
        Assert.Equal("Nord", (string)root["Skin"]!);
    }

    [Fact]
    public void WindowPlaces_OldOnesLoad_NewOnesSurvive_AndAnOlderVersionsMoveWins()
    {
        File.WriteAllText(SettingsPath, """
            { "MainWindowPlacement": { "Left": 10, "Top": 20, "Width": 1000, "Height": 700, "Maximized": true },
              "DashboardWindows": { "a": { "HasPosition": true, "Left": 1, "Top": 2, "Width": 500, "Height": 400, "Open": true } },
              "Sidebar": { "Monitor": "\\\\.\\DISPLAY2" } }
            """);
        var settings = AppSettings.Load();
        Assert.Equal((10, 1000, true), (settings.MainWindowPlacement!.Left, settings.MainWindowPlacement.Width, settings.MainWindowPlacement.Maximized));
        Assert.Null(settings.MainWindowPlacement.CurrentPlace());
        Assert.Null(settings.DashboardWindows["a"].CurrentPlace());
        Assert.Equal((@"\\.\DISPLAY2", null), (settings.Sidebar.Monitor, settings.Sidebar.MonitorIdentity));

        var place = new RememberedPlace
        {
            Monitor = new RememberedMonitor { Id = "path", X = 2560, Width = 1920, Height = 1080, Scale = 1.5 },
            X = 200,
            Y = 100,
            Width = 600,
            Height = 400,
        };
        settings.MainWindowPlacement.Set(place);
        settings.DashboardWindows["a"].Set(place);
        settings.Save();

        settings = AppSettings.Load();
        Assert.Equal(place, settings.MainWindowPlacement!.CurrentPlace());
        Assert.Equal(place, settings.DashboardWindows["a"].CurrentPlace());
        Assert.True(settings.DashboardWindows["a"].Open);

        settings.DashboardWindows["a"].Left = 5; // what an older SpaceDeck writes; it keeps the key it doesn't know
        Assert.Null(settings.DashboardWindows["a"].CurrentPlace());
    }

    [Fact]
    public void Restore_NeverTakesRemoteControlFromTheBackup()
    {
        const string backup = """{ "Remote": { "Enabled": true, "AllowControl": true } }""";

        Assert.Null(JsonNode.Parse(RestoredSettings.From(backup, null, false, NtfySettings.NewTopic).Json)!["Remote"]!["AllowControl"]);
        var kept = JsonNode.Parse(RestoredSettings.From("""{ "Remote": { "AllowControl": false } }""", backup, false, NtfySettings.NewTopic).Json)!;
        Assert.True((bool)kept["Remote"]!["AllowControl"]!);
    }

    [Fact]
    public void BackupWithValuesThisVersionDoesNotKnow_IsRefused()
    {
        var path = Path.Combine(_dir, "new.zip");
        WriteBackup(path, """{ "TemperatureUnit": "Rankine" }""");

        Assert.Contains("settings.json", Assert.Throws<InvalidDataException>(() => BackupService.Inspect(path)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BackupThenRestore_BringsTheSettingsBack_AndDropsWhatIsNotInIt()
    {
        var settings = AppSettings.Load();
        settings.Skin = "Nord";
        settings.NewLook = true;
        settings.Save();
        Directory.CreateDirectory(Path.Combine(_dir, "dashboards"));
        File.WriteAllText(Path.Combine(_dir, "dashboards", "broken.json"), "{ nope"); // must not spoil the backup
        var backup = Path.Combine(_dir, "backup.zip");
        File.WriteAllText(backup + ".tmp", "somebody's own file");
        var report = BackupService.Create(backup, settings);
        Assert.Equal((1, "backup.zip"), (report.Files, report.FileName));
        Assert.Contains("broken.json", Assert.Single(report.LeftOut), StringComparison.Ordinal);
        Assert.Equal("somebody's own file", File.ReadAllText(backup + ".tmp"));

        settings.Skin = "Paper";
        settings.NewLook = false;
        settings.Save();
        File.WriteAllText(Path.Combine(_dir, "sensors.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "sensors.json.bak"), "{}");
        File.WriteAllText(Path.Combine(_dir, "collector-restore.json"), "{}");
        StageWithoutCollector(backup);

        Assert.StartsWith("Restored", BackupService.ApplyPendingRestore(), StringComparison.Ordinal);

        Assert.Equal("Nord", AppSettings.Load().Skin);
        Assert.True(AppSettings.Load().NewLook);
        Assert.False(File.Exists(Path.Combine(_dir, "sensors.json")));
        Assert.False(File.Exists(Path.Combine(_dir, "sensors.json.bak"))); // or the old names would come back from it
        Assert.False(File.Exists(Path.Combine(_dir, "collector-restore.json")));
    }

    [Fact]
    public void ABackup_LeavesOutTheUsersOwnCopies_AndARestoreLeavesThemAlone()
    {
        var settings = AppSettings.Load();
        settings.Ntfy.Topic = "my-topic";
        settings.Save();
        var own = Path.Combine(_dir, "settings - Copy.json");
        File.Copy(SettingsPath, own);
        var backup = Path.Combine(_dir, "backup.zip");
        Assert.Equal(1, BackupService.Create(backup, settings).Files);

        using (var zip = ZipFile.Open(backup, ZipArchiveMode.Update))
        {
            Assert.Null(zip.GetEntry("settings - Copy.json"));
            using var writer = new StreamWriter(zip.CreateEntry("settings - Copy.json").Open()); // as 0.2.3 did
            writer.Write("{}");
        }

        StageWithoutCollector(backup);
        Assert.StartsWith("Restored", BackupService.ApplyPendingRestore(), StringComparison.Ordinal);
        Assert.Contains("my-topic", File.ReadAllText(own), StringComparison.Ordinal);
        Assert.Equal("my-topic", AppSettings.Load().Ntfy.Topic);
    }

    /// <summary>A power cut during the restore, and then the backup can't be used: this PC's files come back from the first try's folder.</summary>
    [Theory]
    [InlineData(true)] // refused before anything is moved
    [InlineData(false)] // fails while it is written
    public void ACutOffRestoreThatFailsAtTheSecondTry_PutsThisPcsFilesBack(bool isDamaged)
    {
        var settings = AppSettings.Load();
        settings.Ntfy.Topic = "my-topic";
        settings.Save();
        var aside = Path.Combine(_dir, "before-restore", "2026-12-23 101500");
        Directory.CreateDirectory(Path.Combine(aside, "dashboards"));
        File.Move(SettingsPath, Path.Combine(aside, "settings.json"));
        File.WriteAllText(Path.Combine(aside, "dashboards", "main.json"), """{ "name": "Mine" }""");
        File.WriteAllText(Path.Combine(_dir, "restore-pending.txt"), "2026-12-23 101500");
        File.WriteAllText(SettingsPath, """{ "Ntfy": { "Topic": "of-the-backup" } }""");

        var pending = Path.Combine(_dir, "restore-pending.zip");
        if (isDamaged)
        {
            File.WriteAllText(pending, "not a zip");
        }
        else
        {
            WriteBackup(pending, """{ "Skin": "Nord", "Skin": "Nord", "Remote": {} }"""); // twice: found out only when it is written
        }

        var message = BackupService.ApplyPendingRestore();
        Assert.StartsWith("Couldn't restore", message, StringComparison.Ordinal);
        Assert.Contains(aside, message, StringComparison.Ordinal);
        Assert.Equal("my-topic", AppSettings.Load().Ntfy.Topic);
        Assert.Contains("Mine", File.ReadAllText(Path.Combine(_dir, "dashboards", "main.json")), StringComparison.Ordinal);
        Assert.False(File.Exists(pending));
        Assert.False(File.Exists(Path.Combine(_dir, "restore-pending.txt")));
    }

    [Fact]
    public void WhenThisPcsSettingsCantBePutBack_TheNextTryStillFindsThem()
    {
        var settings = AppSettings.Load();
        settings.Ntfy.Topic = "my-topic";
        settings.Save();
        var aside = Directory.CreateDirectory(Path.Combine(_dir, "before-restore", "2026-12-23 101500")).FullName;
        File.Move(SettingsPath, Path.Combine(aside, "settings.json"));
        var note = Path.Combine(_dir, "restore-pending.txt");
        File.WriteAllText(note, "2026-12-23 101500");
        Directory.CreateDirectory(SettingsPath); // a folder in its place: nothing can be written there
        var pending = Path.Combine(_dir, "restore-pending.zip");
        WriteBackup(pending, "{}");

        string? message;
        using (new FileStream(pending, FileMode.Open, FileAccess.Read, FileShare.Read)) // can't be deleted
        {
            message = BackupService.ApplyPendingRestore();
        }

        Assert.Contains($"settings.json. They are in {aside}", message, StringComparison.Ordinal);
        Assert.Equal(File.Exists(pending), File.Exists(note));
        if (File.Exists(pending)) // Windows
        {
            Directory.Delete(SettingsPath);
            Assert.StartsWith("Restored", BackupService.ApplyPendingRestore(), StringComparison.Ordinal);
            Assert.Equal("my-topic", AppSettings.Load().Ntfy.Topic);
        }
    }

    [Fact]
    public void WithoutItsNote_AnOlderFolder_IsNotTakenForThisPcsSettings()
    {
        var settings = AppSettings.Load();
        var backup = Path.Combine(_dir, "backup.zip");
        BackupService.Create(backup, settings);
        StageWithoutCollector(backup);
        File.Delete(SettingsPath);
        var older = Directory.CreateDirectory(Path.Combine(_dir, "before-restore", "2026-12-01 090000")).FullName;
        File.WriteAllText(Path.Combine(older, "settings.json"), """{ "Remote": { "Pin": "424242" } }""");

        Assert.StartsWith("Restored", BackupService.ApplyPendingRestore(), StringComparison.Ordinal);
        Assert.NotEqual("424242", AppSettings.Load().Remote.Pin);
    }

    [Fact]
    public void ABackupThatLacksSomething_SaysSo_AndKeepsTheEarlierOne()
    {
        var settings = AppSettings.Load();
        var backup = Path.Combine(_dir, "backup.zip");
        BackupService.Create(backup, settings);
        var before = File.ReadAllBytes(backup);

        var dashboards = Directory.CreateDirectory(Path.Combine(_dir, "dashboards")).FullName;
        File.WriteAllText(Path.Combine(dashboards, "full.json"), $$"""{ "name": "Full", "tiles": [ {{string.Join(',', Enumerable.Repeat("{}", DashboardRepository.MaxTiles + 1))}} ] }""");
        File.WriteAllText(Path.Combine(dashboards, "odd.json"), """{ "name": 5 }"""); // JSON, but no dashboard
        var report = BackupService.Create(backup, settings);

        Assert.Equal(("backup (2).zip", "backup.zip"), (report.FileName, report.KeptEarlier));
        Assert.Equal(before, File.ReadAllBytes(backup));
        Assert.Contains("\"Full\"", report.Text, StringComparison.Ordinal);
        Assert.Contains("odd.json", report.Text, StringComparison.Ordinal);
        Assert.Equal(0, BackupService.Inspect(Path.Combine(_dir, report.FileName)).UnreadableDashboards);
    }

    [Fact]
    public void RestoringABackupWithAnotherPhoneServer_SwitchesPhoneAlertsOff_AndSaysSo()
    {
        var settings = AppSettings.Load();
        settings.Ntfy.Topic = "my-topic";
        settings.Save();
        var backup = Path.Combine(_dir, "theirs.zip");
        WriteBackup(backup, """{ "Ntfy": { "Enabled": true, "Server": "https://other.example", "Topic": "theirs" }, "Remote": { "Enabled": true } }""");
        BackupService.Stage(backup);

        var message = BackupService.ApplyPendingRestore();
        Assert.StartsWith("Restored", message, StringComparison.Ordinal);
        Assert.Contains("https://other.example", message, StringComparison.Ordinal);
        Assert.Contains("the network dashboard", message, StringComparison.Ordinal); // the backup doesn't say which PC it is from
        settings = AppSettings.Load();
        Assert.False(settings.Ntfy.Enabled);
        Assert.StartsWith("spacedeck-", settings.Ntfy.Topic, StringComparison.Ordinal);
        Assert.False(settings.Remote.Enabled);
        Assert.False(File.Exists(Path.Combine(_dir, "restore-pending.txt")));
    }

    [Fact]
    public void ABackupWithEmptySettings_IsRefused()
    {
        var path = Path.Combine(_dir, "null.zip");
        WriteBackup(path, "null");
        Assert.Throws<InvalidDataException>(() => BackupService.Inspect(path));
    }

    [Fact]
    public void ABackupThatCouldNotBeRestored_DoesNotReplaceTheOldOne()
    {
        var settings = AppSettings.Load();
        var backup = Path.Combine(_dir, "backup.zip");
        BackupService.Create(backup, settings);
        var before = File.ReadAllBytes(backup);

        File.WriteAllText(Path.Combine(_dir, "sensors.json"), "[]"); // JSON, but no sensor names
        Assert.Contains("sensors.json", Assert.Throws<InvalidDataException>(() => BackupService.Create(backup, settings)).Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(backup));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void ADashboardsNewSettings_SurviveBackupAndRestore()
    {
        var settings = AppSettings.Load();
        var repo = new DashboardRepository(Path.Combine(_dir, "dashboards"));
        var doc = new DashboardDocument
        {
            Id = "part",
            Tiles =
            [
                new TileSpec { Type = WidgetType.Section, Section = "cpu", Layout = SectionLayouts.Part, BigRows = ["a"], PeakRows = ["b"], RowOrder = ["b", "a"] },
                new TileSpec { Type = WidgetType.ClosestToLimit, Row = 20 },
                new TileSpec { Type = WidgetType.ActiveWarnings, Row = 30 },
            ],
        };
        repo.Save(doc);
        var path = Path.Combine(_dir, "dashboards", "part.json");
        var saved = File.ReadAllText(path);
        var backup = Path.Combine(_dir, "backup.zip");
        Assert.Equal(2, BackupService.Create(backup, settings).Files);
        File.Delete(path);
        File.SetAttributes(backup, FileAttributes.ReadOnly); // a write-protected backup restores too
        try
        {
            BackupService.Stage(backup);
        }
        finally
        {
            File.SetAttributes(backup, FileAttributes.Normal);
        }

        Assert.StartsWith("Restored", BackupService.ApplyPendingRestore(), StringComparison.Ordinal);
        Assert.Equal(saved, File.ReadAllText(path));
        Assert.Equal(3, Assert.Single(repo.LoadAll()).Tiles.Count);
    }

    /// <summary>Every kind of setting 0.2.3 had, as it wrote them.</summary>
    [Fact]
    public void SettingsFrom023_KeepEveryValue()
    {
        var old = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Files-0.2.3", "settings.json"));
        File.WriteAllText(SettingsPath, old);
        AppSettings.Load().Save();
        var saved = File.ReadAllText(SettingsPath);
        AssertHolds(JsonNode.Parse(old)!, JsonNode.Parse(saved), "");
        Assert.False(AppSettings.Load().NewLook);

        AppSettings.Load().Save();
        Assert.Equal(saved, File.ReadAllText(SettingsPath));

        static void AssertHolds(JsonNode old, JsonNode? now, string at)
        {
            if (old is JsonObject o)
            {
                foreach (var (key, value) in o.Where(p => p.Value is not null))
                {
                    AssertHolds(value!, now?[key], $"{at}/{key}");
                }
            }
            else if (old is JsonArray a)
            {
                Assert.Equal(a.Count, (now as JsonArray)?.Count);
                for (var i = 0; i < a.Count; i++)
                {
                    AssertHolds(a[i]!, now![i], $"{at}[{i}]");
                }
            }
            else
            {
                Assert.True(JsonNode.DeepEquals(old, now), $"{at}: {old} became {now}");
            }
        }
    }

    [Fact]
    public void ARestoreCutOffByAPowerCut_StillKeepsThisPcsSecrets()
    {
        var settings = AppSettings.Load();
        settings.Ntfy.Topic = "my-topic";
        settings.Save();
        var backup = Path.Combine(_dir, "backup.zip");
        BackupService.Create(backup, settings);
        StageWithoutCollector(backup);

        // It got as far as putting the settings aside.
        var aside = Directory.CreateDirectory(Path.Combine(_dir, "before-restore", "2026-12-23 101500")).FullName;
        File.Move(SettingsPath, Path.Combine(aside, "settings.json"));
        File.WriteAllText(Path.Combine(_dir, "restore-pending.txt"), "2026-12-23 101500");
        var older = Directory.CreateDirectory(Path.Combine(_dir, "before-restore", "2026-12-01 090000")).FullName;
        File.WriteAllText(Path.Combine(older, "settings.json"), """{ "Ntfy": { "Topic": "older-topic" } }""");
        File.WriteAllText(SettingsPath, """{ "Ntfy": { "Topic": "of-the-backup" } }"""); // cut off while writing the new ones

        Assert.StartsWith("Restored", BackupService.ApplyPendingRestore(), StringComparison.Ordinal);
        Assert.Equal("my-topic", AppSettings.Load().Ntfy.Topic);
    }

    [Fact]
    public void ANumberTooBigInTheSettings_DoesNotStopSaving()
    {
        File.WriteAllText(SettingsPath, """{ "Skin": "Nord", "MainWindowPlacement": { "Left": 1e999 }, "FanMaxRpm": { "a": 1e99 } }""");
        AppSettings.Load().Save();
        Assert.Equal("Nord", AppSettings.Load().Skin);
        Assert.Equal(0, AppSettings.Load().MainWindowPlacement!.Left);
    }

    [Fact]
    public void TheLowestVoltages_AreSaved_AndOlderSettingsLoad()
    {
        File.WriteAllText(SettingsPath, """{ "BarPeaks": { "vcore": 1.316 } }""");
        var settings = AppSettings.Load();
        Assert.Empty(settings.BarLows);
        settings.BarLows["vcore"] = 0.712f;
        settings.Save();
        Assert.Equal((0.712f, 1.316f), (AppSettings.Load().BarLows["vcore"], AppSettings.Load().BarPeaks["vcore"]));

        File.WriteAllText(SettingsPath, """{ "BarLows": null }""");
        Assert.Empty(AppSettings.Load().BarLows);
    }

    [Fact]
    public void RefusedShortcut_KeepsTheSavedOne()
    {
        var result = OnStaThread(() =>
        {
            var settings = new AppSettings { OverlayHotkey = "Ctrl+Shift+Alt+F23" };
            using var other = new GlobalHotkeyService(new AppSettings { OverlayHotkey = settings.OverlayHotkey, ClickThroughHotkey = "" }, null!);
            other.Start(); // "another app" holds it
            using var service = new GlobalHotkeyService(settings, null!);
            service.Start();
            var same = service.Apply(settings.OverlayHotkey);
            var invalid = service.Apply("nonsense");
            return (same, invalid, settings.OverlayHotkey);
        });

        Assert.False(result.same);
        Assert.False(result.invalid);
        Assert.Equal("Ctrl+Shift+Alt+F23", result.OverlayHotkey);
    }

    /// <summary>The PC running the tests may have collector settings, which a backup then holds.</summary>
    private static void StageWithoutCollector(string backup)
    {
        using (var zip = ZipFile.Open(backup, ZipArchiveMode.Update))
        {
            zip.GetEntry("collector/collector.json")?.Delete();
        }

        BackupService.Stage(backup);
    }

    /// <summary>1: 0.2.3 would restore a backup without the phone alerts' topic, and end them without a word.</summary>
    [Fact]
    public void ABackup_SaysItNeedsThisVersion_AndOlderOnesAreRead()
    {
        File.WriteAllText(SettingsPath, "{}");
        var made = Path.Combine(_dir, "made.zip");
        BackupService.Create(made, settingsAreSaved: true);
        using (var zip = ZipFile.OpenRead(made))
        using (var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open()))
        {
            Assert.Equal(2, (int)JsonNode.Parse(reader.ReadToEnd())!["version"]!);
        }

        Assert.NotNull(BackupService.Inspect(made)); // its own check too
        var older = Path.Combine(_dir, "older.zip");
        WriteBackup(older, "{}"); // version 1
        Assert.Equal(1, BackupService.Inspect(older).Files);
    }

    private static void WriteBackup(string path, string settings)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add("manifest.json", """{ "format": "spacedeck-backup", "version": 1 }""");
        Add("settings.json", settings);

        void Add(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
    }

    private static T OnStaThread<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return error is null ? result : throw new InvalidOperationException("Failed on the STA thread.", error);
    }
}
