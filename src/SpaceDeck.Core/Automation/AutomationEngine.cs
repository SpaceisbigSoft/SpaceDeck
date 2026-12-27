using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Automation;

/// <summary>What the engine sees on each check.</summary>
/// <param name="RunningProcesses">Normalized names (<see cref="ProcessNames.Normalize"/>).</param>
/// <param name="SensorValue">A sensor's current reading; null when it has none (see <see cref="AutomationEngine.IsCoolingRule"/>).</param>
/// <param name="SensorDataAvailable">
/// False while there is no live sensor data at all (the app is disconnected from the collector, or readings stopped
/// coming, e.g. a collector restart, reinstall or sleep/resume): sensor rules then keep their last state instead of
/// reading as off, so such a gap doesn't switch profiles. Program and time-of-day rules are not affected.
/// </param>
/// <param name="Uptime">
/// Time since Windows started: shows that the clock was set, so waits still last as long as they should. Null = not known.
/// </param>
/// <param name="KindOf">What a sensor measures, also one that is gone; null = judged by its id.</param>
/// <param name="IsRepeated">
/// The sensor's value is an earlier one, shown again while a hardware read is late: its rules stay as they are and their
/// seconds stand still, or one cool reading before a stall would lower the cooling. Only towards more cooling do they go
/// on: a cooling rule may turn on, and any other (quiet while cool) may end. Null = none is.
/// </param>
public sealed record AutomationInputs(
    DateTimeOffset Now,
    IReadOnlySet<string> RunningProcesses,
    Func<string, double?> SensorValue,
    AlertLevel AlertLevel,
    bool SensorDataAvailable = true,
    TimeSpan? Uptime = null,
    Func<string, SensorKind?>? KindOf = null,
    Func<string, bool>? IsRepeated = null);

/// <summary>The engine's verdict: which profile should be active, why, and whether to switch now.</summary>
public sealed record AutomationStatus(string? Target, bool ShouldSwitch, string Reason, string? ActiveRuleId, bool IsHolding, DateTimeOffset? HoldUntil);

/// <summary>
/// Decides which FanControl config should be active. Priority: an active alert's profile → a manual hold → the first
/// active rule → the default profile → the profile in use before automation switched. Switches are rate-limited by a
/// cool-down (alerts excepted), and sensor rules must hold for N seconds both to turn on and to turn off, so a value
/// sitting on the threshold doesn't flap. Without live sensor data (<see cref="AutomationInputs.SensorDataAvailable"/>)
/// sensor rules keep their last state. A sensor that goes missing never lowers the cooling: a cooling rule that is on
/// stays on, any other sensor rule ends (<see cref="IsCoolingRule"/>). Pure logic: the app does the switching and reports back.
/// </summary>
public sealed class AutomationEngine
{
    /// <summary>A sensor without a reading for this long is worth a note; shorter gaps are normal.</summary>
    private static readonly TimeSpan NoteMissingAfter = TimeSpan.FromSeconds(10);

    /// <summary>Without any readings for this long, a rule that may lower the cooling ends too.</summary>
    private static readonly TimeSpan LongGap = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, SensorRuleState> _sensorStates = new(StringComparer.Ordinal);
    private readonly HashSet<string> _withoutReading = new(StringComparer.Ordinal);
    private readonly string? _startProfile;
    private bool _isFirstCheck = true;
    private DateTimeOffset? _lastCheck;
    private TimeSpan _gap;

    /// <summary>Since the check before.</summary>
    private TimeSpan _passed;

    /// <summary>The clock minus <see cref="AutomationInputs.Uptime"/>: it changes only when the clock is set.</summary>
    private DateTimeOffset? _clockBase;

    /// <summary>The profile the current (or just ended) alert asks for; <see cref="_alertProfile"/> once it is in use.</summary>
    private string? _alertTarget;

    /// <summary>A switch on its way (<see cref="SwitchStarted"/>).</summary>
    private string? _pending;
    private string? _applied;
    private string? _baseline;
    private string? _alertProfile;
    private DateTimeOffset _lastSwitch = DateTimeOffset.MinValue;
    private DateTimeOffset? _holdUntil;
    private string? _failedTarget;
    private DateTimeOffset _retryAfter = DateTimeOffset.MinValue;

    /// <param name="currentProfile">The config in use at start (FanControl doesn't report it; SpaceDeck's last switch).</param>
    /// <param name="baseline">The profile to return to when nothing is active (saved from last time); defaults to the current one.</param>
    /// <param name="holdUntil">A manual pause still running from last time.</param>
    public AutomationEngine(string? currentProfile, string? baseline = null, DateTimeOffset? holdUntil = null)
    {
        _applied = currentProfile;
        _startProfile = currentProfile;
        _baseline = baseline ?? currentProfile;
        _holdUntil = holdUntil;
    }

    /// <summary>The config SpaceDeck believes is active.</summary>
    public string? Applied => _applied;

    /// <summary>The profile to return to (save it to survive restarts).</summary>
    public string? Baseline => _baseline;

    /// <summary>The current manual pause, if any (save it to survive restarts).</summary>
    public DateTimeOffset? HoldUntil => _holdUntil;

    /// <summary>Rule ids whose condition currently holds (for showing which rules are "on").</summary>
    public IReadOnlySet<string> ActiveRules => _activeRules;

    private readonly HashSet<string> _activeRules = new(StringComparer.Ordinal);

    /// <summary>Ids of sensor rules in use whose own sensor has given no reading for a while (to tell the user).</summary>
    public IReadOnlySet<string> RulesWithoutReading => _withoutReading;

    /// <summary>
    /// Whether the rule is there to cool more while it is on, as far as its condition tells: something is high (a
    /// temperature, load, power), or a fan or the flow is low. Without a reading such a rule stays on when it was on (or was
    /// about to be). The others ("CPU below 50 °C: Quiet") then count as not met, because nothing shows it is still cool.
    /// </summary>
    public static bool IsCoolingRule(TriggerKind trigger, SensorKind? kind) =>
        trigger == (kind is SensorKind.Fan or SensorKind.Flow ? TriggerKind.SensorBelow : TriggerKind.SensorAbove);

    /// <summary>The user picked a profile: it becomes the one to return to, and rules pause for the hold time.</summary>
    /// <param name="uptime">As in <see cref="AutomationInputs"/>: the clock may have been set since the last check.</param>
    public void ManualSwitch(string profile, DateTimeOffset now, AutomationSettings settings, TimeSpan? uptime = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        FollowClock(now, uptime);
        _applied = profile;
        _baseline = profile;
        _lastSwitch = now;
        _failedTarget = null;
        Hold(now, settings);
    }

    /// <summary>Pause rules on the current profile (e.g. after the user cancelled an administrator prompt).</summary>
    public void Pause(DateTimeOffset now, AutomationSettings settings, TimeSpan? uptime = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        FollowClock(now, uptime);
        _baseline = _applied;
        Hold(now, settings);
    }

    /// <summary>End a manual hold now.</summary>
    public void Resume()
    {
        _holdUntil = null;
        _failedTarget = null;
    }

    /// <summary>
    /// The app is switching to this profile. Until it reports how that went (<see cref="Switched"/>,
    /// <see cref="SwitchFailed"/> or <see cref="SwitchDropped"/>), however late, nothing else is asked for.
    /// </summary>
    public void SwitchStarted(string profile) => _pending = profile;

    /// <summary>The switch was never tried: ask again for whatever is wanted now.</summary>
    public void SwitchDropped() => _pending = null;

    /// <summary>The app switched as told.</summary>
    public void Switched(string profile, DateTimeOffset now, TimeSpan? uptime = null)
    {
        FollowClock(now, uptime);
        _pending = null;
        if (IsSame(profile, _alertTarget))
        {
            _alertProfile = profile;
        }

        _applied = profile;
        _lastSwitch = now;
        _failedTarget = null;
    }

    /// <summary>The switch failed: don't retry that profile for a while (on any path, alerts included).</summary>
    public void SwitchFailed(string target, DateTimeOffset now, AutomationSettings settings, TimeSpan? uptime = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        FollowClock(now, uptime);
        _pending = null;
        _failedTarget = target;
        _retryAfter = now + TimeSpan.FromSeconds(Math.Max(30, settings.CooldownSeconds));
    }

    private void Hold(DateTimeOffset now, AutomationSettings settings) =>
        _holdUntil = settings.HoldMinutes <= 0 ? DateTimeOffset.MaxValue : now.AddMinutes(settings.HoldMinutes);

    public AutomationStatus Evaluate(AutomationSettings settings, AutomationInputs input)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(input);
        CapSavedPause(settings, input.Now);
        FollowClock(input.Now, input.Uptime);
        CountGap(input);
        UpdateRuleStates(settings, input);
        _isFirstCheck = false;

        var holding = _holdUntil is { } until && input.Now < until;
        if (!holding)
        {
            _holdUntil = null;
        }

        // 1. An alert wins over everything, including a hold, and ignores the cool-down.
        if (settings.Alerts.ProfileFor(input.AlertLevel) is { } alertProfile)
        {
            _alertTarget = alertProfile;
            if (IsSame(alertProfile, _applied))
            {
                _alertProfile = alertProfile; // only a profile that is really in use may become the one to keep
            }

            return Decide(alertProfile, $"{input.AlertLevel} alert", null, input.Now, settings, useCooldown: false)
                with { IsHolding = holding, HoldUntil = holding ? _holdUntil : null };
        }

        if (_pending is null)
        {
            _alertTarget = null; // a switch still on its way may yet land on the alert's profile
        }

        var alertJustEnded = _alertProfile is not null;
        if (alertJustEnded)
        {
            if (!settings.Alerts.RevertOnClear)
            {
                // Stay on the alert's profile: treat it like the user's own pick, so rules don't switch away at once.
                _baseline = _alertProfile;
                Hold(input.Now, settings);
                holding = true;
            }

            _alertProfile = null;
        }

        // 2. Manual hold: keep (or go back to) the profile the user picked.
        if (holding)
        {
            var reason = _holdUntil == DateTimeOffset.MaxValue
                ? "Rules paused until you click Resume rules"
                : $"Rules paused until {_holdUntil!.Value.LocalDateTime:t}";
            return Decide(_baseline, reason, null, input.Now, settings, useCooldown: false) with { IsHolding = true, HoldUntil = _holdUntil };
        }

        // 3. First active rule.
        if (settings.Enabled && settings.Rules.FirstOrDefault(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Profile) && _activeRules.Contains(r.Id)) is { } rule)
        {
            var note = _withoutReading.Contains(rule.Id) ? ", its sensor gives no reading" : "";
            return Decide(rule.Profile, $"Rule: {DisplayName(rule)}{note}", rule.Id, input.Now, settings, useCooldown: !alertJustEnded);
        }

        // 4. Nothing active: the default, or back to where we started.
        var fallback = settings.Enabled && !string.IsNullOrWhiteSpace(settings.DefaultProfile) ? settings.DefaultProfile : _baseline;
        var why = !settings.Enabled ? "Rules off"
            : fallback == settings.DefaultProfile ? "No rule active: default profile"
            : "No rule active";
        return Decide(fallback, why, null, input.Now, settings, useCooldown: !alertJustEnded);
    }

    public static string DisplayName(AutomationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return string.IsNullOrWhiteSpace(rule.Name) ? rule.Profile : rule.Name;
    }

    private AutomationStatus Decide(string? target, string reason, string? ruleId, DateTimeOffset now, AutomationSettings settings, bool useCooldown)
    {
        if (target is null || string.Equals(target, _applied, StringComparison.OrdinalIgnoreCase))
        {
            return new AutomationStatus(target ?? _applied, false, reason, ruleId, false, null);
        }

        if (_pending is not null)
        {
            return new AutomationStatus(target, false, $"{reason} (switching)", ruleId, false, null);
        }

        if (IsSame(target, _failedTarget) && now < _retryAfter)
        {
            return new AutomationStatus(target, false, $"{reason} (retrying at {_retryAfter.LocalDateTime:t})", ruleId, false, null);
        }

        var wait = TimeSpan.FromSeconds(Math.Max(0, settings.CooldownSeconds)) - (now - _lastSwitch);
        if (useCooldown && wait > TimeSpan.Zero)
        {
            return new AutomationStatus(target, false, $"{reason} (switching in {Math.Ceiling(wait.TotalSeconds):0} s)", ruleId, false, null);
        }

        return new AutomationStatus(target, true, reason, ruleId, false, null);
    }

    private static bool IsSame(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A pause saved while the clock was ahead lasts no longer than a new one.</summary>
    private void CapSavedPause(AutomationSettings settings, DateTimeOffset now)
    {
        if (_isFirstCheck && _holdUntil is { } saved && saved != DateTimeOffset.MaxValue && settings.HoldMinutes > 0
            && saved > now.AddMinutes(settings.HoldMinutes))
        {
            _holdUntil = now.AddMinutes(settings.HoldMinutes);
        }
    }

    /// <summary>
    /// When the clock was set, everything that waits moves along with it: a pause, the time between switches, a retry and
    /// the rules' seconds end when they would have. Called before any new time is stored.
    /// </summary>
    private void FollowClock(DateTimeOffset now, TimeSpan? uptime)
    {
        if (uptime is not { } up)
        {
            return;
        }

        var clockBase = now - up;
        var step = clockBase - (_clockBase ?? clockBase);
        if (_clockBase is not null && step.Duration() <= TimeSpan.FromSeconds(1))
        {
            return;
        }

        _clockBase = clockBase;
        _lastSwitch = Moved(_lastSwitch, step);
        _retryAfter = Moved(_retryAfter, step);
        _holdUntil = _holdUntil is { } until ? Moved(until, step) : null;
        _lastCheck = _lastCheck is { } last ? Moved(last, step) : null;
        foreach (var state in _sensorStates.Values)
        {
            state.ChangingSince = state.ChangingSince is { } since ? Moved(since, step) : null;
            state.MissingSince = state.MissingSince is { } missing ? Moved(missing, step) : null;
        }

        // "Never" and "until resumed" are no times.
        static DateTimeOffset Moved(DateTimeOffset time, TimeSpan step) =>
            time == DateTimeOffset.MinValue || time == DateTimeOffset.MaxValue ? time : time + step;
    }

    /// <summary>Time the PC slept is no gap in the readings: each check adds a few seconds at most.</summary>
    private void CountGap(AutomationInputs input)
    {
        var passed = input.Now - (_lastCheck ?? input.Now);
        _gap = input.SensorDataAvailable ? TimeSpan.Zero : _gap + TimeSpan.FromSeconds(Math.Clamp(passed.TotalSeconds, 0, 5));
        _passed = passed > TimeSpan.Zero ? passed : TimeSpan.Zero;
        _lastCheck = input.Now;
    }

    private void UpdateRuleStates(AutomationSettings settings, AutomationInputs input)
    {
        _activeRules.Clear();
        _withoutReading.Clear();
        var time = TimeOnly.FromDateTime(input.Now.DateTime);
        foreach (var rule in settings.Rules)
        {
            var active = rule.Trigger switch
            {
                TriggerKind.Process => rule.Processes.Any(p => input.RunningProcesses.Contains(ProcessNames.Normalize(p))),
                TriggerKind.TimeOfDay => TimeWindow.Contains(rule.From, rule.To, time),
                _ => SensorRuleActive(rule, settings, input),
            };

            if (active && rule.Enabled)
            {
                _activeRules.Add(rule.Id);
            }
        }

        // Forget timers of rules that were deleted.
        foreach (var id in _sensorStates.Keys.Where(id => !settings.Rules.Any(r => r.Id == id && r.IsSensorRule)).ToList())
        {
            _sensorStates.Remove(id);
        }
    }

    /// <summary>The condition must hold for ForSeconds to switch on, and fail for ForSeconds to switch off.</summary>
    private bool SensorRuleActive(AutomationRule rule, AutomationSettings settings, AutomationInputs input)
    {
        var isCooling = IsCoolingRule(rule.Trigger, rule.SensorId is { } id ? input.KindOf?.Invoke(id) ?? SensorMatcher.KindFromId(id) : null);

        // An edited rule keeps its id: start its timers over when what it watches changed.
        var signature = (rule.SensorId, rule.Trigger, rule.Threshold);
        if (!_sensorStates.TryGetValue(rule.Id, out var state) || state.Signature != signature)
        {
            // Two cases go on as on until readings show otherwise, so the cooling doesn't drop in between: a cooling rule
            // whose missing sensor was replaced, and one whose profile was in use when SpaceDeck was closed.
            var isOn = isCooling && (state is { Active: true } && (state.Signature.Trigger, state.Signature.Threshold) == (rule.Trigger, rule.Threshold)
                || _isFirstCheck && WasOnBefore(rule, settings, input.Now));
            state = new SensorRuleState { Signature = signature, Active = isOn };
            _sensorStates[rule.Id] = state;
        }

        if (!input.SensorDataAvailable)
        {
            // No readings at all (disconnected, or none arriving): keep the last state rather than read as off. A change
            // that was under way starts its ForSeconds over once readings are back (the gap isn't counted as held).
            state.ChangingSince = null;
            state.Active &= isCooling || _gap < LongGap;
            NoteMissing();
            return state.Active;
        }

        var value = rule.SensorId is null ? null : input.SensorValue(rule.SensorId);
        if (rule.SensorId is { } sensorId && input.IsRepeated?.Invoke(sensorId) == true
            // More cooling doesn't wait for the read: a cooling rule may turn on, and any other (quiet while cool) may end.
            && !(isCooling != state.Active && value is { } held && IsPast(held) == isCooling))
        {
            state.ChangingSince += _passed;
            return state.Active;
        }

        bool condition;
        if (value is { } v && !double.IsNaN(v))
        {
            state.MissingSince = null;
            condition = IsPast(v);
        }
        else
        {
            state.MissingSince ??= input.Now;
            NoteMissing();

            // Only this sensor is gone. A cooling rule stays on, or still turns on when the last readings were past its
            // value; one that was off stays off (a sleeping graphics card has no readings either).
            condition = isCooling && (state.Active || state.ChangingSince is not null);
        }

        if (condition == state.Active)
        {
            state.ChangingSince = null;
        }
        else
        {
            state.ChangingSince ??= input.Now;
            if (input.Now - state.ChangingSince.Value >= TimeSpan.FromSeconds(Math.Max(0, rule.ForSeconds)))
            {
                state.Active = condition;
                state.ChangingSince = null;
            }
        }

        return state.Active;

        bool IsPast(double v) => rule.Trigger == TriggerKind.SensorAbove ? v >= rule.Threshold : v <= rule.Threshold;

        void NoteMissing()
        {
            if (rule.Enabled && state.MissingSince is { } since && input.Now - since >= NoteMissingAfter)
            {
                _withoutReading.Add(rule.Id);
            }
        }
    }

    /// <summary>The profile in use at the start is this rule's, and not one SpaceDeck would be on without the rule.</summary>
    private bool WasOnBefore(AutomationRule rule, AutomationSettings settings, DateTimeOffset now) =>
        settings.Enabled && rule.Enabled && _startProfile is not null && IsSame(rule.Profile, _startProfile)
        && !IsSame(_startProfile, string.IsNullOrWhiteSpace(settings.DefaultProfile) ? _baseline : settings.DefaultProfile)
        && !(_holdUntil is { } until && now < until);

    private sealed class SensorRuleState
    {
        public (string? SensorId, TriggerKind Trigger, double Threshold) Signature { get; init; }

        public bool Active { get; set; }

        public DateTimeOffset? ChangingSince { get; set; }

        /// <summary>Since when only this rule's sensor has had no reading.</summary>
        public DateTimeOffset? MissingSince { get; set; }
    }
}
