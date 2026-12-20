using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Alerts;

/// <summary>
/// Decides which readings may count for alerts. Sensor chips need a while after the PC wakes: on 2026-12-14 three rails
/// read 0 V for 13 seconds and raised three critical alerts. So nothing counts for <see cref="WakeGraceMs"/> after a
/// wake, and a rail at exactly 0 V counts only once it has stayed there for <see cref="ZeroVoltsMs"/> (a PC that keeps
/// running has its rails; a rail or sensor that really is dead still raises its alert, a minute later).
/// Times are the readings' own timestamps.
/// </summary>
public sealed class ReadingGuard
{
    public const long WakeGraceMs = 20_000;
    public const long ZeroVoltsMs = 60_000;

    /// <summary>A hole this long in the readings is a sleep too (Windows doesn't announce every wake).</summary>
    public const long SleepGapMs = 60_000;

    private readonly Dictionary<string, long> _zeroSince = new(StringComparer.Ordinal);
    private long? _last;
    private long? _wokeAt;
    private volatile bool _resumed;
    private bool _settling;

    /// <summary>The PC just woke up: the latest readings are from before the sleep, or too soon after it to count.</summary>
    public bool IsSettling => _resumed || _settling;

    /// <summary>Windows said the PC woke up; the grace starts with the next frame. Any thread.</summary>
    public void Resumed() => _resumed = true;

    /// <summary>Call once per set of readings, before <see cref="Counts"/>.</summary>
    public void Frame(long nowMs)
    {
        if (_resumed || (_last is { } last && nowMs - last >= SleepGapMs))
        {
            _resumed = false;
            _wokeAt = nowMs;
            _zeroSince.Clear();
        }

        _last = nowMs;

        // A clock set back must not stretch the grace.
        _settling = _wokeAt is { } woke && nowMs >= woke && nowMs - woke < WakeGraceMs;
    }

    /// <summary>False while this reading should neither raise nor clear an alert. Call for every watched sensor.</summary>
    /// <param name="raw">The reading before the user's correction.</param>
    public bool Counts(string id, SensorKind kind, double? raw, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (kind != SensorKind.Voltage || raw is not { } volts || Math.Abs(volts) > 0.0005) // rounding left by a correction
        {
            _zeroSince.Remove(id);
            return !IsSettling;
        }

        if (!_zeroSince.TryGetValue(id, out var since) || nowMs < since)
        {
            _zeroSince[id] = since = nowMs;
        }

        return !IsSettling && nowMs - since >= ZeroVoltsMs;
    }
}
