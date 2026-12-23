namespace SpaceDeck.Core.Model;

/// <summary>
/// The first half minute after SpaceDeck starts, the collector restarts or the PC wakes: a device that isn't there yet
/// is waited for, not called missing. Not thread-safe; times are monotonic milliseconds that count sleep too.
/// </summary>
public sealed class DeviceWait
{
    public const long DurationMs = 30_000;

    /// <summary>Checks run once a second: a gap this long means the PC slept.</summary>
    public const long SleepGapMs = 10_000;

    private long? _since;
    private long? _lastCheck;

    /// <summary>True from the start until <see cref="DurationMs"/> after the last <see cref="Begin"/> (or wake).</summary>
    public bool IsWaiting { get; private set; } = true;

    /// <summary>The collector answered, or its sources are being reopened: devices turn up from now on.</summary>
    public void Begin(long nowMs)
    {
        _since = nowMs;
        IsWaiting = true;
    }

    /// <summary>Call about once a second. Returns <see cref="IsWaiting"/>.</summary>
    public bool Check(long nowMs)
    {
        if (_since is not null && _lastCheck is { } last && nowMs - last >= SleepGapMs)
        {
            _since = nowMs;
        }

        _lastCheck = nowMs;
        IsWaiting = _since is not { } since || nowMs - since < DurationMs; // never connected: still waiting
        return IsWaiting;
    }
}
