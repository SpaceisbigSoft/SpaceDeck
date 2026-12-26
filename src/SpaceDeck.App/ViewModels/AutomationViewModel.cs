using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>One rule in the Automation list.</summary>
public sealed partial class AutomationRuleRow : ObservableObject
{
    private readonly Action _save;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private string _summary = "";

    /// <summary>False for the first rule, and the other one for the last: nothing would happen.</summary>
    [ObservableProperty]
    private bool _canMoveUp;

    [ObservableProperty]
    private bool _canMoveDown;

    /// <summary>What a missing sensor does to the rule; null while there is nothing to say.</summary>
    [ObservableProperty]
    private string? _problem;

    /// <summary>The sensor isn't there at all: another one can take its place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReplace))]
    private bool _isSensorGone;

    /// <summary>The rule goes by a calculated sensor, and one of that sensor's inputs isn't there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReplace))]
    private bool _isInputGone;

    /// <summary>The sensor isn't there because reading its kind of device is switched off: nothing has to take its place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReplace))]
    private bool _isSensorSwitchedOff;

    public bool CanReplace => (IsSensorGone && !IsSensorSwitchedOff) || IsInputGone;

    public AutomationRuleRow(AutomationRule rule, SensorStore store, Action save)
    {
        Rule = rule;
        _save = save;
        Refresh(store);
    }

    public AutomationRule Rule { get; }

    public string Title => AutomationEngine.DisplayName(Rule);

    public string Profile => Rule.Profile;

    public bool Enabled
    {
        get => Rule.Enabled;
        set
        {
            if (Rule.Enabled != value)
            {
                Rule.Enabled = value;
                OnPropertyChanged();
                _save();
            }
        }
    }

    public void Refresh(SensorStore store)
    {
        Summary = Describe(Rule, store) + (Rule.Record ? " · records a session" : "");
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Profile));
    }

    /// <summary>After every check of the rules.</summary>
    public void Update(bool isActive, bool isWithoutReading, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        IsActive = isActive;

        // Not before the first list of sensors came.
        IsSensorGone = Rule is { IsSensorRule: true, SensorId: { } id } && store.SensorsById.Count > 0 && !store.SensorsById.ContainsKey(id);
        IsSensorSwitchedOff = IsSensorGone && store.IsSwitchedOff(ReadingState.KindOfId(Rule.SensorId!));
        var what = IsSensorSwitchedOff ? "Its sensor is switched off" : "Its sensor gives no reading";
        var blocked = Rule.IsSensorRule ? BlockedSensors.Of(store, Rule.SensorId) : null;
        IsInputGone = blocked is { NotFound.Count: > 0 };
        Problem = !Rule.Enabled || !(isWithoutReading || IsSensorGone || blocked is not null) ? null
            : (!isActive ? $"{what}, so the rule can’t turn on."
            : AutomationEngine.IsCoolingRule(Rule.Trigger, store.KindOf(Rule.SensorId ?? "")) ? $"{what}. The rule stays on, so the cooling doesn’t drop."
            : $"{what}, so the rule is about to turn off.")
            + (blocked is null ? "" : $" {blocked.Name}: {blocked.Reason}");
    }

    /// <summary>"When eldenring is running", "When CPU Package ≥ 80.0 °C for 10 s", "Every day 22:00–07:00".</summary>
    public static string Describe(AutomationRule rule, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(store);
        switch (rule.Trigger)
        {
            case TriggerKind.Process:
                return rule.Processes.Count == 0 ? "No programs chosen" : $"While {string.Join(" or ", rule.Processes)} is running";
            case TriggerKind.TimeOfDay:
                return $"Every day {Appearance.Unbroken(Appearance.TimeOfDay(rule.From ?? ""))}–{Appearance.Unbroken(Appearance.TimeOfDay(rule.To ?? ""))}";
            default:
                var sign = rule.Trigger == TriggerKind.SensorAbove ? "≥" : "≤";
                if (rule.SensorId is null || !store.SensorsById.TryGetValue(rule.SensorId, out var sensor))
                {
                    // Its name and unit as they were when it was last there.
                    var known = rule.SensorId is { } id ? store.Customizations.Known(id) : null;
                    var name = known is null ? "a missing sensor" : $"{known.Name} ({(store.IsSwitchedOff(ReadingState.KindOfId(rule.SensorId!)) ? "switched off" : "missing")}, {known.Hardware})";
                    var value = rule.SensorId is { } missing && store.KindOf(missing) is { } kind
                        ? UnitFormatter.Format(kind, (float)rule.Threshold, store.TemperatureUnit)
                        : rule.Threshold.ToString("0.##", CultureInfo.CurrentCulture);
                    return $"When {name} {sign} {value}";
                }

                var threshold = UnitFormatter.Format(sensor.Kind, (float)rule.Threshold, store.TemperatureUnit);
                return $"When {sensor.ListName} {sign} {threshold} for {rule.ForSeconds} s";
        }
    }
}

/// <summary>The Automation page: automatic fan profiles, alert actions, and the current state.</summary>
public sealed partial class AutomationViewModel : ObservableObject
{
    public const string KeepPrevious = "Go back to the previous profile";
    public const string DontSwitch = "Don't switch";
    public const string SameAsWarning = "Same as warning";

    private readonly AutomationService _automation;
    private readonly FanProfileService _fans;
    private readonly SensorStore _store;
    private readonly DialogService _dialogs;
    private readonly SensorLinker? _linker;
    private bool _loading;

    [ObservableProperty]
    private string? _defaultChoice;

    [ObservableProperty]
    private string? _warningChoice;

    [ObservableProperty]
    private string? _criticalChoice;

    [ObservableProperty]
    private string? _message;

    public AutomationViewModel(AutomationService automation, FanProfileService fans, SensorStore store, DialogService dialogs, SensorLinker? linker = null)
    {
        ArgumentNullException.ThrowIfNull(automation);
        ArgumentNullException.ThrowIfNull(store);
        _automation = automation;
        _fans = fans;
        _store = store;
        _dialogs = dialogs;
        _linker = linker;
        if (linker is not null)
        {
            linker.Relinked += _ => RefreshSummaries();
        }

        automation.Evaluated += UpdateActive;
        store.CatalogApplied += RefreshSummaries;
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStore.TemperatureUnit) or nameof(SensorStore.SwitchedOff))
            {
                RefreshSummaries();
            }
        };
        Appearance.Changed += RefreshSummaries; // 12- or 24-hour clock
        Themes.SkinManager.NewLookChanged += (_, _) => RefreshSummaries();
        LoadProfiles();
        RebuildRows();
    }

    public AutomationService Automation => _automation;

    private AutomationSettings Settings => _automation.Settings;

    public ObservableCollection<AutomationRuleRow> Rules { get; } = [];

    public bool HasNoRules => Rules.Count == 0;

    /// <summary>"Go back to the previous profile" + FanControl configs.</summary>
    public ObservableCollection<string> DefaultChoices { get; } = [];

    /// <summary>"Don't switch" + FanControl configs.</summary>
    public ObservableCollection<string> AlertChoices { get; } = [];

    /// <summary>"Same as warning" + FanControl configs (a critical alert falls back to the warning profile).</summary>
    public ObservableCollection<string> CriticalChoices { get; } = [];

    public bool Enabled
    {
        get => Settings.Enabled;
        set => Set(Settings.Enabled, value, v => Settings.Enabled = v);
    }

    public int CooldownSeconds
    {
        get => Settings.CooldownSeconds;
        set => Set(Settings.CooldownSeconds, Math.Clamp(value, 0, 3600), v => Settings.CooldownSeconds = v);
    }

    public int HoldMinutes
    {
        get => Settings.HoldMinutes;
        set => Set(Settings.HoldMinutes, Math.Clamp(value, 0, 24 * 60), v => Settings.HoldMinutes = v);
    }

    public bool WarningSound
    {
        get => Settings.Alerts.WarningSound;
        set => Set(Settings.Alerts.WarningSound, value, v => Settings.Alerts.WarningSound = v);
    }

    public bool CriticalSound
    {
        get => Settings.Alerts.CriticalSound;
        set => Set(Settings.Alerts.CriticalSound, value, v => Settings.Alerts.CriticalSound = v);
    }

    public bool RevertOnClear
    {
        get => Settings.Alerts.RevertOnClear;
        set => Set(Settings.Alerts.RevertOnClear, value, v => Settings.Alerts.RevertOnClear = v);
    }

    public bool FanControlMissing => _fans.Install is null;

    /// <summary>Re-reads FanControl's configs (called each time the Automation page is shown).</summary>
    public void LoadProfiles()
    {
        _loading = true;
        try
        {
            _fans.Refresh();
            var names = _fans.Configs.Select(c => c.Name).ToList();
            Fill(DefaultChoices, KeepPrevious, names, Settings.DefaultProfile);
            Fill(AlertChoices, DontSwitch, names, Settings.Alerts.WarningProfile);
            Fill(CriticalChoices, SameAsWarning, names, Settings.Alerts.CriticalProfile);
            DefaultChoice = WarningChoice = CriticalChoice = null; // so the combos re-select after the lists were refilled
            DefaultChoice = Pick(DefaultChoices, Settings.DefaultProfile);
            WarningChoice = Pick(AlertChoices, Settings.Alerts.WarningProfile);
            CriticalChoice = Pick(CriticalChoices, Settings.Alerts.CriticalProfile);
            OnPropertyChanged(nameof(FanControlMissing));
            OnPropertyChanged(nameof(WarningSound)); // the Alerts page has these two as well
            OnPropertyChanged(nameof(CriticalSound));
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnDefaultChoiceChanged(string? value) => SaveChoice(value, KeepPrevious, v => Settings.DefaultProfile = v);

    partial void OnWarningChoiceChanged(string? value) => SaveChoice(value, DontSwitch, v => Settings.Alerts.WarningProfile = v);

    partial void OnCriticalChoiceChanged(string? value) => SaveChoice(value, SameAsWarning, v => Settings.Alerts.CriticalProfile = v);

    /// <summary>The list's own entry for a saved name (any case), or the "none" entry.</summary>
    private static string Pick(ObservableCollection<string> list, string? saved) =>
        (saved is null ? null : list.Skip(1).FirstOrDefault(n => n.Equals(saved, StringComparison.OrdinalIgnoreCase))) ?? list[0];

    [RelayCommand]
    private void Resume() => _automation.Resume();

    [RelayCommand]
    private void OpenLog()
    {
        if (!System.IO.File.Exists(AutomationService.LogFilePath))
        {
            Message = "Nothing logged yet.";
            return;
        }

        Message = CollectorServiceStatus.OpenUrl(AutomationService.LogFilePath) ? null : "Couldn't open the log.";
    }

    [RelayCommand]
    private void AddRule()
    {
        if (_dialogs.EditAutomationRule(null) is { } rule)
        {
            Settings.Rules.Add(rule);
            Save();
            RebuildRows();
        }
    }

    [RelayCommand]
    private void EditRule(AutomationRuleRow? row)
    {
        if (row is null || _dialogs.EditAutomationRule(row.Rule) is not { } edited)
        {
            return;
        }

        var before = row.Rule;
        var index = Settings.Rules.IndexOf(before);
        if (index >= 0)
        {
            Settings.Rules[index] = edited;
            if (edited.SensorId is { } id && !edited.HasSameCondition(before))
            {
                _store.Customizations.Claim(id, SensorSettings.KeyOf(edited)); // set for this reading, whatever had its number before
            }

            Save();
            RebuildRows();
        }
    }

    /// <summary>Puts another sensor in the place of one that is gone, here and everywhere else it was used.</summary>
    [RelayCommand]
    private void ReplaceSensor(AutomationRuleRow? row)
    {
        if (row is { IsInputGone: true } && _store.CalculatedSensors.FirstOrDefault(c => c.SensorId == row.Rule.SensorId) is { } calculated)
        {
            _dialogs.EditCalculatedSensor(calculated); // the rule's own sensor is fine
            return;
        }

        if (row?.Rule.SensorId is not { } missing || _linker is null || _dialogs.PickReplacement(missing) is not { } id
            || !_store.SensorsById.TryGetValue(id, out var sensor))
        {
            return;
        }

        if (_store.KindOf(missing) != sensor.Kind)
        {
            Message = $"{sensor.Name} may measure something else, so the rule’s value may not fit it. Edit the rule to choose it with a new value.";
            return;
        }

        Message = null;
        _linker.Relink(missing, sensor);
    }

    [RelayCommand]
    private void DeleteRule(AutomationRuleRow? row)
    {
        if (row is null || !_dialogs.Confirm($"Delete the rule \"{row.Title}\"?"))
        {
            return;
        }

        Settings.Rules.Remove(row.Rule);
        Save();
        RebuildRows();
    }

    [RelayCommand]
    private void MoveUp(AutomationRuleRow? row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(AutomationRuleRow? row) => Move(row, +1);

    private void Move(AutomationRuleRow? row, int delta)
    {
        if (row is null)
        {
            return;
        }

        var index = Settings.Rules.IndexOf(row.Rule);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= Settings.Rules.Count)
        {
            return;
        }

        (Settings.Rules[index], Settings.Rules[target]) = (Settings.Rules[target], Settings.Rules[index]);
        Rules.Move(index, target);
        MarkEnds();
        Save();
    }

    private void MarkEnds()
    {
        for (var i = 0; i < Rules.Count; i++)
        {
            (Rules[i].CanMoveUp, Rules[i].CanMoveDown) = (i > 0, i < Rules.Count - 1);
        }
    }

    private void RebuildRows()
    {
        Rules.Clear();
        foreach (var rule in Settings.Rules)
        {
            Rules.Add(new AutomationRuleRow(rule, _store, Save));
        }

        MarkEnds();
        OnPropertyChanged(nameof(HasNoRules));
        UpdateActive();
    }

    private void RefreshSummaries()
    {
        foreach (var row in Rules)
        {
            row.Refresh(_store);
        }

        UpdateActive(); // whether a sensor is there
    }

    private void UpdateActive()
    {
        foreach (var row in Rules)
        {
            row.Update(_automation.ActiveRules.Contains(row.Rule.Id), _automation.RulesWithoutReading.Contains(row.Rule.Id), _store);
        }
    }

    private void Save() => _automation.SaveSettings();

    private void Set<T>(T current, T value, Action<T> apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
        {
            return;
        }

        apply(value);
        OnPropertyChanged(name);
        Save();
    }

    private void SaveChoice(string? value, string none, Action<string?> apply)
    {
        if (_loading || value is null)
        {
            return;
        }

        apply(value == none ? null : value);
        Save();
    }

    /// <summary>The "none" entry, the configs, and any saved choice FanControl no longer lists (so it isn't lost).</summary>
    private static void Fill(ObservableCollection<string> target, string none, List<string> names, params string?[] keep)
    {
        target.Clear();
        target.Add(none);
        foreach (var name in names.Concat(keep.OfType<string>()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            target.Add(name);
        }
    }
}
