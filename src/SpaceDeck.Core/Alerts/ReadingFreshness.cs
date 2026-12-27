namespace SpaceDeck.Core.Alerts;

/// <summary>
/// The one rule for "the readings stopped": none for max(8 s, 3 polls), or disconnected for 5 s. So a quick reconnect or
/// a late frame changes nothing. Time the app itself wasn't running (a stall, the PC asleep) doesn't count: after a gap
/// between checks the readings get the full time again to come back.
/// </summary>
/// <remarks>Not thread-safe. Times are monotonic milliseconds; the wall clock is only kept to show "since".</remarks>
public sealed class ReadingFreshness
{
    /// <summary>How long a lost connection may take to come back.</summary>
    public const long ReconnectMs = 5_000;

    /// <summary>
    /// The shortest silence that counts while connected. A busy PC can hold the whole collector up for 7 s (2026-12-26): with
    /// 5 s here every number on screen went away for a moment.
    /// </summary>
    public const long MinimumMs = 8_000;

    /// <summary>Checks run once a second: a longer gap than this means the app was stalled or the PC slept.</summary>
    public const long MaxCheckGapMs = 3_000;

    private long? _lastCheck;
    private long _quietSince;
    private long? _disconnectedSince;
    private bool _armed;
    private DateTimeOffset _lastReading;

    /// <summary>The readings stopped. False until the first connection: then nothing has stopped yet.</summary>
    public bool IsStale { get; private set; }

    /// <summary>When the last reading came in, while <see cref="IsStale"/>; null otherwise.</summary>
    public DateTimeOffset? StaleSince => IsStale ? _lastReading : null;

    /// <summary>How long readings may stay away at this poll interval.</summary>
    public static long LimitMs(int pollIntervalMs) => Math.Max(MinimumMs, 3L * pollIntervalMs);

    /// <summary>Readings arrived: fresh again at once.</summary>
    public void DataArrived(long nowMs, DateTimeOffset at)
    {
        _armed = true;
        _quietSince = nowMs;
        _lastReading = at;
        IsStale = false;
    }

    /// <summary>Call about once a second. Returns <see cref="IsStale"/>.</summary>
    /// <param name="nowMs">Monotonic time, the same clock as <see cref="DataArrived"/>.</param>
    /// <param name="now">The wall clock (the "since" when connected but nothing ever came).</param>
    public bool Check(long nowMs, DateTimeOffset now, bool connected, int pollIntervalMs)
    {
        var gap = _lastCheck is { } last && nowMs - last > MaxCheckGapMs;
        _lastCheck = nowMs;
        if (gap)
        {
            _quietSince = nowMs;
        }

        if (connected)
        {
            _disconnectedSince = null;
        }
        else if (_disconnectedSince is null || gap)
        {
            _disconnectedSince = nowMs;
        }

        if (!_armed)
        {
            if (!connected)
            {
                return false;
            }

            _armed = true; // connected: readings are due from now on
            _quietSince = nowMs;
            _lastReading = now;
        }

        IsStale = IsStale
            || nowMs - _quietSince >= LimitMs(pollIntervalMs)
            || (_disconnectedSince is { } lost && nowMs - lost >= ReconnectMs);
        return IsStale;
    }
}
