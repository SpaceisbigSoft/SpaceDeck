using System.ComponentModel;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Services;

/// <summary>
/// The new look's bar states and scales for live sensors: gathers the facts and asks <see cref="ReadingRules"/> and
/// <see cref="ReadingScale"/>, for every place that shows a reading. Full load is timed once per sensor and threshold, so
/// all places turn blue together, and what is past a limit is remembered once per sensor and limit. UI thread only. Costs nothing until something asks (the classic look never does).
/// </summary>
public static class ReadingStates
{
    private static readonly Dictionary<(string Id, int Percent), FullLoadTracker> Trackers = [];

    /// <summary>Which readings are past a limit, so a mark goes only once the reading is clearly back.</summary>
    private static readonly LimitMemory Limits = new();

    /// <summary>Each processor's own temperature by hardware id: every core asks for it with every reading.</summary>
    private static readonly Dictionary<string, SensorItem?> Packages = new(StringComparer.Ordinal);

    /// <summary>Each processor's and graphics card's own load by hardware id, for its power's full load.</summary>
    private static readonly Dictionary<string, SensorItem?> Loads = new(StringComparer.Ordinal);

    /// <summary>Per device, the near-maximum settings the lists go by (<see cref="TakeListColours"/>).</summary>
    private static Dictionary<string, SectionColours> _listColours = new(StringComparer.Ordinal);

    private static SensorStore? _store;

    /// <summary>
    /// A sensor's full load or its words began or ended, its mark ran out (<see cref="LimitMemory.Hold"/>), or its bar's 100 % was learned (its id): the reading itself may have stayed the
    /// same, so ask again.
    /// </summary>
    public static event Action<string>? FullLoadChanged;

    /// <summary><see cref="IsLostProblem"/> may have changed for sensors whose own state stayed the same.</summary>
    public static event Action? LostChanged;

    /// <summary>Call once at startup.</summary>
    public static void Attach(SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (_store is { } earlier)
        {
            earlier.ValuesApplied -= Observe;
            earlier.CatalogApplied -= Forget;
            earlier.PropertyChanged -= OnStoreChanged;
        }

        _store = store;
        Packages.Clear();
        Loads.Clear();
        _listColours = new(StringComparer.Ordinal);
        Limits.Forget();
        HighestSeenScale.Learned -= OnLearned;
        HighestSeenScale.Learned += OnLearned;
        store.ValuesApplied += Observe;
        store.CatalogApplied += Forget;
        store.PropertyChanged += OnStoreChanged;
    }

    /// <summary>Its reading stopped and that is a problem (<see cref="LostReadings"/>): it has the triangle. Not while all are stopped: the status line says so once.</summary>
    public static bool IsLostProblem(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        return sensor.State.Kind == ReadingStateKind.NoReading && _store?.IsStale != true
            && LostReadings.IsProblem(sensor.HardwareKind, sensor.HardwareId, sensor.Kind, _store?.SourceStatuses ?? [], _store?.CollectorStatus);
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
        var range = sensor.HasNominal ? null : BarPeakScale.RangeFor(sensor);
        var facts = new ReadingFacts(sensor.Id, sensor.Kind, sensor.HardwareKind, sensor.OriginalName, sensor.GroupName)
        {
            Nominal = sensor.Nominal,
            Minimum = range?.Start,
            Maximum = range?.End ?? MaximumOf(sensor, total),
            MaximumIsReal = sensor.Kind switch
            {
                SensorKind.Fan => FanScale.MaxFor(sensor).Source is FanMaxSource.Calibration or FanMaxSource.FullDuty,
                SensorKind.Power => PowerScale.IsReal(sensor),
                _ => total is not null,
            },
            Rule = limitsFrom.Rule,
            IsRuleArmed = limitsFrom.IsRuleArmed,
            TileWarning = tile?.Warning,
            TileCritical = tile?.Critical,
            TileMinimum = tile?.ScaleMin,
            TileMaximum = tile?.ScaleMax,
            Colours = tile is not null ? SectionColours.Of(tile) : _listColours.GetValueOrDefault(sensor.HardwareId, SectionColours.Default),
        };
        var held = Limits.LevelOf(facts, sensor.Value);
        return held == facts.Held ? facts : facts with { Held = held }; // hundreds with every update, almost all normal: no second copy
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

    /// <summary>The load of the whole processor or graphics card a sensor belongs to; null when it reports none.</summary>
    internal static SensorItem? LoadOf(SensorItem sensor)
    {
        if (_store is not { } store || sensor.HardwareKind is not (HardwareKind.Cpu or HardwareKind.Gpu))
        {
            return null;
        }

        if (!Loads.TryGetValue(sensor.HardwareId, out var load))
        {
            string[] names = sensor.HardwareKind == HardwareKind.Cpu ? ["CPU Total"] : ["GPU Core", "D3D 3D"];
            Loads[sensor.HardwareId] = load = DefaultDashboard.Pick([.. store.Sensors.Where(s => s.HardwareId == sensor.HardwareId)],
                sensor.HardwareKind, SensorKind.Load, names, anyFallback: false);
        }

        return load;
    }

    /// <summary>The bar's state now.</summary>
    public static BarDecision StateOf(SensorItem sensor, ReadingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var isFull = ReadingRules.FullLoadPercentOf(facts) is { } percent && TrackerFor(sensor, percent).IsFull;
        return ReadingRules.Decide(facts, sensor.Value, isFull);
    }

    /// <summary>
    /// The state in words. The colour waits a few seconds before it goes, the words don't: "Full load" beside 67 % looked
    /// wrong (owner, 2026-12-23). They come back only at the threshold (<see cref="FullLoadTracker.HasWords"/>).
    /// </summary>
    public static string WordsOf(BarState state, SensorItem sensor, ReadingFacts facts)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        return state == BarState.FullLoad && !HasFullLoadWords(sensor, facts) ? "" : ReadingRules.TextOf(state, sensor.Kind);
    }

    private static bool HasFullLoadWords(SensorItem sensor, ReadingFacts facts) =>
        ReadingRules.FullLoadPercentOf(facts) is { } percent
            && TrackerFor(sensor, percent).HasWordsAt(
                ReadingRules.FullLoadShareOf(facts, sensor.Value, sensor.Kind == SensorKind.Power ? LoadOf(sensor)?.Value : null), percent, sensor.Kind == SensorKind.Fan);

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
        SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => false, // fixed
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

    /// <summary>
    /// What gives all of the memory that a "… Used" or "… Available" reading is a part of: a sensor for the total, else the
    /// other part. A drawing listens to that one: it changes a moment after the reading itself, and the sum of both is only right then.
    /// </summary>
    internal static (SensorItem? Total, SensorItem? Other) MemoryPartsOf(SensorItem sensor)
    {
        if (_store is not { } store || sensor.Kind is not (SensorKind.Data or SensorKind.SmallData) || sensor.HardwareKind is not (HardwareKind.Gpu or HardwareKind.Memory))
        {
            return default;
        }

        var isUsed = sensor.OriginalName.Contains("Used", StringComparison.Ordinal);
        if (!isUsed && !sensor.OriginalName.Contains("Available", StringComparison.Ordinal))
        {
            return default;
        }

        SensorItem? Sibling(string word) => store.Sensors.FirstOrDefault(s => s.HardwareId == sensor.HardwareId && s.Kind == sensor.Kind
            && s.OriginalName == sensor.OriginalName.Replace(isUsed ? "Used" : "Available", word, StringComparison.Ordinal));
        return (Sibling("Total"), Sibling(isUsed ? "Available" : "Used"));
    }

    /// <summary>From the last readings once they stopped: how much memory there is stays known, and with it the empty ruler and its limit.</summary>
    private static double? TotalOf(SensorItem sensor)
    {
        var (total, other) = MemoryPartsOf(sensor);
        return Last(total) ?? Last(sensor) + Last(other);

        static float? Last(SensorItem? part) => part?.Value ?? part?.History.LastReading()?.Value;
    }

    private static FullLoadTracker TrackerFor(SensorItem sensor, int percent)
    {
        if (!Trackers.TryGetValue((sensor.Id, percent), out var tracker))
        {
            // From the readings so far, so a dashboard opened in the middle of a game is blue at once.
            tracker = new FullLoadTracker();
            var facts = FactsOf(sensor);
            Dictionary<long, float> loads = [];
            if (sensor.Kind == SensorKind.Power)
            {
                LoadOf(sensor)?.History.ForEach((time, value) => loads[time] = value);
            }

            sensor.History.ForEach((time, value) => tracker.Update(
                ReadingRules.FullLoadShareOf(facts, value, loads.TryGetValue(time, out var load) ? load : null), percent, time, ReadingRules.IsStopped(sensor.Kind, value), sensor.Kind == SensorKind.Fan));
            Trackers[(sensor.Id, percent)] = tracker;
        }

        return tracker;
    }

    /// <summary>A new sensor list: other processors, and no timing for sensors that are gone (one that returns starts from its history).</summary>
    private static void Forget()
    {
        Packages.Clear();
        Loads.Clear();
        foreach (var key in Trackers.Keys.Where(k => _store?.SensorsById.ContainsKey(k.Id) != true).ToList())
        {
            Trackers.Remove(key);
        }

        Limits.Forget(id => _store?.SensorsById.ContainsKey(id) != true);
    }

    private static void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.IsStale) or nameof(SensorStore.SourceStatuses))
        {
            if (_store?.IsStale == true)
            {
                Limits.Forget(); // nobody knows what happened meanwhile
            }

            LostChanged?.Invoke();
        }
    }

    private static void Observe(long timestampUnixMs)
    {
        List<string> changed = [.. Limits.Observe(id => _store?.SensorsById.GetValueOrDefault(id)?.Value, timestampUnixMs,
            id => _store?.SensorsById.GetValueOrDefault(id)?.IsRepeated == true)];
        foreach (var ((id, percent), tracker) in Trackers)
        {
            var before = (tracker.IsFull, tracker.HasWords);
            var sensor = _store?.SensorsById.GetValueOrDefault(id);
            var share = sensor is null ? null
                : ReadingRules.FullLoadShareOf(FactsOf(sensor), sensor.Value, sensor.Kind == SensorKind.Power ? LoadOf(sensor)?.Value : null);
            tracker.Update(share, percent, timestampUnixMs, sensor is not null && ReadingRules.IsStopped(sensor.Kind, sensor.Value),
                sensor?.Kind == SensorKind.Fan);
            if ((tracker.IsFull, tracker.HasWords) != before)
            {
                changed.Add(id);
            }
        }

        // After the loop: a listener that asks for a new threshold adds a tracker.
        foreach (var id in changed)
        {
            FullLoadChanged?.Invoke(id);
        }
    }
}
