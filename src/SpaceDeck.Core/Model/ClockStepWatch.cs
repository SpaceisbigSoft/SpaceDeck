namespace SpaceDeck.Core.Model;

/// <summary>
/// Notices the PC's clock being set back. LibreHardwareMonitor works out a processor's watts from that clock, and after a step
/// back it leaves the last ones in place until the clock has caught up, which can take hours. Pure: the caller passes the times.
/// </summary>
/// <remarks>Not thread-safe.</remarks>
public sealed class ClockStepWatch
{
    /// <summary>A smaller step freezes the watts for no longer than a poll or two.</summary>
    public static readonly TimeSpan SmallestStep = TimeSpan.FromSeconds(2);

    private (DateTime Utc, TimeSpan Running)? _last;

    /// <summary>True when the clock went back by <see cref="SmallestStep"/> or more since the last call.</summary>
    /// <param name="running">Time from any clock that only goes forward.</param>
    public bool WentBack(DateTime utc, TimeSpan running)
    {
        var step = _last is { } last ? (utc - last.Utc) - (running - last.Running) : TimeSpan.Zero;
        _last = (utc, running);
        return step <= -SmallestStep;
    }
}
