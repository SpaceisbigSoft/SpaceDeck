using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Readings;

/// <summary>
/// Which readings are past their limit, for the marks on screen: past it at once, back only when clearly back, by the
/// margin the alerts use (<see cref="AlertTracker.DefaultHysteresis"/>). Without it a reading at its limit switched mark, color and
/// words with every update. One for the whole app: every place asks for the same limits and gets the same answer
/// (<see cref="ReadingFacts.Held"/>).
/// </summary>
/// <remarks>Asking again with the same value changes nothing, so any number of places may ask. Not thread-safe.</remarks>
public sealed class LimitMemory
{
    /// <summary>Only what is past a limit is kept.</summary>
    private readonly Dictionary<Key, (AlertLevel Level, AlertRule Rule)> _past = [];

    /// <summary>The level the reading's mark has with this value; without one, the level it had.</summary>
    public AlertLevel LevelOf(ReadingFacts reading, double? value)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (ReadingRules.LimitsInEffect(reading) is not { } limits)
        {
            return AlertLevel.Normal;
        }

        // A section's limits by their percentages: in GB they move with the total, which is often a sum of two readings.
        var rule = limits.Rule;
        var key = limits.Source == LimitSource.Section
            ? new Key(reading.Id, limits.Source, reading.Colours.NearMaxWarn, reading.Colours.NearMaxCritical, null, null)
            : new Key(reading.Id, limits.Source, rule.WarningAbove, rule.CriticalAbove, rule.WarningBelow, rule.CriticalBelow);
        return Follow(key, rule, _past.TryGetValue(key, out var past) ? past.Level : AlertLevel.Normal, value);
    }

    /// <summary>Call after every update: a reading that no place asks for meanwhile must not keep an old level.</summary>
    public void Observe(Func<string, double?> valueOf)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        foreach (var (key, past) in _past.ToList())
        {
            Follow(key, past.Rule, past.Level, valueOf(key.Id));
        }
    }

    /// <summary>Starts over, for the sensors that are gone or for all of them.</summary>
    public void Forget(Func<string, bool>? isGone = null)
    {
        foreach (var key in _past.Keys.Where(k => isGone?.Invoke(k.Id) != false).ToList())
        {
            _past.Remove(key);
        }
    }

    private AlertLevel Follow(Key key, AlertRule rule, AlertLevel held, double? value)
    {
        if (value is not { } v || !double.IsFinite(v))
        {
            return held; // a missed reading says neither that it is back nor that it isn't
        }

        var level = rule.Classify(v, held);
        if (level == AlertLevel.Normal)
        {
            _past.Remove(key);
        }
        else if (level != held)
        {
            _past[key] = (level, rule.Clone());
        }

        return level;
    }

    private readonly record struct Key(string Id, LimitSource Source, double? WarningAbove, double? CriticalAbove, double? WarningBelow, double? CriticalBelow);
}
