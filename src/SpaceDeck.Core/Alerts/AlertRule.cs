using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceDeck.Core.Alerts;

/// <summary>How worrying a reading is.</summary>
public enum AlertLevel
{
    Normal,
    Warning,
    Critical,
}

/// <summary>
/// Warning/critical limits for one sensor, in the sensor's base unit (°C, V, RPM…). Any limit may be null (off).
/// "Above" limits fire at or above the value, "below" limits at or below it.
/// </summary>
public sealed class AlertRule
{
    public string SensorId { get; set; } = "";

    public bool Enabled { get; set; } = true;

    public double? WarningAbove { get; set; }

    public double? CriticalAbove { get; set; }

    public double? WarningBelow { get; set; }

    public double? CriticalBelow { get; set; }

    public bool HasLimits => WarningAbove is not null || CriticalAbove is not null || WarningBelow is not null || CriticalBelow is not null;

    public bool HasSameLimits(AlertRule? other) => other is not null && WarningAbove == other.WarningAbove && CriticalAbove == other.CriticalAbove
        && WarningBelow == other.WarningBelow && CriticalBelow == other.CriticalBelow;

    public AlertRule Clone() => new()
    {
        SensorId = SensorId,
        Enabled = Enabled,
        WarningAbove = WarningAbove,
        CriticalAbove = CriticalAbove,
        WarningBelow = WarningBelow,
        CriticalBelow = CriticalBelow,
        OtherKeys = OtherKeys,
    };

    /// <summary>
    /// The level a value is at right now. <paramref name="hysteresis"/> (≥ 0) loosens every limit by that fraction of
    /// its magnitude; trackers use it to decide when a level has clearly ended.
    /// </summary>
    public AlertLevel Classify(double value, double hysteresis = 0) => Classify(value, hysteresis, nominal: null);

    private AlertLevel Classify(double value, double hysteresis, double? nominal)
    {
        if (!Enabled || double.IsNaN(value))
        {
            return AlertLevel.Normal;
        }

        bool AtOrAbove(double v, double? limit, double? low, double h) => limit is { } l && v >= l - Margin(l, low, nominal, h);
        bool AtOrBelow(double v, double? limit, double? high, double h) => limit is { } l && v <= l + Margin(l, high, nominal, h);

        if (AtOrAbove(value, CriticalAbove, CriticalBelow, hysteresis) || AtOrBelow(value, CriticalBelow, CriticalAbove, hysteresis))
        {
            return AlertLevel.Critical;
        }

        if (AtOrAbove(value, WarningAbove, WarningBelow, hysteresis) || AtOrBelow(value, WarningBelow, WarningAbove, hysteresis))
        {
            return AlertLevel.Warning;
        }

        return AlertLevel.Normal;
    }

    /// <summary>
    /// The level for a value whose level was <paramref name="held"/> until now: a higher one counts at once, a lower one only
    /// when the value is clearly back, by the margin that also ends an alert.
    /// </summary>
    /// <param name="nominal">A voltage rail's nominal value: back is a fifth of the way there, however large the voltage itself is.</param>
    public AlertLevel Classify(double value, AlertLevel held, double? nominal = null)
    {
        var now = Classify(value);
        if (held <= now)
        {
            return now;
        }

        var loose = Classify(value, AlertTracker.DefaultHysteresis, nominal); // never lower than now
        return loose < held ? loose : held;
    }

    /// <summary>
    /// At most a tenth of the way to the limit on the other side, or a fifth of the way to the nominal value: 2 % of 11.4 V is
    /// more than a third of what lies between a good +12 V and its limit. With 11.8 and 12.2 V the two margins would even meet, and
    /// nothing in between would count as back.
    /// </summary>
    private static double Margin(double limit, double? opposite, double? nominal, double fraction)
    {
        var margin = Math.Max(Math.Abs(limit) * fraction, fraction > 0 ? 0.01 : 0);
        margin = opposite is { } other ? Math.Min(margin, Math.Abs(limit - other) / 10) : margin;
        return nominal is { } n ? Math.Min(margin, Math.Abs(limit - n) / 5) : margin;
    }

    /// <summary>Keys a newer version wrote that this one doesn't know: kept, and written back.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherKeys { get; set; }
}

/// <summary>A sensor moving from one level to another.</summary>
public sealed record AlertTransition(string SensorId, AlertLevel From, AlertLevel To, double Value, long TimestampUnixMs)
{
    public bool IsRaise => To > From;
}

/// <summary>
/// Debounce and hysteresis for one sensor, so a reading hovering on a limit doesn't flap:
/// a higher level must hold for <see cref="RaiseSamples"/> readings in a row before it counts, and a level only ends
/// once the reading is clearly back (limits loosened by <see cref="Hysteresis"/>) for <see cref="ClearSamples"/> readings.
/// </summary>
public sealed class AlertTracker
{
    public const int DefaultRaiseSamples = 3;
    public const int DefaultClearSamples = 5;
    public const double DefaultHysteresis = 0.02;

    private int _warningRun;
    private int _criticalRun;
    private int _warningClears;
    private int _criticalClears;

    /// <summary>When the last reading or held number past a limit came.</summary>
    private long _lastPast;

    public AlertTracker(string sensorId)
    {
        SensorId = sensorId;
    }

    public string SensorId { get; }

    public AlertLevel Level { get; private set; } = AlertLevel.Normal;

    public int RaiseSamples { get; init; } = DefaultRaiseSamples;

    public int ClearSamples { get; init; } = DefaultClearSamples;

    public double Hysteresis { get; init; } = DefaultHysteresis;

    /// <summary>
    /// Feeds a number that is only shown again because a hardware read is late. It counts towards raising, twice: the collector
    /// waits a second for the read and leaves out the repeat that would follow at once. It never ends anything and takes no
    /// reading's count away. So a stuck read right after the first readings past a limit doesn't hold the alert back.
    /// </summary>
    public AlertTransition? Repeat(AlertRule rule, double? value, long timestampUnixMs)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return value is { } v && double.IsFinite(v) ? Raise(rule.Classify(v), v, timestampUnixMs, 2) : null;
    }

    /// <summary>Adds to the runs of the levels this value has reached, and raises when that is enough.</summary>
    private AlertTransition? Raise(AlertLevel now, double value, long timestampUnixMs, int count)
    {
        if (now == AlertLevel.Normal)
        {
            return null;
        }

        _lastPast = timestampUnixMs;
        _warningRun += _warningRun == 0 ? 1 : count; // the first one is only one
        if (now == AlertLevel.Critical)
        {
            _criticalRun += _criticalRun == 0 ? 1 : count;
        }

        return _criticalRun >= RaiseSamples && Level < AlertLevel.Critical ? Move(AlertLevel.Critical, value, timestampUnixMs)
            : _warningRun >= RaiseSamples && Level < AlertLevel.Warning ? Move(AlertLevel.Warning, value, timestampUnixMs)
            : null;
    }

    /// <summary>Feeds one reading. Returns a transition when the confirmed level changes, else null.</summary>
    /// <param name="intervalMs">
    /// The poll interval, when it is known: a reading that comes much later than that counts for the repeat between too
    /// (<see cref="Repeat"/>), or reads that are always slow would raise an alert later than quick ones.
    /// </param>
    public AlertTransition? Update(AlertRule? rule, double? value, long timestampUnixMs, int intervalMs = 0)
    {
        if (rule is null || !rule.Enabled || !rule.HasLimits)
        {
            // Rule removed or disabled: end any active alert straight away.
            return Reset(value ?? double.NaN, timestampUnixMs);
        }

        if (value is not { } v || double.IsNaN(v) || double.IsInfinity(v))
        {
            // No reading: neither raise nor clear.
            _warningRun = 0;
            _criticalRun = 0;
            _warningClears = 0;
            _criticalClears = 0;
            return null;
        }

        // Separate runs per level, so a reading bouncing between warning and critical still raises (to warning).
        var now = rule.Classify(v);
        _warningRun = now >= AlertLevel.Warning ? _warningRun : 0;
        _criticalRun = now >= AlertLevel.Critical ? _criticalRun : 0;
        var isLate = intervalMs > 0 && timestampUnixMs - _lastPast > intervalMs * 1.5;
        var raised = Raise(now, v, timestampUnixMs, isLate ? 2 : 1);
        if (raised is not null || now > Level)
        {
            _warningClears = 0;
            _criticalClears = 0;
            return raised;
        }

        var loose = rule.Classify(v, Hysteresis);

        // Each level by itself: four readings back at warning and one below that end the critical level, not the warning.
        _criticalClears = loose < AlertLevel.Critical ? _criticalClears + 1 : 0;
        _warningClears = loose < AlertLevel.Warning ? _warningClears + 1 : 0;
        if (Level != AlertLevel.Normal && _warningClears >= ClearSamples)
        {
            return Move(AlertLevel.Normal, v, timestampUnixMs);
        }

        return Level == AlertLevel.Critical && _criticalClears >= ClearSamples ? Move(AlertLevel.Warning, v, timestampUnixMs) : null;
    }

    private AlertTransition? Reset(double value, long timestampUnixMs)
    {
        _warningRun = 0;
        _criticalRun = 0;
        _warningClears = 0;
        _criticalClears = 0;
        return Level == AlertLevel.Normal ? null : Move(AlertLevel.Normal, value, timestampUnixMs);
    }

    private AlertTransition Move(AlertLevel to, double value, long timestampUnixMs)
    {
        var transition = new AlertTransition(SensorId, Level, to, value, timestampUnixMs);
        Level = to;

        // The runs go on: critical readings that also raised the warning count towards critical. On the way down they are 0 already.
        return transition;
    }
}
