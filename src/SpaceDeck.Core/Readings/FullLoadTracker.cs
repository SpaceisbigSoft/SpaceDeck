namespace SpaceDeck.Core.Readings;

/// <summary>
/// Whether one reading is at full load, with a delay both ways: on after <see cref="Hold"/> at the threshold or more, off
/// after <see cref="Hold"/> without a reading that supports it (too low or missing, in any mix). Without it a graphics card in a game
/// changed colour 94 times an hour (measured 2026-12-23); with it, 5 times.
/// </summary>
public sealed class FullLoadTracker
{
    /// <summary>How long the reading must stay up (or down) before the state changes.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(10);

    /// <summary>Percentage points under the threshold below which full load ends: 85 % for 90 %.</summary>
    public const int OffBelow = 5;

    /// <summary>
    /// The same two for a fan: its speed changes slowly, so it needs less patience, and a bar at 86 % that still says "full"
    /// looked wrong (owner, 2026-12-23).
    /// </summary>
    public const int FanOffBelow = 2;

    /// <inheritdoc cref="FanOffBelow"/>
    public static readonly TimeSpan FanHoldOff = TimeSpan.FromSeconds(4);

    /// <summary>Longer without an update (sleep, a restarted service) and it starts over: nobody knows what happened meanwhile.</summary>
    private static readonly TimeSpan Forget = TimeSpan.FromSeconds(30);

    private long? _lastMs;
    private long? _sinceMs;

    public bool IsFull { get; private set; }

    /// <summary>
    /// Whether the words "Full load" stood there at the last reading. They come with <see cref="IsFull"/> and go at once when the
    /// reading drops under <see cref="EndsBelow"/>, but then return only after <see cref="WordsHold"/> at the threshold: around 85 %,
    /// and between 84 and 91 %, they came and went with every reading.
    /// </summary>
    public bool HasWords { get; private set; }

    /// <summary>How long the reading must be at the threshold again before the words return.</summary>
    public static readonly TimeSpan WordsHold = TimeSpan.FromSeconds(4);

    /// <summary>Since when it has been there again.</summary>
    private long? _wordsSinceMs;

    /// <summary><see cref="HasWords"/> for the reading shown now, which may be newer than the last one added. Changes nothing.</summary>
    /// <param name="share">As in <see cref="Update"/>; without one there are no words.</param>
    public bool HasWordsAt(double? share, int percent, bool isFan = false) =>
        IsFull && HasWords && share is { } s && double.IsFinite(s) && s >= EndsBelow(percent, isFan);

    /// <summary>The share of the maximum (0–1) under which full load ends.</summary>
    public static double EndsBelow(int percent, bool isFan) => Math.Max(1, percent - (isFan ? FanOffBelow : OffBelow)) / 100.0;

    /// <summary>Adds a reading; true while at full load. Several calls for one time count once.</summary>
    /// <param name="share">The reading as a share of its maximum (0–1); null or NaN without a reading or a maximum.</param>
    /// <param name="percent">The threshold (<see cref="ReadingRules.FullLoadPercentOf"/>).</param>
    /// <param name="nowMs">The reading's time.</param>
    /// <param name="isStopped">A fan that reads 0 RPM: it can't be at full speed, so nothing is waited for.</param>
    /// <param name="isFan">A fan or pump speed: ends sooner (<see cref="FanOffBelow"/>).</param>
    public bool Update(double? share, int percent, long nowMs, bool isStopped = false, bool isFan = false)
    {
        if (nowMs == _lastMs)
        {
            return IsFull;
        }

        var wasFull = IsFull;
        Follow(share, percent, nowMs, isStopped, isFan);

        HasWords = IsFull && (!wasFull || AreWordsDue(share, percent, nowMs, isFan));
        return IsFull;
    }

    private bool AreWordsDue(double? share, int percent, long nowMs, bool isFan)
    {
        var s = share is { } known && double.IsFinite(known) ? known : (double?)null;
        if (HasWords || s is null || s < percent / 100.0)
        {
            _wordsSinceMs = null;
            return HasWords && (s is null || HasWordsAt(s, percent, isFan)); // one missed reading doesn't take them away for good
        }

        if (_wordsSinceMs is not { } since || nowMs < since) // the clock was set back
        {
            _wordsSinceMs = since = nowMs;
        }

        return nowMs - since >= (long)WordsHold.TotalMilliseconds;
    }

    private void Follow(double? share, int percent, long nowMs, bool isStopped, bool isFan)
    {
        if (nowMs < _lastMs)
        {
            // The clock was set back: only the run being timed is lost.
            _sinceMs = null;
        }
        else if (nowMs - _lastMs > (long)Forget.TotalMilliseconds)
        {
            _sinceMs = null;
            IsFull = false;
        }

        _lastMs = nowMs;
        if (isStopped)
        {
            _sinceMs = null;
            IsFull = false;
            return;
        }

        // A missed reading doesn't end full load at once, but it doesn't support it either, and it breaks a run up.
        var s = share is { } known && double.IsFinite(known) ? known : double.NegativeInfinity;
        var changing = IsFull ? s < EndsBelow(percent, isFan) : s >= percent / 100.0;
        if (!changing)
        {
            _sinceMs = null;
            return;
        }

        _sinceMs ??= nowMs;
        var hold = IsFull && isFan && double.IsFinite(s) ? FanHoldOff : Hold;
        if (nowMs - _sinceMs >= (long)hold.TotalMilliseconds)
        {
            IsFull = !IsFull;
            _sinceMs = null;
        }
    }
}
