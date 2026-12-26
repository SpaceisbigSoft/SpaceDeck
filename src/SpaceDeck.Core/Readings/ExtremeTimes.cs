namespace SpaceDeck.Core.Readings;

/// <summary>
/// When a sensor's lowest and highest reading were reached (Unix ms). The collector sends the numbers (since it started
/// or the last reset) without times, so the app notes them as they change. One that was reached while the app was closed
/// has no time until <see cref="Fill"/> finds it in the history.
/// </summary>
public sealed class ExtremeTimes
{
    /// <summary>A change seen this soon after the previous update happened now, also when the frame with the reading itself was skipped.</summary>
    private const long RecentMs = 10_000;

    private float? _min;
    private float? _max;
    private long? _lastMs;
    private bool _restart;

    public long? MinAt { get; private set; }

    public long? MaxAt { get; private set; }

    /// <summary>For the item that continues this sensor in a new catalog.</summary>
    public ExtremeTimes Copy() => (ExtremeTimes)MemberwiseClone();

    /// <summary>Takes in an update. True when the time of a minimum or maximum isn't known, or no longer (<see cref="Fill"/> may know).</summary>
    public bool Update(float? value, float? min, float? max, long nowMs)
    {
        min = Usable(min);
        max = Usable(max);
        var (hadMin, hadMax) = (MinAt is not null, MaxAt is not null);
        var recent = nowMs >= _lastMs && nowMs - _lastMs <= RecentMs;
        if (min > _min || max < _max || (_restart && min is not null && min == max))
        {
            // Only a reset (or a restarted collector) makes the range smaller: both start over.
            _restart = false;
            MinAt = null;
            MaxAt = null;
        }

        var newMin = min != _min;
        var newMax = max != _max;
        MinAt = TimeOf(value, min, newMin, MinAt, recent, nowMs);
        MaxAt = TimeOf(value, max, newMax, MaxAt, recent, nowMs);
        (_min, _max, _lastMs) = (min, max, nowMs);

        // Also for one that a reset left as it is: its time went, but not its number.
        return ((newMin || hadMin) && min is not null && MinAt is null) || ((newMax || hadMax) && max is not null && MaxAt is null);
    }

    /// <summary>
    /// Adds the times found in the history, where still unknown. Give the last time each value was read: an earlier one
    /// may be from before the last reset.
    /// </summary>
    public void Fill(long? minAt, long? maxAt)
    {
        MinAt ??= _min is null ? null : minAt;
        MaxAt ??= _max is null ? null : maxAt;
    }

    /// <summary>
    /// The user reset the range. <see cref="Update"/> notices that by itself, except for a reading that never changes: that
    /// one gets a new time with the next update.
    /// </summary>
    public void Restart() => _restart = true;

    /// <summary>The range was converted (the user's correction): same moments, other numbers.</summary>
    /// <param name="swapped">A negative scale: the lowest became the highest.</param>
    public void Convert(float? min, float? max, bool swapped)
    {
        (_min, _max) = (Usable(min), Usable(max));
        if (swapped)
        {
            (MinAt, MaxAt) = (MaxAt, MinAt);
        }
    }

    private static long? TimeOf(float? value, float? extreme, bool isNew, long? known, bool recent, long nowMs) =>
        extreme is null ? null
        : value == extreme && (isNew || known is null) ? nowMs
        : !isNew ? known
        : recent ? nowMs
        : null;

    private static float? Usable(float? value) => value is { } v && float.IsFinite(v) ? v : null;
}
