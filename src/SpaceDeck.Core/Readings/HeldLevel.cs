using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Readings;

/// <summary>
/// The level of one mark: up at once, down only when the reading is clearly back (<see cref="AlertRule.Classify(double, AlertLevel)"/>).
/// What <see cref="LimitMemory"/> is for the new look's rules, for a place that has its limits itself.
/// </summary>
/// <remarks>Asking again with the same value changes nothing. Not thread-safe.</remarks>
public sealed class HeldLevel
{
    private AlertLevel _level;
    private AlertRule? _limits;

    /// <summary>The level with this value; other limits than last time start over. Without a value it is normal, and the memory stays: a missed reading says nothing.</summary>
    public AlertLevel Next(AlertRule limits, double? value)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (value is not { } v || !double.IsFinite(v))
        {
            return AlertLevel.Normal;
        }

        var held = limits.HasSameLimits(_limits) ? _level : AlertLevel.Normal;
        var level = limits.Classify(v, held);
        if (level != _level || held != _level)
        {
            (_level, _limits) = (level, limits.Clone()); // a copy: the user's rule is changed in place
        }

        return level;
    }

    /// <summary>Starts over: the readings stopped, and nobody knows what happened meanwhile.</summary>
    public void Forget() => (_level, _limits) = (AlertLevel.Normal, null);
}
