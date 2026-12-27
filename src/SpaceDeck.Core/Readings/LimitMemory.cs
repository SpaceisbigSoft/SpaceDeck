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

    /// <summary>Longer without a reading (sleep, a restarted service) and it starts over, as <see cref="FullLoadTracker"/>: nobody knows what happened meanwhile.</summary>
    internal static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    /// <summary>Only what is past a limit is kept.</summary>
    private readonly Dictionary<Key, HeldMark> _past = [];

    /// <summary>The level the reading's mark has with this value; without one, the level it had.</summary>
    public AlertLevel LevelOf(ReadingFacts reading, double? value)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var limits = ReadingRules.LimitsInEffect(reading);
        Key? key = limits is null ? null : KeyOf(reading, limits);
        if (reading.TileWarning is null && reading.TileCritical is null)
        {
            // A sensor has one rule, its own or a borrowed one. Changed or switched off, what was past the old one is forgotten.
            // A plain loop: hundreds ask with every update, and a query made its objects each time. Removing meanwhile is allowed.
            foreach (var old in _past.Keys)
            {
                if (old.Id == reading.Id && old.Source == LimitSource.AlertRule && old != key)
                {
                    _past.Remove(old);
                }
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
            _past[now] = new HeldMark { Level = level, Rule = limits.Rule.Clone(), Nominal = reading.Nominal }; // a copy: the user's rule is changed in place
        }
        else
        {
            past.Level = level;
        }

        return level;
    }

    /// <summary>Call after every update. It also follows the readings that no place asks for meanwhile.</summary>
    /// <param name="nowMs">The readings' time.</param>
    /// <param name="isRepeated">Its value is an earlier one, shown again while a read is late: that is no reading past the limit.</param>
    /// <returns>The sensors whose level changed here, though perhaps not their reading: ask again.</returns>
    public IReadOnlyList<string> Observe(Func<string, double?> valueOf, long nowMs, Func<string, bool>? isRepeated = null)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        List<string> changed = [];
        foreach (var (key, past) in _past.ToList())
        {
            var level = past.Follow(valueOf(key.Id), nowMs, isRepeated?.Invoke(key.Id) == true);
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

    /// <summary>A section's limits by their percentages: in GB they move with the total, which is often a sum of two readings.</summary>
    private static Key KeyOf(ReadingFacts reading, ReadingLimits limits) => limits.Source == LimitSource.Section
        ? new Key(reading.Id, limits.Source, reading.Colours.NearMaxWarn, reading.Colours.NearMaxCritical, null, null)
        : new Key(reading.Id, limits.Source, limits.Rule.WarningAbove, limits.Rule.CriticalAbove, limits.Rule.WarningBelow, limits.Rule.CriticalBelow);

    private readonly record struct Key(string Id, LimitSource Source, double? WarningAbove, double? CriticalAbove, double? WarningBelow, double? CriticalBelow);
}
