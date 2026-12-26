using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Status;

/// <summary>One reading in one place on screen, with the facts its mark is decided by there.</summary>
/// <param name="HardwareId">The device it belongs to.</param>
/// <param name="Value">Null when there is none right now.</param>
public sealed record ShownReading(ReadingFacts Facts, string HardwareId, double? Value)
{
    /// <summary>An earlier value shown again, because a hardware read is late: it neither starts nor ends what is counted.</summary>
    public bool IsRepeated { get; init; }
}

/// <summary>An alert as the alert service has it: raised after a few readings past the limit, ended when clearly back.</summary>
public sealed record RaisedAlert(string SensorId, AlertLevel Level, DateTime Since, bool IsSilenced = false, bool IsMonitoring = false);

/// <summary>What only the app knows of a sensor, asked for only when it is named.</summary>
/// <param name="Name">As sentences use it.</param>
/// <param name="LastValue">The reading, or the last known one.</param>
public sealed record WatchedSensor(string Name, SensorKind Kind, double? LastValue, bool IsLost = false, DateTime? LastReading = null);

/// <summary>
/// What the status line, the sidebar's header, the menu's badge and "Active now" count: the readings that have a mark on
/// screen, by the same decision (<see cref="ReadingRules.Decide"/>), and every alert. Memory, drives and single cores have a
/// mark but no alert: they are counted here and never notify. The other way round, an alert whose reading is back within its
/// limit has no mark any more: it is still listed, but not counted.
/// </summary>
/// <remarks>
/// <para>A mark comes with the first reading past its limit and stays until it is clearly back (<see cref="LimitMemory"/>). What is
/// counted changes only once that has lasted for <see cref="Stays"/>, and a count begins only with a reading that is itself past the
/// limit, not one that merely still has its mark: a processor under load touches its limit for a second again and again. Meanwhile, and for
/// <see cref="Quiet"/> after, <see cref="HasUncounted"/> keeps the top from saying that nothing is past a limit.</para>
/// <para>All cores of a processor that only borrow its limit count as one, named after one of the worst; so do the readings
/// of one memory.</para>
/// <para>Not thread-safe.</para>
/// </remarks>
public sealed class LimitWatch
{
    /// <summary>As long as an alert's three readings take at one a second.</summary>
    public static readonly TimeSpan ShortestStay = TimeSpan.FromSeconds(3);

    /// <summary>How long the words stay careful after a short crossing, so they don't change with every reading.</summary>
    public static readonly TimeSpan Quiet = AlertSpells.Quiet;

    private readonly AlertSpells _spells = new();
    private readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);
    private DateTime? _uncountedAt;
    private readonly HashSet<string> _limited = new(StringComparer.Ordinal);

    /// <summary>The sensors that had a limit at the last <see cref="Update"/>.</summary>
    public IReadOnlySet<string> Limited => _limited;

    /// <summary>How long a reading must be past its limit to be counted, and back within it to be dropped. Longer than one poll.</summary>
    public TimeSpan Stays { get; set; } = ShortestStay;

    /// <summary>Something is marked on screen, or was a moment ago, that isn't counted.</summary>
    public bool HasUncounted => _uncountedAt is not null;

    /// <summary>The same for this moment alone: the reading named as back within its limit may be the one from a moment ago.</summary>
    public bool HasUncountedNow { get; private set; }

    /// <summary>Call with every reading.</summary>
    /// <param name="readings">Every place that shows a reading; a sensor may come several times, with other limits.</param>
    public IReadOnlyList<StatusAlert> Update(
        IReadOnlyList<ShownReading> readings, IReadOnlyList<RaisedAlert> alerts, DateTime now, Func<string, WatchedSensor?> describe)
    {
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(describe);
        var raised = alerts.ToDictionary(a => a.SensorId, StringComparer.Ordinal);
        var worst = new Dictionary<string, Shown>(StringComparer.Ordinal);
        _limited.Clear();
        foreach (var reading in readings)
        {
            if (ReadingRules.LimitsOf(reading.Facts) is not { } limits)
            {
                continue;
            }

            var id = reading.Facts.Id;
            _limited.Add(id);
            var shown = new Shown(reading, limits, LevelOf(reading), StrictLevelOf(reading));
            if (!worst.TryGetValue(id, out var other) || shown.Level > other.Level || (shown.Level == other.Level && shown.Strict > other.Strict)
                || (shown.Level == other.Level && shown.Strict == other.Strict && limits.Source == LimitSource.AlertRule && other.Limits.Source != LimitSource.AlertRule))
            {
                worst[id] = shown;
            }
        }

        // Used memory comes in GB and in percent, and a processor's cores are hot together: one problem each.
        var groups = worst.Values.GroupBy(s => KeyOf(s, raised)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var gone in _items.Keys.Where(k => !groups.ContainsKey(k)).ToList())
        {
            _items.Remove(gone); // its limit was taken away, or its sensor went
        }

        var active = new List<(string Key, AlertLevel Level, DateTime Since)>();
        var isUncounted = false;
        foreach (var (key, shown) in groups)
        {
            var alert = raised.GetValueOrDefault(key);
            var level = shown.Max(s => s.Level);
            var strict = shown.Max(s => s.Strict);
            if (!_items.TryGetValue(key, out var item))
            {
                _items[key] = item = new Item();
            }

            var isRepeated = shown.TrueForAll(s => s.Reading.IsRepeated);
            item.Warning.Update(strict >= AlertLevel.Warning, level >= AlertLevel.Warning, alert?.Level >= AlertLevel.Warning, now, Stays, isRepeated);
            item.Critical.Update(strict >= AlertLevel.Critical, level >= AlertLevel.Critical, alert?.Level >= AlertLevel.Critical, now, Stays, isRepeated);
            var counted = item.Critical.IsOn ? AlertLevel.Critical : item.Warning.IsOn ? AlertLevel.Warning : AlertLevel.Normal;
            item.IsJustBack = counted != AlertLevel.Normal && strict < counted && now - (counted == AlertLevel.Critical ? item.Critical : item.Warning).LastPast >= Stays;
            isUncounted |= level != AlertLevel.Normal && counted == AlertLevel.Normal;

            // The one named stays while it is among the worst: the hottest core changes with every reading.
            if (item.Named is not { } named || (level != AlertLevel.Normal && !shown.Exists(s => s.Reading.Facts.Id == named && s.Level == level)))
            {
                item.Named = shown.OrderByDescending(s => s.Level).ThenBy(s => s.Reading.Facts.Kind == SensorKind.Load)
                    .ThenByDescending(s => s.Reading.Facts.Kind == SensorKind.Temperature ? s.Reading.Value : null)
                    .ThenBy(s => s.Reading.Facts.Id, StringComparer.Ordinal).First().Reading.Facts.Id;
            }

            if (counted != AlertLevel.Normal && (alert is null || shown.Exists(s => HasValue(s.Reading))))
            {
                active.Add((key, counted, alert?.Since ?? (counted == AlertLevel.Critical ? item.Critical : item.Warning).Since));
            }
        }

        HasUncountedNow = isUncounted;
        _uncountedAt = isUncounted ? now : _uncountedAt is { } at && now >= at && now - at < Quiet ? at : null;

        // Without a reading there is no mark to go by: the alert stands as it is.
        active.AddRange(alerts.Where(a => a.IsMonitoring || !worst.TryGetValue(a.SensorId, out var shown) || !HasValue(shown.Reading))
            .Select(a => (a.SensorId, a.Level, a.Since)));

        var result = new List<StatusAlert>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spell in _spells.Update(active, now))
        {
            var id = _items.TryGetValue(spell.SensorId, out var item) ? item.Named! : spell.SensorId;

            // One that ended because its limit was taken away, or its sensor went, doesn't come back.
            if (spell.IsHeld && !raised.ContainsKey(id) && (!worst.TryGetValue(id, out var shown) || !HasValue(shown.Reading)))
            {
                continue;
            }

            Add(id, spell.Level, spell.Since, spell.IsHeld, item?.IsJustBack == true);
        }

        foreach (var alert in alerts.Where(a => !listed.Contains(a.SensorId)))
        {
            Add(alert.SensorId, alert.Level, alert.Since, isHeld: true);
        }

        return result;

        void Add(string id, AlertLevel level, DateTime since, bool isHeld, bool isJustBack = false)
        {
            listed.Add(id);
            var alert = raised.GetValueOrDefault(id);
            var shown = worst.GetValueOrDefault(id);
            if (describe(id) is not { } sensor)
            {
                return;
            }

            var facts = shown?.Reading.Facts;
            var bySection = shown?.Limits.Source == LimitSource.Section;
            result.Add(new StatusAlert(id, sensor.Name, sensor.Kind, isHeld && alert is not null ? alert.Level : level,
                shown is not null && HasValue(shown.Reading) ? shown.Reading.Value : sensor.LastValue, shown?.Limits.Rule, since,
                IsSilenced: alert?.IsSilenced == true, sensor.IsLost, sensor.LastReading, isHeld, alert?.IsMonitoring == true)
            {
                Raised = alert?.Level ?? AlertLevel.Normal,
                IsJustBack = isJustBack,
                IsOnlyShown = alert is null && !IsOwnRule(shown),
                IsSectionLimit = alert is null && bySection,
                IsOneOfTheCores = shown is not null && IsBorrowingCore(shown, raised),
                Total = bySection && facts!.Kind is SensorKind.Data or SensorKind.SmallData ? ReadingRules.MaximumOf(facts) : null,
            });
        }
    }

    /// <summary>The level of the mark this reading has on screen.</summary>
    public static AlertLevel LevelOf(ShownReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        return ReadingRules.Decide(reading.Facts, reading.Value, isFullLoad: false).State switch
        {
            BarState.Critical => AlertLevel.Critical,
            BarState.Warning => AlertLevel.Warning,
            _ => AlertLevel.Normal,
        };
    }

    /// <summary>The level of the reading itself, whatever mark it still has.</summary>
    private static AlertLevel StrictLevelOf(ShownReading reading) =>
        LevelOf(reading.Facts.Held == AlertLevel.Normal ? reading : reading with { Facts = reading.Facts with { Held = AlertLevel.Normal } });

    /// <summary>Its alert will be raised if the reading stays; a core only borrows the processor's rule.</summary>
    private static bool IsOwnRule(Shown? shown) =>
        shown is { Limits.Source: LimitSource.AlertRule } && (shown.Limits.Rule.SensorId.Length == 0 || shown.Limits.Rule.SensorId == shown.Reading.Facts.Id);

    /// <summary>What counts as one item: an alert always does by itself.</summary>
    private static string KeyOf(Shown shown, Dictionary<string, RaisedAlert> raised) =>
        raised.ContainsKey(shown.Reading.Facts.Id) ? shown.Reading.Facts.Id
        : shown.Limits.Source == LimitSource.Section ? "memory of " + shown.Reading.HardwareId
        : IsBorrowingCore(shown, raised) ? "cores of " + shown.Reading.HardwareId
        : shown.Reading.Facts.Id;

    /// <summary>A core without a limit rule of its own: with one it is an alert like any other.</summary>
    private static bool IsBorrowingCore(Shown shown, Dictionary<string, RaisedAlert> raised) =>
        ReadingRules.IsCpuCore(shown.Reading.Facts.Kind, shown.Reading.Facts.Hardware, shown.Reading.Facts.Name)
        && !raised.ContainsKey(shown.Reading.Facts.Id) && !IsOwnRule(shown);

    private static bool HasValue(ShownReading reading) => reading.Value is { } v && double.IsFinite(v);

    private sealed record Shown(ShownReading Reading, ReadingLimits Limits, AlertLevel Level, AlertLevel Strict);

    /// <summary>What is counted as one.</summary>
    private sealed class Item
    {
        public Stay Warning { get; } = new();

        public Stay Critical { get; } = new();

        /// <summary><see cref="StatusAlert.IsJustBack"/>.</summary>
        public bool IsJustBack { get; set; }

        /// <summary>The sensor its sentence is about.</summary>
        public string? Named { get; set; }
    }

    /// <summary>Past a limit, changed only by what lasts. The first look counts at once: there is nothing to compare it with.</summary>
    private sealed class Stay
    {
        private bool? _isOn;
        private DateTime? _otherSince;

        public bool IsOn => _isOn == true;

        /// <summary>When the reading crossed the limit, not when it was counted.</summary>
        public DateTime Since { get; private set; }

        /// <summary>When a reading was last past the limit itself.</summary>
        public DateTime LastPast { get; private set; }

        /// <param name="isStrict">The reading is past the limit now.</param>
        /// <param name="isMarked">Or it still has its mark: enough to go on counting, not to begin.</param>
        public void Update(bool isStrict, bool isMarked, bool isRaised, DateTime now, TimeSpan stays, bool isRepeated)
        {
            LastPast = isStrict || now < LastPast ? now : LastPast;
            if (isRepeated && _isOn is not null)
            {
                return; // the next real reading decides, with the time since the crossing
            }

            var isPast = _isOn is null ? isStrict : isMarked;
            if (_isOn == false && isMarked && !isStrict && !isRaised)
            {
                return; // touched for a moment: only another reading past the limit, while the mark stands, makes it last
            }

            if (_isOn == isPast)
            {
                _otherSince = null;
                return;
            }

            if (_otherSince is not { } since || now < since) // the clock was set back
            {
                _otherSince = since = now;
            }

            if (_isOn is null || now - since >= stays || (isPast && isRaised))
            {
                _isOn = isPast;
                Since = isPast ? since : Since;
                _otherSince = null;
            }
        }
    }
}
