using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Status;

/// <summary>One reading in one place on screen, with the facts its mark is decided by there.</summary>
/// <param name="HardwareId">The device it belongs to.</param>
/// <param name="Value">Null when there is none right now.</param>
public sealed record ShownReading(ReadingFacts Facts, string HardwareId, double? Value);

/// <summary>An alert as the alert service has it: raised after a few readings past the limit, ended when clearly back.</summary>
public sealed record RaisedAlert(string SensorId, AlertLevel Level, DateTime Since, bool IsSilenced = false, bool IsMonitoring = false);

/// <summary>What only the app knows of a sensor, asked for only when it is named.</summary>
/// <param name="Name">As sentences use it.</param>
/// <param name="LastValue">The reading, or the last known one.</param>
public sealed record WatchedSensor(string Name, SensorKind Kind, double? LastValue, bool IsLost = false, DateTime? LastReading = null);

/// <summary>
/// What the status line, the sidebar's header, the menu's badge and "Active now" count: every reading that has a mark on
/// screen, by the same decision (<see cref="ReadingRules.Decide"/>), and every alert. Memory, drives and single cores have a
/// mark but no alert: they are counted here and never notify. The other way round, an alert whose reading is back within its
/// limit has no mark any more: it is still listed, but not counted.
/// </summary>
/// <remarks>Not thread-safe.</remarks>
public sealed class LimitWatch
{
    private readonly AlertSpells _spells = new();
    private readonly HashSet<string> _limited = new(StringComparer.Ordinal);

    /// <summary>The sensors that had a limit at the last <see cref="Update"/>.</summary>
    public IReadOnlySet<string> Limited => _limited;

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
            var shown = new Shown(reading, limits, LevelOf(reading));
            if (!worst.TryGetValue(id, out var other) || shown.Level > other.Level
                || (shown.Level == other.Level && limits.Source == LimitSource.AlertRule && other.Limits.Source != LimitSource.AlertRule))
            {
                worst[id] = shown;
            }
        }

        // Used memory comes in GB and in percent: one problem, whichever of them is shown.
        var marked = worst.Values.Where(s => s.Level != AlertLevel.Normal).ToList();
        var twins = marked.Where(s => s.Limits.Source == LimitSource.Section)
            .GroupBy(s => s.Reading.HardwareId, StringComparer.Ordinal)
            .SelectMany(g => g.OrderByDescending(s => s.Level).ThenBy(s => s.Reading.Facts.Kind == SensorKind.Load).ThenBy(s => s.Reading.Facts.Id, StringComparer.Ordinal).Skip(1))
            .ToHashSet();
        var active = marked.Where(s => !twins.Contains(s))
            .Select(s => (s.Reading.Facts.Id, s.Level, raised.TryGetValue(s.Reading.Facts.Id, out var alert) ? alert.Since : now)).ToList();

        // Without a reading there is no mark to go by: the alert stands as it is.
        active.AddRange(alerts.Where(a => a.IsMonitoring || !worst.TryGetValue(a.SensorId, out var shown) || !HasValue(shown.Reading))
            .Select(a => (a.SensorId, a.Level, a.Since)));

        var result = new List<StatusAlert>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spell in _spells.Update(active, now))
        {
            // One that ended because its limit was taken away, or its sensor went, doesn't come back.
            if (spell.IsHeld && !raised.ContainsKey(spell.SensorId) && (!worst.TryGetValue(spell.SensorId, out var shown) || !HasValue(shown.Reading)))
            {
                continue;
            }

            Add(spell.SensorId, spell.Level, spell.Since, spell.IsHeld);
        }

        foreach (var alert in alerts.Where(a => !listed.Contains(a.SensorId)))
        {
            Add(alert.SensorId, alert.Level, alert.Since, isHeld: true);
        }

        return result;

        void Add(string id, AlertLevel level, DateTime since, bool isHeld)
        {
            listed.Add(id);
            var alert = raised.GetValueOrDefault(id);
            var shown = worst.GetValueOrDefault(id);
            if (describe(id) is not { } sensor)
            {
                return;
            }

            var facts = shown?.Reading.Facts;
            result.Add(new StatusAlert(id, sensor.Name, sensor.Kind, isHeld && alert is not null ? alert.Level : level,
                shown is not null && HasValue(shown.Reading) ? shown.Reading.Value : sensor.LastValue, shown?.Limits.Rule, since,
                IsSilenced: alert?.IsSilenced == true, sensor.IsLost, sensor.LastReading, isHeld, alert?.IsMonitoring == true)
            {
                Raised = alert?.Level ?? AlertLevel.Normal,
                IsOnlyShown = alert is null && !IsOwnRule(shown),
                Total = shown?.Limits.Source == LimitSource.Section && facts!.Kind is SensorKind.Data or SensorKind.SmallData ? ReadingRules.MaximumOf(facts) : null,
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

    /// <summary>Its alert will be raised if the reading stays; a core only borrows the processor's rule.</summary>
    private static bool IsOwnRule(Shown? shown) =>
        shown is { Limits.Source: LimitSource.AlertRule } && (shown.Limits.Rule.SensorId.Length == 0 || shown.Limits.Rule.SensorId == shown.Reading.Facts.Id);

    private static bool HasValue(ShownReading reading) => reading.Value is { } v && double.IsFinite(v);

    private sealed record Shown(ShownReading Reading, ReadingLimits Limits, AlertLevel Level);
}
