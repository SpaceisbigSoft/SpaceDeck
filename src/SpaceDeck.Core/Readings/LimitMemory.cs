using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Readings;

/// <summary>
/// Which readings are past their limit, for the marks on screen: past it at once, back only when clearly back, by the
/// margin the alerts use (<see cref="AlertTracker.DefaultHysteresis"/>), or when it hasn't touched the limit again for
/// <see cref="Hold"/>. Without it a reading at its limit switched mark, color and words with every update. One for the whole
/// app: every place asks for the same limits and gets the same answer (<see cref="ReadingFacts.Held"/>).
/// </summary>
/// <remarks>Asking again with the same value changes nothing, so any number of places may ask. Not thread-safe.</remarks>
public sealed class LimitMemory
{
    /// <summary>
    /// How long a mark stands after the last reading that was past the limit itself, while the reading stays in the margin: 85 °C
    /// for one second and then 84 °C for hours is no warning for hours.
    /// </summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(10);

    /// <summary>Longer without a value (sleep, a restarted service) and it starts over, as <see cref="FullLoadTracker"/>: nobody knows what happened meanwhile.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    /// <summary>Only what is past a limit is kept.</summary>
    private readonly Dictionary<Key, Past> _past = [];

    /// <summary>The level the reading's mark has with this value; without one, the level it had.</summary>
    public AlertLevel LevelOf(ReadingFacts reading, double? value)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var limits = ReadingRules.LimitsInEffect(reading);
        Key? key = limits is null ? null : KeyOf(reading, limits);
        if (reading.TileWarning is null && reading.TileCritical is null)
        {
            // A sensor has one rule, its own or a borrowed one. Changed or switched off, what was past the old one is forgotten.
            foreach (var old in _past.Keys.Where(k => k.Id == reading.Id && k.Source == LimitSource.AlertRule && k != key).ToList())
            {
                _past.Remove(old);
            }
        }

        if (key is not { } now)
        {
            return AlertLevel.Normal;
        }

        var past = _past.GetValueOrDefault(now);
        if (value is not { } v || !double.IsFinite(v))
        {
            return past?.Level ?? AlertLevel.Normal; // a missed reading says neither that it is back nor that it isn't
        }

        var level = limits!.Rule.Classify(v, past?.Level ?? AlertLevel.Normal, reading.Nominal);
        if (level == AlertLevel.Normal)
        {
            _past.Remove(now);
        }
        else if (past is null)
        {
            _past[now] = new Past { Level = level, Rule = limits.Rule.Clone(), Nominal = reading.Nominal }; // a copy: the user's rule is changed in place
        }
        else
        {
            past.Level = level;
        }

        return level;
    }

    /// <summary>Call after every update. It also follows the readings that no place asks for meanwhile.</summary>
    /// <param name="nowMs">The readings' time.</param>
    /// <returns>The sensors whose level changed here, though perhaps not their reading: ask again.</returns>
    public IReadOnlyList<string> Observe(Func<string, double?> valueOf, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        List<string> changed = [];
        foreach (var (key, past) in _past.ToList())
        {
            var level = Follow(past, valueOf(key.Id), nowMs);
            if (level == past.Level)
            {
                continue;
            }

            changed.Add(key.Id);
            past.Level = level;
            if (level == AlertLevel.Normal)
            {
                _past.Remove(key);
            }
        }

        return changed;
    }

    /// <summary>Starts over, for the sensors that are gone or for all of them.</summary>
    public void Forget(Func<string, bool>? isGone = null)
    {
        foreach (var key in _past.Keys.Where(k => isGone?.Invoke(k.Id) != false).ToList())
        {
            _past.Remove(key);
        }
    }

    private static AlertLevel Follow(Past past, double? value, long nowMs)
    {
        if (past.SeenMs is not { } seen || nowMs < seen) // new, or the clock was set back
        {
            past.SeenMs = past.WarningMs = past.CriticalMs = seen = nowMs;
        }

        var isLongAgo = nowMs - seen > (long)Silence.TotalMilliseconds;
        if (value is not { } v || !double.IsFinite(v))
        {
            return isLongAgo ? AlertLevel.Normal : past.Level;
        }

        past.SeenMs = nowMs;
        var strict = past.Rule.Classify(v);
        past.WarningMs = strict >= AlertLevel.Warning ? nowMs : past.WarningMs;
        past.CriticalMs = strict >= AlertLevel.Critical ? nowMs : past.CriticalMs;
        if (isLongAgo)
        {
            return strict;
        }

        var level = past.Rule.Classify(v, past.Level, past.Nominal);
        level = level == AlertLevel.Critical && HasRunOut(past.CriticalMs) ? AlertLevel.Warning : level;
        return level == AlertLevel.Warning && HasRunOut(past.WarningMs) ? AlertLevel.Normal : level;

        bool HasRunOut(long lastMs) => nowMs - lastMs >= (long)Hold.TotalMilliseconds;
    }

    /// <summary>A section's limits by their percentages: in GB they move with the total, which is often a sum of two readings.</summary>
    private static Key KeyOf(ReadingFacts reading, ReadingLimits limits) => limits.Source == LimitSource.Section
        ? new Key(reading.Id, limits.Source, reading.Colours.NearMaxWarn, reading.Colours.NearMaxCritical, null, null)
        : new Key(reading.Id, limits.Source, limits.Rule.WarningAbove, limits.Rule.CriticalAbove, limits.Rule.WarningBelow, limits.Rule.CriticalBelow);

    private readonly record struct Key(string Id, LimitSource Source, double? WarningAbove, double? CriticalAbove, double? WarningBelow, double? CriticalBelow);

    private sealed class Past
    {
        public required AlertLevel Level { get; set; }

        public required AlertRule Rule { get; init; }

        public double? Nominal { get; init; }

        /// <summary>When it last had a value; null until the first <see cref="Observe"/>.</summary>
        public long? SeenMs { get; set; }

        /// <summary>When a reading was last past the warning, or the critical limit itself.</summary>
        public long WarningMs { get; set; }

        public long CriticalMs { get; set; }
    }
}
