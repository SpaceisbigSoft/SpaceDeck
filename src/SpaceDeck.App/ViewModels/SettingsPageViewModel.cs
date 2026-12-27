using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Search;

namespace SpaceDeck.App.ViewModels;

/// <summary>A group of the Settings page (new look).</summary>
public sealed record SettingsGroup(string Key, string Title);

/// <summary>
/// Settings of the new look: the classic Settings, Diagnostics and About pages in one, in groups, with a search. The
/// settings themselves are those pages' view models; here is only what the new page adds.
/// </summary>
public sealed partial class SettingsPageViewModel : ObservableObject, IPageWithParts
{
    private const string ReplayReason = "Not available in a replay window.";

    private readonly SensorStore _store;
    private string? _wantedRow;

    private SettingsGroup _selectedGroup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    [NotifyPropertyChangedFor(nameof(Results))]
    [NotifyPropertyChangedFor(nameof(HasNoResults))]
    [NotifyPropertyChangedFor(nameof(NoResultsText))]
    private string _searchText = "";

    public SettingsPageViewModel(SettingsViewModel settings, DiagnosticsViewModel diagnostics, AboutViewModel about, DashboardViewModel dashboards)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Settings = settings;
        Diagnostics = diagnostics;
        About = about;
        Dashboards = dashboards;
        _store = settings.Store;
        _selectedGroup = Groups[0];
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.PollIntervalMs))
            {
                OnPropertyChanged(nameof(Intervals)); // the value may be one that isn't among the usual steps
                OnPropertyChanged(nameof(Interval));
            }
            else if (e.PropertyName == nameof(SettingsViewModel.KnowsSensorGroups))
            {
                OnPropertyChanged(nameof(ControllersNote));
            }
        };
        _store.PropertyChanged += OnStoreChanged;
        diagnostics.ControllersSwitchWanted += () => Show(SettingsIndex.Troubleshooting, "group-usb");
        diagnostics.GroupSwitchWanted += key => Show(SettingsIndex.Troubleshooting, key);
    }

    public SettingsViewModel Settings { get; }

    public DiagnosticsViewModel Diagnostics { get; }

    public AboutViewModel About { get; }

    /// <summary>For "Restore my old layout…".</summary>
    public DashboardViewModel Dashboards { get; }

    public IReadOnlyList<SettingsGroup> Groups { get; } = [.. SettingsIndex.Groups.Select(g => new SettingsGroup(g.Key, g.Title))];

    public SettingsGroup SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            // A list that is taken down (the look was changed) lets go of its choice: the page keeps it.
            if (value is not null && SetProperty(ref _selectedGroup, value))
            {
                OnPropertyChanged(nameof(OpenPart));
                OnPropertyChanged(nameof(ApplyText));
            }
        }
    }

    /// <summary>When a change counts, above the open group. A shortcut is typed letter by letter, so it can't be at once.</summary>
    public string ApplyText => SelectedGroup.Key == SettingsIndex.Shortcuts ? "A shortcut applies with Enter or Apply, or when you leave its box." : "Changes apply at once.";

    // ── Going to a setting ────────────────────────────────────────────

    /// <summary>A setting should be brought into sight (<see cref="TakeWantedRow"/>).</summary>
    public event Action? RowWanted;

    /// <summary>The search found something that has its own page: open <see cref="SettingEntry.Page"/>, <see cref="SettingEntry.Tab"/>.</summary>
    public event Action<SettingEntry>? ElsewhereRequested;

    public string? OpenPart => SelectedGroup.Key;

    public bool Show(string key) => Show(key, null);

    /// <summary>Opens a group (a key of <see cref="SettingsIndex"/>), at one of its settings if given. False if there is no such group.</summary>
    public bool Show(string group, string? row)
    {
        if (Groups.FirstOrDefault(g => g.Key == group) is not { } wanted)
        {
            return false;
        }

        SearchText = "";
        SelectedGroup = wanted;
        _wantedRow = row;
        if (row is not null)
        {
            RowWanted?.Invoke();
        }

        return true;
    }

    /// <summary>The key of the wanted setting, once per request: also for a view that is only made after it.</summary>
    internal string? TakeWantedRow()
    {
        var row = _wantedRow;
        _wantedRow = null;
        return row;
    }

    // ── Search ────────────────────────────────────────────────────────

    public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

    public IReadOnlyList<SettingEntry> Results => SettingsSearch.Find(SearchText, SettingsIndex.All);

    public bool HasNoResults => IsSearching && Results.Count == 0;

    public string NoResultsText => $"No setting matches “{SearchText.Trim()}”.";

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    [RelayCommand]
    private void OpenResult(SettingEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        if (entry.IsElsewhere)
        {
            SearchText = "";
            ElsewhereRequested?.Invoke(entry);
        }
        else
        {
            Show(entry.Tab!, entry.Key);
        }
    }

    /// <summary>Enter in the search box.</summary>
    [RelayCommand]
    private void OpenFirstResult() => OpenResult(Results.Count > 0 ? Results[0] : null);

    // ── Why something can't be used now (null: it can) ────────────────

    /// <summary>For what a replay window never does.</summary>
    public string? NotInReplay => AppMode.IsReplay ? ReplayReason : null;

    public string? OldLayoutReason => Dashboards.HasOldLayout ? null : NotInReplay ?? "There is no copy from before an update.";

    /// <summary>The sensor groups: the background service must be there, new enough, and take changes from this app.</summary>
    public string? ServiceReason => Settings.CollectorSupportsSettings ? null : IntervalReason
        ?? (_store.CollectorProtocolVersion >= ProtocolInfo.SettingsVersion ? "Waiting for the background service’s settings." : OlderService);

    /// <summary>Memory temperatures and graphics cards: services up to 0.3.0 can't switch these.</summary>
    public string? MemoryAndGraphicsReason => ServiceReason ?? (Settings.KnowsMemoryAndGraphics ? null : OlderService);

    /// <summary>The update interval: older services take it too, until they restart.</summary>
    public string? IntervalReason => _store.ConnectionState != ConnectionState.Connected ? "SpaceDeck’s background service is not connected." : PlainWords.Of(_store.CollectorChangesRefused);

    public string? RestartSensorsReason => Diagnostics.CanRestartSensors ? null : IntervalReason ?? NotInReplay ?? OlderService;

    /// <summary>Beside the switch for USB controllers; without the switch there is nothing to leave off.</summary>
    public string? ControllersNote => Settings.KnowsSensorGroups
        ? "Leave this off while FanControl or its plugins (such as FanControl.LianLi) control a USB device: two programs talking to one controller can disturb each other."
        : null;

    private const string OlderService = "Update SpaceDeck’s background service first.";

    /// <summary>"Runs as a Windows service. Version 0.3.0, 14 devices."</summary>
    public string ServiceText
    {
        get
        {
            if (_store.ConnectionState != ConnectionState.Connected)
            {
                return _store.ConnectionState == ConnectionState.Connecting ? "Connecting…" : "Not connected.";
            }

            var how = _store.CollectorStatus is not { } status ? "Connected."
                : (status.IsService ? "Runs as a Windows service" : "Runs in a terminal, not as a Windows service")
                    + (status.IsElevated ? "." : ", and not as administrator.");
            return $"{how} Version {_store.ServerVersion ?? "unknown"}, {_store.HardwareCount} devices.";
        }
    }

    public string? ServiceSettingsText => _store.CollectorStatus is { } status ? $"Its settings are saved to {status.ConfigPath}." : null;

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.ConnectionState) or nameof(SensorStore.CollectorStatus) or nameof(SensorStore.CollectorProtocolVersion)
            or nameof(SensorStore.ServerVersion) or nameof(SensorStore.HardwareCount) or nameof(SensorStore.SupportsRestartSensors))
        {
            OnPropertyChanged(nameof(ServiceReason));
            OnPropertyChanged(nameof(MemoryAndGraphicsReason));
            OnPropertyChanged(nameof(IntervalReason));
            OnPropertyChanged(nameof(RestartSensorsReason));
            OnPropertyChanged(nameof(ServiceText));
            OnPropertyChanged(nameof(ServiceSettingsText));
        }
    }

    // ── Update interval: a list, applied when picked ──────────────────

    private static readonly IReadOnlyList<Option<int>> UsualIntervals = [.. Enumerable.Range(1, 20).Select(i => IntervalOption(i * 250))];

    /// <summary>A quarter second to five seconds, and the present value if it is another one (set in the service's own file).</summary>
    public IReadOnlyList<Option<int>> Intervals => UsualIntervals.Any(o => o.Value == Settings.PollIntervalMs)
        ? UsualIntervals
        : [.. UsualIntervals.Append(IntervalOption(Settings.PollIntervalMs)).OrderBy(o => o.Value)];

    public Option<int>? Interval
    {
        get => Intervals.FirstOrDefault(o => o.Value == Settings.PollIntervalMs);
        set
        {
            if (value is not null && value.Value != Settings.PollIntervalMs)
            {
                Settings.PollIntervalMs = value.Value;
                Settings.ApplyPollIntervalCommand.Execute(null);
            }
        }
    }

    private static Option<int> IntervalOption(int ms) =>
        new(ms == 1000 ? "Every second" : string.Create(System.Globalization.CultureInfo.CurrentCulture, $"Every {ms / 1000.0:0.###} seconds"), ms);
}
