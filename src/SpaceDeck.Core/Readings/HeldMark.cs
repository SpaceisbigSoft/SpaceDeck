using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Readings;

/// <summary>One reading past one limit, with the times that end its mark; <see cref="LimitMemory"/> and <see cref="HeldLevel"/> share it.</summary>
internal sealed class HeldMark
{
    public required AlertLevel Level { get; set; }

    public required AlertRule Rule { get; init; }

    public double? Nominal { get; init; }

    /// <summary>When it was last read; null until the first <see cref="Follow"/>.</summary>
    private long? _seenMs;

    /// <summary>When a reading was last past the warning, or the critical limit itself.</summary>
    private long _warningMs;

    private long _criticalMs;

    /// <summary>The level with this value at this time. The caller keeps it in <see cref="Level"/>; asking again changes nothing.</summary>
    /// <param name="isRepeated">
    /// An earlier value, shown again while a read is late: it doesn't start the time over. The mark still stands while the
    /// value shown is past the limit itself.
    /// </param>
    public AlertLevel Follow(double? value, long nowMs, bool isRepeated)
    {
        if (_seenMs is not { } seen || nowMs < seen) // new, or the clock was set back
        {
            _seenMs = _warningMs = _criticalMs = seen = nowMs;
        }

        var isLongAgo = nowMs - seen > (long)LimitMemory.Silence.TotalMilliseconds;
        if (value is not { } v || !double.IsFinite(v))
        {
            return isLongAgo ? AlertLevel.Normal : Level;
        }

        var strict = Rule.Classify(v);
        if (!isRepeated)
        {
            _seenMs = nowMs;
            _warningMs = strict >= AlertLevel.Warning ? nowMs : _warningMs;
            _criticalMs = strict >= AlertLevel.Critical ? nowMs : _criticalMs;
        }

        if (isLongAgo)
        {
            return strict;
        }

        var level = Rule.Classify(v, Level, Nominal);
        level = level == AlertLevel.Critical && HasRunOut(_criticalMs) ? AlertLevel.Warning : level;
        level = level == AlertLevel.Warning && HasRunOut(_warningMs) ? AlertLevel.Normal : level;
        return level > strict ? level : strict;

        bool HasRunOut(long lastMs) => nowMs - lastMs >= (long)LimitMemory.Hold.TotalMilliseconds;
    }
}
