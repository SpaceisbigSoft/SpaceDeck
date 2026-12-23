namespace SpaceDeck.Core.Readings;

/// <summary>
/// Whether one reading is at full load, with a delay both ways: on after <see cref="Hold"/> at the threshold or more, off
/// after <see cref="Hold"/> more than <see cref="OffBelow"/> points below it. Without it a graphics card in a game
/// changed colour 94 times an hour (measured 2026-12-23); with it, 5 times.
/// </summary>
public sealed class FullLoadTracker
{
    /// <summary>How long the reading must stay up (or down) before the state changes.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(10);

    /// <summary>Percentage points under the threshold below which full load ends: 85 % for 90 %.</summary>
    public const int OffBelow = 5;

    /// <summary>Longer without an update (sleep, a restarted service) and it starts over: nobody knows what happened meanwhile.</summary>
    private static readonly TimeSpan Forget = TimeSpan.FromSeconds(30);

    private long? _lastMs;
    private long? _sinceMs;
    private long? _missingMs;

    public bool IsFull { get; private set; }

    /// <summary>Adds a reading; true while at full load. Several calls for one time count once.</summary>
    /// <param name="share">The reading as a share of its maximum (0–1); null or NaN without a reading or a maximum.</param>
    /// <param name="percent">The threshold (<see cref="ReadingRules.FullLoadPercentOf"/>).</param>
    /// <param name="nowMs">The reading's time.</param>
    public bool Update(double? share, int percent, long nowMs)
    {
        if (nowMs == _lastMs)
        {
            return IsFull;
        }

        if (nowMs < _lastMs)
        {
            // The clock was set back: only the run being timed is lost.
            _sinceMs = null;
            _missingMs = null;
        }
        else if (nowMs - _lastMs > (long)Forget.TotalMilliseconds)
        {
            _sinceMs = null;
            _missingMs = null;
            IsFull = false;
        }

        _lastMs = nowMs;
        if (share is not { } s || !double.IsFinite(s))
        {
            // One missed reading doesn't end full load, but it breaks a run.
            _sinceMs = null;
            _missingMs ??= nowMs;
            IsFull &= nowMs - _missingMs < (long)Hold.TotalMilliseconds;
            return IsFull;
        }

        _missingMs = null;
        var changing = IsFull ? s < Math.Max(1, percent - OffBelow) / 100.0 : s >= percent / 100.0;
        if (!changing)
        {
            _sinceMs = null;
            return IsFull;
        }

        _sinceMs ??= nowMs;
        if (nowMs - _sinceMs >= (long)Hold.TotalMilliseconds)
        {
            IsFull = !IsFull;
            _sinceMs = null;
        }

        return IsFull;
    }
}
