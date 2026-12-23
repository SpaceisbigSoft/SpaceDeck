using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Services;

/// <summary>
/// The new look's bar states and scales for live sensors: gathers the facts and asks <see cref="ReadingRules"/> and
/// <see cref="ReadingScale"/>, for every place that shows a reading. Full load is timed once per sensor and threshold, so
/// all places turn blue together. UI thread only. Costs nothing until something asks (the classic look never does).
/// </summary>
public static class ReadingStates
{
    private static readonly Dictionary<(string Id, int Percent), FullLoadTracker> Trackers = [];

    /// <summary>Each processor's own temperature by hardware id: every core asks for it with every reading.</summary>
    private static readonly Dictionary<string, SensorItem?> Packages = new(StringComparer.Ordinal);

    /// <summary>Per device, the near-maximum settings the lists go by (<see cref="TakeListColours"/>).</summary>
    private static Dictionary<string, SectionColours> _listColours = new(StringComparer.Ordinal);

    private static SensorStore? _store;

    /// <summary>
    /// A sensor's full load began or ended, or its bar's 100 % was learned (its id): the reading itself may have stayed the
    /// same, so ask again.
    /// </summary>
    public static event Action<string>? FullLoadChanged;

    /// <summary>Call once at startup.</summary>
    public static void Attach(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (_store is { } earlier)
        {
            earlier.ValuesApplied -= Observe;
            earlier.CatalogApplied -= Forget;
        }

        _store = store;
        Packages.Clear();
        _listColours = new(StringComparer.Ordinal);
        HighestSeenScale.Learned -= OnLearned;
        HighestSeenScale.Learned += OnLearned;
        store.ValuesApplied += Observe;
        store.CatalogApplied += Forget;
    }

    /// <summary>What the rules need to know about a sensor on a tile.</summary>
    /// <param name="tile">The tile or section showing it (its limits, scale and near-maximum settings); null = a list or a core map.</param>
    /// <param name="total">A memory reading's total; null = looked up.</param>
    public static ReadingFacts FactsOf(SensorItem sensor, TileSpec? tile = null, double? total = null)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        total ??= TotalOf(sensor);
        if (tile is { Type: not (WidgetType.Section or WidgetType.CoreMap) } && UsesHighestSeen(sensor, total))
        {
            BarLearning.Watch(sensor.Id); // sections watch the rows that have a bar themselves; a core map has no scale
        }

        var limitsFrom = sensor.Rule is null ? LimitsFrom(sensor) ?? sensor : sensor;
        return new ReadingFacts(sensor.Id, sensor.Kind, sensor.HardwareKind, sensor.OriginalName, sensor.GroupName)
        {
            Nominal = sensor.Nominal,
            Maximum = MaximumOf(sensor, total),
            MaximumIsReal = sensor.Kind == SensorKind.Fan
                ? FanScale.MaxFor(sensor).Source is FanMaxSource.Calibration or FanMaxSource.FullDuty
                : total is not null,
            Rule = limitsFrom.Rule,
            IsRuleArmed = limitsFrom.IsRuleArmed,
            TileWarning = tile?.Warning,
            TileCritical = tile?.Critical,
            TileMinimum = tile?.ScaleMin,
            TileMaximum = tile?.ScaleMax,
            Colours = tile is not null ? SectionColours.Of(tile) : _listColours.GetValueOrDefault(sensor.HardwareId, SectionColours.Default),
        };
    }

    /// <summary>
    /// Memory and drives have their warnings from the section that shows them; in the lists of the other pages they go by the
    /// same section, or a list would mark what the sidebar doesn't. Several sections: by the one that is worst now.
    /// </summary>
    internal static void TakeListColours(IReadOnlyList<ShownReading> onTiles) =>
        _listColours = onTiles.Where(r => ReadingRules.NearMaximumOf(r.Facts) == NearMaximum.FillingUp)
            .GroupBy(r => r.HardwareId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(LimitWatch.LevelOf).ThenBy(r => r.Facts.Colours.NearMax == SectionColours.Off).ThenBy(r => r.Facts.Colours.NearMaxWarn)
                    .First().Facts.Colours,
                StringComparer.Ordinal);

    /// <summary>
    /// The sensor whose limits this one is drawn with: a processor core has no alert of its own, so its mark and line follow
    /// the processor's own temperature, unless it was given a rule. It never notifies. Null = no such sensor; whoever keeps a drawing listens to its <see cref="SensorItem.Rule"/> too.
    /// </summary>
    public static SensorItem? LimitsFrom(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        if (_store is not { } store || !ReadingRules.IsCpuCore(sensor.Kind, sensor.HardwareKind, sensor.OriginalName))
        {
            return null;
        }

        if (!Packages.TryGetValue(sensor.HardwareId, out var package))
        {
            Packages[sensor.HardwareId] = package = DefaultDashboard.CpuPackage(store.Sensors, sensor.HardwareId);
        }

        return package;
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

    /// <summary>Its 100 % is the highest reading seen: clocks, currents, transfer rates, a Vcore, GB without a known total.</summary>
    private static bool UsesHighestSeen(SensorItem sensor, double? total) => sensor is { Value: not null, HasNominal: false } && sensor.Kind switch
    {
        SensorKind.Fan or SensorKind.Power => false, // scales of their own
        SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => false, // always 100
        SensorKind.Data or SensorKind.SmallData => total is null,
        _ => true,
    };

    private static void OnLearned(string id) => FullLoadChanged?.Invoke(id);

    private static double? MaximumOf(SensorItem sensor, double? total) => sensor.Kind switch
    {
        SensorKind.Fan => FanScale.MaxFor(sensor).MaxRpm,
        SensorKind.Power => PowerScale.MaxFor(sensor),
        SensorKind.Data or SensorKind.SmallData => total ?? BarPeakScale.MaxFor(sensor),
        _ => BarPeakScale.MaxFor(sensor),
    };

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

    /// <summary>A new sensor list: other processors, and no timing for sensors that are gone (one that returns starts from its history).</summary>
    private static void Forget()
    {
        Packages.Clear();
        foreach (var key in Trackers.Keys.Where(k => _store?.SensorsById.ContainsKey(k.Id) != true).ToList())
        {
            Trackers.Remove(key);
        }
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
