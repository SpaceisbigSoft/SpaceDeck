using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Services;

/// <summary>Display options shared by every sensor row.</summary>
public sealed class DisplayOptions
{
    public TemperatureUnit TemperatureUnit { get; set; } = TemperatureUnit.Celsius;
}

/// <summary>How worrying a reading is. Drives accent/critical coloring of numbers and bars.</summary>
public enum ValueLevel
{
    Normal,
    Warning,
    Critical,
}

/// <summary>
/// One sensor as the UI sees it: identity from the catalog plus live value, min, max and recent history.
/// Only raises change notifications for properties whose value actually changed.
/// </summary>
public sealed class SensorItem : ObservableObject
{
    /// <summary>One hour at the default 1 s poll interval; read more often, the older samples are thinned out to an hour all the same.</summary>
    public const int HistoryCapacity = 3600;

    // Fallback warning/critical points for temperatures that have no alert rule (rules drive Level otherwise).
    private const float TemperatureWarning = 80f;
    private const float TemperatureCritical = 90f;

    private static readonly AlertRule TemperatureLimits = new() { WarningAbove = TemperatureWarning, CriticalAbove = TemperatureCritical };

    private readonly DisplayOptions _display;
    private readonly HeldLevel _held = new();
    private ValueLevel _level;
    private double _scaleMaximum;

    public SensorItem(SensorInfo info, string groupName, HardwareKind hardwareKind, DisplayOptions display)
    {
        ArgumentNullException.ThrowIfNull(info);
        _display = display;
        Id = info.Id;
        HardwareId = info.HardwareId;
        OriginalName = info.Name;
        GroupName = groupName;
        HardwareKind = hardwareKind;
        Kind = info.Kind;
        Nominal = info.NominalValue;
        Unit = info.Unit ?? "";
        IsAdvanced = info.HardwareId != "calc" && (Kind is SensorKind.Timing or SensorKind.Other
            || info.Name.Contains("Limit", StringComparison.OrdinalIgnoreCase)
            || info.Name.Contains("Resolution", StringComparison.OrdinalIgnoreCase)
            || info.Name.Contains("Distance to TjMax", StringComparison.OrdinalIgnoreCase)
            || info.Name.StartsWith("D3D ", StringComparison.Ordinal));
        _scaleMaximum = InitialScale(Kind, Nominal);
    }

    /// <summary>The unit choice this sensor's texts follow.</summary>
    internal DisplayOptions Display => _display;

    public string Id { get; }

    public string HardwareId { get; }

    /// <summary>The name shown everywhere: the user's rename, or the hardware's own name.</summary>
    public string Name => _givenName ?? AutomaticName;

    private string? _givenName;
    private string? _slotName;

    /// <summary>What it is called without a rename: a memory stick by its slot in the new look, else the hardware's own name.</summary>
    public string AutomaticName => _slotName ?? OriginalName;

    /// <summary>The name in lists and on tiles: in the new look spelled as sentences have it (<see cref="StatusNames.InList"/>), unless the user gave one.</summary>
    public string ListName => !Themes.SkinManager.NewLook || IsRenamed || HardwareId == "calc" ? Name : StatusNames.InList(AutomaticName, Kind, HardwareKind);

    /// <summary>
    /// "DIMM 2", numbered as the sidebar does (<see cref="MemorySlots.StickNames"/>); null = the hardware's own name. True when
    /// the shown name changed.
    /// </summary>
    internal bool SetSlotName(string? name)
    {
        var before = Name;
        _slotName = name;
        if (Name == before)
        {
            return false;
        }

        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ListName));
        return true;
    }

    /// <summary>The hardware's own name. Use this (not <see cref="Name"/>) to recognize sensors in code.</summary>
    public string OriginalName { get; }

    /// <summary>Hidden by the user: left out of lists and pickers, still works where already used.</summary>
    public bool IsHidden { get; private set; }

    public bool IsRenamed => _givenName is not null && (_slotName is not null || !string.Equals(_givenName, OriginalName, StringComparison.Ordinal));

    /// <summary>A scale/offset correction is applied to the readings.</summary>
    public bool HasCorrection => _correction is not null;

    /// <summary>Tooltip explaining customizations, e.g. "Originally "System Fan #1" · corrected…"; null when none.</summary>
    public string? CustomizationNote
    {
        get
        {
            var parts = new List<string>();
            if (IsRenamed)
            {
                parts.Add($"Originally \"{OriginalName}\"");
            }

            if (_correction is { } c)
            {
                parts.Add(System.FormattableString.Invariant($"corrected: reading × {c.Scale:0.####} {(c.Offset < 0 ? "−" : "+")} {Math.Abs(c.Offset):0.####}"));
            }

            if (IsHidden)
            {
                parts.Add("hidden");
            }

            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }
    }

    /// <summary>Group header, e.g. "MSI PRO Z790-A WIFI · Nuvoton NCT6687D".</summary>
    public string GroupName { get; }

    private string? _slotHeading;

    /// <summary>The heading over the sensor in the table: <see cref="GroupName"/>, with a memory stick's slot in the new look.</summary>
    public string GroupHeading => _slotHeading ?? GroupName;

    /// <summary>True when the heading changed. Lists that group by it must refresh.</summary>
    internal bool SetSlotHeading(string? heading)
    {
        var before = GroupHeading;
        _slotHeading = heading;
        if (GroupHeading == before)
        {
            return false;
        }

        OnPropertyChanged(nameof(GroupHeading));
        return true;
    }

    public HardwareKind HardwareKind { get; }

    /// <summary>The collector's base unit ("°C", "V", "RPM", "B/s"…), used for exports.</summary>
    public string Unit { get; }

    public SensorKind Kind { get; }

    /// <summary>
    /// The sparkline's minimum span for this kind of sensor: fan and pump speeds wobble by a tach step or two
    /// (3,000 ↔ 3,060 rpm) and temperatures by half a degree, which a tightly fitted sparkline draws as big swings.
    /// </summary>
    public SparklineSpan SparklineSpan => SparklineScale.For(Kind);

    public double? Nominal { get; }

    public bool HasNominal => Nominal.HasValue;

    /// <summary>A standard ATX rail (±5 % applies). False for the CMOS battery, which is judged by minimum voltage instead.</summary>
    public bool HasTolerance => Nominal is { } n && !VoltageRails.IsBattery(n);

    /// <summary>Static limits, SPD timings and per-engine counters: hidden unless "Show advanced" is on.</summary>
    public bool IsAdvanced { get; }

    private bool _isCharted;
    private AlertRule? _rule;

    /// <summary>The alert rule in effect (default or user's), set by the alert service. Drives <see cref="Level"/>.</summary>
    public AlertRule? Rule
    {
        get => _rule;
        set
        {
            _rule = value;
            OnPropertyChanged();
            UpdateLevel();
        }
    }

    /// <summary>True while this sensor is plotted on the History page (drives the picker's marker).</summary>
    public bool IsCharted
    {
        get => _isCharted;
        set => SetProperty(ref _isCharted, value);
    }

    private string? _pickerName;

    /// <summary>
    /// <see cref="ListName"/> in the lists to choose a sensor from: with the kind where its device has another kind of sensor under
    /// the same name (<see cref="SensorNames"/>). The store sets it; in the classic look it is the plain name.
    /// </summary>
    public string PickerName
    {
        get => _pickerName ?? ListName;
        internal set => SetProperty(ref _pickerName, value);
    }

    /// <summary>
    /// False for a fan whose rule has a "below" limit but which hasn't been seen above it yet, now or on an earlier day
    /// (<see cref="RememberedRpm"/>): an unused header reads 0 RPM and shouldn't alarm. Everything else is always armed.
    /// </summary>
    public bool IsRuleArmed
    {
        get
        {
            if (Kind != SensorKind.Fan || _rule is null)
            {
                return true;
            }

            var below = Math.Max(_rule.WarningBelow ?? double.MinValue, _rule.CriticalBelow ?? double.MinValue);
            return below == double.MinValue || (Max is { } max && max > below) || (RememberedRpm is { } seen && seen > below);
        }
    }

    /// <summary>A memory stick's temperature: the limits the stick reports itself, set by the alert service for the default rule.</summary>
    internal (double Warning, double Critical)? StickLimits { get; set; }

    private float? _rememberedRpm;

    /// <summary>The speed this fan has reached on this PC before, set by the alert service once it had time to spin up.</summary>
    internal float? RememberedRpm
    {
        get => _rememberedRpm;
        set
        {
            if (value != _rememberedRpm)
            {
                _rememberedRpm = value;
                UpdateLevel();
            }
        }
    }

    public float? Value { get; private set; }

    /// <summary>
    /// <see cref="Value"/> is an earlier one, shown again because a hardware read is late (<see cref="Core.Protocol.ValuesMessage.Held"/>).
    /// It is shown like any other, but alerts, what is learned and the graphs wait for the next real one.
    /// </summary>
    public bool IsRepeated { get; private set; }

    /// <summary>The time of the last update (Unix ms), also of one without a value.</summary>
    internal long UpdatedMs { get; private set; }

    /// <summary>After every update, also when nothing changed: a mark at a limit ends with time (<see cref="HeldLevel"/>).</summary>
    internal event Action? Updated;

    /// <summary><see cref="Value"/> when it was read just now; null while it is only repeated. For whatever judges or learns from it.</summary>
    public float? ValueNow => IsRepeated ? null : Value;

    /// <summary>With a repeated result of a calculated maximum or minimum: that of the inputs read now (<see cref="Core.Calculated.MarkedResult.ReadNow"/>).</summary>
    public float? ReadNow { get; private set; }

    private bool _hadReading;
    private int _missedReadings;

    /// <summary>
    /// The sensor had readings but has sent none for a few updates in a row (it shows "–"). Flagged with an advisory
    /// glyph; a sensor that never reported isn't stale.
    /// </summary>
    public bool IsStale => SensorAdvisories.IsStale(_hadReading, _missedReadings);

    /// <summary>It delivers, or did: also before this app started (then the collector has a minimum or maximum for it).</summary>
    public bool HasDelivered => _hadReading || Min is not null || Max is not null;

    /// <summary>
    /// The readings stopped, for the status line: like <see cref="IsStale"/>, but also for a sensor that was already gone
    /// when the app started.
    /// </summary>
    public bool IsLost => SensorAdvisories.IsStale(HasDelivered, _missedReadings);

    private DateTime? _lastReading;
    private bool _settling;

    /// <summary>What to say instead of the value ("No reading since 9:14 PM"…); <see cref="ReadingState.Live"/> while there is one.</summary>
    public ReadingState State { get; private set; } = ReadingState.Live;

    /// <summary>A fan's duty sensor, set with every new sensor list: tells a fan that stopped on purpose from a stalled one.</summary>
    public SensorItem? Duty { get; internal set; }

    /// <summary>A thread's load: the load of its whole core (<see cref="CoreLoads"/>), set with every new sensor list; null for anything else.</summary>
    internal SensorItem? CoreLoad { get; set; }

    /// <summary>The first half minute after a start, a collector restart or a wake (<see cref="SensorStore.IsSettling"/>).</summary>
    internal void SetSettling(bool settling)
    {
        _settling = settling;
        RefreshState();
    }

    private bool _isSwitchedOff;

    /// <summary>Reading it is switched off; one that stays in the list, a memory stick's temperature, says so.</summary>
    internal void SetSwitchedOff(bool isOff)
    {
        if (isOff != _isSwitchedOff)
        {
            _isSwitchedOff = isOff;
            RefreshState();
        }
    }

    /// <summary>Works out <see cref="State"/> again (also after midnight, when "since" gets its date).</summary>
    internal void RefreshState()
    {
        var hasValue = Value is { } v && float.IsFinite(v);
        var state = hasValue && Kind == SensorKind.Fan && Level == ValueLevel.Normal && SensorAdvisories.IsStoppedOnPurpose(Value, Duty?.Value)
            && !OriginalName.Contains("pump", StringComparison.OrdinalIgnoreCase) // a pump never stops on purpose
                ? ReadingState.StoppedFan
                : !hasValue && _isSwitchedOff ? ReadingState.SwitchedOff(null)
                : ReadingState.OfSensor(hasValue, _settling, IsLost, _lastReading, HardwareKind, DateTime.Now, t => Appearance.Time(t));
        if (state != State)
        {
            State = state;
            OnPropertyChanged(nameof(State));
        }
    }

    /// <summary>
    /// When the last good value came in (local time), also from before the app started if the collector still has it; null
    /// when it isn't known. Kept for as long as the app runs: the history forgets after an hour.
    /// </summary>
    public DateTime? LastReading => _lastReading;

    public float? Min { get; private set; }

    public float? Max { get; private set; }

    private ExtremeTimes _extremes = new();

    /// <summary>When <see cref="Min"/> was reached (local time); null when that isn't known.</summary>
    public DateTimeOffset? MinAt => LocalTime(_extremes.MinAt);

    /// <summary>When <see cref="Max"/> was reached (local time); null when that isn't known.</summary>
    public DateTimeOffset? MaxAt => LocalTime(_extremes.MaxAt);

    /// <summary>Recent samples for sparklines and charts (backfilled from the collector on connect).</summary>
    public TimeSeries History { get; } = new(HistoryCapacity, most: 4 * HistoryCapacity); // an hour at the shortest interval too

    /// <summary>Upper end of the bar/gauge scale: fixed for percentages and temperatures, grows with the session max otherwise.</summary>
    public double ScaleMaximum => _scaleMaximum;

    public ValueLevel Level => _level;

    public string DisplayValue => Kind == SensorKind.Throughput && Value is { } rate && float.IsFinite(rate) && _rateUnit is { } unit
        ? UnitFormatter.Rate(rate, unit)
        : UnitFormatter.Format(Kind, Value, _display.TemperatureUnit);

    /// <summary>The unit a transfer rate is shown in now (<see cref="UnitFormatter.RateUnitOf"/>); null without a reading.</summary>
    private int? _rateUnit;

    public string DisplayMin => UnitFormatter.Format(Kind, Min, _display.TemperatureUnit);

    public string DisplayMax => UnitFormatter.Format(Kind, Max, _display.TemperatureUnit);

    /// <summary>The value without its unit, for big-number displays: "35.0".</summary>
    public string DisplayNumber => SplitUnit(DisplayValue).Number;

    /// <summary>The unit alone: "°C".</summary>
    public string DisplayUnit => SplitUnit(DisplayValue).Unit;

    public RailStatus RailStatus => VoltageRails.Evaluate(Value, Nominal);

    /// <summary>"+0.8 %" from nominal; the classic look keeps its narrow "+0.8%".</summary>
    public string DeviationText => Themes.SkinManager.NewLook ? SpacedDeviationText : SpacedDeviationText.Replace(" ", "", StringComparison.Ordinal);

    /// <summary>"+0.8 %" in both looks, as every other percentage is written.</summary>
    internal string SpacedDeviationText =>
        HasTolerance && Nominal is { } n && Value is { } v
            ? string.Create(CultureInfo.CurrentCulture, $"{VoltageRails.Deviation(v, n) * 100:+0.0;-0.0;0.0} %")
            : "";

    /// <summary>Signed fractional deviation from nominal (0.026 = +2.6 %), or null.</summary>
    public double? Deviation => HasTolerance && Nominal is { } n && Value is { } v ? VoltageRails.Deviation(v, n) : null;

    /// <summary>
    /// Applies the user's rename / hidden / correction. A changed correction also re-maps the history and the
    /// current, min and max values, so charts don't jump.
    /// </summary>
    internal void ApplyOverride(SensorOverride? o)
    {
        var oldName = Name;
        var newCorrection = o is { HasCorrection: true } ? o.Clone() : null;
        var oldCorrection = _correction;

        if (!SameCorrection(oldCorrection, newCorrection))
        {
            float Remap(float v) => float.IsNaN(v) ? v : (float)Correct(newCorrection, Raw(oldCorrection, v));
            History.Map(Remap);
            _correction = newCorrection;
            Value = Value is { } v ? Remap(v) : null;
            _rateUnit = null; // chosen anew: another scale can be another unit
            Min = Min is { } mn ? Remap(mn) : null;
            Max = Max is { } mx ? Remap(mx) : null;
            var swapped = Min is { } a && Max is { } b && a > b;
            if (swapped)
            {
                (Min, Max) = (Max, Min); // negative scale
            }

            _extremes.Convert(Min, Max, swapped);

            OnPropertyChanged(nameof(Value));
            OnPropertyChanged(nameof(Min));
            OnPropertyChanged(nameof(Max));
            OnPropertyChanged(nameof(MinAt));
            OnPropertyChanged(nameof(MaxAt));
            OnPropertyChanged(nameof(HasCorrection));

            // Bars/gauges: start the scale over for the corrected range.
            _scaleMaximum = InitialScale(Kind, Nominal);
            GrowScale(Max);
            OnPropertyChanged(nameof(ScaleMaximum));
            if (HasNominal)
            {
                OnPropertyChanged(nameof(Deviation));
                OnPropertyChanged(nameof(DeviationText));
            }

            UpdateLevel();
        }

        _givenName = string.IsNullOrWhiteSpace(o?.Name) ? null : o!.Name;
        if (Name != oldName)
        {
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(ListName));
            OnPropertyChanged(nameof(IsRenamed));
        }

        var hidden = o?.Hidden ?? false;
        if (hidden != IsHidden)
        {
            IsHidden = hidden;
            OnPropertyChanged(nameof(IsHidden));
        }

        OnPropertyChanged(nameof(CustomizationNote));
        RefreshDisplay();
    }

    /// <summary>The current reading before the user's correction (what the hardware reports).</summary>
    public double? RawValue => ToRaw(Value);

    /// <summary>Undoes this sensor's scale/offset correction on a shown value (null for missing/NaN).</summary>
    public double? ToRaw(float? shown) => shown is { } v && !float.IsNaN(v) ? Raw(_correction, v) : null;

    /// <summary>Applies the correction to raw values from the collector (history backfill).</summary>
    internal float?[] CorrectRaw(float?[] raw)
    {
        // Exports call this from a background thread while the user may clear the correction.
        if (_correction is not { } correction)
        {
            return raw;
        }

        var result = new float?[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            result[i] = raw[i] is { } v && !float.IsNaN(v) ? (float)correction.Apply(v) : raw[i];
        }

        return result;
    }

    internal void Update(float? value, float? min, float? max, long timestampUnixMs, bool isRepeated = false, float? readNow = null)
    {
        IsRepeated = isRepeated && value is not null;
        UpdatedMs = timestampUnixMs;
        ReadNow = IsRepeated && readNow is { } now && _correction is { } correction ? (float)correction.Apply(now) : IsRepeated ? readNow : null;
        if (_correction is { } c)
        {
            value = value is { } v && !float.IsNaN(v) ? (float)c.Apply(v) : value;
            var cmin = min is { } a && !float.IsNaN(a) ? (float)c.Apply(a) : min;
            var cmax = max is { } b && !float.IsNaN(b) ? (float)c.Apply(b) : max;
            (min, max) = c.Scale < 0 ? (cmax, cmin) : (cmin, cmax);
        }

        if (!IsRepeated)
        {
            History.Add(timestampUnixMs, value);
        }

        var wasStale = IsStale;
        var hasReading = value is { } reading && float.IsFinite(reading);
        _hadReading |= hasReading;
        if (hasReading && !IsRepeated)
        {
            _lastReading = DateTimeOffset.FromUnixTimeMilliseconds(timestampUnixMs).LocalDateTime;
        }

        _missedReadings = SensorAdvisories.CountMissed(_missedReadings, hasReading);
        if (IsStale != wasStale)
        {
            OnPropertyChanged(nameof(IsStale));
        }

        SetValue(value);

        if (min != Min)
        {
            Min = min;
            OnPropertyChanged(nameof(Min));
            OnPropertyChanged(nameof(DisplayMin));
        }

        if (max != Max)
        {
            Max = max;
            OnPropertyChanged(nameof(Max));
            OnPropertyChanged(nameof(DisplayMax));
            GrowScale(max);
            UpdateLevel(); // a fan's first maximum arms its rule, also while the value stays 0
        }

        var (minAt, maxAt) = (_extremes.MinAt, _extremes.MaxAt);
        if (_extremes.Update(value, min, max, timestampUnixMs))
        {
            FindInHistory();
        }

        NotifyExtremeTimes(minAt, maxAt);

        History.IsStopped = IsLost;

        if (_held.IsMarked)
        {
            UpdateLevel(); // it can end although the value stayed the same
        }

        Updated?.Invoke();

        // Not for a sensor that stays silent: its words stay the same. A fan's duty may change while it stays at 0 RPM.
        if (hasReading ? !ReferenceEquals(State, ReadingState.Live) || Kind == SensorKind.Fan : State.HasValue)
        {
            RefreshState();
        }
    }

    /// <summary>
    /// After the collector's history was loaded: looks up when min and max were reached, and when the last reading came, where
    /// that isn't known.
    /// </summary>
    internal void FindTimes()
    {
        if (_lastReading is null && History.LastReading() is { } last)
        {
            _lastReading = DateTimeOffset.FromUnixTimeMilliseconds(last.Time).LocalDateTime; // it stopped before the app started
            RefreshState();
        }

        var (minAt, maxAt) = (_extremes.MinAt, _extremes.MaxAt);
        FindInHistory();
        NotifyExtremeTimes(minAt, maxAt);
    }

    /// <summary>Min and max were reset: their times start over too.</summary>
    internal void RestartExtremeTimes() => _extremes.Restart();

    private void FindInHistory()
    {
        if (_extremes.MinAt is not null && _extremes.MaxAt is not null)
        {
            return;
        }

        long? minAt = null, maxAt = null;
        History.ForEach((time, v) =>
        {
            minAt = v == Min ? time : minAt;
            maxAt = v == Max ? time : maxAt;
        });
        _extremes.Fill(minAt, maxAt);
    }

    private void NotifyExtremeTimes(long? minAt, long? maxAt)
    {
        if (_extremes.MinAt != minAt)
        {
            OnPropertyChanged(nameof(MinAt));
        }

        if (_extremes.MaxAt != maxAt)
        {
            OnPropertyChanged(nameof(MaxAt));
        }
    }

    private static DateTimeOffset? LocalTime(long? unixMs) =>
        unixMs is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime() : null;

    private void SetValue(float? value)
    {
        if (value == Value)
        {
            return;
        }

        Value = value;
        if (Kind == SensorKind.Throughput)
        {
            _rateUnit = value is { } rate && float.IsFinite(rate) ? UnitFormatter.RateUnitOf(rate, _rateUnit) : null;
        }

        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(DisplayValue));
        OnPropertyChanged(nameof(DisplayNumber));
        OnPropertyChanged(nameof(DisplayUnit));
        if (HasNominal)
        {
            OnPropertyChanged(nameof(RailStatus));
            OnPropertyChanged(nameof(DeviationText));
            OnPropertyChanged(nameof(Deviation));
        }

        UpdateLevel();
    }

    /// <summary>
    /// The readings stopped for every sensor (<see cref="SensorStore.IsStale"/>): no value, marked stale at once. Min, max
    /// and history stay, and the history gets a gap.
    /// </summary>
    internal void Blank()
    {
        History.AddGap();
        IsRepeated = false;
        ReadNow = null;
        _held.Forget();
        var wasStale = IsStale;
        _missedReadings = SensorAdvisories.StaleAfterMissedReadings;
        if (IsStale != wasStale)
        {
            OnPropertyChanged(nameof(IsStale));
        }

        History.IsStopped = IsLost;
        History.HasEnded = true;
        SetValue(null);
        RefreshState();
    }

    /// <summary>
    /// Continues the same sensor from an earlier catalog (a reconnect, or hardware was added), so nothing blinks or
    /// starts over. Call on a new item, after <see cref="ApplyOverride"/>.
    /// </summary>
    /// <remarks>Not when another model has the id now (a new graphics card in the old one's slot): that one starts afresh.</remarks>
    /// <param name="keepValue">False when that catalog is older than the last one: its value is long gone.</param>
    internal void ContinueFrom(SensorItem earlier, bool keepValue)
    {
        if (earlier.Id != Id || earlier.Kind != Kind || earlier.Unit != Unit || !SameCorrection(earlier._correction, _correction)
            || !TiedHardware.IsSame(earlier.GroupName, GroupName))
        {
            return;
        }

        History.CopyFrom(earlier.History);
        _hadReading = earlier._hadReading;
        _missedReadings = earlier._missedReadings;
        _lastReading = earlier._lastReading;
        _scaleMaximum = Math.Max(_scaleMaximum, earlier._scaleMaximum);
        Min = earlier.Min;
        Max = earlier.Max;
        _extremes = earlier._extremes.Copy();
        if (keepValue)
        {
            Value = earlier.Value;
            _rateUnit = earlier._rateUnit;
            IsRepeated = earlier.IsRepeated;
        }
        else
        {
            History.AddGap();
        }

        History.IsStopped = IsLost;
        UpdateLevel();
        RefreshState();
    }

    /// <summary>Re-renders all text and colors, e.g. after switching °C/°F or the skin.</summary>
    internal void RefreshDisplay()
    {
        OnPropertyChanged(nameof(DisplayValue));
        OnPropertyChanged(nameof(DisplayNumber));
        OnPropertyChanged(nameof(DisplayUnit));
        OnPropertyChanged(nameof(DisplayMin));
        OnPropertyChanged(nameof(DisplayMax));

        // Colors come from converters reading the skin; re-raising these makes bindings re-run them (skin change).
        OnPropertyChanged(nameof(Level));
        OnPropertyChanged(nameof(Kind));
        OnPropertyChanged(nameof(RailStatus));
    }

    private SensorOverride? _correction;

    private static double Correct(SensorOverride? c, double raw) => c is null ? raw : c.Apply(raw);

    private static double Raw(SensorOverride? c, double shown) => c is null || c.Scale == 0 ? shown : (shown - c.Offset) / c.Scale;

    private static bool SameCorrection(SensorOverride? a, SensorOverride? b) =>
        (a is null && b is null) || (a is not null && b is not null && a.Scale == b.Scale && a.Offset == b.Offset);

    /// <summary>What <see cref="Level"/> would be for a value, by the limits as they are now. For use on any thread.</summary>
    internal Func<float?, ValueLevel> LevelRule()
    {
        var (rule, isArmed, kind, isAdvanced, nominal) = (_rule?.Clone(), IsRuleArmed, Kind, IsAdvanced, Nominal);
        return value => LevelOf(rule, isArmed, kind, isAdvanced, nominal, value);
    }

    private static ValueLevel LevelOf(AlertRule? rule, bool isArmed, SensorKind kind, bool isAdvanced, double? nominal, float? value)
    {
        if (rule is not null && (!rule.Enabled || !rule.HasLimits))
        {
            // The user switched this sensor's alert off: no warning colors either.
            return ValueLevel.Normal;
        }

        if (rule is not null)
        {
            return isArmed && value is { } v && !float.IsNaN(v)
                ? rule.Classify(v) switch
                {
                    AlertLevel.Critical => ValueLevel.Critical,
                    AlertLevel.Warning => ValueLevel.Warning,
                    _ => ValueLevel.Normal,
                }
                : ValueLevel.Normal;
        }

        if (kind == SensorKind.Temperature && value is { } t && !isAdvanced)
        {
            return t >= TemperatureCritical ? ValueLevel.Critical : t >= TemperatureWarning ? ValueLevel.Warning : ValueLevel.Normal;
        }

        if (nominal is not null)
        {
            return VoltageRails.Evaluate(value, nominal) switch
            {
                RailStatus.Critical => ValueLevel.Critical,
                RailStatus.Warning => ValueLevel.Warning,
                _ => ValueLevel.Normal,
            };
        }

        return ValueLevel.Normal;
    }

    private void UpdateLevel()
    {
        var level = LevelOf(_rule, IsRuleArmed, Kind, IsAdvanced, Nominal, Value);

        // At its limit the mark went on and off with every reading: it stays until the reading is clearly back, or for a few seconds.
        var limits = _rule is not null ? (IsRuleArmed && _rule.Enabled ? _rule : null) : Kind == SensorKind.Temperature && !IsAdvanced ? TemperatureLimits : null;
        if (limits is not null)
        {
            level = (ValueLevel)_held.Next(limits, Value, Nominal, UpdatedMs, IsRepeated);
        }
        else
        {
            _held.Forget();
        }

        if (level != _level)
        {
            _level = level;
            OnPropertyChanged(nameof(Level));
        }
    }

    private void GrowScale(float? max)
    {
        if (Kind is SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity
            || HasNominal || max is not { } m || !float.IsFinite(m))
        {
            return;
        }

        // A misread fan register (65535 RPM) would squash bars and gauges for the rest of the session.
        if (Kind == SensorKind.Fan && m > FanScale.MaxPlausibleRpm)
        {
            return;
        }

        // Round up to a "nice" step with ~15 % headroom so bars don't sit pinned at 100 %.
        var target = NiceCeiling(m * 1.15);
        if (target > _scaleMaximum)
        {
            _scaleMaximum = target;
            OnPropertyChanged(nameof(ScaleMaximum));
        }
    }

    private static double InitialScale(SensorKind kind, double? nominal) => kind switch
    {
        SensorKind.Temperature => 100,
        SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => 100,
        SensorKind.Fan => 2000,
        SensorKind.Power => 100,
        SensorKind.Voltage when nominal is { } n => Math.Abs(n) * 1.25,
        SensorKind.Voltage => 2,
        SensorKind.Clock => 1000,
        _ => 1,
    };

    internal static double NiceCeiling(double value)
    {
        if (value <= 0 || !double.IsFinite(value))
        {
            return 1;
        }

        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (var step in new[] { 1.0, 2.0, 2.5, 5.0, 10.0 })
        {
            if (step * magnitude >= value)
            {
                return step * magnitude;
            }
        }

        return 10 * magnitude;
    }

    private static (string Number, string Unit) SplitUnit(string text)
    {
        // Not the space of "1 250 RPM": some people set that as the thousands separator in Windows.
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        while (space >= 0 && space + 1 < text.Length && char.IsAsciiDigit(text[space + 1]))
        {
            space = text.IndexOf(' ', space + 1);
        }

        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..]);
    }
}
