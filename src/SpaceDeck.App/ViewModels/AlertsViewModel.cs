using System.Collections.ObjectModel;
using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// One sensor's limits on the Alerts page. Limits are shown and typed in the unit the app displays (°F when chosen)
/// and saved in the sensor's base unit. Editing a default rule turns it into the user's own.
/// </summary>
public sealed partial class AlertRuleRow : ObservableObject
{
    private readonly AlertsViewModel _owner;
    private readonly bool _fahrenheit;
    private bool _loading;

    /// <summary>The rule as it was last shown or saved: what a switch goes by while a box holds no number.</summary>
    private AlertRule _saved = new();

    [ObservableProperty]
    private bool _enabled;

    [ObservableProperty]
    private string _warningAbove = "";

    [ObservableProperty]
    private string _criticalAbove = "";

    [ObservableProperty]
    private string _warningBelow = "";

    [ObservableProperty]
    private string _criticalBelow = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Source), nameof(CanReset))]
    private bool _isCustom;

    /// <summary>Why the last change wasn't saved, or null (new look: under the row itself).</summary>
    [ObservableProperty]
    private string? _error;

    /// <summary>"No value. Not found: GPU Power.": a calculated sensor that has none, so its limits do nothing; else null.</summary>
    [ObservableProperty]
    private string? _blocked;

    /// <summary>Another sensor can take the place of the one that isn't found.</summary>
    [ObservableProperty]
    private bool _canReplaceInput;

    /// <summary>After readings came, or the list of sensors.</summary>
    internal void FindBlocked(SensorStore store)
    {
        var blocked = Enabled && HasLimits ? BlockedSensors.Of(store, Sensor.Id) : null;
        Blocked = blocked?.Reason;
        CanReplaceInput = blocked is { NotFound.Count: > 0 };
    }

    [RelayCommand]
    private void ReplaceInput() => _owner.ReplaceInput(Sensor);

    public AlertRuleRow(AlertsViewModel owner, SensorItem sensor, AlertRule rule, bool isCustom, bool hasDefault, bool fahrenheit)
    {
        _owner = owner;
        Sensor = sensor;
        HasDefault = hasDefault;
        _fahrenheit = fahrenheit && sensor.Kind == SensorKind.Temperature;
        Load(rule, isCustom);
    }

    /// <summary>Shows a rule without saving it.</summary>
    internal void Load(AlertRule rule, bool isCustom)
    {
        _loading = true;
        Error = null;
        _saved = rule;
        IsCustom = isCustom;
        Enabled = rule.Enabled;
        WarningAbove = Show(rule.WarningAbove);
        CriticalAbove = Show(rule.CriticalAbove);
        WarningBelow = Show(rule.WarningBelow);
        CriticalBelow = Show(rule.CriticalBelow);
        _loading = false;
    }

    public SensorItem Sensor { get; }

    public bool HasDefault { get; }

    /// <summary>"Default" (built in), "Changed" (built-in default edited) or "Custom" (added by the user).</summary>
    public string Source => !IsCustom ? "Default" : HasDefault ? "Changed" : "Custom";

    /// <summary>Reset puts the default back; for a sensor without a default it removes the rule.</summary>
    public string ResetText => HasDefault ? "Reset" : "Remove";

    public bool CanReset => IsCustom;

    internal bool HasLimits => $"{WarningAbove}{CriticalAbove}{WarningBelow}{CriticalBelow}".Trim().Length > 0;

    public string Unit
    {
        get
        {
            var text = UnitFormatter.Format(Sensor.Kind, 0f, _fahrenheit ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius);
            var space = text.IndexOf(' ', StringComparison.Ordinal);
            return space < 0 ? "" : text[(space + 1)..];
        }
    }

    partial void OnEnabledChanged(bool value)
    {
        if (_loading || Commit())
        {
            return;
        }

        if (value)
        {
            // Not saved, so it stays off, and the switch must not say otherwise.
            _loading = true;
            Enabled = false;
            _loading = false;

            // Again once the switch has finished telling: it may not listen while it does.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() => OnPropertyChanged(nameof(Enabled)));
            return;
        }

        // Switching off always works: with the limits that were valid last.
        var off = _saved.Clone();
        off.Enabled = false;
        Save(off);
        _owner.SetError(this, $"{Sensor.ListName}: the alert is off. Limits must be numbers (or blank for none), so the last valid ones are kept.");
    }

    partial void OnWarningAboveChanged(string value) => Commit();

    partial void OnCriticalAboveChanged(string value) => Commit();

    partial void OnWarningBelowChanged(string value) => Commit();

    partial void OnCriticalBelowChanged(string value) => Commit();

    /// <summary>Saves what the row shows; false when it can't be saved (the row then says why).</summary>
    private bool Commit()
    {
        if (_loading)
        {
            return true;
        }

        if (!TryParse(WarningAbove, _saved.WarningAbove, out var wa) || !TryParse(CriticalAbove, _saved.CriticalAbove, out var ca)
            || !TryParse(WarningBelow, _saved.WarningBelow, out var wb) || !TryParse(CriticalBelow, _saved.CriticalBelow, out var cb))
        {
            _owner.SetError(this, $"{Sensor.ListName}: limits must be numbers (or blank for none). Not saved.");
            return false;
        }

        // A rule that is off never fires, so it may keep inverted limits (e.g. saved by an older version): the user
        // must always be able to switch an alert off.
        if (Enabled
            && ((wa is { } warnAbove && ca is { } critAbove && critAbove < warnAbove)
                || (wb is { } warnBelow && cb is { } critBelow && critBelow > warnBelow)))
        {
            _owner.SetError(this, Themes.LookWords.Pick(
                $"{Sensor.ListName}: the critical limit must be past the warning one (higher for ≥, lower for ≤). Not saved.",
                $"{Sensor.ListName}: “Critical from” can’t be lower than “Warns at”, and “Critical at or below” can’t be higher than “Warns at or below”. Not saved."));
            return false;
        }

        _owner.SetError(this, null);
        Save(new AlertRule
        {
            SensorId = Sensor.Id,
            Enabled = Enabled,
            WarningAbove = wa,
            CriticalAbove = ca,
            WarningBelow = wb,
            CriticalBelow = cb,
        });
        return true;
    }

    private void Save(AlertRule rule)
    {
        _saved = rule;
        _owner.Save(rule);
        IsCustom = true;
    }

    [RelayCommand]
    private void Reset() => _owner.Reset(this);

    private string Show(double? value) => LimitText.Show(value, _fahrenheit, CultureInfo.CurrentCulture);

    private bool TryParse(string text, double? saved, out double? value) =>
        LimitText.TryRead(text, saved, _fahrenheit, CultureInfo.CurrentCulture, out value);
}

/// <summary>The user's limits for a sensor that isn't there now: kept for its return, and shown so that they can be removed.</summary>
/// <param name="IsSwitchedOff">Reading its kind of device is switched off: nothing to replace, and removed limits wouldn't be there when it is on again.</param>
public sealed record MissingRule(string SensorId, string Name, string Detail, bool IsSwitchedOff = false)
{
    public bool CanChange => !IsSwitchedOff;
}

/// <summary>The Alerts page: notification settings, what's wrong right now, per-sensor limits and the history.</summary>
public sealed partial class AlertsViewModel : ObservableObject
{
    private const int DefaultRepeatMinutes = 15;

    private readonly AlertService _alerts;
    private readonly SensorStore _store;
    private readonly AppSettings _settings;
    private readonly DialogService? _dialogs;
    private readonly SensorLinker? _linker;
    private bool _saving;
    private bool _logWasCleared;
    private readonly Dictionary<AlertRuleRow, string> _errors = new();

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private string _searchText = "";

    public AlertsViewModel(AlertService alerts, SensorStore store, AppSettings settings, NtfyService phone, StatusLineService status,
        DialogService? dialogs = null, SensorLinker? linker = null)
    {
        _dialogs = dialogs;
        _linker = linker;
        Status = status;
        status.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StatusLineService.Line))
            {
                OnPropertyChanged(nameof(NothingActiveText));
            }
        };
        ArgumentNullException.ThrowIfNull(phone);
        Phone = phone;
        phone.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NtfyService.IsEnabled))
            {
                OnPropertyChanged(nameof(NotifiesAnywhere));
            }
        };
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(store);
        _alerts = alerts;
        _store = store;
        _settings = settings;
        store.CatalogApplied += RebuildRows;
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SensorStore.TemperatureUnit))
            {
                RebuildRows();
            }
            else if (e.PropertyName == nameof(SensorStore.IsSettling))
            {
                FindMissingRules(); // "Waiting" becomes "Not found"
                FindBlocked();
                OnPropertyChanged(nameof(NothingRightNowText));
            }
            else if (e.PropertyName == nameof(SensorStore.CollectorStatus))
            {
                FindMissingRules(); // or "Switched off"
                FindBlocked();
                OnPropertyChanged(nameof(NothingRightNowText));
            }
            else if (e.PropertyName is nameof(SensorStore.IsStale) or nameof(SensorStore.StaleText) or nameof(SensorStore.LastUpdate) or nameof(SensorStore.SourceStatuses))
            {
                FindBlocked();
                OnPropertyChanged(nameof(NothingRightNowText));
            }
        };
        alerts.RulesChanged += () =>
        {
            if (!_saving)
            {
                RebuildRows();
            }
        };
        ShownRows = new ListCollectionView(Rows) { Filter = row => SensorsViewModel.MatchesSearch(((AlertRuleRow)row).Sensor, SearchText) };
        Appearance.Changed += ShowQuietTimes; // 12- or 24-hour clock
        Themes.SkinManager.NewLookChanged += (_, _) =>
        {
            ShowQuietTimes();
            OnPropertyChanged(nameof(LimitsHint));
        };
        RebuildRows();
    }

    public AlertService Alerts => _alerts;

    /// <summary>"Active now" of the new look, worded and ordered (<see cref="StatusLineService.Alerts"/>).</summary>
    public StatusLineService Status { get; }

    /// <summary>"Active now" without a row. While readings are waited for nothing was checked, so nothing is said to be fine.</summary>
    public string NothingActiveText => Status.Line.Severity == StatusSeverity.Waiting ? "Waiting for readings." : NothingRightNowText;

    /// <summary>The classic page's "Right now" without a row: what keeps limits from warning, or that all is well. From the store: the status line rests in that look.</summary>
    public string NothingRightNowText => _store.IsStale ? $"{_store.StaleText ?? "No data"}."
        : _store.LastUpdate is null ? "Waiting for readings."
        : AppNotices.SourceProblem(_store.SourceStatuses, _store.Hardware) is { Status: SourceStatus.Error, Message: { Length: > 0 } problem } ? problem // as in the bar above
        : Rows.FirstOrDefault(r => r.Blocked is not null) is { } row ? $"{row.Sensor.Name}: {row.Blocked} Its limits don’t work."
        : LimitsWithoutSensor() ?? (SwapNotice is null ? WarningTexts.Nothing : "No alerts right now.");

    /// <summary>
    /// The classic page's line about a swapped card, with "Check…" (<see cref="AppNotices.ForSwapped"/>); null = none. The notice bar
    /// can be taken for weeks by a problem with a button of its own.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NothingRightNowText))]
    private string? _swapNotice;

    public static StatusAction CheckSwapAction { get; } = new(StatusActionKind.CheckSwap, "Check…");

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(NothingRightNowText))
        {
            OnPropertyChanged(nameof(NothingActiveText));
        }
    }

    /// <summary>
    /// Limits that are on and can't warn, as their sensor isn't there or is switched off (a memory stick's stays in the list then).
    /// Not from <see cref="MissingRules"/>: the search shortens that. A replay may be of another PC, which has other sensors.
    /// </summary>
    internal string? LimitsWithoutSensor()
    {
        if (AppMode.IsReplay)
        {
            return null;
        }

        var missing = new List<(string Name, bool IsSwitchedOff)>();
        foreach (var id in _settings.AlertRules.Where(r => r is { Enabled: true, HasLimits: true }).Select(r => r.SensorId))
        {
            if (_store.SensorsById.TryGetValue(id, out var sensor))
            {
                if (!RealReading.Is(sensor.Value) && _store.IsSwitchedOff(sensor.HardwareKind, sensor.Kind))
                {
                    missing.Add((sensor.Name, true));
                }
            }
            else if (!CalculatedSensor.IsCalculated(id)) // a deleted one: older versions left its limits behind
            {
                missing.Add((NameOfMissing(id), SwitchedOff(id) is not null));
            }
        }

        return _store.IsSettling && missing.Exists(m => !m.IsSwitchedOff) ? "Waiting for readings." : WarningTexts.LimitsWithoutSensor(missing);
    }

    private string NameOfMissing(string sensorId) =>
        _store.Customizations.Get(sensorId)?.Name ?? _store.Customizations.Known(sensorId)?.Name ?? sensorId;

    /// <summary>The switch that keeps a sensor that isn't there from being read, or null.</summary>
    private SwitchedOffGroup? SwitchedOff(string sensorId) => _store.SwitchFor(ReadingState.KindOfId(sensorId));

    /// <summary>No sensor list yet: there is nothing to set limits for (new look).</summary>
    public bool WaitsForSensors => _store.Sensors.Count == 0;

    /// <summary>A row's button that leads to another page ("Show graph"); the main window's view model does it.</summary>
    public event Action<StatusAction>? ActionRequested;

    /// <summary>"Set up…" beside the phone switch: the topic, the server and a test are on the phone's own page.</summary>
    public event Action? PhoneSetupRequested;

    [RelayCommand]
    private void SetUpPhone() => PhoneSetupRequested?.Invoke();

    [RelayCommand]
    private void RunAction(StatusAction? action)
    {
        if (action is { Kind: StatusActionKind.Silence, SensorId: { } id })
        {
            _alerts.Silence(id);
        }
        else if (action is not null)
        {
            ActionRequested?.Invoke(action);
        }
    }

    public ObservableCollection<MissingRule> MissingRules { get; } = [];

    [RelayCommand]
    private void RemoveMissing(MissingRule? rule)
    {
        if (rule is not null)
        {
            _alerts.ResetRule(rule.SensorId);
        }
    }

    /// <summary>Everything that used the missing sensor takes another one, as "Replace sensor…" on a tile does it.</summary>
    [RelayCommand]
    private void ReplaceMissing(MissingRule? rule)
    {
        if (rule is not null && _linker is not null && _dialogs?.PickReplacement(rule.SensorId) is { } id
            && _store.SensorsById.TryGetValue(id, out var sensor) && !_store.SensorsById.ContainsKey(rule.SensorId))
        {
            _linker.Relink(rule.SensorId, sensor);
        }
    }

    /// <summary>The search found no sensor at all, with or without limits.</summary>
    [ObservableProperty]
    private EmptyList? _noMatches;

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    /// <summary>Phone alerts: whether they are on and how the last one went.</summary>
    public NtfyService Phone { get; }

    /// <summary>Windows or phone notifications are on (the choices below apply to both).</summary>
    public bool NotifiesAnywhere => NotificationsEnabled || Phone.IsEnabled;

    public bool RepeatCritical
    {
        get => _settings.AlertRepeatMinutes > 0;
        set => SetRepeat(value ? DefaultRepeatMinutes : 0);
    }

    public string RepeatMinutes
    {
        get => (RepeatCritical ? _settings.AlertRepeatMinutes : DefaultRepeatMinutes).ToString(CultureInfo.CurrentCulture);
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out var minutes) && minutes is >= 1 and <= 1440)
            {
                SetRepeat(minutes);
            }
            else
            {
                OnPropertyChanged(); // show the saved number again
            }
        }
    }

    private void SetRepeat(int minutes)
    {
        _settings.AlertRepeatMinutes = minutes;
        _settings.Save();
        OnPropertyChanged(nameof(RepeatCritical));
        OnPropertyChanged(nameof(RepeatMinutes));
    }

    /// <summary>The same switches as on the Fan profiles page.</summary>
    public bool WarningSound
    {
        get => _settings.Automation.Alerts.WarningSound;
        set
        {
            _settings.Automation.Alerts.WarningSound = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool CriticalSound
    {
        get => _settings.Automation.Alerts.CriticalSound;
        set
        {
            _settings.Automation.Alerts.CriticalSound = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Called each time the page is shown: they may have been changed on the other page.</summary>
    internal void RefreshSounds()
    {
        OnPropertyChanged(nameof(WarningSound));
        OnPropertyChanged(nameof(CriticalSound));
    }

    /// <summary>The log without an entry. After "Clear log" there may well have been alerts.</summary>
    public string EmptyLogText => _logWasCleared ? "No alerts since the log was cleared." : "No alerts since SpaceDeck started.";

    public ObservableCollection<AlertRuleRow> Rows { get; } = [];

    /// <summary>The rows matching the search (new look; the classic page shows them all and searches only for others).</summary>
    public ICollectionView ShownRows { get; }

    /// <summary>Sensors matching the search that don't have a rule yet.</summary>
    public ObservableCollection<SensorItem> Candidates { get; } = [];

    public bool NotificationsEnabled
    {
        get => _settings.AlertsEnabled;
        set
        {
            _settings.AlertsEnabled = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(NotifiesAnywhere));
        }
    }

    public bool NotifyWarnings
    {
        get => _settings.AlertNotifyWarnings;
        set
        {
            _settings.AlertNotifyWarnings = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool NotifyCleared
    {
        get => _settings.AlertNotifyCleared;
        set
        {
            _settings.AlertNotifyCleared = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool QuietHoursEnabled
    {
        get => _settings.QuietHoursEnabled;
        set
        {
            _settings.QuietHoursEnabled = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public string QuietFrom
    {
        get => Appearance.TimeOfDay(_settings.QuietFrom);
        set => SetQuietTime(value, v => _settings.QuietFrom = v);
    }

    public string QuietTo
    {
        get => Appearance.TimeOfDay(_settings.QuietTo);
        set => SetQuietTime(value, v => _settings.QuietTo = v);
    }

    public bool QuietAllowCritical
    {
        get => _settings.QuietAllowCritical;
        set
        {
            _settings.QuietAllowCritical = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    private void ShowQuietTimes()
    {
        OnPropertyChanged(nameof(QuietFrom));
        OnPropertyChanged(nameof(QuietTo));
    }

    /// <summary>Saves a time as "HH:mm", however it was typed; anything else shows an error and isn't saved.</summary>
    private void SetQuietTime(string value, Action<string> apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (SpaceDeck.Core.Automation.TimeWindow.TryParse(value, out var time))
        {
            apply(SpaceDeck.Core.Automation.TimeWindow.Saved(time));
            _settings.Save();
            QuietError = null;
        }
        else
        {
            QuietError = Themes.LookWords.Pick("Use 24-hour times like 22:30.", "Use times like 22:30 or 10:30 PM.");
        }

        OnPropertyChanged(name);
    }

    [ObservableProperty]
    private string? _quietError;

    public string LimitsHint => Themes.LookWords.Of(_store.TemperatureUnit == TemperatureUnit.Fahrenheit
        ? "Limits are in the sensor's unit (temperatures in °F). Blank = no limit."
        : "Limits are in the sensor's unit. Blank = no limit.");

    /// <summary>Tracks errors per row, so fixing one row doesn't hide another row's problem.</summary>
    internal void SetError(AlertRuleRow row, string? message)
    {
        row.Error = message;
        if (message is null)
        {
            _errors.Remove(row);
        }
        else
        {
            _errors[row] = message;
        }

        Error = _errors.Count == 0 ? null : string.Join(Environment.NewLine, _errors.Values);
    }

    internal void Save(AlertRule rule)
    {
        // The row already shows what was typed; don't rebuild the list under the user's cursor.
        _saving = true;
        try
        {
            _alerts.SetCustomRule(rule);
        }
        finally
        {
            _saving = false;
        }
    }

    internal void Reset(AlertRuleRow row)
    {
        _alerts.ResetRule(row.Sensor.Id);
        row.Load(AlertService.DefaultRuleFor(row.Sensor) ?? new AlertRule { SensorId = row.Sensor.Id }, isCustom: false); // one in a dialog stays open
        RebuildRows();
    }

    /// <summary>One sensor's limits for a dialog, also for a sensor without any. Give it back with <see cref="CloseRow"/>.</summary>
    internal AlertRuleRow OpenRow(SensorItem sensor)
    {
        var custom = _alerts.CustomRuleFor(sensor.Id);
        var fallback = AlertService.DefaultRuleFor(sensor);
        return new(this, sensor, custom ?? fallback ?? new AlertRule { SensorId = sensor.Id }, custom is not null, fallback is not null,
            _store.TemperatureUnit == TemperatureUnit.Fahrenheit);
    }

    internal void CloseRow(AlertRuleRow row)
    {
        if (row is { IsCustom: true, HasDefault: false, HasLimits: false })
        {
            _alerts.ResetRule(row.Sensor.Id); // every limit was taken out again: no empty rule in the list
        }

        RebuildRows();
    }

    partial void OnSearchTextChanged(string value)
    {
        ShownRows.Refresh();
        FindMissingRules();
        RefreshCandidates();
    }

    [RelayCommand]
    private void Add(SensorItem? sensor)
    {
        if (sensor is null)
        {
            return;
        }

        _alerts.SetCustomRule(new AlertRule { SensorId = sensor.Id });
        if (!Themes.SkinManager.NewLook)
        {
            SearchText = ""; // in the new look the search stays: it shows the new row
        }
    }

    [RelayCommand]
    private void SendTest() => _alerts.SendTestNotification();

    [RelayCommand]
    private void Silence(ActiveAlert? alert)
    {
        if (alert is not null)
        {
            _alerts.Silence(alert.Sensor.Id);
        }
    }

    [RelayCommand]
    private void ClearLog()
    {
        _logWasCleared = true;
        _alerts.ClearLog();
        OnPropertyChanged(nameof(EmptyLogText));
    }

    [RelayCommand]
    private void OpenLogFile()
    {
        var path = AlertService.LogFilePath;
        try
        {
            if (File.Exists(path))
            {
                // Full path: a bare "explorer.exe" is looked up through the search path (current directory included).
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                Process.Start(new ProcessStartInfo(explorer, $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose();
            }
            else
            {
                Directory.CreateDirectory(AppSettings.Directory);
                Process.Start(new ProcessStartInfo(AppSettings.Directory) { UseShellExecute = true })?.Dispose();
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            // Nothing useful to do; the history is also shown on the page.
        }
    }

    private void RebuildRows()
    {
        _errors.Clear();
        Error = null;
        Rows.Clear();
        var fahrenheit = _store.TemperatureUnit == TemperatureUnit.Fahrenheit;
        foreach (var sensor in _store.Sensors)
        {
            var custom = _alerts.CustomRuleFor(sensor.Id);
            var fallback = AlertService.DefaultRuleFor(sensor);
            if ((custom ?? fallback) is { } rule)
            {
                Rows.Add(new AlertRuleRow(this, sensor, rule, custom is not null, fallback is not null, fahrenheit));
            }
        }

        FindBlocked();
        OnPropertyChanged(nameof(LimitsHint));
        OnPropertyChanged(nameof(WaitsForSensors));
        FindMissingRules();
        RefreshCandidates();
        OnPropertyChanged(nameof(NothingRightNowText));
    }

    private void FindBlocked()
    {
        foreach (var row in Rows.Where(r => CalculatedSensor.IsCalculated(r.Sensor.Id)))
        {
            row.FindBlocked(_store);
        }
    }

    internal void ReplaceInput(SensorItem sensor)
    {
        if (_store.CalculatedSensors.FirstOrDefault(c => c.SensorId == sensor.Id) is { } calculated)
        {
            _dialogs?.EditCalculatedSensor(calculated);
        }
    }

    private void FindMissingRules()
    {
        MissingRules.Clear();
        if (_store.Sensors.Count == 0)
        {
            return; // no list yet: nothing can be called missing
        }

        foreach (var rule in _settings.AlertRules.Where(r => !_store.SensorsById.ContainsKey(r.SensorId)))
        {
            var known = _store.Customizations.Known(rule.SensorId);
            var off = SwitchedOff(rule.SensorId);
            var state = off is not null ? "Switched off"
                : (_store.IsSettling ? ReadingState.WaitingFor(ReadingState.KindOfId(rule.SensorId)) : ReadingState.NotFound(null)).Text;
            var missing = new MissingRule(rule.SensorId, NameOfMissing(rule.SensorId),
                (known is null ? state : $"{state} · {known.Hardware}")
                + (off is null ? "" : $". These limits work again when {off.Name} are switched on."),
                off is not null);
            if (SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
                    missing.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || missing.Detail.Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                MissingRules.Add(missing);
            }
        }
    }

    private void RefreshCandidates()
    {
        Candidates.Clear();
        NoMatches = null;
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return;
        }

        var taken = Rows.Select(r => r.Sensor.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var sensor in _store.Sensors
                     .Where(s => !taken.Contains(s.Id))
                     .Where(s => !s.IsHidden)
                     .Where(s => SensorsViewModel.MatchesSearch(s, SearchText))
                     .Take(12))
        {
            Candidates.Add(sensor);
        }

        if (!WaitsForSensors && Candidates.Count == 0 && ShownRows.IsEmpty && MissingRules.Count == 0)
        {
            NoMatches = SensorWords.Empty("sensor", SearchText, isFiltered: false);
        }
    }
}
