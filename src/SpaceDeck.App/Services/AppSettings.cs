using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Remote;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Storage;
using CoreRect = SpaceDeck.Core.Screens.PixelRect;

namespace SpaceDeck.App.Services;

/// <summary>Per-user UI settings, stored in <c>%AppData%\SpaceDeck\settings.json</c>.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        FiniteNumbers.AddTo(options);
        return options;
    }

    /// <summary>%AppData%\SpaceDeck.</summary>
    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceDeck");

    /// <summary>Where this instance keeps its files: <see cref="DefaultDirectory"/>, or a replay's own profile folder.</summary>
    public static string Directory { get; private set; } = DefaultDirectory;

    /// <summary>Use another folder (replay mode). Call before anything loads or saves.</summary>
    internal static void UseDirectory(string directory) => Directory = directory;

    private static string FilePath => Path.Combine(Directory, "settings.json");

    public TemperatureUnit TemperatureUnit { get; set; } = TemperatureUnit.Celsius;

    /// <summary>Visual skin id (one of <c>SkinManager.Available</c>, see Themes/Skins); "Monochrome" by default.</summary>
    public string Skin { get; set; } = "Monochrome";

    /// <summary>
    /// The skin in its new form (0.3) instead of as it was before ("classic"). False when the file doesn't say, so an
    /// update never changes anybody's look; only a brand-new install starts with it on (see <see cref="Load"/>).
    /// </summary>
    public bool NewLook { get; set; }

    /// <summary>
    /// The High contrast skin stands in for <see cref="Skin"/> while Windows has a contrast theme on (<see cref="ChosenLook"/>).
    /// Null = a file from before this choice; decided at the next start.
    /// </summary>
    public bool? FollowContrastTheme { get; set; }

    /// <summary>Sensor ids picked on the History page.</summary>
    public List<string> HistorySensors { get; set; } = [];

    /// <summary>The user took every sensor off the History page: it stays empty instead of getting the usual ones again.</summary>
    public bool HistoryIsEmpty { get; set; }

    public int HistoryWindowSeconds { get; set; } = 300;

    /// <summary>The same for the new look's page, which has longer ranges too; 0 = as <see cref="HistoryWindowSeconds"/>.</summary>
    public int HistoryRangeSeconds { get; set; }

    /// <summary>New look: crashes and alerts aren't marked on the History page.</summary>
    public bool HistoryHidesMarks { get; set; }

    /// <summary>Optional override when FanControl isn't found automatically.</summary>
    public string? FanControlExePath { get; set; }

    /// <summary>The FanControl config SpaceDeck last switched to (FanControl doesn't report its active config).</summary>
    public string? LastFanProfile { get; set; }

    public string? LastPage { get; set; }

    /// <summary>Id of the dashboard tab shown last.</summary>
    public string? LastDashboard { get; set; }

    /// <summary>Windows pop-ups for alerts (levels still color the UI when off). The phone has its own: <see cref="NtfySettings.Enabled"/>.</summary>
    public bool AlertsEnabled { get; set; } = true;

    /// <summary>Also notify for warnings (critical always notifies).</summary>
    public bool AlertNotifyWarnings { get; set; } = true;

    /// <summary>Notify when a sensor is back to normal.</summary>
    public bool AlertNotifyCleared { get; set; }

    /// <summary>Minutes until an alert that stays critical is notified again (later repeats wait longer: AlertReminders); 0 = once only.</summary>
    public int AlertRepeatMinutes { get; set; } = 15;

    /// <summary>
    /// Highest RPM every fan has held on this PC, per sensor id: a fan that has spun before and stands still after a
    /// start raises its alert. Unlike <see cref="FanMaxRpm"/> it covers all fans, not only those shown in a section.
    /// </summary>
    public Dictionary<string, float> FansSeenSpinning { get; set; } = new();

    /// <summary>User rules, overriding the built-in defaults for the same sensor (a disabled rule silences it).</summary>
    public List<AlertRule> AlertRules { get; set; } = [];

    /// <summary>The window's close button hides SpaceDeck to the tray instead of quitting.</summary>
    public bool CloseToTray { get; set; }

    /// <summary>
    /// <see cref="CloseToTray"/> was chosen, in the question at the first close or in Settings. False in settings from before
    /// 0.3.0: whoever hasn't turned it on is asked once.
    /// </summary>
    public bool CloseAnswered { get; set; }

    /// <summary>
    /// The choice behind Windows' own "start with Windows" entry, which an uninstall removes: after installing again the entry is put
    /// back (<see cref="AppLifetime.KeepStartWithWindows"/>). Null = never seen on.
    /// </summary>
    public bool? StartWithWindows { get; set; }

    /// <summary>
    /// An update brought limits that this user hasn't been told of (<see cref="AlertService.NewLimitsText"/>). Null in settings from
    /// before 0.3.0, which <see cref="Load"/> takes for true; a new installation has false.
    /// </summary>
    public bool? NewLimitsPending { get; set; }

    /// <summary>Minimizing hides SpaceDeck to the tray instead of the taskbar.</summary>
    public bool MinimizeToTray { get; set; }

    /// <summary>False until the user finishes the first-run setup page (Diagnostics).</summary>
    /// <remarks>Defaults to true so existing settings files (without the key) don't re-run setup; only a brand-new
    /// install starts with it false (see <see cref="Load"/>).</remarks>
    public bool SetupCompleted { get; set; } = true;

    /// <summary>Sensors computed from others (All sensors → Add calculated sensor).</summary>
    public List<CalculatedSensor> CalculatedSensors { get; set; } = [];

    /// <summary>Text and layout size, 0.8–1.6 (1 = normal).</summary>
    public double UiScale { get; set; } = 1.0;

    /// <summary>Accent color "#RRGGBB" over the skin's own; null = the skin's.</summary>
    public string? AccentColor { get; set; }

    /// <summary>"system", "12" or "24": how clocks show the time.</summary>
    public string ClockFormat { get; set; } = "system";

    /// <summary>Network dashboard (Steam Deck, phones…): serve dashboards to browsers on the home network.</summary>
    public RemoteSettings Remote { get; set; } = new();

    /// <summary>Highest RPM seen per fan sensor id (100 % for fans FanControl hasn't calibrated).</summary>
    public Dictionary<string, float> FanMaxRpm { get; set; } = new();

    /// <summary>
    /// Per fan sensor id: its highest 10-second average RPM (without misreads) while its duty sat at 100 % (100 % for fans FanControl hasn't
    /// calibrated; wins over <see cref="FanMaxRpm"/>).
    /// </summary>
    public Dictionary<string, float> FanFullRpm { get; set; } = new();

    /// <summary>
    /// Version of how <see cref="FanMaxRpm"/> is learned. 0 = before 2026-12-05 (single readings counted, so one glitch
    /// could stick): those values are dropped once and learned again.
    /// </summary>
    public int PeakLearning { get; set; }

    private const int CurrentPeakLearning = 1;

    /// <summary>Highest watts seen per power sensor id (100 % of a power bar in a section).</summary>
    public Dictionary<string, float> PowerMaxWatts { get; set; } = new();

    /// <summary>The same, counting only while the processor or graphics card was busy: until then its highest is no measure of full load.</summary>
    public Dictionary<string, float> PowerBusyWatts { get; set; } = new();

    /// <summary>
    /// Highest reading seen per sensor id for the other section bars without a fixed top (clocks, voltages, memory
    /// without a known total…): their 100 %.
    /// </summary>
    public Dictionary<string, float> BarPeaks { get; set; } = new();

    /// <summary>Lowest reading seen per voltage id: its bar runs from here to its <see cref="BarPeaks"/>, not from 0.</summary>
    public Dictionary<string, float> BarLows { get; set; } = new();

    /// <summary>The screen-edge sidebar (off by default).</summary>
    public SidebarSettings Sidebar { get; set; } = new();

    /// <summary>Phone notifications through ntfy.</summary>
    public NtfySettings Ntfy { get; set; } = new();

    /// <summary>Global shortcut that shows/hides all dashboard windows, e.g. "Ctrl+Alt+D". Empty = off.</summary>
    public string OverlayHotkey { get; set; } = "Ctrl+Alt+D";

    /// <summary>Global shortcut that turns click-through on/off for dashboard windows. Empty = off.</summary>
    public string ClickThroughHotkey { get; set; } = "Ctrl+Shift+Alt+C";

    /// <summary>Opt-in: look for a newer SpaceDeck about once a day (never downloads or installs).</summary>
    public bool UpdateCheckEnabled { get; set; }

    /// <summary>Release feed override (GitHub "latest release" API URL); empty = the built-in one.</summary>
    public string? UpdateFeedUrl { get; set; }

    public DateTime? LastUpdateCheckUtc { get; set; }

    /// <summary>Automatic fan profiles and alert actions (Automation page).</summary>
    public AutomationSettings Automation { get; set; } = new();

    /// <summary>No notifications or sounds between <see cref="QuietFrom"/> and <see cref="QuietTo"/>.</summary>
    public bool QuietHoursEnabled { get; set; }

    public string QuietFrom { get; set; } = "23:00";

    public string QuietTo { get; set; } = "07:00";

    /// <summary>Critical alerts still notify during quiet hours.</summary>
    public bool QuietAllowCritical { get; set; } = true;

    /// <summary>True when a notification or sound of this severity should stay silent right now.</summary>
    public bool IsQuietNow(bool critical) =>
        QuietHoursEnabled && !(critical && QuietAllowCritical) && TimeWindow.Contains(QuietFrom, QuietTo, TimeOnly.FromDateTime(DateTime.Now));

    /// <summary>Set once the "still running in the tray" hint has been shown.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>Cooler screens (Settings → Cooler screen), one entry per screen hardware id; off unless turned on.</summary>
    public List<CoolerScreenSettings> CoolerScreens { get; set; } = [];

    /// <summary>Where each dashboard's own window was, keyed by dashboard id (restored next time, reopened at startup).</summary>
    public Dictionary<string, DashboardWindowState> DashboardWindows { get; set; } = new();

    /// <summary>When the lows and peaks of a dashboard were last reset (Unix ms), by dashboard id: the background service only reports a reset of all.</summary>
    public Dictionary<string, long> PeaksReset { get; set; } = new();

    /// <summary>Where the main window was and how big (restored at the next start); null until it has been shown.</summary>
    public WindowPlacement? MainWindowPlacement { get; set; }

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }

    /// <summary>
    /// The settings on disk, or their last good copy; defaults when neither can be read. A file that couldn't be read is
    /// never written over (<see cref="SafeJsonFile"/>), and the notice bar says what happened.
    /// </summary>
    public static AppSettings Load()
    {
        var file = new SafeJsonFile(FilePath);
        var mustSave = false;
        var loaded = file.Load(json =>
        {
            var parsed = Parse(json);
            mustSave = parsed is not null && Normalize(parsed);
            return parsed;
        });
        if (file.Problem("your settings") is { } problem)
        {
            StorageNotices.Shared.Report("settings.json", problem);
        }

        // No file at all = first run.
        var firstRun = file.State == StoredFileState.Missing;
        // FollowContrastTheme set: ChosenLook then has nothing to decide, and writes no defaults over a file that couldn't be read.
        loaded ??= new AppSettings { SetupCompleted = !firstRun, NewLook = firstRun, PeakLearning = CurrentPeakLearning, FollowContrastTheme = true, NewLimitsPending = false };
        loaded.NewLimitsPending ??= true;
        if (firstRun && !AppMode.IsReplay)
        {
            // What somebody has already told Windows need not be looked for again here.
            loaded.UiScale = Core.Accessibility.WindowsAids.FirstScale(ChosenLook.WindowsTextSize());
            loaded.Skin = Core.Accessibility.WindowsAids.FirstSkin(Themes.SkinManager.WindowsUsesLightTheme());
        }

        loaded._file = file;
        if (mustSave)
        {
            // The plain tokens leave the file now, not at the next unrelated save; so do programs' keys among the devices.
            if (loaded.TrySave()) // else the copy may be the only good one
            {
                TryDelete(file.CopyPath); // …and the copy of the old file that save just made
            }
        }

        return loaded;
    }

    /// <summary>The settings in <paramref name="json"/> as they are; null for JSON null.</summary>
    /// <exception cref="JsonException">Not settings this version can read (damaged, or a value only a newer one knows).</exception>
    internal static AppSettings? Parse(string json) => JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

    /// <summary><see cref="Parse"/> with missing and out-of-range values repaired, as at startup.</summary>
    /// <exception cref="JsonException">As for <see cref="Parse"/>.</exception>
    internal static AppSettings? ParseRepaired(string json)
    {
        var settings = Parse(json);
        if (settings is not null)
        {
            Normalize(settings);
        }

        return settings;
    }

    /// <summary>Repairs missing and out-of-range values. True if plain device tokens were hashed or keys moved (the file should be saved).</summary>
    private static bool Normalize(AppSettings loaded)
    {
        loaded.HistorySensors = [.. (loaded.HistorySensors ?? []).Where(id => id is not null)]; // hand-edited "null"
        // JSON null inside a list or dictionary is kept by the serializer even for non-nullable types, and would
        // throw later on the UI thread (hand edits, restored backups): dropped here.
        loaded.DashboardWindows = new Dictionary<string, DashboardWindowState>(
            (loaded.DashboardWindows ?? new()).Where(kv => kv.Value is not null));
        loaded.PeaksReset ??= new();
        loaded.AlertRules = [.. (loaded.AlertRules ?? []).Where(r => r is not null && !string.IsNullOrEmpty(r.SensorId))];
        loaded.Skin ??= "Monochrome";
        loaded.Automation ??= new();
        loaded.Automation.Rules = [.. (loaded.Automation.Rules ?? []).Where(r => r is not null)];
        loaded.Automation.Alerts ??= new();
        foreach (var rule in loaded.Automation.Rules)
        {
            rule.Processes = [.. (rule.Processes ?? []).Where(p => !string.IsNullOrWhiteSpace(p))];
            rule.Profile ??= "";
            rule.Id = string.IsNullOrWhiteSpace(rule.Id) ? Guid.NewGuid().ToString("N") : rule.Id;
        }

        loaded.CalculatedSensors = [.. (loaded.CalculatedSensors ?? []).Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Id))];
        foreach (var calc in loaded.CalculatedSensors)
        {
            calc.Inputs = [.. (calc.Inputs ?? []).Where(id => id is not null)]; // positions matter (e.g. a difference): only nulls go
            calc.Name ??= "Calculated";
            calc.Unit ??= "";
        }

        loaded.OverlayHotkey ??= "";
        loaded.ClickThroughHotkey ??= "";
        loaded.ClockFormat ??= "system";
        loaded.UiScale = double.IsFinite(loaded.UiScale) ? Math.Clamp(loaded.UiScale, 0.8, 1.6) : 1.0;
        loaded.Remote ??= new();
        loaded.Sidebar ??= new();
        loaded.FanMaxRpm ??= new();
        loaded.FanFullRpm ??= new();
        if (loaded.PeakLearning < CurrentPeakLearning)
        {
            // Fan maxima learned from single readings could hold a glitch (one at ~3,600 RPM left a ~1,790 RPM fan
            // half full): learn them again from held levels. Power and other peaks are kept (resettable per section).
            loaded.FanMaxRpm.Clear();
            loaded.PeakLearning = CurrentPeakLearning;
        }
        loaded.FansSeenSpinning ??= new();
        loaded.AlertRepeatMinutes = Math.Clamp(loaded.AlertRepeatMinutes, 0, 1440);
        loaded.PowerMaxWatts ??= new();
        loaded.PowerBusyWatts ??= new();
        loaded.BarPeaks ??= new();
        loaded.BarLows ??= new();
        loaded.Sidebar.Opacity = Math.Clamp(loaded.Sidebar.Opacity, SidebarSettings.MinOpacity, 1);
        loaded.Sidebar.Columns = Math.Clamp(loaded.Sidebar.Columns, SidebarSettings.MinColumns, SidebarSettings.MaxColumns);
        loaded.Remote.Devices = [.. (loaded.Remote.Devices ?? []).Where(d => d is not null)];
        var tokensHashed = HashPlainTokens(loaded.Remote.Devices);
        loaded.Remote.Devices = [.. loaded.Remote.Devices.Where(d => RemoteTokens.IsHash(d.TokenHash))];
        var programsMoved = loaded.Remote.Devices.Exists(d => d.DataOnly); // written so by builds of 0.3.0 before its release
        loaded.Remote.Programs = [.. (loaded.Remote.Programs ?? []).Where(d => d is not null && RemoteTokens.IsHash(d.TokenHash)),
            .. loaded.Remote.Devices.Where(d => d.DataOnly)];
        loaded.Remote.Devices.RemoveAll(d => d.DataOnly);
        loaded.Remote.Programs.ForEach(d => d.DataOnly = true); // whatever a hand edit says: the list decides
        if (loaded.Remote.Pin is not { Length: 6 } pin || !pin.All(char.IsAsciiDigit))
        {
            loaded.Remote.Pin = RemoteSettings.NewPin(); // hand-edited: an empty or short PIN must never pair
        }

        loaded.Ntfy ??= new();
        loaded.Ntfy.Server ??= NtfySettings.DefaultServer;
        loaded.Ntfy.Topic ??= NtfySettings.NewTopic();
        loaded.QuietFrom ??= "23:00";
        loaded.QuietTo ??= "07:00";
        loaded.CoolerScreens = CoolerScreenSettings.Clean(loaded.CoolerScreens);
        return tokensHashed || programsMoved;
    }

    /// <summary>
    /// Writes settings.json, so that a crash or power cut leaves the old file or the new one (<see cref="SafeJsonFile"/>).
    /// Serialized, because background work may save too. A failed save shows in the notice bar.
    /// </summary>
    public void Save() => TrySave();

    /// <summary><see cref="Save"/>; true when the file now holds these settings.</summary>
    internal bool TrySave()
    {
        lock (SaveLock)
        {
            _file ??= new SafeJsonFile(FilePath);
            return StorageNotices.Shared.Save(_file, JsonSerializer.Serialize(this, JsonOptions));
        }
    }

    /// <summary>The text <see cref="Save"/> writes.</summary>
    internal string ToJson()
    {
        lock (SaveLock)
        {
            return JsonSerializer.Serialize(this, JsonOptions);
        }
    }

    private static readonly Lock SaveLock = new();

    /// <summary>The file these settings came from: it knows whether it may be written.</summary>
    private SafeJsonFile? _file;

    /// <summary>
    /// Settings from before tokens were hashed: each device's plain <see cref="RemoteDevice.Token"/> becomes its
    /// <see cref="RemoteDevice.TokenHash"/> (the browser keeps working, it still sends the same token) and is cleared.
    /// True if any was.
    /// </summary>
    private static bool HashPlainTokens(List<RemoteDevice> devices)
    {
        var any = false;
        foreach (var device in devices)
        {
            if (device.Token is null)
            {
                continue;
            }

            device.TokenHash = RemoteTokens.StoredHash(device.TokenHash, device.Token) ?? "";
            device.Token = null;
            any = true;
        }

        return any;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }
}

/// <summary>A window's position and size in device-independent pixels (the normal bounds while maximized).</summary>
public sealed class WindowPlacement
{
    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public bool Maximized { get; set; }

    /// <summary>The same place with the monitor it is on; null in settings from 0.2.3 or older.</summary>
    public RememberedPlace? Place { get; set; }

    /// <summary><see cref="Place"/>, unless an older SpaceDeck has moved the window since.</summary>
    internal RememberedPlace? CurrentPlace() =>
        Place is { IsUsable: true } p && p.Agrees(new CoreRect(Left, Top, Width, Height), Maximized) ? p : null;

    internal void Set(RememberedPlace place)
    {
        Place = place;
        (Left, Top, Width, Height) = place.ToWindowUnits();
        Maximized = place.Maximized;
    }

    /// <inheritdoc cref="AppSettings.OtherKeys"/>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>A dashboard window's placement and options.</summary>
public sealed class DashboardWindowState
{
    /// <summary>False until the window has been shown once (then Left/Top are real, even 0,0).</summary>
    public bool HasPosition { get; set; }

    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; } = 1280;

    public double Height { get; set; } = 800;

    public bool Maximized { get; set; }

    /// <inheritdoc cref="WindowPlacement.Place"/>
    public RememberedPlace? Place { get; set; }

    /// <inheritdoc cref="WindowPlacement.CurrentPlace"/>
    internal RememberedPlace? CurrentPlace() =>
        HasPosition && Place is { IsUsable: true } p && p.Agrees(new CoreRect(Left, Top, Width, Height), Maximized) ? p : null;

    internal void Set(RememberedPlace place)
    {
        Place = place;
        HasPosition = true;
        (Left, Top, Width, Height) = place.ToWindowUnits();
        Maximized = place.Maximized;
    }

    public bool Topmost { get; set; }

    /// <summary>0.4–1.</summary>
    public double Opacity { get; set; } = 1;

    /// <summary>Open when the app last exited: reopen at startup.</summary>
    public bool Open { get; set; }

    /// <summary>Show each dashboard in turn, this many seconds apart; 0 = stay on one.</summary>
    public int RotateSeconds { get; set; }

    /// <summary>Mouse clicks go through the window to whatever is under it (a game); turned off from the tray or hotkey.</summary>
    public bool ClickThrough { get; set; }

    /// <summary>Shrink the content so all of it fits the window height (down to 70 %; see <see cref="ContentSize"/>).</summary>
    public bool FitToHeight { get; set; }

    /// <summary>Content size while <see cref="FitToHeight"/> is off: 0.7–1.5 (1 = 100 %); clamped where it's applied.</summary>
    public double ContentScale { get; set; } = 1;

    /// <inheritdoc cref="AppSettings.OtherKeys"/>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

public enum SidebarEdge
{
    Left,
    Right,
}

/// <summary>A dashboard docked to the left or right edge of one monitor, like a second taskbar.</summary>
public sealed class SidebarSettings
{
    /// <summary>Never fully see-through.</summary>
    public const double MinOpacity = 0.4;

    /// <summary>The widths the sidebar menu offers; a hand-edited value can't fill the screen.</summary>
    public const int MinColumns = 2;

    /// <summary>See <see cref="MinColumns"/>.</summary>
    public const int MaxColumns = 6;

    public bool Enabled { get; set; }

    /// <summary>The dashboard it shows (null = the first one).</summary>
    public string? DashboardId { get; set; }

    /// <summary>Monitor device name (e.g. \\.\DISPLAY2); null or unplugged = the primary monitor. Change it with <see cref="ChooseMonitor"/>.</summary>
    public string? Monitor { get; set; }

    /// <summary>Which monitor that is, however Windows numbers the displays; null until the sidebar has been on it (0.2.3 and older).</summary>
    public RememberedMonitor? MonitorIdentity { get; set; }

    /// <summary>Puts the sidebar on another monitor; its identity is filled in when the sidebar docks there.</summary>
    public void ChooseMonitor(string deviceName)
    {
        Monitor = deviceName;
        MonitorIdentity = null;
    }

    public SidebarEdge Edge { get; set; } = SidebarEdge.Right;

    /// <summary>Reserve the strip like the taskbar does (maximized windows stop at it); off = float on top.</summary>
    public bool ReserveSpace { get; set; } = true;

    /// <summary>Get out of the way while a game or video is fullscreen on the same monitor.</summary>
    public bool HideWhenFullscreen { get; set; } = true;

    /// <summary>0.4–1.</summary>
    public double Opacity { get; set; } = 1;

    /// <summary>The new look's first line: "All within limits" and the clock, or what is wrong. Off: only a word when the readings stopped.</summary>
    public bool StatusLine { get; set; }

    /// <summary>Width in dashboard columns (2–6; 3 ≈ 250 px). Wider dashboards reflow to fit.</summary>
    public int Columns { get; set; } = 3;

    /// <summary>Shrink the content so every row fits the screen height (down to 70 %, then it scrolls; see <see cref="ContentSize"/>).</summary>
    public bool FitToHeight { get; set; } = true;

    /// <summary>Content size while <see cref="FitToHeight"/> is off: 0.7–1.5 (1 = 100 %); clamped where it's applied.</summary>
    public double ContentScale { get; set; } = 1;

    /// <inheritdoc cref="AppSettings.OtherKeys"/>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>Network dashboard settings. Off by default; devices pair once with the PIN.</summary>
public sealed class RemoteSettings
{
    public const int DefaultPort = 8187;

    public bool Enabled { get; set; }

    public int Port { get; set; } = DefaultPort;

    /// <summary>Paired devices may switch the fan profile.</summary>
    public bool AllowControl { get; set; }

    /// <summary>Also serve <c>/data.json</c> in LibreHardwareMonitor's web-server format (Home Assistant, Stream Deck, ESP32 tools).</summary>
    public bool ServeLhmJson { get; set; }

    /// <summary>Also serve <c>/metrics</c> in Prometheus' text format (Prometheus, Grafana).</summary>
    public bool ServePrometheus { get; set; }

    /// <summary>
    /// <c>/data.json</c> and <c>/metrics</c> answer any home-network client without a paired device's token (for tools
    /// that can't send one). Read-only sensor readings, but readable by anyone on the network. Never taken from a backup.
    /// </summary>
    public bool DataWithoutPairing { get; set; }

    /// <summary>A second port serving only <c>/data.json</c> and <c>/metrics</c> (LibreHardwareMonitor's is 8085); 0 = none.</summary>
    public int DataPort { get; set; }

    /// <summary>Shown in SpaceDeck; typed on a new device to pair it.</summary>
    public string Pin { get; set; } = NewPin();

    /// <summary>Browsers: they may open the dashboards, and with <see cref="AllowControl"/> switch the fan profile.</summary>
    public List<RemoteDevice> Devices { get; set; } = [];

    /// <summary>
    /// Paired programs (<see cref="RemoteDevice.DataOnly"/>). Apart from <see cref="Devices"/>, as 0.2.3 doesn't know the difference
    /// and would open everything to them.
    /// </summary>
    public List<RemoteDevice> Programs { get; set; } = [];

    /// <summary>Everything that is paired.</summary>
    [JsonIgnore]
    public IEnumerable<RemoteDevice> AllPaired => Devices.Concat(Programs);

    public static string NewPin() =>
        System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc cref="AppSettings.OtherKeys"/>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>A browser that paired with the PIN; it sends its token with every request.</summary>
public sealed class RemoteDevice
{
    public string Name { get; set; } = "";

    /// <summary>
    /// The SHA-256 of the device's token (<see cref="RemoteTokens.Hash"/>); the token itself is never stored, so a copy of
    /// settings.json can't be used to reach the dashboard.
    /// </summary>
    public string TokenHash { get; set; } = "";

    /// <summary>
    /// The token in plain text, as older versions of SpaceDeck kept it. Only ever read: <see cref="AppSettings.Load"/>
    /// moves it into <see cref="TokenHash"/> (the device stays paired) and clears it, and null isn't written.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Token { get; set; }

    public DateTimeOffset Paired { get; set; }

    public DateTimeOffset? LastSeen { get; set; }

    /// <summary>Paired as a program ("for": "data"): only <c>/data.json</c> and <c>/metrics</c>, not the dashboards or fan profiles. Then it is one of <see cref="RemoteSettings.Programs"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DataOnly { get; set; }

    /// <inheritdoc cref="AppSettings.OtherKeys"/>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>ntfy (ntfy.sh or a self-hosted server): alerts also go to the ntfy phone app.</summary>
public sealed class NtfySettings
{
    public const string DefaultServer = RestoredSettings.DefaultPhoneServer;

    public bool Enabled { get; set; }

    public string Server { get; set; } = DefaultServer;

    /// <summary>Anyone who knows the topic can read it on a public server, so it's long and random by default.</summary>
    public string Topic { get; set; } = NewTopic();

    /// <summary>Optional access token for protected topics / self-hosted servers.</summary>
    public string? AccessToken { get; set; }

    public static string NewTopic() =>
        "spacedeck-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    /// <inheritdoc cref="AppSettings.OtherKeys"/>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}
