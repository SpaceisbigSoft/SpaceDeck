using System.IO;
using System.Windows;
using Microsoft.Win32;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Services;

/// <summary>Opens the app's dialogs and windows so view models don't touch WPF windows directly.</summary>
public sealed class DialogService
{
    private readonly SensorStore _store;
    private readonly AppSettings _settings;
    private readonly FanProfileService _fans;
    private readonly List<DashboardWindow> _dashboardWindows = [];

    /// <summary>The windows of dashboards deleted since the start, by dashboard id, for undo: the place, and whether it was open.</summary>
    private readonly Dictionary<string, (DashboardWindowState State, bool WasOpen)> _removedWindows = new(StringComparer.Ordinal);

    /// <summary>Every dashboard (set by the dashboard page) — dashboard windows can switch between them.</summary>
    public Func<IReadOnlyList<DashboardDocumentViewModel>> AllDashboards { get; set; } = () => [];

    /// <summary>A dashboard was changed, added, moved or deleted (raised by the dashboard page): the phone page follows.</summary>
    public event Action? DashboardsChanged;

    public void OnDashboardsChanged() => DashboardsChanged?.Invoke();

    /// <summary>The dashboard selected on the dashboard page (opened by the overlay hotkey when no window is open).</summary>
    public Func<DashboardDocumentViewModel?> SelectedDashboard { get; set; } = () => null;

    /// <summary>True when any dashboard window lets clicks through.</summary>
    public bool AnyClickThrough => _dashboardWindows.Any(w => w.ClickThrough);

    /// <summary>Tray/hotkey: turns click-through off everywhere if any window has it, else on for all open windows.</summary>
    public void ToggleClickThrough()
    {
        var on = !AnyClickThrough;
        foreach (var window in _dashboardWindows)
        {
            window.ClickThrough = on; // turning it on also keeps the window on top
        }
    }

    /// <summary>Global hotkey: hides all dashboard windows if any is on the screen (minimized ones aren't), else shows them (or opens the current one).</summary>
    public void ToggleDashboardWindows()
    {
        if (_dashboardWindows.Count == 0)
        {
            if (SelectedDashboard() is { } dashboard)
            {
                OpenDashboardWindow(dashboard);
            }

            return;
        }

        var anyVisible = _dashboardWindows.Any(w => w.IsOnScreen);
        foreach (var window in _dashboardWindows)
        {
            if (anyVisible)
            {
                window.Hide();
            }
            else
            {
                window.Reveal();
            }
        }
    }

    public DialogService(SensorStore store, AppSettings settings, FanProfileService fans)
    {
        _store = store;
        _settings = settings;
        _fans = fans;
        SystemEvents.DisplaySettingsChanged += (_, _) => // on Windows' own thread; lives as long as the app
            Application.Current?.Dispatcher.BeginInvoke(() => DashboardWindowsChanged?.Invoke());
    }

    private static Window? Owner =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
            ?? (Application.Current?.MainWindow is { IsVisible: true } main ? main : null); // in the tray it can't own a dialog

    /// <summary>Add (<paramref name="existing"/> null) or edit a tile. Returns the new spec, or null if cancelled.</summary>
    public TileSpec? EditTile(TileSpec? existing, IReadOnlyCollection<string>? shownDevices = null)
    {
        var window = new TileEditorWindow(new TileEditorViewModel(_store, existing, () => PickOpenFile("Picture or GIF", MediaFiles.PictureFilter), shownDevices)) { Owner = Owner };
        return window.ShowDialog() == true ? window.Result : null;
    }

    /// <summary>"Choose rows…" of a section tile. True for Done; the model has the result.</summary>
    public bool ChooseRows(ChooseRowsViewModel model) => new ChooseRowsWindow(model) { Owner = Owner }.ShowDialog() == true;

    /// <summary>"Choose rows…" of one device on a Devices tile. True for Done; the choice is then in <paramref name="spec"/>.</summary>
    /// <param name="all">The sensors there are; only the card's are offered.</param>
    public bool ChooseReadings(DeviceCard card, IReadOnlyList<SensorItem> all, TileSpec spec)
    {
        using var model = new ChooseReadingsViewModel(_store, card, all, spec);
        if (new ChooseReadingsWindow(model) { Owner = Owner }.ShowDialog() != true)
        {
            return false;
        }

        model.ApplyTo(spec);
        return true;
    }

    /// <summary>"Colors…" of a Devices tile. The tile follows while the window is open; false = cancelled, and <paramref name="spec"/> is as before.</summary>
    /// <param name="preview">Runs after every change of the colours in <paramref name="spec"/>, also when they go back.</param>
    public bool ChooseReadingColours(TileSpec spec, Action preview)
    {
        var model = new ReadingColoursViewModel(spec, preview);
        if (new ReadingColoursWindow(model) { Owner = Owner }.ShowDialog() == true)
        {
            return true;
        }

        model.Cancel();
        return false;
    }

    /// <summary>One reading with a large graph.</summary>
    /// <param name="ink">The colour of its kind on the dashboard.</param>
    public void ShowReading(SensorItem sensor, System.Windows.Media.Brush ink)
    {
        using var model = new ReadingDetailViewModel(_store, sensor, ink) { EditLimits = _editLimits };
        if (new ReadingDetailWindow(model, _openHistory is not null) { Owner = Owner }.ShowDialog() == true && model.Sensor is { } shown)
        {
            _openHistory?.Invoke(shown);
        }
    }

    private Action<SensorItem>? _editLimits;
    private Action<SensorItem>? _openHistory;

    /// <summary>Where the buttons of <see cref="ShowReading"/> lead. Without it (as in tests) they are left out.</summary>
    /// <param name="editLimits">Opens the window with a sensor's limits.</param>
    /// <param name="openHistory">Shows a sensor on the History page.</param>
    public void Attach(Action<SensorItem> editLimits, Action<SensorItem> openHistory) => (_editLimits, _openHistory) = (editLimits, openHistory);

    /// <summary>The "Build sidebar" checklist. Returns the layout and whether it replaces <paramref name="existing"/>; null if cancelled.</summary>
    /// <param name="existing">The sidebar dashboard to update, or null for a new one.</param>
    /// <param name="monitors">The monitors to choose from, and the sidebar's now.</param>
    public (SpaceDeck.Core.Dashboards.DashboardDocument Document, bool Replace, MonitorInfo? Monitor)? BuildSidebar(
        int columns, SpaceDeck.Core.Dashboards.DashboardDocument? existing, IReadOnlyList<MonitorInfo> monitors, MonitorInfo? monitor)
    {
        var model = new SidebarBuilderViewModel(_store, columns, existing) { MonitorList = monitors, Monitor = monitor };
        return new SidebarBuilderWindow(model) { Owner = Owner }.ShowDialog() == true && model.Result is { } doc
            ? (doc, model.ReplaceExisting, model.Monitor)
            : null;
    }

    /// <summary>Rename / hide / scale-correct a sensor.</summary>
    public void EditSensor(SensorItem sensor)
    {
        using var model = new SensorEditViewModel(sensor, _store.Customizations, _store.TemperatureUnit);
        new SensorEditWindow(model) { Owner = Owner }.ShowDialog();
    }

    /// <summary>One sensor's limits; each change is saved as soon as it is typed, as on the Alerts page.</summary>
    public void EditLimits(AlertRuleRow row) => new Views.Pages.SensorLimitWindow(row) { Owner = Owner }.ShowDialog();

    /// <summary>Add (<paramref name="existing"/> null) or edit a calculated sensor; saves or deletes it in the store.</summary>
    public void EditCalculatedSensor(SpaceDeck.Core.Calculated.CalculatedSensor? existing)
    {
        using var model = new CalculatedSensorViewModel(_store, existing, id => PickReplacement(id, "Pick what replaces it. Only this calculated sensor changes."));
        if (new CalculatedSensorWindow(model) { Owner = Owner }.ShowDialog() != true)
        {
            return;
        }

        if (model.Deleted && existing is not null)
        {
            if (Confirm($"Delete the calculated sensor \"{existing.Name}\"? Its limits are deleted too. Tiles using it will show it as missing."))
            {
                _store.DeleteCalculated(existing.Id);
            }
        }
        else if (model.Result is { } result)
        {
            _store.SaveCalculated(result);
        }
    }

    /// <summary>Shows a recording's per-sensor statistics.</summary>
    public void ShowRecordingSummary(RecordingSummary summary) =>
        new RecordingSummaryWindow(new RecordingSummaryViewModel(summary, _store.TemperatureUnit)) { Owner = Owner }.ShowDialog();

    /// <summary>Add (<paramref name="existing"/> null) or edit an automation rule. Null if cancelled.</summary>
    public SpaceDeck.Core.Automation.AutomationRule? EditAutomationRule(SpaceDeck.Core.Automation.AutomationRule? existing)
    {
        // The app's own service: a second one would take in a profile picked in FanControl first, and automation and the
        // pickers would never hear of it.
        _fans.Refresh();
        IReadOnlyList<string> running;
        try
        {
            running = AutomationService.RunningProgramNames();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            running = [];
        }

        using var model = new RuleEditorViewModel(_store, _fans.Configs.Select(c => c.Name), running, existing);
        var window = new RuleEditorWindow(model) { Owner = Owner };
        return window.ShowDialog() == true ? model.Result : null;
    }

    /// <summary>Asks which sensor replaces a missing one. Returns its id, or null if cancelled.</summary>
    /// <param name="whatMoves">What the choice changes, when that isn't everything the sensor is used in.</param>
    public string? PickReplacement(string missingId, string? whatMoves = null)
    {
        var window = new RelinkWindow(new RelinkViewModel(_store, missingId, whatMoves)) { Owner = Owner };
        return window.ShowDialog() == true ? window.Result : null;
    }

    /// <summary>
    /// Lists what else used a device that is gone, and asks whether all of it is replaced too. Set in tests, where nobody can answer.
    /// </summary>
    public Func<RestOfDevice, RestAnswer> ReplaceRest { get; set; } = rest =>
    {
        var window = new ReplaceRestWindow(rest) { Owner = Owner };
        window.ShowDialog();
        return window.Answer;
    };

    /// <summary>Asks for a line of text. Null if cancelled or left blank.</summary>
    public string? Prompt(string title, string label, string initial)
    {
        var window = new PromptWindow(title, label, initial) { Owner = Owner };
        return window.ShowDialog() == true && !string.IsNullOrWhiteSpace(window.Value) ? window.Value.Trim() : null;
    }

    /// <summary>"New dashboard" in the new look: the dashboard to add, or null if cancelled.</summary>
    public DashboardDocument? NewDashboard(NewDashboardViewModel model) =>
        new NewDashboardWindow(model) { Owner = Owner }.ShowDialog() == true ? model.Create() : null;

    public bool Confirm(string message) =>
        Show(message, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    public void ShowError(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Warning);

    private static MessageBoxResult Show(string message, MessageBoxButton buttons, MessageBoxImage image)
    {
        message = Themes.LookWords.Of(message);
        return Owner is { } owner
            ? MessageBox.Show(owner, message, "SpaceDeck", buttons, image)
            : MessageBox.Show(message, "SpaceDeck", buttons, image);
    }

    public string? PickOpenFile() => PickOpenFile("Import dashboard", "SpaceDeck dashboard (*.json)|*.json|All files (*.*)|*.*");

    public string? PickOpenFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter };
        return ShowFileDialog(dialog) ? dialog.FileName : null;
    }

    /// <summary>Asks for a folder. Null if cancelled.</summary>
    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return ShowFileDialog(dialog) ? dialog.FolderName : null;
    }

    private static bool ShowFileDialog(CommonDialog dialog) =>
        (Owner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;

    public string? PickSaveFile(string suggestedName) =>
        PickSaveFile("Export dashboard", suggestedName, "SpaceDeck dashboard (*.json)|*.json");

    public string? PickSaveFile(string title, string suggestedName, string filter)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. suggestedName.Select(c => invalid.Contains(c) ? '_' : c)]);
        // Extension from the filter's first pattern ("CSV file (*.csv)|*.csv" → ".csv").
        var pattern = filter.Split('|').ElementAtOrDefault(1) ?? "*.json";
        var extension = Path.GetExtension(pattern.Split(';')[0]);
        if (string.IsNullOrEmpty(extension) || extension.Contains('*', StringComparison.Ordinal))
        {
            extension = ".json";
        }

        var dialog = new SaveFileDialog
        {
            Title = title,
            FileName = safe + extension,
            Filter = filter,
            DefaultExt = extension,
        };
        return ShowFileDialog(dialog) ? dialog.FileName : null;
    }

    /// <summary>Windows is signing out: remember every open dashboard window so it reopens next time.</summary>
    public void SaveDashboardWindowsForExit()
    {
        foreach (var window in _dashboardWindows)
        {
            window.RememberForExit();
        }

        _settings.Save();
    }

    /// <summary>
    /// The dashboard goes (deleted, or undo took it away): closes its window, if any, and forgets the place, except for
    /// <see cref="ReturnDashboardWindow"/>.
    /// </summary>
    public void CloseDashboardWindow(DashboardDocumentViewModel dashboard)
    {
        var wasOpen = _dashboardWindows.Any(w => ReferenceEquals(w.Home, dashboard));
        foreach (var window in _dashboardWindows.ToList())
        {
            if (ReferenceEquals(window.Home, dashboard))
            {
                window.Close();
            }
            else if (ReferenceEquals(window.DataContext, dashboard))
            {
                window.ShowDashboard(window.Home); // was showing it while rotating
            }
        }

        if (_settings.DashboardWindows.Remove(dashboard.Id, out var state))
        {
            _removedWindows[dashboard.Id] = (state, wasOpen);
            _settings.Save();
            DashboardWindowsChanged?.Invoke();
        }
    }

    /// <summary>A dashboard came back: its window gets its place again.</summary>
    /// <param name="reopen">Also opens it if it was open (undo and redo); otherwise it stays closed.</param>
    public void ReturnDashboardWindow(DashboardDocumentViewModel dashboard, bool reopen)
    {
        if (!_removedWindows.Remove(dashboard.Id, out var removed) || !_settings.DashboardWindows.TryAdd(dashboard.Id, removed.State))
        {
            return;
        }

        if (!reopen || !removed.WasOpen)
        {
            _settings.Save();
            DashboardWindowsChanged?.Invoke();
            return;
        }

        var active = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        OpenDashboardWindow(dashboard); // saves too
        active?.Activate(); // the next Ctrl+Z belongs to the window of this one
    }

    /// <summary>A dashboard window opened, closed or belongs somewhere else now, or monitors came or went. On the UI thread.</summary>
    public event Action? DashboardWindowsChanged;

    /// <summary>
    /// The dashboards that have (or had) their own window, in tab order: the monitor each belongs to and whether that is
    /// connected now.
    /// </summary>
    public IReadOnlyList<PlacedWindow> DashboardWindowList()
    {
        var monitors = Monitors.Connected();
        return
        [
            .. AllDashboards()
                .Where(d => _settings.DashboardWindows.ContainsKey(d.Id))
                .Select(d => PlacedWindows.Describe(
                    d.Id, d.Name, _dashboardWindows.Any(w => ReferenceEquals(w.Home, d)), _settings.DashboardWindows[d.Id].CurrentPlace(), monitors)),
        ];
    }

    /// <summary>Shows a dashboard in its own borderless window (full screen, or on a second monitor).</summary>
    public void OpenDashboardWindow(DashboardDocumentViewModel dashboard)
    {
        var existing = _dashboardWindows.FirstOrDefault(w => ReferenceEquals(w.Home, dashboard));
        if (existing is not null)
        {
            existing.Reveal();
            existing.Activate();
            return;
        }

        if (!_settings.DashboardWindows.TryGetValue(dashboard.Id, out var state))
        {
            state = new DashboardWindowState();
            if (PlacedWindows.FullScreenFor(dashboard.Document.Screen, Monitors.Connected()) is { } place)
            {
                state.Set(place); // made for a monitor of this size: the first time it opens full screen there
            }

            _settings.DashboardWindows[dashboard.Id] = state;
        }

        state.Open = true;
        _settings.Save();

        var window = new DashboardWindow(state, _settings.Save, dashboard, AllDashboards, _store);
        window.Closed += (_, _) =>
        {
            _dashboardWindows.Remove(window);
            DashboardWindowsChanged?.Invoke();
        };
        window.PlaceChanged += () => DashboardWindowsChanged?.Invoke();
        _dashboardWindows.Add(window);
        window.Show();
        DashboardWindowsChanged?.Invoke();
    }
}
