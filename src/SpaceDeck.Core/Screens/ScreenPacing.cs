namespace SpaceDeck.Core.Screens;

/// <summary>
/// When to send the next cooler screen frame: as soon as the picture changes, but never more often than the screen's
/// "max frames per second", and a picture that doesn't change again after <see cref="KeepAlive"/> (the collector turns a
/// screen black that got no frame for 20 s). Times are from any clock that only moves forward; pure, so the
/// pacing is tested on a manual clock.
/// </summary>
/// <remarks>
/// Frames are kept on a grid of <see cref="MinInterval"/> while the content changes faster than that, so a timer that
/// wakes late (the 15.6 ms system tick) costs no frames on average: the next one is due a little sooner. After a pause,
/// or a stall longer than an interval, the grid starts again at the frame being sent.
/// </remarks>
public sealed class FramePacer
{
    private TimeSpan? _lastSlot;
    private long _lastVersion;

    /// <param name="maxFramesPerSecond">1–30 (clamped).</param>
    /// <param name="keepAlive">A picture that hasn't changed is sent again this long after the last frame.</param>
    public FramePacer(int maxFramesPerSecond, TimeSpan keepAlive)
    {
        MaxFramesPerSecond = Math.Clamp(maxFramesPerSecond, CoolerScreenSettings.MinFps, CoolerScreenSettings.MaxFps);
        MinInterval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / MaxFramesPerSecond);
        KeepAlive = keepAlive < MinInterval ? MinInterval : keepAlive;
    }

    public int MaxFramesPerSecond { get; }

    public TimeSpan MinInterval { get; }

    public TimeSpan KeepAlive { get; }

    /// <summary>
    /// Whether to send a frame now, for the content's <paramref name="version"/> (any number that changes whenever the
    /// picture does). True also takes the slot: the next frame is measured from it.
    /// </summary>
    public bool ShouldSend(TimeSpan now, long version)
    {
        if (_lastSlot is not { } last)
        {
            _lastSlot = now;
            _lastVersion = version;
            return true;
        }

        var due = last + MinInterval;
        if (now < due || (version == _lastVersion && now < last + KeepAlive))
        {
            return false;
        }

        _lastSlot = now - due < MinInterval ? due : now;
        _lastVersion = version;
        return true;
    }

    /// <summary>
    /// When to look again: right away before the first frame; at the next slot when the content showing now
    /// (<paramref name="version"/>) hasn't been sent; otherwise at its next change (<paramref name="nextChange"/>, null
    /// for none), but not before the next slot and not after the keep-alive.
    /// </summary>
    public TimeSpan NextCheck(TimeSpan now, long version, TimeSpan? nextChange)
    {
        if (_lastSlot is not { } last)
        {
            return now;
        }

        var due = last + MinInterval;
        var keep = last + KeepAlive;
        var wake = version != _lastVersion ? due
            : nextChange is { } change ? Min(Max(change, due), keep)
            : keep;
        return Max(wake, now);
    }

    /// <summary>
    /// A version for a picture drawn from live parts (a dashboard with a GIF): changes whenever one of its pictures shows
    /// another frame (<paramref name="framesShown"/>, a count that only grows) and at least every <paramref name="refresh"/>
    /// (for its readings).
    /// </summary>
    public static long ContentVersion(long framesShown, TimeSpan now, TimeSpan refresh) =>
        framesShown + (refresh > TimeSpan.Zero ? now.Ticks / refresh.Ticks : 0);

    /// <summary>When <see cref="ContentVersion"/> changes next because of <paramref name="refresh"/> alone.</summary>
    public static TimeSpan NextRefresh(TimeSpan now, TimeSpan refresh) =>
        refresh > TimeSpan.Zero ? TimeSpan.FromTicks(((now.Ticks / refresh.Ticks) + 1) * refresh.Ticks) : now;

    /// <summary>Forgets the last frame: the next <see cref="ShouldSend"/> sends at once.</summary>
    public void Reset() => _lastSlot = null;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}

/// <summary>Frames a second over the last few seconds, for the status line ("24.0 fps").</summary>
public sealed class FrameRateMeter
{
    private readonly Queue<TimeSpan> _times = new();
    private readonly TimeSpan _window;

    public FrameRateMeter()
        : this(TimeSpan.FromSeconds(2))
    {
    }

    public FrameRateMeter(TimeSpan window)
    {
        _window = window > TimeSpan.Zero ? window : TimeSpan.FromSeconds(2);
    }

    /// <summary>A frame was sent at <paramref name="time"/>.</summary>
    public void Add(TimeSpan time)
    {
        _times.Enqueue(time);
        Trim(time);
    }

    /// <summary>
    /// Frames a second between the first and the last frame of the window ending at <paramref name="now"/>; 0 with
    /// fewer than two frames in it.
    /// </summary>
    public double FramesPerSecond(TimeSpan now)
    {
        Trim(now);
        if (_times.Count < 2)
        {
            return 0;
        }

        var span = (_times.Last() - _times.Peek()).TotalSeconds;
        return span > 0 ? (_times.Count - 1) / span : 0;
    }

    public void Clear() => _times.Clear();

    private void Trim(TimeSpan now)
    {
        while (_times.Count > 0 && _times.Peek() <= now - _window)
        {
            _times.Dequeue();
        }
    }
}

/// <summary>
/// Fewer frames a second where drawing them would take more than a quarter of one core: a cooler's picture must not cost a game
/// its frames. Looked at about once a second; back up only with room to spare, so that it doesn't go to and fro.
/// </summary>
public sealed class FrameRoom
{
    /// <summary>Of one core's time.</summary>
    public const double MostShare = 0.25;

    private const double ShareToRise = 0.2;

    private readonly int[] _rates;
    private double _sum;
    private int _count;
    private bool _isWarm;

    /// <param name="most">The frames a second wanted.</param>
    public FrameRoom(int most)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most);
        FramesPerSecond = most;
        _rates = [most, .. new[] { 30, 24, 20, 15, 12, 10, 8, 5, 3, 2, 1 }.Where(r => r < most)];
    }

    /// <summary>The frames a second there is room for now.</summary>
    public int FramesPerSecond { get; private set; }

    /// <summary>After every frame: what it took. The first ones include the compiler's work and don't count.</summary>
    /// <returns><see cref="FramesPerSecond"/>.</returns>
    public int After(TimeSpan frame)
    {
        _sum += frame.TotalSeconds;
        if (++_count < Math.Clamp(FramesPerSecond, 3, 30))
        {
            return FramesPerSecond;
        }

        var each = _sum / _count;
        (_sum, _count) = (0, 0);
        if (_isWarm)
        {
            FramesPerSecond = _rates.FirstOrDefault(r => r * each <= (r > FramesPerSecond ? ShareToRise : MostShare), _rates[^1]);
        }

        _isWarm = true;
        return FramesPerSecond;
    }
}

/// <summary>
/// How long to wait before a screen that failed is tried again: 10 seconds at first (Windows may just be waking up), then twice as
/// long each time it fails again soon, 5 minutes at most.
/// </summary>
public sealed class RetryPause
{
    public static readonly TimeSpan First = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    private TimeSpan? _lastFailure;
    private TimeSpan _pause;

    /// <summary>Something else is shown from now on: its first failure is a new one.</summary>
    public void Reset() => _lastFailure = null;

    /// <param name="now">From any clock that only moves forward.</param>
    public TimeSpan AfterFailure(TimeSpan now)
    {
        // It ran for a minute since the last try: this is a new failure, not the same one.
        var isSame = _lastFailure is { } last && now - last < _pause + TimeSpan.FromMinutes(1);
        _pause = isSame ? _pause * 2 < Longest ? _pause * 2 : Longest : First;
        _lastFailure = now;
        return _pause;
    }
}

/// <summary>
/// The newest report from a player's thread to the app's window: while one waits there, a newer one takes its place, so that
/// a window that is busy finds one report later and not hundreds with a picture each. Any thread.
/// </summary>
public sealed class LatestReport
{
    private Action? _waiting;

    public bool IsWaiting => Volatile.Read(ref _waiting) is not null;

    /// <summary>True when none was waiting: then <see cref="Run"/> has to be asked for.</summary>
    public bool Put(Action report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return Interlocked.Exchange(ref _waiting, report) is null;
    }

    /// <summary>On the window's thread.</summary>
    public void Run() => Interlocked.Exchange(ref _waiting, null)?.Invoke();
}
