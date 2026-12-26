using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Readings;

/// <summary>
/// The level of one mark: up at once, down when the reading is clearly back or hasn't touched the limit again for
/// <see cref="LimitMemory.Hold"/>. What <see cref="LimitMemory"/> is for the new look's rules, for a place that has its limits itself.
/// </summary>
/// <remarks>Asking again with the same value and time changes nothing. Not thread-safe.</remarks>
public sealed class HeldLevel
{
    private HeldMark? _mark;

    /// <summary>A mark stands: ask again with every update, as it can end although the reading stays the same.</summary>
    public bool IsMarked => _mark is not null;

    /// <summary>The level with this value; other limits than last time start over. Without a value it is normal, and the memory stays: a missed reading says nothing.</summary>
    /// <param name="nominal">A voltage rail's nominal value.</param>
    /// <param name="nowMs">The reading's time.</param>
    /// <param name="isRepeated">An earlier value, shown again while a read is late.</param>
    public AlertLevel Next(AlertRule limits, double? value, double? nominal, long nowMs, bool isRepeated = false)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (_mark is { } old && !(limits.Enabled && limits.HasSameLimits(old.Rule)))
        {
            _mark = null;
        }

        var hasValue = value is { } v && double.IsFinite(v);
        if (_mark is null && (!hasValue || limits.Classify(value!.Value) == AlertLevel.Normal))
        {
            return AlertLevel.Normal;
        }

        _mark ??= new HeldMark { Level = AlertLevel.Normal, Rule = limits.Clone(), Nominal = nominal }; // a copy: the user's rule is changed in place
        _mark.Level = _mark.Follow(value, nowMs, isRepeated);
        if (_mark.Level != AlertLevel.Normal)
        {
            return hasValue ? _mark.Level : AlertLevel.Normal;
        }

        _mark = null;
        return AlertLevel.Normal;
    }

    /// <summary>Starts over: the readings stopped, and nobody knows what happened meanwhile.</summary>
    public void Forget() => _mark = null;
}
