using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Services;

/// <summary>
/// The new look's bar states and scales for live sensors: gathers the facts and asks <see cref="ReadingRules"/> and
/// <see cref="ReadingScale"/>, for every place that shows a reading. Full load is timed once per sensor and threshold, so
/// all places turn blue together. UI thread only. Costs nothing until something asks (the classic look never does).
/// </summary>
public static class ReadingStates
{
    private static readonly Dictionary<(string Id, int Percent), FullLoadTracker> Trackers = [];
    private static SensorStore? _store;

    /// <summary>A sensor's full load began or ended (its id): the reading itself may have stayed the same, so ask again.</summary>
    public static event Action<string>? FullLoadChanged;

    /// <summary>Call once at startup.</summary>
    public static void Attach(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        store.ValuesApplied += Observe;
    }

    /// <summary>What the rules need to know about a sensor on a tile.</summary>
    /// <param name="tile">The tile or section showing it (its limits, scale and near-maximum settings); null = defaults.</param>
    /// <param name="total">A memory reading's total; null = looked up.</param>
    public static ReadingFacts FactsOf(SensorItem sensor, TileSpec? tile = null, double? total = null)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        total ??= TotalOf(sensor);
        return new ReadingFacts(sensor.Id, sensor.Kind, sensor.HardwareKind, sensor.OriginalName, sensor.GroupName)
        {
            Nominal = sensor.Nominal,
            Maximum = MaximumOf(sensor, total),
            MaximumIsReal = sensor.Kind == SensorKind.Fan
                ? FanScale.MaxFor(sensor).Source is FanMaxSource.Calibration or FanMaxSource.FullDuty
                : total is not null,
            Rule = sensor.Rule ?? PackageRule(sensor),
            IsRuleArmed = sensor.IsRuleArmed,
            TileWarning = tile?.Warning,
            TileCritical = tile?.Critical,
            TileMinimum = tile?.ScaleMin,
            TileMaximum = tile?.ScaleMax,
            Colours = tile is null ? SectionColours.Default : SectionColours.Of(tile),
        };
    }

    /// <summary>
    /// A processor core has no alert of its own: its mark and line follow the package's limits. Only for drawing: it never
    /// notifies and the status line doesn't count it.
    /// </summary>
    /// <param name="package">The processor's own temperature (<see cref="DefaultDashboard.CpuPackage"/>); null = no limits.</param>
    public static ReadingFacts FactsOfCore(SensorItem core, SensorItem? package, TileSpec? tile = null)
    {
        var facts = FactsOf(core, tile);
        return core.Rule is null && package is not null ? facts with { Rule = package.Rule, IsRuleArmed = package.IsRuleArmed } : facts;
    }

    /// <summary>The bar's state now.</summary>
    public static BarDecision StateOf(SensorItem sensor, ReadingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var isFull = ReadingRules.FullLoadPercentOf(facts) is { } percent && TrackerFor(sensor, percent).IsFull;
        return ReadingRules.Decide(facts, sensor.Value, isFull);
    }

    /// <summary>The scale and the limit in words, in the unit the app shows.</summary>
    public static ReadingScale ScaleOf(ReadingFacts facts, DisplayOptions display)
    {
        ArgumentNullException.ThrowIfNull(display);
        return ReadingScale.Of(facts, display.TemperatureUnit);
    }

    private static double? MaximumOf(SensorItem sensor, double? total) => sensor.Kind switch
    {
        SensorKind.Fan => FanScale.MaxFor(sensor).MaxRpm,
        SensorKind.Power => PowerScale.MaxFor(sensor),
        SensorKind.Data or SensorKind.SmallData => total ?? BarPeakScale.MaxFor(sensor),
        _ => BarPeakScale.MaxFor(sensor),
    };

    /// <summary>A core's limits are its processor's (<see cref="ReadingRules.IsCpuCore"/>); null for any other sensor.</summary>
    private static Core.Alerts.AlertRule? PackageRule(SensorItem sensor) =>
        _store is { } store && ReadingRules.IsCpuCore(sensor.Kind, sensor.HardwareKind, sensor.OriginalName)
            ? DefaultDashboard.Pick([.. store.Sensors.Where(s => s.HardwareId == sensor.HardwareId)], HardwareKind.Cpu, SensorKind.Temperature,
                DefaultDashboard.CpuTemperatureNames, anyFallback: false)?.Rule
            : null;

    /// <summary>All of the memory that a "… Used" or "… Available" reading is a part of; null when it isn't known.</summary>
    private static double? TotalOf(SensorItem sensor)
    {
        if (_store is not { } store || sensor.Kind is not (SensorKind.Data or SensorKind.SmallData) || sensor.HardwareKind is not (HardwareKind.Gpu or HardwareKind.Memory))
        {
            return null;
        }

        var isUsed = sensor.OriginalName.Contains("Used", StringComparison.Ordinal);
        if (!isUsed && !sensor.OriginalName.Contains("Available", StringComparison.Ordinal))
        {
            return null;
        }

        float? Sibling(string word) => store.Sensors.FirstOrDefault(s => s.HardwareId == sensor.HardwareId && s.Kind == sensor.Kind
            && s.OriginalName == sensor.OriginalName.Replace(isUsed ? "Used" : "Available", word, StringComparison.Ordinal))?.Value;
        return Sibling("Total") ?? sensor.Value + Sibling(isUsed ? "Available" : "Used");
    }

    private static FullLoadTracker TrackerFor(SensorItem sensor, int percent)
    {
        if (!Trackers.TryGetValue((sensor.Id, percent), out var tracker))
        {
            // From the readings so far, so a dashboard opened in the middle of a game is blue at once.
            tracker = new FullLoadTracker();
            var maximum = Share(1, sensor);
            sensor.History.ForEach((time, value) => tracker.Update(value * maximum, percent, time));
            Trackers[(sensor.Id, percent)] = tracker;
        }

        return tracker;
    }

    private static void Observe(long timestampUnixMs)
    {
        List<string>? changed = null;
        foreach (var ((id, percent), tracker) in Trackers)
        {
            var wasFull = tracker.IsFull;
            var sensor = _store?.SensorsById.GetValueOrDefault(id);
            if (tracker.Update(sensor?.Value is { } value ? Share(value, sensor) : null, percent, timestampUnixMs) != wasFull)
            {
                (changed ??= []).Add(id);
            }
        }

        // After the loop: a listener that asks for a new threshold adds a tracker.
        foreach (var id in changed ?? [])
        {
            FullLoadChanged?.Invoke(id);
        }
    }

    private static double? Share(double value, SensorItem sensor) => value / ReadingRules.MaximumOf(FactsOf(sensor));
}
