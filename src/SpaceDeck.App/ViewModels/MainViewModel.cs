using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Navigation;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Status;
using SpaceDeck.Core.Storage;
using SpaceDeck.Integrations.FanControl;

namespace SpaceDeck.App.ViewModels;

/// <summary>An entry in the left navigation.</summary>
/// <param name="Glyph">Segoe Fluent Icons / MDL2 code point.</param>
public sealed record NavItem(string Key, string Title, string Glyph, object Page);

public sealed partial class MainViewModel : ObservableObject
{
    private const string PawnIoUrl = "https://pawnio.eu";

    private readonly SensorStore _store;
    private readonly ScreensPageViewModel _screens;
    private readonly AppSettings _settings;
    private readonly FanProfileService _fans;
    private readonly AlertService _alerts;
    private readonly AutomationService _automation;
    private readonly RecordingService _recorder;
    private readonly CoolerRestartViewModel _coolerRestart;
    private Action? _bannerAction;

    /// <summary>The collector or sensor-source problem there is, or null; its rank decides what it goes before.</summary>
    private readonly TrayService _tray;
    private bool _toldSwap;
    private (string Text, string? ActionText, Action? Action, NoticeSeverity Severity, SystemNoticeRank Rank)? _systemNotice;
    private bool _suppressProfileSwitch;

    /// <summary>False while the main window is hidden (see <see cref="SetWindowShown"/>).</summary>
    private bool _windowShown = true;

    [ObservableProperty]
    private NavItem? _selectedNav;

    [ObservableProperty]
    private bool _showBanner;

    [ObservableProperty]
    private string _bannerText = "";

    [ObservableProperty]
    private string? _bannerActionText;

    [ObservableProperty]
    private NoticeSeverity _bannerSeverity;

    /// <summary>Count of active alerts for the Alerts nav item's badge; null when none.</summary>
    [ObservableProperty]
    private string? _alertsBadge;

    [ObservableProperty]
    private AlertLevel _alertsBadgeLevel;

    [ObservableProperty]
    private string _connectionText = "Connecting…";

    [ObservableProperty]
    private string? _selectedFanProfile;

    [ObservableProperty]
    private string? _fanProfileStatus;

    [ObservableProperty]
    private bool _fanControlAvailable;

    /// <summary>What closing the window does; the question at the first close answers there, so an open Settings page follows.</summary>
    public SettingsViewModel TraySettings { get; }

    public MainViewModel(
        SensorStore store,
        AppSettings settings,
        FanProfileService fans,
        DashboardViewModel dashboard,
        SensorsViewModel sensors,
        VoltagesViewModel voltages,
        FansViewModel fansPage,
        HistoryViewModel history,
        RecordingsViewModel recordings,
        StabilityViewModel stability,
        AlertsViewModel alerts,
        AutomationViewModel automation,
        SettingsViewModel settingsPage,
        DiagnosticsViewModel diagnostics,
        AboutViewModel about,
        FanProfilesViewModel fanProfiles,
        ScreensPageViewModel screens,
        SettingsPageViewModel newSettingsPage,
        TrayService tray,
        StatusLineService status,
        RecordingService recorder)
    {
        Status = status;
        _recorder = recorder;
        _tray = tray;
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        _store = store;
        _settings = settings;
        _fans = fans;
        _alerts = alerts.Alerts;
        _automation = automation.Automation;
        _coolerRestart = settingsPage.CoolerRestart;
        TraySettings = settingsPage;

        NavItems =
        [
            new NavItem("overview", "Dashboard", "\uE80F", dashboard),
            new NavItem("sensors", "All sensors", "\uE8FD", sensors),
            new NavItem("voltages", "Voltages", "\uE945", voltages),
            new NavItem("fans", "Fans & pump", "\uE9CA", fansPage),
            new NavItem("history", "History", "\uE81C", history),
            new NavItem("recordings", "Recordings", "\uE7C8", recordings),
            new NavItem("stability", "Stability", "\uE9F9", stability),
            new NavItem("alerts", "Alerts", "\uE7BA", alerts),
            new NavItem("automation", "Automation", "\uE916", automation),
            new NavItem("settings", "Settings", "\uE713", settingsPage),
            new NavItem("diagnostics", "Diagnostics", "\uE9D9", diagnostics),
            new NavItem("about", "About", "\uE946", about),
        ];

        CreatePages(dashboard, fanProfiles, screens, newSettingsPage);
        _screens = screens;
        newSettingsPage.ElsewhereRequested += e => Open(e.Tab is null ? e.Page : $"{e.Page}/{e.Tab}"); // found by the settings search

        // First run starts on the setup checklist; "Looks good" moves on to the dashboard.
        Go(PageMap.Find(settings.SetupCompleted ? settings.LastPage : "diagnostics") ?? new PagePlace(PageMap.Dashboard));
        diagnostics.SetupFinished += () => Open(PageMap.Dashboard);
        alerts.ActionRequested += RunStatusAction; // "Show graph" on the Alerts page
        alerts.PhoneSetupRequested += () => Open("screens/phone");

        // Settings → Cooler screen → "Edit layout": that dashboard, on the dashboard page, in edit mode (the square frame).
        void EditLayout(DashboardDocumentViewModel shown)
        {
            Open(PageMap.Dashboard);
            dashboard.Selected = shown;
            dashboard.IsEditing = true;
        }

        settingsPage.CoolerScreens.EditLayoutRequested += EditLayout;
        dashboard.EditRequested += EditLayout; // from a dashboard's own window

        store.PropertyChanged += OnStorePropertyChanged;
        store.CatalogApplied += () =>
        {
            UpdateConnectionText();
            UpdateBanner(); // whether the Lian Li plugin matters depends on the hardware
        };
        fans.ProfileSwitched += OnProfileSwitched;
        fans.Refreshed += TakeInFanProfiles; // FanControl may start, or be chosen in Settings, long after SpaceDeck
        tray.NotificationClicked += Open;
        _alerts.Active.CollectionChanged += (_, _) => UpdateNotices();
        _alerts.NewLimitsChanged += UpdateNotices;
        _automation.Evaluated += UpdateNotices; // every check: a pause starts, ends or moves

        // The notice bar's and badge's colours come from converters reading the skin: re-run them on a skin change.
        SkinManager.SkinChanged += () =>
        {
            OnPropertyChanged(nameof(BannerSeverity));
            OnPropertyChanged(nameof(AlertsBadgeLevel));
            UpdateConnectionText();
        };
        RefreshFanProfiles();
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        StorageNotices.Shared.Changed += () => dispatcher.BeginInvoke(UpdateBanner); // a save can fail anywhere
        UpdateBanner();
    }

    /// <summary>Keeps the header picker in step when a dashboard tile, automation or FanControl itself switches the profile.</summary>
    internal void OnProfileSwitched(string name)
    {
        FanProfileStatus = $"FanControl: {name}";
        FanProfileProblem = null; // also when the picker shows this profile already: an earlier switch may have failed
        if (string.Equals(SelectedFanProfile, name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _suppressProfileSwitch = true;
        try
        {
            if (!FanProfiles.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                FillFanProfiles(); // saved in FanControl since the list was read
            }

            SelectedFanProfile = FanProfiles.FirstOrDefault(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _suppressProfileSwitch = false;
        }
    }

    public IReadOnlyList<NavItem> NavItems { get; }

    /// <summary>Shows the dashboard page with the n-th (0-based) dashboard tab. False if there is no such tab.</summary>
    public bool ShowDashboard(int index)
    {
        if (index < 0 || index >= Dashboards.Dashboards.Count)
        {
            return false;
        }

        Open(PageMap.Dashboard);
        Dashboards.Selected = Dashboards.Dashboards[index];
        return true;
    }

    public SensorStore Store => _store;

    /// <summary>The status line, menu badge and active alerts of the new look (the notice bar stays the classic one's).</summary>
    public StatusLineService Status { get; }

    /// <summary>Does what a button of <see cref="Status"/> says: the line's, or a row's on the Alerts page.</summary>
    [RelayCommand]
    private void RunStatusAction(StatusAction? action)
    {
        switch (action?.Kind)
        {
            case StatusActionKind.ShowGraph when action.SensorId is { } id && _store.SensorsById.TryGetValue(id, out var sensor):
                NavItems.Select(n => n.Page).OfType<HistoryViewModel>().First().Show(sensor);
                Open("history");
                break;
            case StatusActionKind.ShowDashboard:
                Open(PageMap.Dashboard);
                Dashboards.Selected = Dashboards.Dashboards.FirstOrDefault(d => d.Id == action.DashboardId) ?? Dashboards.Selected;
                break;
            case StatusActionKind.ChooseDevice:
                Open(PageMap.Dashboard);
                Dashboards.Selected = Dashboards.Dashboards.FirstOrDefault(d => d.Id == action.DashboardId) ?? Dashboards.Selected;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync( // once the page is there, if it wasn't
                    () => Dashboards.Selected?.AskForDevice(action.Device), System.Windows.Threading.DispatcherPriority.Loaded);
                break;
            case StatusActionKind.RemoveTiles when action.Device is { } card:
                Open(PageMap.Dashboard);
                Dashboards.Selected = Dashboards.Dashboards.FirstOrDefault(d => d.Id == action.DashboardId) ?? Dashboards.Selected;
                Dashboards.RemoveTilesOf(card, action.DashboardId);
                break;
            case StatusActionKind.ShowAll:
                Open("alerts");
                break;
            case StatusActionKind.ShowLimits:
                ShowNewLimits();
                break;
            case StatusActionKind.ReplaceInput when action.SensorId is { } id && _store.SensorsById.TryGetValue(id, out var calculated):
                NavItems.Select(n => n.Page).OfType<SensorsViewModel>().First().EditCalculatedCommand.Execute(calculated);
                break;
            case StatusActionKind.Fix: // the panel that restarts the cooler's USB connection
                Open("screens/cooler");
                _screens.ShowCoolerRestart();
                break;
            case StatusActionKind.ShowChecks:
                Open("diagnostics");
                break;
            case StatusActionKind.StartService:
                Status.StartService();
                break;
            case StatusActionKind.GetPawnIo:
                CollectorServiceStatus.OpenUrl(PawnIoUrl);
                break;
            case StatusActionKind.Resume:
                _automation.Resume();
                break;
            case StatusActionKind.Dismiss:
                StorageNotices.Shared.Dismiss();
                break;
            case StatusActionKind.CheckSwap:
                CheckSwap();
                break;
            case StatusActionKind.StopRecording:
                _recorder.StopByUser(); // or its rule would start another at once
                break;
            case StatusActionKind.Silence when action.SensorId is { } id:
                _alerts.Silence(id);
                break;
        }
    }

    private void CheckSwap()
    {
        Dashboards.CheckSwap();
        UpdateNotices();
    }

    public ObservableCollection<string> FanProfiles { get; } = [];

    /// <summary>
    /// The main window was shown or hidden (in the tray, or never shown: started with Windows). Pages that poll
    /// (History's long range runs a disk-history query each minute; Diagnostics) run only while the window shows them.
    /// </summary>
    public void SetWindowShown(bool shown)
    {
        _windowShown = shown;
        UpdatePageVisibility();
        NoteNewLimitsSeen();
    }

    private void ShowNewLimits()
    {
        Open("alerts");
        _alerts.CloseNewLimits();
    }

    /// <summary>The notice about new limits counts as given once it stands in a window that isn't in the tray.</summary>
    private void NoteNewLimitsSeen()
    {
        if (_windowShown && (SkinManager.NewLook ? Status.Line.Action?.Kind == StatusActionKind.ShowLimits : ShowBanner && _showsNewLimits))
        {
            _alerts.NewLimitsSeen();
        }
    }

    private bool _showsNewLimits;

    /// <summary>Tells the polling pages whether they are on screen: the selected page of a shown window.</summary>
    private void UpdatePageVisibility()
    {
        foreach (var item in NavItems)
        {
            // The new Settings page has the checks among its parts, not as a page of their own.
            var visible = _windowShown && (item.Page == CurrentPage
                || (item.Page is DiagnosticsViewModel && SkinManager.NewLook && Here is { Page: PageMap.Settings, Tab: null or "diagnostics" }));
            if (item.Page is DiagnosticsViewModel diagnostics)
            {
                if (diagnostics.IsPageVisible != visible)
                {
                    diagnostics.IsPageVisible = visible; // true re-runs the checks, so only on a change
                }
            }
            else if (item.Page is HistoryViewModel historyPage)
            {
                if (historyPage.IsPageVisible != visible)
                {
                    historyPage.IsPageVisible = visible;
                }
            }
        }
    }

    partial void OnSelectedFanProfileChanged(string? value)
    {
        if (_suppressProfileSwitch || string.IsNullOrEmpty(value))
        {
            return;
        }

        _ = SwitchFanProfileAsync(value);
    }

    private async Task SwitchFanProfileAsync(string name)
    {
        var result = await _fans.SwitchAsync(name);
        FanProfileStatus = result.IsDone ? $"FanControl: {_fans.LastProfile ?? name}" : result.Message;
        FanProfileProblem = result.IsDone ? null : result.Message;

        if (!result.IsDone)
        {
            // Back to the profile in use, once the picker has finished its own update; the reason stays in the status.
            _ = System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(ShowCurrentProfile);
        }
    }

    private void FillFanProfiles()
    {
        FanProfiles.Clear();
        foreach (var config in _fans.Configs)
        {
            FanProfiles.Add(config.Name);
        }
    }

    private void ShowCurrentProfile()
    {
        _suppressProfileSwitch = true;
        try
        {
            SelectedFanProfile = FanProfiles.FirstOrDefault(p => p.Equals(_fans.LastProfile, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _suppressProfileSwitch = false;
        }
    }

    /// <summary>Re-reads FanControl's configs (called when the picker opens) without switching anything.</summary>
    public void RefreshFanProfiles()
    {
        _fans.Refresh(); // TakeInFanProfiles does the rest
        if (FanControlAvailable)
        {
            FanProfileProblem = null;
        }
    }

    /// <summary>The main window came to the front: the picker is off while FanControl isn't found, so opening it can't look again.</summary>
    public void LookForFanControl()
    {
        if (!FanControlAvailable && !AppMode.IsReplay)
        {
            _fans.Refresh();
        }
    }

    /// <summary>The service has looked for FanControl and its configs, whoever asked for it.</summary>
    private void TakeInFanProfiles()
    {
        _suppressProfileSwitch = true;
        try
        {
            // LastProfile follows FanControl's own record when it has one (a profile picked in FanControl itself).
            var current = _fans.LastProfile ?? SelectedFanProfile;
            if (!FanProfiles.SequenceEqual(_fans.Configs.Select(c => c.Name), StringComparer.Ordinal))
            {
                FillFanProfiles(); // only then: the picker may be open
            }

            var wasAvailable = FanControlAvailable;
            FanControlAvailable = _fans.Install is not null && !AppMode.IsReplay;
            SelectedFanProfile = FanProfiles.FirstOrDefault(p => p.Equals(current, StringComparison.OrdinalIgnoreCase));
            if (!FanControlAvailable)
            {
                FanProfileStatus = AppMode.IsReplay ? "Replay" : "FanControl not found";
                FanProfileProblem = AppMode.IsReplay ? null : "FanControl not found";
            }
            else if (!wasAvailable)
            {
                FanProfileStatus = null; // "not found" is over; why a switch failed stays
                FanProfileProblem = null;
            }
        }
        finally
        {
            _suppressProfileSwitch = false;
        }
    }

    [RelayCommand]
    private void BannerAction() => _bannerAction?.Invoke();

    private void OnStorePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.ConnectionState) or nameof(SensorStore.SourceStatuses) or nameof(SensorStore.CollectorProtocolVersion)
            or nameof(SensorStore.ConnectionProblem) or nameof(SensorStore.CoolerRestart))
        {
            UpdateBanner();
            UpdateConnectionText();
        }
        else if (e.PropertyName == nameof(SensorStore.IsStale))
        {
            UpdateConnectionText();
        }
        else if (e.PropertyName == nameof(SensorStore.LastUpdate))
        {
            UpdateLive();
        }
    }

    private void UpdateConnectionText()
    {
        UpdateLive();
        ConnectionText = _store.ConnectionState switch
        {
            ConnectionState.Connected when _store.IsStale => SpaceDeck.App.Themes.SkinManager.NewLook ? "No readings" : "No data", // classic as before 0.3
            ConnectionState.Connected when AppMode.IsReplay => $"Replay · {_store.Sensors.Count} sensors",
            ConnectionState.Connected => $"Live · {_store.Sensors.Count} sensors",
            ConnectionState.Connecting => "Connecting…",
            _ => "Collector offline",
        };
    }

    private void UpdateBanner()
    {
        // Another program answered on the collector's pipe: say so instead of "connecting" (its data isn't used).
        if (_store.ConnectionState != ConnectionState.Connected && _store.ConnectionProblem is { } refused)
        {
            SetBanner(refused, null, null, isError: true);
            return;
        }

        if (AppMode.IsReplay)
        {
            var failed = _store.SourceStatuses.FirstOrDefault(s => s.Status == SourceStatus.Error);
            if (failed is not null)
            {
                SetBanner(failed.Message ?? "The replay couldn't be loaded.", null, null, isError: true);
            }
            else if (_store.ConnectionState != ConnectionState.Connected)
            {
                SetBanner("Starting the replay…", null, null, isError: false);
            }
            else
            {
                SetBanner($"Replay of {AppMode.ReplayName}: recorded values, not this PC. Dashboards and settings here are separate from your real ones.", null, null, isError: false, SystemNoticeRank.Replay);
            }

            return;
        }

        if (_store.ConnectionState != ConnectionState.Connected)
        {
            switch (CollectorServiceStatus.Query())
            {
                case CollectorInstallState.NotInstalled:
                    SetBanner(
                        "The SpaceDeck collector service isn't installed. Run scripts\\Install-Collector.ps1 as administrator, or run the collector from an elevated terminal while developing.",
                        null,
                        null,
                        isError: true);
                    return;

                case CollectorInstallState.Stopped:
                    SetBanner("The SpaceDeck collector service is stopped.", "Start service", StartService, isError: true);
                    return;

                default:
                    SetBanner(_store.ConnectionState == ConnectionState.Connecting ? "Connecting to the collector…" : "Waiting for the collector…", null, null, isError: false);
                    return;
            }
        }

        // Version handshake: the app and collector must speak the same protocol for every feature to work.
        if (_store.CollectorProtocolVersion is > 0 and var collectorProtocol && collectorProtocol != ProtocolInfo.Version)
        {
            SetBanner(
                collectorProtocol < ProtocolInfo.Version
                    ? $"The collector service is older than this app (protocol {collectorProtocol}, app {ProtocolInfo.Version}), so some features are off. Update the collector: rebuild it and run scripts\\Install-Collector.ps1 again (or reinstall SpaceDeck)."
                    : $"The collector service is newer than this app (protocol {collectorProtocol}, app {ProtocolInfo.Version}). Update SpaceDeck so everything works.",
                "Details",
                () => Open("diagnostics"),
                isError: false,
                SystemNoticeRank.Info);
            return;
        }

        var problem = AppNotices.SourceProblem(_store.SourceStatuses, _store.Hardware);
        if (problem is null)
        {
            _systemNotice = null;
            UpdateNotices();
            return;
        }

        switch (problem.Status)
        {
            case SourceStatus.DriverMissing:
                SetBanner(problem.Message ?? "The PawnIO driver isn't installed, so motherboard and CPU sensors are missing.", "Get PawnIO", () => CollectorServiceStatus.OpenUrl(PawnIoUrl), isError: true, SystemNoticeRank.Error);
                break;
            default:
                // A cooler that stopped answering can be repaired in Settings, but only while the panel has something to offer.
                var canFix = problem is { Source: "lianli", Status: SourceStatus.Error }
                    && CoolerRestartText.HasPanel(_store.CoolerRestart, _store.SourceStatuses);
                SetBanner(problem.Message ?? $"Sensor source '{problem.Source}': {problem.Status}.", canFix ? "Fix…" : null, canFix ? ShowCoolerRestart : null,
                    isError: problem.Status == SourceStatus.Error,
                    problem.Status == SourceStatus.Error ? SystemNoticeRank.Error : SystemNoticeRank.Info);
                break;
        }
    }

    /// <summary>The classic look's way to the panel that restarts the cooler's USB connection (the new look: <see cref="StatusActionKind.Fix"/>).</summary>
    private void ShowCoolerRestart()
    {
        Open("settings");
        _coolerRestart.RequestPanel();
    }

    private void SetBanner(string text, string? actionText, Action? action, bool isError, SystemNoticeRank rank = SystemNoticeRank.NoReadings)
    {
        _systemNotice = (text, actionText, action, isError ? NoticeSeverity.Critical : NoticeSeverity.Info, rank);
        UpdateNotices();
    }

    private void ShowNotice(string text, string? actionText, Action? action, NoticeSeverity severity)
    {
        BannerText = text;
        BannerActionText = actionText;
        _bannerAction = action;
        BannerSeverity = severity;
        ShowBanner = true;
    }

    /// <summary>
    /// The Alerts badge, and the notice bar: the most important of the collector or sensor problem, active alerts, the
    /// user's files and paused automation rules (<see cref="AppNotices.Pick"/>).
    /// </summary>
    private void UpdateNotices()
    {
        var active = _alerts.Active.Select(a => (Sensor: a.Sensor.Name, a.Level)).ToList();
        var level = active.Count == 0 ? AlertLevel.Normal : active.Max(a => a.Level);
        AlertsBadge = active.Count == 0 ? null : active.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        AlertsBadgeLevel = level;

        var settings = _automation.Settings;
        var rulesInUse = settings.Enabled && settings.Rules.Any(r => r.Enabled);
        var until = _automation.HoldUntil is { } hold && hold != DateTimeOffset.MaxValue ? Appearance.Time(hold.LocalDateTime) : null;
        var storage = AppNotices.ForStorage(StorageNotices.Shared.Current);
        var paused = AppNotices.ForPausedAutomation(_automation.IsHolding, rulesInUse, until);
        var swapped = AppNotices.ForSwapped(Dashboards.SwapNotice);
        if (swapped is not null && !_toldSwap)
        {
            _toldSwap = true; // the window may be in the tray; once per start until it is decided
            _tray.Notify("Check your alert limits and rules", swapped.Text, critical: false, page: "alerts");
        }

        NavItems.Select(n => n.Page).OfType<AlertsViewModel>().First().SwapNotice = swapped?.Text; // the bar's one button may be another problem's
        var newLimits = AppNotices.ForNewLimits(_alerts.NewLimitsText);
        var kind = AppNotices.Pick(_systemNotice?.Rank, storage is not null, level, paused is not null, newLimits is not null, swapped is not null);
        _showsNewLimits = kind == NoticeKind.NewLimits;

        switch (kind)
        {
            case NoticeKind.System when _systemNotice is { } system:
                // A lasting sensor-source error mustn't hide the alerts and a swapped card (with no readings or in a replay they're old).
                var shown = new AppNotice(system.Severity, system.Text, system.ActionText);
                var action = system.Action;
                if (system.Rank is SystemNoticeRank.Error or SystemNoticeRank.Info)
                {
                    shown = AppNotices.WithAlerts(shown, AppNotices.ForAlerts(active), swapped);
                    action ??= swapped is null ? null : CheckSwap;
                }

                ShowNotice(shown.Text, shown.ActionText, action, shown.Severity);
                break;
            case NoticeKind.Storage:
                Show(storage, StorageNotices.Shared.Dismiss); // "OK" shows whatever else there is
                break;
            case NoticeKind.Swapped:
                Show(AppNotices.WithAlerts(swapped!, AppNotices.ForAlerts(active)), CheckSwap);
                break;
            case NoticeKind.Alerts:
                Show(AppNotices.ForAlerts(active), () => Open("alerts"));
                break;
            case NoticeKind.PausedAutomation:
                Show(paused, _automation.Resume);
                break;
            case NoticeKind.NewLimits:
                Show(newLimits, ShowNewLimits);
                break;
            default:
                ShowBanner = false;
                break;
        }

        NoteNewLimitsSeen();

        void Show(AppNotice? notice, Action action)
        {
            if (notice is not null)
            {
                ShowNotice(notice.Text, notice.ActionText, action, notice.Severity);
            }
        }
    }

    private void StartService()
    {
        if (!CollectorServiceStatus.TryStart(out var error))
        {
            SetBanner($"Couldn't start the collector: {error}", "Start service", StartService, isError: true);
        }
    }
}
