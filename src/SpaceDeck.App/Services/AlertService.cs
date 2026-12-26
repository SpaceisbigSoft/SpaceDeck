using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>One line in the alert history.</summary>
public sealed record AlertEvent(DateTime Time, string SensorName, string GroupName, AlertLevel From, AlertLevel To, string Message)
{
    /// <summary>The device as the lists name it (<see cref="SensorItem.GroupHeading"/>); the files keep <see cref="GroupName"/>.</summary>
    public string GroupHeading { get; init; } = GroupName;

    public bool IsRaise => To > From;

    /// <summary>Color to show: the new level for a raise, "ok" for back to normal.</summary>
    public AlertLevel ShownLevel => To;

    public string LevelText => To == AlertLevel.Normal ? "Back to normal" : IsRaise ? To.ToString() : $"Down to {To}";
}

/// <summary>A sensor that is in warning or critical right now.</summary>
/// <param name="IsSilenced">The user wants no more notifications about it until it has cleared.</param>
public sealed record ActiveAlert(SensorItem Sensor, AlertLevel Level, DateTime Since, bool IsSilenced = false)
{
    /// <summary>Only critical alerts are repeated, so only those need silencing.</summary>
    public bool CanSilence => Level == AlertLevel.Critical && !IsSilenced;
}

/// <summary>
/// Watches every sensor that has an alert rule (built-in default or the user's), confirms level changes with
/// debounce/hysteresis (<see cref="AlertTracker"/>), keeps an active list and a history, and raises Windows
/// notifications through the tray icon and phone notifications through ntfy, each with its own switch. Runs while the app is open (including minimized).
/// </summary>
public sealed class AlertService : IDisposable
{
    private const int MaxLogEntries = 500;

    /// <summary>The stand-in sensor of the "Monitoring stopped" alert (no real sensor can have this id).</summary>
    internal const string MonitoringId = "app:monitoring";

    /// <summary>Under every reminder: how to stop them without turning repeats off for everything.</summary>
    private const string StopRemindersText = "To stop these reminders, click \"Silence until it clears\" on the Alerts page.";

    private readonly SensorStore _store;
    private readonly AppSettings _settings;
    private readonly TrayService _tray;
    private readonly NtfyService _ntfy;
    private readonly Dictionary<string, AlertTracker> _trackers = new(StringComparer.Ordinal);
    private readonly List<(SensorItem Sensor, AlertRule Rule, AlertTracker Tracker)> _watched = [];
    /// <summary>Id: the alert's sensor, for critical ones (a missed phone message is sent again). Repeat: a reminder.</summary>
    private readonly List<(string Title, string Text, bool Critical, string? Id, bool Repeat)> _pending = [];
    /// <summary>Each memory stick's temperature with its own limit sensors.</summary>
    private readonly List<(SensorItem Stick, IReadOnlyList<SensorItem> Limits)> _sticks = [];
    private readonly ReadingGuard _guard = new();
    private readonly FanMemory _fanMemory;
    private readonly AlertReminders _reminders = new();
    private readonly StoppedReadings _stopped = new();
    private readonly DispatcherTimer _timer = new() { Interval = StoppedReadings.CheckEvery };
    private long? _firstReadingsMs;
    private bool _memoryIsOff; // the switch for memory temperatures, as of the last status
    private bool _fansHadTime; // remembered fans may count: see FanMemory.StartDelayMs

    public AlertService(SensorStore store, AppSettings settings, TrayService tray, SensorLinker linker, NtfyService ntfy)
    {
        _ntfy = ntfy;
        ArgumentNullException.ThrowIfNull(linker);
        linker.Relinked += _ =>
        {
            Rebuild();
            RulesChanged?.Invoke();
        };
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _settings = settings;
        _tray = tray;
        _fanMemory = new FanMemory(settings.FansSeenSpinning);
        store.CatalogApplied += Rebuild;
        store.CustomizationApplied += _ =>
        {
            // A name can make a pump of a header that takes a fan as well, and take that back.
            if (_store.Sensors.Any(s => s.Kind == SensorKind.Fan && CustomRuleFor(s.Id) is null && (s.Rule is null) != (DefaultRuleFor(s) is null)))
            {
                Rebuild();
                RulesChanged?.Invoke();
            }
        };
        store.ValuesApplied += Evaluate;
        _seeksNewLimits = settings.NewLimitsPending == true && !AppMode.IsReplay;
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStore.IsSettling) or nameof(SensorStore.TemperatureUnit))
            {
                FindNewLimits();
            }
            else if (e.PropertyName == nameof(SensorStore.CollectorStatus) && _store.CollectorStatus?.MemoryTemperaturesEnabled == false != _memoryIsOff)
            {
                _memoryIsOff = !_memoryIsOff;
                Rebuild();
            }
            else if (e.PropertyName == nameof(SensorStore.SwitchedOff))
            {
                Rebuild(); // the sensor list without a card can come before the word that it is switched off
            }
        };

        // A replay is about recorded values, not this PC: its end isn't "monitoring stopped".
        if (!AppMode.IsReplay)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _timer.Tick += (_, _) => CheckLasting();
            _timer.Start();
        }

        // Level colors come from the skin through a converter; replacing the items makes the lists re-render.
        Themes.SkinManager.SkinChanged += () =>
        {
            for (var i = 0; i < Active.Count; i++)
            {
                Active[i] = Active[i] with { };
            }

            for (var i = 0; i < Log.Count; i++)
            {
                Log[i] = Log[i] with { };
            }
        };
    }

    /// <summary>Newest first.</summary>
    public ObservableCollection<AlertEvent> Log { get; } = [];

    public ObservableCollection<ActiveAlert> Active { get; } = [];

    /// <summary>A year of level changes, also from earlier sessions (for the History page's marks).</summary>
    public PastAlertFile Past { get; } = new(Path.Combine(AppSettings.Directory, "alert-history.jsonl"), LogFilePath, TimeZoneInfo.Local);

    /// <summary>Raised after a level change was added to <see cref="Log"/> and <see cref="Past"/>.</summary>
    public event Action? AlertRecorded;

    /// <summary>Raised after rules change (so the Alerts page can refresh).</summary>
    public event Action? RulesChanged;

    /// <summary>Raised when a sensor goes up to warning or critical (for alert sounds).</summary>
    public event Action<AlertLevel>? AlertRaised;

    /// <summary>
    /// The worst level of the alerts that more cooling can help (drives fan profiles: <see cref="CoolingAlerts"/>;
    /// "Monitoring stopped" is no reading, so it doesn't count).
    /// </summary>
    public AlertLevel HighestLevel => Active.Where(a => a.Sensor.Id != MonitoringId && CoolingAlerts.DrivesFans(a.Sensor.Kind))
        .Select(a => a.Level).DefaultIfEmpty(AlertLevel.Normal).Max();

    public static string LogFilePath => Path.Combine(AppSettings.Directory, "alerts.log");

    public AlertRule? CustomRuleFor(string sensorId) => _settings.AlertRules.FirstOrDefault(r => r.SensorId == sensorId);

    public static AlertRule? DefaultRuleFor(SensorItem sensor) => DefaultAlertRules.For(sensor);

    public AlertRule? EffectiveRuleFor(SensorItem sensor) => CustomRuleFor(sensor.Id) ?? DefaultRuleFor(sensor);

    /// <summary>
    /// After an update, for this session: the default limits that are new for what this PC has; null when there are none, or the
    /// user has looked.
    /// </summary>
    public string? NewLimitsText { get; private set; }

    public event Action? NewLimitsChanged;

    private bool _seeksNewLimits;

    private void FindNewLimits()
    {
        if (!_seeksNewLimits || _store.IsSettling || _store.Sensors.Count == 0)
        {
            return; // a cooler can come a few seconds later than the rest
        }

        var text = NewLimits.Text(
            _store.Sensors.Where(s => s.Kind == SensorKind.Temperature && CustomRuleFor(s.Id) is null
                    && (s.HasDelivered || !CoolingParts.IsCoolant(s.OriginalName))) // an input for a probe that isn't there
                .Select(s => (Sensor: s, Rule: DefaultRuleFor(s)))
                .Where(s => s.Rule is { WarningAbove: not null, CriticalAbove: not null })
                .Select(s => new NewLimits.Reading(s.Sensor.HardwareKind, s.Sensor.GroupName, s.Sensor.OriginalName, (s.Rule!.WarningAbove!.Value, s.Rule.CriticalAbove!.Value))),
            DefaultAlertRules.IsLaptop, _store.TemperatureUnit, CultureInfo.CurrentCulture);
        if (text is null)
        {
            NewLimitsSeen(); // nothing to say, also not when a new drive is put in some day
        }

        if (text != NewLimitsText)
        {
            NewLimitsText = text;
            NewLimitsChanged?.Invoke();
        }
    }

    /// <summary>The notice is on screen: it doesn't come back at the next start.</summary>
    public void NewLimitsSeen()
    {
        if (_settings.NewLimitsPending == true)
        {
            _settings.NewLimitsPending = false;
            _settings.Save();
        }
    }

    /// <summary>The user went to the limits.</summary>
    public void CloseNewLimits()
    {
        NewLimitsSeen();
        _seeksNewLimits = false;
        if (NewLimitsText is not null)
        {
            NewLimitsText = null;
            NewLimitsChanged?.Invoke();
        }
    }

    /// <summary>Saves a user rule for a sensor (replacing any earlier one) and applies it.</summary>
    public void SetCustomRule(AlertRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (!rule.HasSameLimits(CustomRuleFor(rule.SensorId)))
        {
            _store.Customizations.Claim(rule.SensorId, SensorSettings.LimitsKey); // not the old card's any more
        }

        _settings.AlertRules.RemoveAll(r => r.SensorId == rule.SensorId);
        _settings.AlertRules.Add(rule);
        _settings.Save();
        Rebuild();
        RulesChanged?.Invoke();
    }

    /// <summary>Drops the user's rule so the built-in default (if any) applies again.</summary>
    public void ResetRule(string sensorId)
    {
        if (_settings.AlertRules.RemoveAll(r => r.SensorId == sensorId) > 0)
        {
            _store.Customizations.Claim(sensorId, SensorSettings.LimitsKey);
            _settings.Save();
            Rebuild();
            RulesChanged?.Invoke();
        }
    }

    public void SendTestNotification() =>
        _tray.Notify("SpaceDeck", "Notifications are working. Alerts will appear like this.", critical: false, page: "alerts");

    public void ClearLog() => Log.Clear();

    /// <summary>No more notifications about this alert until it has cleared; it stays in the list, the badge and the notice bar.</summary>
    public void Silence(string sensorId)
    {
        for (var i = 0; i < Active.Count; i++)
        {
            if (Active[i].Sensor.Id == sensorId)
            {
                _reminders.Silence(sensorId);
                Active[i] = Active[i] with { IsSilenced = true };
            }
        }
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Stop();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _guard.Resumed();
        }
    }

    private void Rebuild()
    {
        _watched.Clear();
        DefaultAlertRules.IsLaptop = _store.Sensors.Any(s => s.HardwareKind == HardwareKind.Battery);
        FindSticks();
        ReadStickLimits();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var stillWatched = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sensor in _store.Sensors)
        {
            var rule = EffectiveRuleFor(sensor);
            sensor.Rule = rule;
            RecallFan(sensor);
            if (rule is not { Enabled: true, HasLimits: true }
                || (_memoryIsOff && IsMemoryTemperature(sensor.Id))
                || _store.CalculatedSensors.FirstOrDefault(c => c.SensorId == sensor.Id)?.IsWithout(IsInputOff) == true) // no reading would end its alert
            {
                continue;
            }

            if (!_trackers.TryGetValue(sensor.Id, out var tracker))
            {
                tracker = new AlertTracker(sensor.Id);
                _trackers[sensor.Id] = tracker;
            }

            _watched.Add((sensor, rule, tracker));
            stillWatched.Add(sensor.Id);
        }

        // A new catalog brings new sensor objects: point active alerts at them.
        for (var i = 0; i < Active.Count; i++)
        {
            if (_store.SensorsById.TryGetValue(Active[i].Sensor.Id, out var current) && !ReferenceEquals(current, Active[i].Sensor))
            {
                Active[i] = Active[i] with { Sensor = current };
            }
        }

        // Rules removed/disabled (or sensors gone or switched off): end their alerts.
        foreach (var (id, tracker) in _trackers.ToList())
        {
            if (!stillWatched.Contains(id))
            {
                var sensor = _store.SensorsById.TryGetValue(id, out var s) ? s : null;
                if (tracker.Update(null, sensor?.Value, now) is { } transition && sensor is not null)
                {
                    Handle(transition, sensor, null, notify: false);
                }

                _trackers.Remove(id);
                _reminders.Cleared(id);
                RemoveActive(id);
            }
        }

        FindNewLimits();
    }

    /// <summary>A stick's temperature at once, before its last value is gone.</summary>
    private bool IsInputOff(string id) => (_memoryIsOff && IsMemoryTemperature(id)) || BlockedSensors.IsSwitchedOff(_store, id);

    private bool IsMemoryTemperature(string id) =>
        _store.SensorsById.TryGetValue(id, out var sensor) && sensor is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Temperature };

    private void Evaluate(long timestampUnixMs)
    {
        _guard.Frame(timestampUnixMs);
        WatchFans(timestampUnixMs);
        if (ReadStickLimits())
        {
            Rebuild();
            RulesChanged?.Invoke();
        }

        foreach (var (sensor, rule, tracker) in _watched)
        {
            // Below-limits on fans only count once the fan has been seen spinning: an unused header reads 0 RPM.
            // Readings right after a wake, and a rail that only just reads 0 V, neither raise nor clear.
            var counts = _guard.Counts(sensor.Id, sensor.Kind, sensor.RawValue, timestampUnixMs);
            var value = counts && sensor.IsRuleArmed ? sensor.Value : null;
            if ((sensor.IsRepeated ? tracker.Repeat(rule, value, timestampUnixMs) : tracker.Update(rule, value, timestampUnixMs, _store.PollIntervalMs)) is { } transition)
            {
                Handle(transition, sensor, rule, notify: true);
            }
        }

        FlushNotifications();
    }

    /// <summary>The memory sticks among the sensors; a stick reports its limits as temperatures of its own hardware.</summary>
    private void FindSticks()
    {
        _sticks.Clear();
        foreach (var stick in _store.Sensors.Where(s => s is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Temperature }).GroupBy(s => s.HardwareId))
        {
            var limits = stick.Where(s => !TemperatureNames.IsRealTemperature(s.OriginalName)).ToList();
            if (limits.Count > 0)
            {
                _sticks.AddRange(stick.Except(limits).Select(s => (s, (IReadOnlyList<SensorItem>)limits)));
            }
        }
    }

    /// <summary>
    /// Takes the sticks' own limits over into their default rules. The sensor list comes before the first readings, so
    /// this looks again with every reading; true when a limit changed. Without any reading the last known ones stay.
    /// </summary>
    private bool ReadStickLimits()
    {
        var changed = false;
        foreach (var (stick, limits) in _sticks)
        {
            if (limits.All(l => l.Value is null))
            {
                continue;
            }

            var own = MemoryStickLimits.From(limits.Select(l => (l.OriginalName, l.Value)));
            changed |= own != (stick.StickLimits ?? (MemoryStickLimits.Warning, MemoryStickLimits.Critical));
            stick.StickLimits = own;
        }

        return changed;
    }

    /// <summary>Remembers fans that spin, and lets remembered ones count once they had time to start.</summary>
    private void WatchFans(long timestampUnixMs)
    {
        var learned = false;
        foreach (var sensor in _store.Sensors)
        {
            if (sensor.Kind == SensorKind.Fan)
            {
                learned |= _fanMemory.Add(sensor.Id, sensor.ValueNow, timestampUnixMs);
            }
        }

        if (learned)
        {
            _settings.Save();
        }

        _firstReadingsMs ??= timestampUnixMs;
        if (!_fansHadTime && timestampUnixMs - _firstReadingsMs >= FanMemory.StartDelayMs)
        {
            _fansHadTime = true;
            foreach (var sensor in _store.Sensors)
            {
                RecallFan(sensor);
            }
        }
    }

    /// <summary>
    /// Tells a fan's item how fast it has spun before, so one that never starts raises its alert. Not for graphics cards:
    /// their fans stand still on purpose until the card is warm, also right after a start.
    /// </summary>
    private void RecallFan(SensorItem sensor)
    {
        if (_fansHadTime && sensor.Kind == SensorKind.Fan && sensor.HardwareKind != HardwareKind.Gpu)
        {
            sensor.RememberedRpm = _fanMemory.For(sensor.Id);
        }
    }

    /// <summary>Every few seconds, also without readings: have they stopped, and which critical alerts need a reminder.</summary>
    private void CheckLasting()
    {
        if (_stopped.Update(_store.IsStale, DateTimeOffset.UtcNow))
        {
            var sensor = Active.FirstOrDefault(a => a.Sensor.Id == MonitoringId)?.Sensor
                ?? new SensorItem(new SensorInfo(MonitoringId, "app", "Monitoring stopped", SensorKind.Other, "", "app", null), "SpaceDeck", HardwareKind.Other, _store.Display);
            if (_stopped.IsStopped)
            {
                Report(sensor, AlertLevel.Normal, AlertLevel.Critical, StoppedText(), notify: true);
            }
            else
            {
                Report(sensor, AlertLevel.Critical, AlertLevel.Normal, "Readings are back", notify: true);
            }
        }

        // Not while a reading can't be trusted: what is shown then is old. Quiet hours hold reminders back until they end.
        if (!_settings.IsQuietNow(critical: true))
        {
            foreach (var (id, repeat) in _reminders.Due(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(_settings.AlertRepeatMinutes), IsStillCritical))
            {
                if (Active.FirstOrDefault(a => a.Sensor.Id == id) is { } alert)
                {
                    var text = id == MonitoringId ? StoppedText() : Format(alert.Sensor, alert.Sensor.Value ?? double.NaN);
                    Queue($"{(repeat ? "Still critical" : "Critical")}: {alert.Sensor.ListName}", $"{text}, since {Since(alert)}\n{alert.Sensor.GroupName}", critical: true, id, repeat);
                }
            }

            // A phone message that didn't go out, sent to the phone alone (the PC showed it).
            foreach (var (id, repeat) in _reminders.PhoneDue(DateTimeOffset.UtcNow, IsStillCritical))
            {
                if (Active.FirstOrDefault(a => a.Sensor.Id == id) is { } alert)
                {
                    var text = id == MonitoringId ? StoppedText() : Format(alert.Sensor, alert.Sensor.Value ?? double.NaN);
                    var body = $"{text}, since {Since(alert)}\n{alert.Sensor.GroupName}{(repeat ? "\n" + StopRemindersText : "")}";
                    _ = PublishToPhoneAsync($"{(repeat ? "Still critical" : "Critical")}: {alert.Sensor.ListName}", body, critical: true, repeat, [id]);
                }
            }
        }

        FlushNotifications();
    }

    /// <summary>With the date when it wasn't today.</summary>
    private static string Since(ActiveAlert alert) => Core.Status.StatusNames.When(alert.Since, DateTime.Now, t => Appearance.Time(t));

    private string StoppedText() =>
        _store.StaleSince is { } since ? ReadingState.NoReadingsSince(since.LocalDateTime, DateTime.Now, t => Appearance.Time(t)) : "No readings";

    private bool IsStillCritical(string sensorId)
    {
        if (sensorId == MonitoringId)
        {
            return _stopped.IsStopped;
        }

        return !_store.IsStale && !_guard.IsSettling
            && _store.SensorsById.TryGetValue(sensorId, out var sensor)
            && sensor.Value is { } value
            && EffectiveRuleFor(sensor)?.Classify(value, AlertTracker.DefaultHysteresis) == AlertLevel.Critical;
    }

    /// <summary>
    /// Notifications from one update are combined: Windows shows one tray notification at a time, so several
    /// separate ones would replace each other.
    /// </summary>
    private void FlushNotifications()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        // Quiet hours: drop what may not notify now (still in the history and alerts.log). A replay never notifies:
        // its alerts are about recorded values, not this PC.
        _pending.RemoveAll(p => AppMode.IsReplay || _settings.IsQuietNow(p.Critical));
        if (_pending.Count == 0)
        {
            return;
        }

        var critical = _pending.Any(p => p.Critical);
        var (title, text) = _pending.Count == 1
            ? (_pending[0].Title, _pending[0].Text)
            : ($"{_pending.Count} sensor alerts", string.Join(Environment.NewLine, _pending.Select(p => $"{p.Title} — {p.Text.Split('\n')[0]}")));
        if (_pending.Any(p => p.Repeat))
        {
            text += "\n" + StopRemindersText;
        }

        if (_settings.AlertsEnabled)
        {
            _tray.Notify(title, text, critical, page: "alerts");
        }

        // Only reminders: the phone needn't break through Do Not Disturb again for what it already said.
        var repeat = !_pending.Any(p => p.Critical && !p.Repeat);
        var ids = _pending.Where(p => p.Critical && p.Id is not null).Select(p => p.Id!).ToList();
        _ = PublishToPhoneAsync(title, text, critical, repeat, ids);

        _pending.Clear();
    }

    /// <summary>
    /// Sends to the phone (if turned on); never throws, the Alerts page shows how it went. When it didn't go out even
    /// after its retries, the critical alerts in it are sent again later.
    /// </summary>
    private async Task PublishToPhoneAsync(string title, string text, bool critical, bool repeat, IReadOnlyList<string> ids)
    {
        if (await _ntfy.PublishAsync(title, text, critical, repeat: repeat) is not null)
        {
            foreach (var id in ids)
            {
                _reminders.PhoneMissed(id, DateTimeOffset.UtcNow, repeat);
            }
        }
    }

    private void Handle(AlertTransition transition, SensorItem sensor, AlertRule? rule, bool notify)
    {
        var value = Format(sensor, transition.Value);
        var message = transition.IsRaise && rule is not null
            ? $"{value} ({LimitText(sensor, rule, transition.To, transition.Value)})"
            : value;

        // A fan armed only because it spun on an earlier day may have been taken out since: say what to do then.
        var hint = transition.IsRaise && sensor.Kind == SensorKind.Fan && transition.Value < 1 && sensor.Max is not > 0
            ? "It has spun on this PC before. If you removed it, turn its alert off on the Alerts page."
            : null;
        Report(sensor, transition.From, transition.To, message, notify, hint,
            transition.IsRaise && rule is not null ? CrossedLimit(rule, transition.To, transition.Value) : null, transition.Value);
    }

    /// <summary>Puts a level change in the history and the active list, and notifies.</summary>
    private void Report(SensorItem sensor, AlertLevel from, AlertLevel to, string message, bool notify, string? hint = null,
        (double Limit, bool IsBelow)? crossed = null, double? value = null)
    {
        var entry = new AlertEvent(DateTime.Now, sensor.ListName, sensor.GroupName, from, to, message) { GroupHeading = sensor.GroupHeading };
        Log.Insert(0, entry);
        while (Log.Count > MaxLogEntries)
        {
            Log.RemoveAt(Log.Count - 1);
        }

        // Before the text log: the first time, this takes over what the log holds.
        Past.Append(new PastAlertEvent(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), sensor.Id, OneLine(sensor.ListName), OneLine(sensor.GroupName), from, to, OneLine(message),
            crossed is null ? null : sensor.Kind, value, crossed?.Limit, crossed?.IsBelow == true));
        AppendToFile(entry);

        RemoveActive(sensor.Id);
        var silenced = to != AlertLevel.Normal && _reminders.IsSilenced(sensor.Id);
        if (to != AlertLevel.Normal)
        {
            Active.Insert(0, new ActiveAlert(sensor, to, entry.Time, silenced));
        }

        switch (to)
        {
            case AlertLevel.Critical:
                // No readings at all hides every other problem: that one doesn't slow down.
                var pace = sensor.Id == MonitoringId ? ReminderPace.Steady : AlertReminders.PaceFor(sensor.Kind, sensor.HardwareKind);
                _reminders.Raised(sensor.Id, DateTimeOffset.UtcNow, notified: !_settings.IsQuietNow(critical: true), pace);
                break;
            case AlertLevel.Warning:
                _reminders.Eased(sensor.Id);
                break;
            default:
                _reminders.Cleared(sensor.Id);
                break;
        }

        // Only now: who listens may look at the active list too.
        AlertRecorded?.Invoke();

        // Silenced, and back up from a warning without having cleared: still the same alert.
        if (!notify || silenced)
        {
            return;
        }

        if (entry.IsRaise && AlertSound.Allowed(isNewKind: sensor.Id == MonitoringId || hint is not null, notificationsOn: _settings.AlertsEnabled || _ntfy.IsEnabled))
        {
            AlertRaised?.Invoke(to);
        }

        if (entry.IsRaise && (to == AlertLevel.Critical || _settings.AlertNotifyWarnings))
        {
            Queue($"{to}: {sensor.ListName}", $"{message}\n{sensor.GroupName}{(hint is null ? "" : "\n" + hint)}", to == AlertLevel.Critical, sensor.Id);
        }
        else if (to == AlertLevel.Normal && _settings.AlertNotifyCleared)
        {
            Queue($"Back to normal: {sensor.ListName}", $"{message}\n{sensor.GroupName}", critical: false);
        }
    }

    /// <summary>Queues a notification for the PC and the phone, if either is on.</summary>
    private void Queue(string title, string text, bool critical, string? id = null, bool repeat = false)
    {
        if (_settings.AlertsEnabled || _ntfy.IsEnabled)
        {
            _pending.Add((title, text, critical, critical ? id : null, repeat));
        }
    }

    private void RemoveActive(string sensorId)
    {
        for (var i = Active.Count - 1; i >= 0; i--)
        {
            if (Active[i].Sensor.Id == sensorId)
            {
                Active.RemoveAt(i);
            }
        }
    }

    /// <summary>"limit 95.0 °C" / "below 2.600 V": which limit was crossed.</summary>
    private string LimitText(SensorItem sensor, AlertRule rule, AlertLevel level, double value) => CrossedLimit(rule, level, value) switch
    {
        { IsBelow: false } above => $"limit {Format(sensor, above.Limit)}",
        { } below => $"below {Format(sensor, below.Limit)}",
        null => "limit crossed",
    };

    private static (double Limit, bool IsBelow)? CrossedLimit(AlertRule rule, AlertLevel level, double value)
    {
        var (above, below) = level == AlertLevel.Critical
            ? (rule.CriticalAbove, rule.CriticalBelow)
            : (rule.WarningAbove, rule.WarningBelow);

        if (above is { } a && value >= a)
        {
            return (a, false);
        }

        return below is { } b ? (b, true) : null;
    }

    private string Format(SensorItem sensor, double value) =>
        UnitFormatter.Format(sensor.Kind, (float)value, _store.Display.TemperatureUnit);

    private static void AppendToFile(AlertEvent entry)
    {
        // Names come from the hardware or the user's rename: keep each entry on one line.
        LogFiles.Append(
            LogFilePath,
            string.Create(CultureInfo.InvariantCulture, $"{entry.Time:yyyy-MM-dd HH:mm:ss}  {entry.LevelText,-14}  {OneLine(entry.SensorName)} ({OneLine(entry.GroupName)})  {OneLine(entry.Message)}{Environment.NewLine}"));
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");
}
