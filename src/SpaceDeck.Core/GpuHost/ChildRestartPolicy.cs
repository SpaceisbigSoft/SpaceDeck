namespace SpaceDeck.Core.GpuHost;

/// <summary>
/// When a child process that crashed (the GPU reader) is started again: after a delay that grows with the number of
/// crashes in a recent window, and only every <see cref="DefaultBackOff"/> once too many crashes fall in that window
/// (never giving up for good: a driver install that took a few minutes must not leave GPU sensors blank until a reboot).
/// Pure: the caller passes the time (any steadily increasing clock, such as the time since the collector started).
/// </summary>
/// <remarks>Not thread-safe: one per child, used from the poll thread.</remarks>
public sealed class ChildRestartPolicy
{
    /// <summary>1 s, 5 s, 15 s, 30 s: the n-th crash in the window waits the n-th delay (the last one repeats).</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultDelays =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)];

    /// <summary>Five crashes within <see cref="DefaultWindow"/> switch to the back-off delay.</summary>
    public const int DefaultMaxCrashes = 5;

    /// <summary>Ten minutes: a driver that crashes once a day restarts after a second every time.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(10);

    /// <summary>Five minutes: the wait after each crash while too many fall in the window.</summary>
    public static readonly TimeSpan DefaultBackOff = TimeSpan.FromMinutes(5);

    private readonly TimeSpan[] _delays;
    private readonly TimeSpan _backOff;
    private readonly int _maxCrashes;
    private readonly TimeSpan _window;
    private readonly Queue<TimeSpan> _crashes = new();

    /// <param name="delays">Wait before the restart after the 1st, 2nd, … crash in the window; null for <see cref="DefaultDelays"/>.</param>
    /// <param name="maxCrashes">This many crashes within <paramref name="window"/> switch to <paramref name="backOff"/> (at least 1).</param>
    /// <param name="window">How far back crashes count; null for <see cref="DefaultWindow"/>.</param>
    /// <param name="backOff">The wait while backing off; null for <see cref="DefaultBackOff"/>.</param>
    public ChildRestartPolicy(IReadOnlyList<TimeSpan>? delays = null, int maxCrashes = DefaultMaxCrashes, TimeSpan? window = null,
        TimeSpan? backOff = null)
    {
        _delays = [.. delays ?? DefaultDelays];
        if (_delays.Length == 0 || _delays.Any(d => d < TimeSpan.Zero))
        {
            throw new ArgumentException("At least one delay, none negative.", nameof(delays));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxCrashes, 1);
        _maxCrashes = maxCrashes;
        _window = window ?? DefaultWindow;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_window, TimeSpan.Zero, nameof(window));
        _backOff = backOff ?? DefaultBackOff;
        ArgumentOutOfRangeException.ThrowIfLessThan(_backOff, TimeSpan.Zero, nameof(backOff));
    }

    /// <summary>Crashes recorded within the window, as of the last <see cref="RecordCrash"/>.</summary>
    public int RecentCrashes => _crashes.Count;

    /// <summary>True when the last <see cref="RecordCrash"/> returned the back-off delay (too many crashes in the window).</summary>
    public bool BackingOff { get; private set; }

    /// <summary>The window crashes are counted in (for log lines).</summary>
    public TimeSpan Window => _window;

    /// <summary>
    /// Records a crash at <paramref name="now"/>. Returns how long to wait before starting the child again: the next of
    /// the growing delays, or the back-off delay once this crash makes <c>maxCrashes</c> within the window
    /// (<see cref="BackingOff"/>). Crashes that fall out of the window are forgotten, so a child that runs for a while
    /// again starts over with the short delays.
    /// </summary>
    public TimeSpan RecordCrash(TimeSpan now)
    {
        while (_crashes.Count > 0 && now - _crashes.Peek() >= _window)
        {
            _crashes.Dequeue();
        }

        _crashes.Enqueue(now);
        BackingOff = _crashes.Count >= _maxCrashes;
        return BackingOff ? _backOff : _delays[Math.Min(_crashes.Count, _delays.Length) - 1];
    }
}
