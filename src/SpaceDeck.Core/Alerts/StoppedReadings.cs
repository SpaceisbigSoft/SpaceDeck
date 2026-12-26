namespace SpaceDeck.Core.Alerts;

/// <summary>
/// "Monitoring stopped": readings stopped and stayed away for over a minute. Counts only time this PC was awake, so
/// waking up after a night (when the last readings are hours old) raises nothing unless they really don't come back.
/// </summary>
public sealed class StoppedReadings
{
    /// <summary>Counted from when the readings count as stopped (<see cref="ReadingFreshness"/>), which is 3 s later than it was up to 0.3.0.</summary>
    public static readonly TimeSpan After = TimeSpan.FromSeconds(57);

    /// <summary>How often to call <see cref="Update"/>.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);

    private TimeSpan _missing;
    private DateTimeOffset? _last;

    public bool IsStopped { get; private set; }

    /// <summary>Returns true when <see cref="IsStopped"/> changed.</summary>
    public bool Update(bool stale, DateTimeOffset now)
    {
        var step = _last is { } last ? now - last : TimeSpan.Zero;
        _last = now;
        if (!stale)
        {
            _missing = TimeSpan.Zero;
        }
        else if (step > TimeSpan.Zero)
        {
            // A longer step is sleep (or a blocked app), not a minute without readings.
            _missing += step < CheckEvery * 2 ? step : CheckEvery;
        }

        var stopped = stale && (IsStopped || _missing > After);
        var changed = stopped != IsStopped;
        IsStopped = stopped;
        return changed;
    }
}
