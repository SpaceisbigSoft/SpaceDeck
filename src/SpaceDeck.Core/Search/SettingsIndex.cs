namespace SpaceDeck.Core.Search;

/// <summary>
/// Everything the search on the Settings page knows. A test compares it with the rows in the views: a new row needs an
/// entry here, with the same key and title.
/// </summary>
public static class SettingsIndex
{
    /// <summary>Pages as <see cref="SettingEntry.Page"/>: the keys of the new look's menu.</summary>
    public const string SettingsPage = "settings";
    public const string DashboardPage = "overview";
    public const string SensorsPage = "sensors";
    public const string HistoryPage = "history";
    public const string AlertsPage = "alerts";
    public const string FanProfilesPage = "profiles";
    public const string StabilityPage = "stability";
    public const string ScreensPage = "screens";

    /// <summary>Groups of the Settings page.</summary>
    public const string Look = "look";
    public const string Startup = "startup";
    public const string Shortcuts = "shortcuts";
    public const string Troubleshooting = "diagnostics";
    public const string Backup = "backup";
    public const string About = "about";

    /// <summary>Tabs of the Screens page.</summary>
    public const string SidebarTab = "sidebar";
    public const string CoolerTab = "cooler";
    public const string PhoneTab = "phone";
    public const string MonitorsTab = "monitors";
    public const string ProgramsTab = "programs";

    /// <summary>The groups of the Settings page, in order.</summary>
    public static IReadOnlyList<(string Key, string Title)> Groups { get; } =
    [
        (Look, "Look"),
        (Startup, "Start-up and tray"),
        (Shortcuts, "Shortcuts"),
        (Troubleshooting, "Troubleshooting"),
        (Backup, "Backup"),
        (About, "About and updates"),
    ];

    /// <summary>The tabs of the Screens page, in order.</summary>
    public static IReadOnlyList<(string Key, string Title)> ScreensTabs { get; } =
    [
        (SidebarTab, "Sidebar"),
        (CoolerTab, "Cooler screen"),
        (PhoneTab, "Phone"),
        (MonitorsTab, "Other monitors"),
        (ProgramsTab, "Other programs"),
    ];

    public static IReadOnlyList<SettingEntry> All { get; } =
    [
        Setting(Look, "look", "Look", "theme skin design style colours colors dark light mode classic new old monochrome fluent nord dracula contrast"),
        Setting(Look, "contrast", "High contrast with a Windows contrast theme", "accessibility black white automatic follow system"),
        Setting(Look, "accent", "Accent color", "colour highlight buttons"),
        Setting(Look, "size", "Text and layout size", "zoom scale scaling font bigger smaller larger percent"),
        Setting(Look, "clock", "Clock", "time 12 24 hour format am pm"),
        Setting(Look, "units", "Temperature unit", "celsius fahrenheit degrees units"),

        Setting(Startup, "start-with-windows", "Start with Windows", "autostart boot startup launch automatically sign login"),
        Setting(Startup, "minimize-to-tray", "Minimize to the tray", "minimise taskbar hide icon notification area"),
        Setting(Startup, "keep-running", "Keep running when I close the window", "close exit quit background tray"),

        Setting(Shortcuts, "shortcut-windows", "Show or hide dashboard windows", "hotkey keyboard keys overlay game"),
        Setting(Shortcuts, "shortcut-click-through", "Click-through for dashboard windows", "hotkey keyboard keys mouse overlay clicks"),
        Setting(Shortcuts, "shortcuts-fixed", "Other shortcuts", "hotkey keyboard keys ctrl undo redo"),

        Setting(Troubleshooting, "checks", "Setup checklist", "diagnostics problem fix pawnio driver install check again connection help error"),
        Setting(Troubleshooting, "restart-sensors", "Restart sensors", "diagnostics reload refresh missing readings frozen gpu"),
        Setting(Troubleshooting, "service", "Background service", "collector status version connection protocol windows"),
        Setting(Troubleshooting, "interval", "Read the sensors", "update interval poll polling every seconds speed refresh rate collector"),
        Setting(Troubleshooting, "group-drives", "Drives", "disk ssd hdd nvme smart storage wear sensor groups"),
        Setting(Troubleshooting, "group-network", "Network adapters", "ethernet wifi throughput download upload sensor groups"),
        Setting(Troubleshooting, "group-usb", "USB fan and cooler controllers", "aio lian li corsair nzxt hub controller sensor groups"),
        Setting(Troubleshooting, "group-memory", "Memory temperatures", "ram dimm module smbus stutter lag sensor groups"),
        Setting(Troubleshooting, "group-graphics", "Graphics cards", "gpu nvidia amd intel stutter lag sensor groups"),
        Setting(Troubleshooting, "fancontrol", "FanControl location", "browse path exe program find fan profile"),
        Setting(Troubleshooting, "board-profile", "Board profile", "motherboard export import share names corrections renames"),
        Setting(Troubleshooting, "reset-names", "Reset all names and corrections", "sensor rename hidden customize customise original"),
        Setting(Troubleshooting, "copy-diagnostics", "Copy diagnostics", "report clipboard support bug"),
        Setting(Troubleshooting, "hardware-report", "Save a hardware report", "sensors list support export json"),
        Setting(Troubleshooting, "logs", "Background service logs", "collector log files folder errors"),
        Setting(Troubleshooting, "settings-folder", "Settings folder", "appdata files open data"),
        Setting(Troubleshooting, "replay-record", "Record a replay file", "recording demo sdrec test"),
        Setting(Troubleshooting, "replay-open", "Open a replay", "recording demo sdrec hardware report test"),
        Setting(Troubleshooting, "replay-folder", "Replay files", "recordings folder demo"),

        Setting(Backup, "backup-save", "Save a backup", "export zip copy settings dashboards"),
        Setting(Backup, "backup-restore", "Restore a backup", "import zip load settings dashboards"),
        Setting(Backup, "backup-old-layout", "Restore my old layout", "before update previous dashboards undo classic back"),

        Setting(About, "version", "Version", "about spacedeck collector number"),
        Setting(About, "data-folder", "Your data", "folder settings dashboards recordings appdata open"),
        Setting(About, "updates-daily", "Check for a new version once a day", "update automatic"),
        Setting(About, "updates-now", "Updates", "update check now download install new version release"),
        Setting(About, "licence", "License, privacy and safety", "licence legal notices mit telemetry terms"),
        Setting(About, "components", "Third-party components", "libraries open source credits librehardwaremonitor licenses licences"),

        Elsewhere(ScreensPage, SidebarTab, "Sidebar", "Screens, Sidebar", "dock edge left right width reserve space monitor opacity build fullscreen game status line clock settings"),
        Elsewhere(ScreensPage, CoolerTab, "Cooler screen", "Screens, Cooler screen", "lcd lian li gif video picture slideshow rotation jpeg quality ready-made display ring aio pump settings motion animation smooth colors colours hue"),
        Elsewhere(ScreensPage, CoolerTab, "Restart cooler USB", "Screens, Cooler screen", "stopped answering coolant connection hang"),
        Elsewhere(ScreensPage, PhoneTab, "Phone", "Screens, Phone", "network dashboard tablet steam deck browser pin pair paired devices port address android iphone server remote settings"),
        Elsewhere(ScreensPage, PhoneTab, "Alerts on your phone", "Screens, Phone", "ntfy notifications topic token push"),
        Elsewhere(ScreensPage, MonitorsTab, "Other monitors", "Screens, Other monitors", "second monitor display dashboard window full screen overlay"),
        Elsewhere(ScreensPage, ProgramsTab, "Other programs", "Screens, Other programs",
            "home assistant prometheus grafana data.json metrics stream deck esp32 endpoint api data port without pairing"),
        Elsewhere(DashboardPage, null, "Dashboards", "Dashboard", "tiles layout edit add export import background widgets move groups"),
        Elsewhere(DashboardPage, null, "Devices dashboard", "Dashboard", "all cards cores readings rows choose heading palette colors colours kind"),
        Elsewhere(SensorsPage, "sensors", "All sensors", "Sensors", "list rename hide advanced hidden calculated min max reset"),
        Elsewhere(SensorsPage, "voltages", "Voltages", "Sensors, Voltages", "rails 12v 5v 3.3v vcore volts psu"),
        Elsewhere(SensorsPage, "fans", "Fans and pump", "Sensors, Fans and pump", "rpm speed duty"),
        Elsewhere(HistoryPage, "history", "History", "History", "graph chart csv export past"),
        Elsewhere(HistoryPage, "recordings", "Recordings", "History, Recordings", "record csv summary benchmark"),
        Elsewhere(AlertsPage, null, "Alerts", "Alerts", "limits warning critical notifications sound quiet hours silence thresholds"),
        Elsewhere(FanProfilesPage, null, "Fan profiles", "Fan profiles", "automation rules games programs switch profile cool-down pause"),
        Elsewhere(StabilityPage, null, "Stability", "Stability", "crash whea errors blue screen reports"),
    ];

    private static SettingEntry Setting(string group, string key, string title, string words) =>
        new(key, title, Groups.First(g => g.Key == group).Title, words, SettingsPage, group);

    private static SettingEntry Elsewhere(string page, string? tab, string title, string place, string words) => new("", title, place, words, page, tab);
}
