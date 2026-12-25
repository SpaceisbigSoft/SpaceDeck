using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SensorStore _store;
    private readonly CollectorClient _client;
    private readonly AppSettings _settings;
    private readonly FanProfileService _fans;

    [ObservableProperty]
    private int _pollIntervalMs = 1000;

    [ObservableProperty]
    private string? _pollStatus;

    [ObservableProperty]
    private string _fanControlLocation = "Not found";

    private readonly DialogService _dialogs;

    public SettingsViewModel(SensorStore store, CollectorClient client, AppSettings settings, FanProfileService fans, DialogService dialogs, GlobalHotkeyService hotkeys, RemoteSettingsViewModel remote, SidebarSettingsViewModel sidebar, CoolerScreenService coolerScreens, CoolerRestartViewModel coolerRestart)
    {
        Remote = remote;
        Sidebar = sidebar;
        CoolerScreens = coolerScreens;
        CoolerRestart = coolerRestart;
        _dialogs = dialogs;
        _hotkeys = hotkeys;
        ClickThroughHotkey = settings.ClickThroughHotkey;
        hotkeys.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GlobalHotkeyService.Status))
            {
                OnPropertyChanged(nameof(HotkeyStatus));
            }
            else if (e.PropertyName == nameof(GlobalHotkeyService.ClickThroughStatus))
            {
                OnPropertyChanged(nameof(ClickThroughHotkeyStatus));
            }
        };
        OverlayHotkey = settings.OverlayHotkey;
        store.CustomizationApplied += _ => OnPropertyChanged(nameof(CustomizationSummary));
        _store = store;
        _client = client;
        _settings = settings;
        _fans = fans;
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SensorStore.PollIntervalMs))
            {
                PollIntervalMs = store.PollIntervalMs;
            }
            else if (e.PropertyName == nameof(SensorStore.CollectorStatus))
            {
                OnCollectorStatus(store.CollectorStatus);
            }
            else if (e.PropertyName == nameof(SensorStore.ConnectionState))
            {
                OnPropertyChanged(nameof(CollectorModeText));
            }
        };
        SkinManager.SkinChanged += () =>
        {
            foreach (var accent in Accents)
            {
                accent.Refresh(); // each look and skin shows an accent in its own shade
            }
        };
        ChosenLook.Changed += () =>
        {
            OnPropertyChanged(nameof(SelectedSkin));
            OnPropertyChanged(nameof(FollowsContrastTheme));
            OnPropertyChanged(nameof(ContrastThemeNote));
        };
        fans.Refreshed += ShowFanControlLocation;
        fans.Refresh();
    }

    public IReadOnlyList<TemperatureUnit> TemperatureUnits { get; } = [TemperatureUnit.Celsius, TemperatureUnit.Fahrenheit];

    /// <summary>The Look list, grouped: the classic looks stand under their own heading.</summary>
    public System.ComponentModel.ICollectionView Skins { get; } = new System.Windows.Data.ListCollectionView(SkinManager.Available.ToList())
    {
        GroupDescriptions = { new System.Windows.Data.PropertyGroupDescription(nameof(SkinChoice.Group)) },
    };

    /// <summary>The look. Applies immediately (no restart) and is remembered.</summary>
    public SkinChoice SelectedSkin
    {
        get => SkinManager.Available.FirstOrDefault(s => s.Id == SkinManager.Current && s.NewLook == SkinManager.NewLook) ?? SkinManager.Available[0];
        set
        {
            if (value is null || value == SelectedSkin)
            {
                return;
            }

            // Picked while High contrast stands in for the chosen look: this one is wanted in spite of the contrast theme.
            if (ChosenLook.IsStandIn)
            {
                _settings.FollowContrastTheme = false;
            }

            _settings.Skin = value.Id;
            _settings.NewLook = value.NewLook;
            _settings.Save();
            ChosenLook.Show(_settings);
            OnPropertyChanged();
        }
    }

    /// <summary>High contrast stands in for the look while Windows has a contrast theme on.</summary>
    public bool FollowsContrastTheme
    {
        get => _settings.FollowContrastTheme ?? false;
        set
        {
            _settings.FollowContrastTheme = value;
            _settings.Save();
            ChosenLook.Show(_settings);
        }
    }

    /// <summary>Why the look is not the chosen one; null while Windows has no contrast theme on.</summary>
    public string? ContrastThemeNote => !ChosenLook.IsThemeOn ? null
        : ChosenLook.IsStandIn ? $"A contrast theme is on, so High contrast shows. Your own look, {ChosenName}, comes back afterwards{(_settings.AccentColor is null ? "" : ", with its accent color")}."
        : FollowsContrastTheme && _settings.Skin != Core.Accessibility.WindowsAids.ContrastSkin
            ? "A light contrast theme is on. A classic look stays as it is with one; the new looks change to High contrast."
        : "A contrast theme is on now.";

    private string ChosenName => (SkinManager.Available.FirstOrDefault(s => s.Id == _settings.Skin && s.NewLook == _settings.NewLook) ?? SkinManager.Available[0]).Name;

    public bool CloseToTray
    {
        get => _settings.CloseToTray;
        set
        {
            _settings.CloseToTray = value;
            _settings.CloseAnswered = true; // closing the window needn't ask any more
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set
        {
            _settings.MinimizeToTray = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Starts SpaceDeck in the tray when you sign in to Windows.</summary>
    public bool StartWithWindows
    {
        get => AppLifetime.StartsWithWindows;
        set
        {
            if (AppMode.IsReplay)
            {
                StartupStatus = "Not available in a replay window.";
                OnPropertyChanged();
                return;
            }

            var isDone = AppLifetime.SetStartWithWindows(value);
            StartupStatus = isDone ? null : "Couldn't change the Windows startup entry.";
            if (isDone)
            {
                _settings.StartWithWindows = value; // an uninstall removes the entry, not this
                _settings.Save();
            }

            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    private string? _startupStatus;

    [ObservableProperty]
    private string? _backupStatus;

    /// <summary>A replay window has its own throwaway profile, so backups are only offered in the real one.</summary>
    public bool CanBackup => !AppMode.IsReplay;

    /// <summary>Off the UI thread: the pictures and videos can be some hundred MB.</summary>
    [RelayCommand]
    private async Task SaveBackupAsync()
    {
        var path = _dialogs.PickSaveFile("Save backup", $"SpaceDeck backup {DateTime.Now:yyyy-MM-dd}", "SpaceDeck backup (*.zip)|*.zip");
        if (path is null)
        {
            return;
        }

        BackupStatus = "Saving the backup…";
        try
        {
            var areSaved = _settings.TrySave(); // the newest in-memory state
            BackupStatus = (await Task.Run(() => BackupService.Create(path, areSaved))).Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException
                                       or ArgumentException) // a key that is in settings.json twice
        {
            BackupStatus = $"Couldn't save the backup: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task RestoreBackupAsync()
    {
        var path = _dialogs.PickOpenFile("Restore from backup", "SpaceDeck backup (*.zip)|*.zip|All files (*.*)|*.*");
        if (path is null)
        {
            return;
        }

        BackupStatus = "Checking the backup…";
        BackupInfo info;
        string changes;
        try
        {
            info = await Task.Run(() => BackupService.Inspect(path));
            changes = SpaceDeck.Core.Storage.RestoredSettings.From(info.Settings, _settings.ToJson(), info.IsFromOtherPc, NtfySettings.NewTopic).Before();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            BackupStatus = ex.Message; // ArgumentException: a key that is in its settings twice
            return;
        }

        BackupStatus = null;
        var from = info.Created is { } created ? $" from {Appearance.When(created.LocalDateTime)}" : "";
        var machine = string.IsNullOrEmpty(info.Machine) ? "" : $" ({info.Machine})";
        var unreadable = info.UnreadableDashboards == 0 ? ""
            : $"\n\nThis version of SpaceDeck can't show {(info.UnreadableDashboards == 1 ? "1 dashboard" : $"{info.UnreadableDashboards} dashboards")} in it.";
        if (!_dialogs.Confirm(
                $"Restore the backup{from}{machine}?\n\nIt replaces your dashboards, alert rules, sensor names and settings ({info.Files} files). "
                + $"Your current files are kept in a \"before-restore\" folder, {(info.IsFromOtherPc ? "" : "paired network devices stay paired, ")}and SpaceDeck restarts."
                + (changes.Length == 0 ? "" : "\n\n" + changes) + unreadable))
        {
            return;
        }

        try
        {
            await Task.Run(() => BackupService.Stage(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            BackupStatus = $"Couldn't restore: {ex.Message}";
            return;
        }

        if (!BackupService.Restart())
        {
            BackupStatus = "Ready to restore: close SpaceDeck (tray → Exit) and start it again to finish.";
            return;
        }

        _dialogs.SaveDashboardWindowsForExit();
        AppLifetime.IsExiting = true;
        System.Windows.Application.Current?.Shutdown();
    }

    [ObservableProperty]
    private string? _profileStatus;

    /// <summary>"3 sensors renamed, hidden or corrected".</summary>
    public string CustomizationSummary => _store.Customizations.Count switch
    {
        0 => "No sensors customized yet. Double-click a sensor on All sensors to rename, hide or correct it.",
        1 => "1 sensor renamed, hidden or corrected.",
        var n => $"{n} sensors renamed, hidden or corrected.",
    };

    private const string ProfileFilter = "SpaceDeck board profile (*.json)|*.json|All files (*.*)|*.*";

    [RelayCommand]
    private void ExportBoardProfile()
    {
        var board = _store.MotherboardName ?? "My board";
        var path = _dialogs.PickSaveFile("Export board profile", board, ProfileFilter);
        if (path is null)
        {
            return;
        }

        try
        {
            SpaceDeck.Core.Customization.CustomizationStore.ExportProfile(path, _store.Customizations.ExportProfile(board));
            ProfileStatus = $"Saved {_store.Customizations.Count} sensor settings for {board}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ProfileStatus = $"Couldn't save: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ImportBoardProfile()
    {
        var path = _dialogs.PickOpenFile("Import board profile", ProfileFilter);
        if (path is null)
        {
            return;
        }

        try
        {
            var profile = SpaceDeck.Core.Customization.CustomizationStore.ImportProfile(path);
            var board = _store.MotherboardName;
            if (board is not null && !string.Equals(profile.Board, board, StringComparison.OrdinalIgnoreCase)
                && !_dialogs.Confirm($"This profile was made for \"{profile.Board}\", but this PC has \"{board}\". Sensor ids may not match. Import anyway?"))
            {
                return;
            }

            var count = _store.Customizations.Import(profile);
            ProfileStatus = $"Imported {count} sensor settings from {profile.Board}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ProfileStatus = $"Couldn't import: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ResetCustomizations()
    {
        if (_dialogs.Confirm("Remove every sensor rename, hidden flag and correction?"))
        {
            _store.Customizations.ResetAll();
            ProfileStatus = "All sensor customizations removed.";
        }
    }

    public TemperatureUnit TemperatureUnit
    {
        get => _store.TemperatureUnit;
        set
        {
            _store.TemperatureUnit = value;
            OnPropertyChanged();
        }
    }

    public SensorStore Store => _store;

    // ── Appearance (accent, size, clock) ──────────────────────────────

    public IReadOnlyList<AccentChoice> Accents { get; } =
    [
        new("Skin default", null),
        new("Orange", "#C2410C"),
        new("Red", "#DC2626"),
        new("Amber", "#D97706"),
        new("Green", "#16A34A"),
        new("Teal", "#0D9488"),
        new("Blue", "#2563EB"),
        new("Indigo", "#4F46E5"),
        new("Purple", "#9333EA"),
        new("Pink", "#DB2777"),
    ];

    public AccentChoice Accent
    {
        get => Accents.FirstOrDefault(a => string.Equals(a.Hex, _settings.AccentColor, StringComparison.OrdinalIgnoreCase)) ?? Accents[0];
        set
        {
            _settings.AccentColor = value?.Hex;
            _settings.Save();
            ChosenLook.Show(_settings);
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<Option<double>> Scales { get; } =
        [new("80 %", 0.8), new("90 %", 0.9), new("100 %", 1.0), new("110 %", 1.1), new("125 %", 1.25), new("150 %", 1.5)];

    public Option<double> Scale
    {
        get => Scales.OrderBy(s => Math.Abs(s.Value - _settings.UiScale)).First();
        set
        {
            _settings.UiScale = value?.Value ?? 1.0;
            _settings.Save();
            Appearance.Set(_settings.UiScale, _settings.ClockFormat);
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<Option<string>> ClockFormats { get; } =
        [new("Windows setting", "system"), new("12-hour", "12"), new("24-hour", "24")];

    public Option<string> ClockFormat
    {
        get => ClockFormats.FirstOrDefault(c => c.Value == _settings.ClockFormat) ?? ClockFormats[0];
        set
        {
            _settings.ClockFormat = value?.Value ?? "system";
            _settings.Save();
            Appearance.Set(_settings.UiScale, _settings.ClockFormat);
            OnPropertyChanged();
        }
    }

    private readonly GlobalHotkeyService _hotkeys;

    /// <summary>Network dashboard + phone notifications section.</summary>
    public RemoteSettingsViewModel Remote { get; }

    /// <summary>Screen-edge sidebar section.</summary>
    public SidebarSettingsViewModel Sidebar { get; }

    /// <summary>Cooler screen section: a dashboard on a cooler's own LCD.</summary>
    public CoolerScreenService CoolerScreens { get; }

    /// <summary>The cooler's USB connection, shown in the Cooler screen section only when the cooler has stopped answering.</summary>
    public CoolerRestartViewModel CoolerRestart { get; }

    [ObservableProperty]
    private string _overlayHotkey = "";

    /// <summary>Whether the shortcut is registered (or why not).</summary>
    public string HotkeyStatus => _hotkeys.Status;

    [RelayCommand]
    private void ApplyHotkey()
    {
        _hotkeys.Apply(OverlayHotkey);
        _hotkeys.ApplyClickThrough(ClickThroughHotkey);
        OverlayHotkey = _settings.OverlayHotkey;
        ClickThroughHotkey = _settings.ClickThroughHotkey;
    }

    /// <summary>For leaving the boxes: applies only the one that was changed. One that can't be used stays in its box, to be corrected.</summary>
    internal void ApplyChangedHotkeys()
    {
        if (OverlayHotkey.Trim() != _settings.OverlayHotkey && _hotkeys.Apply(OverlayHotkey))
        {
            OverlayHotkey = _settings.OverlayHotkey;
        }

        if (ClickThroughHotkey.Trim() != _settings.ClickThroughHotkey && _hotkeys.ApplyClickThrough(ClickThroughHotkey))
        {
            ClickThroughHotkey = _settings.ClickThroughHotkey;
        }
    }

    [ObservableProperty]
    private string _clickThroughHotkey = "";

    public string ClickThroughHotkeyStatus => _hotkeys.ClickThroughStatus;

    private bool _syncingGroups;
    private bool _storageEnabled;
    private bool _networkEnabled;
    private bool _controllersEnabled;
    private bool _memoryTemperaturesEnabled;
    private bool _gpuEnabled;

    /// <summary>The connected collector reports and saves its settings (protocol v2+) and takes changes from this app.</summary>
    public bool CollectorSupportsSettings => _store.CollectorStatus is { ChangesRefused: null };

    /// <summary>
    /// "Running as a Windows service · settings in C:\ProgramData\…", why the collector takes no changes from this app,
    /// or a hint when the collector is older.
    /// </summary>
    public string CollectorModeText => _store.CollectorStatus is { ChangesRefused: { } refused }
        ? refused
        : _store.CollectorStatus is { } s
        ? $"{(s.IsService ? "Running as a Windows service" : "Running in a terminal (not as a service)")}{(s.IsElevated ? "" : " · not as administrator")} · settings saved to {s.ConfigPath}"
        : _store.ConnectionState == ConnectionState.Connected && _store.CollectorProtocolVersion >= ProtocolInfo.SettingsVersion
            ? "Reading collector settings…"
            : _store.ConnectionState == ConnectionState.Connected
            ? "This collector is an older version: rebuild and restart it to change sensor groups here."
            : "Not connected to the collector.";

    /// <summary>The collector said which sensor groups it reads. Until then "off" would be a guess, so the new look shows no switch.</summary>
    public bool KnowsSensorGroups => _store.CollectorStatus is not null;

    /// <summary>Drives (SMART). Can wake sleeping hard drives.</summary>
    public bool StorageEnabled
    {
        get => _storageEnabled;
        set => SetGroup(ref _storageEnabled, value, new SetConfigRequest(null, value, null, Persist: true));
    }

    public bool NetworkEnabled
    {
        get => _networkEnabled;
        set => SetGroup(ref _networkEnabled, value, new SetConfigRequest(null, null, value, Persist: true));
    }

    /// <summary>USB fan/AIO controllers LHM supports. Off when FanControl (or its plugins) owns them.</summary>
    public bool ControllersEnabled
    {
        get => _controllersEnabled;
        set => SetGroup(ref _controllersEnabled, value, new SetConfigRequest(null, null, null, ControllersEnabled: value, Persist: true));
    }

    /// <summary>The interval that was sent, until the collector's answer to it. Set by tests, which have no collector.</summary>
    internal int? RequestedIntervalMs { get; set; }

    /// <summary>The collector can switch memory temperatures and graphics cards (one of 0.3.0 or older doesn't say, and can't).</summary>
    public bool KnowsMemoryAndGraphics => _store.CollectorStatus is { MemoryTemperaturesEnabled: not null, GpuEnabled: not null };

    /// <summary>The memory modules' temperatures. Read over the memory bus (SMBus), which other programs use too.</summary>
    public bool MemoryTemperaturesEnabled
    {
        get => _memoryTemperaturesEnabled;
        set => SetGroup(ref _memoryTemperaturesEnabled, value, new SetConfigRequest(null, null, null, Persist: true, MemoryTemperaturesEnabled: value));
    }

    /// <summary>Graphics cards.</summary>
    public bool GpuEnabled
    {
        get => _gpuEnabled;
        set => SetGroup(ref _gpuEnabled, value, new SetConfigRequest(null, null, null, Persist: true, GpuEnabled: value));
    }

    private void SetGroup(ref bool field, bool value, SetConfigRequest request, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        OnPropertyChanged(name);
        if (!_syncingGroups)
        {
            _ = SendGroupChangeAsync(request);
        }
    }

    private async Task SendGroupChangeAsync(SetConfigRequest request)
    {
        if (_store.CollectorChangesRefused is { } refused)
        {
            // The switches are disabled then; should one change anyway, put it back once its own update is done.
            await Task.Yield();
            OnCollectorStatus(_store.CollectorStatus);
            PollStatus = refused;
            return;
        }

        try
        {
            await _client.SetConfigAsync(request);
            PollStatus = "Saved. The collector reopens the hardware, so the sensor list refreshes in a moment.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
        {
            PollStatus = "Couldn't reach the collector service.";
            OnCollectorStatus(_store.CollectorStatus); // put the switches back
        }
    }

    private void OnCollectorStatus(CollectorStatusMessage? status)
    {
        _syncingGroups = true;
        try
        {
            StorageEnabled = status?.StorageEnabled ?? false;
            NetworkEnabled = status?.NetworkEnabled ?? false;
            ControllersEnabled = status?.ControllersEnabled ?? false;
            MemoryTemperaturesEnabled = status?.MemoryTemperaturesEnabled ?? false;
            GpuEnabled = status?.GpuEnabled ?? false;
        }
        finally
        {
            _syncingGroups = false;
        }

        // The answer has the new interval, or says why not: then with the old one, which the store reports as no change. Any
        // other status is about something else, and none at all is a lost connection, perhaps with the request in it.
        if (RequestedIntervalMs is { } requested
            && (status is null || status.PollIntervalMs == requested || (status.ConfigError ?? status.ChangesRefused) is not null))
        {
            RequestedIntervalMs = null;
            PollIntervalMs = status?.PollIntervalMs ?? _store.PollIntervalMs;
            PollStatus = PollIntervalMs == requested ? PollStatus : status?.ChangesRefused ?? PollStatus;
        }

        if (status?.ConfigError is { } error)
        {
            PollStatus = error;
        }

        OnPropertyChanged(nameof(KnowsSensorGroups));
        OnPropertyChanged(nameof(KnowsMemoryAndGraphics));
        OnPropertyChanged(nameof(CollectorSupportsSettings));
        OnPropertyChanged(nameof(CollectorModeText));
    }

    [RelayCommand]
    private async Task ApplyPollIntervalAsync()
    {
        if (_store.CollectorChangesRefused is { } refused)
        {
            PollStatus = refused;
            await ShowStoredIntervalAsync();
            return;
        }

        var requested = PollIntervalMs;
        try
        {
            RequestedIntervalMs = requested;
            // Persist: the collector saves it to collector.json, so it survives restarts (older collectors ignore the flag).
            await _client.SetConfigAsync(new SetConfigRequest(requested, null, null, Persist: true));
            if (RequestedIntervalMs is null && (PollIntervalMs != requested || _store.CollectorStatus?.ConfigError is not null))
            {
                return; // the answer was faster than this, and it is no
            }

            PollStatus = CollectorSupportsSettings
                ? $"Saved: the collector reads sensors every {requested} ms."
                : $"The collector now reads sensors every {requested} ms until it restarts (update the collector to save it).";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
        {
            RequestedIntervalMs = null;
            PollStatus = "Couldn't reach the collector service.";
            await ShowStoredIntervalAsync();
        }
    }

    /// <summary>The interval was not taken: shows the one in use again, once the list it was picked in is done with its own update.</summary>
    private async Task ShowStoredIntervalAsync()
    {
        await Task.Yield();
        PollIntervalMs = _store.PollIntervalMs;
    }

    [RelayCommand]
    private void BrowseFanControl()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Locate FanControl.exe",
            Filter = "FanControl|FanControl.exe|Programs (*.exe)|*.exe",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() == true)
        {
            _settings.FanControlExePath = dialog.FileName;
            _settings.Save();
            _fans.Refresh();
        }
    }

    [RelayCommand]
    private void OpenLogs()
    {
        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpaceDeck", "logs");
        if (!Directory.Exists(logs))
        {
            PollStatus = "No collector logs yet. They appear once the collector has run.";
            return;
        }

        CollectorServiceStatus.OpenUrl(logs);
    }

    private void ShowFanControlLocation()
    {
        FanControlLocation = _fans.Install is { } install
            ? $"{install.ExePath} ({_fans.Configs.Count} configs)"
            : _fans.Rejected is { } rejected
                ? $"Found but not used automatically: {rejected}. Browse to FanControl.exe to use it anyway."
                : "Not found. Start FanControl, or browse to FanControl.exe.";
    }
}

/// <summary>An accent color choice (null hex = the skin's own).</summary>
public sealed class AccentChoice(string name, string? hex) : ObservableObject
{
    public string Name => name;

    public string? Hex => hex;

    /// <summary>As the skin and look in use show it.</summary>
    public System.Windows.Media.Brush Brush => Appearance.TryParseColor(Hex, out var c)
        ? new System.Windows.Media.SolidColorBrush(SpaceDeck.App.Themes.SkinManager.AccentFor(c))
        : SpaceDeck.App.Themes.SkinManager.SkinAccent;

    internal void Refresh() => OnPropertyChanged(nameof(Brush));
}
