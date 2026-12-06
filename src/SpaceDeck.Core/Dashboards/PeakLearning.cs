namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The level a reading has <em>held</em> for a while, per sensor: the lowest sample of the last <see cref="Hold"/>,
/// once the samples cover that long. A highest-seen scale (<see cref="HighestSeen"/>) learns from this instead of from
/// single readings, so a one-off misread (a fan header reporting double for one poll, a power spike of one sample) can't
/// become a bar's 100 % (2026-12-05: a board fan running ~1,790 RPM had learned ~3,600 and showed half full).
/// Not thread-safe: the app calls it under its scales' lock.
/// </summary>
public sealed class SustainedLevel
{
    /// <summary>How long a reading must hold before it can become a new highest (5 s).</summary>
    public static readonly TimeSpan DefaultHold = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, Queue<(long Ms, float Value)>> _samples = new(StringComparer.Ordinal);
    private readonly long _holdMs;

    public SustainedLevel()
        : this(DefaultHold)
    {
    }

    public SustainedLevel(TimeSpan hold)
    {
        if (hold <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(hold), hold, "Hold must be positive.");
        }

        Hold = hold;
        _holdMs = (long)hold.TotalMilliseconds;
    }

    public TimeSpan Hold { get; }

    /// <summary>
    /// Adds a sample (a second sample at the same or an earlier time is ignored: several bars may show one sensor) and
    /// returns the level held over the last <see cref="Hold"/>, or null until the samples cover it. An unusable reading
    /// (NaN, zero or below, above <paramref name="limit"/>) starts the sensor over.
    /// </summary>
    public float? Add(string id, long nowMs, float? value, float limit)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!HighestSeen.IsUsable(value, limit))
        {
            _samples.Remove(id);
            return null;
        }

        if (!_samples.TryGetValue(id, out var queue))
        {
            queue = new Queue<(long, float)>();
            _samples[id] = queue;
        }

        if (queue.Count > 0 && nowMs <= LastMs(queue))
        {
            return Held(queue, nowMs);
        }

        queue.Enqueue((nowMs, value!.Value));

        // Keep one sample at or before the window's start: it proves the window is covered and its value held until the next.
        var start = nowMs - _holdMs;
        while (queue.Count > 1 && SecondMs(queue) <= start)
        {
            queue.Dequeue();
        }

        return Held(queue, nowMs);
    }

    /// <summary>Starts a sensor over (after its learned maximum was reset).</summary>
    public void Forget(string id) => _samples.Remove(id);

    private float? Held(Queue<(long Ms, float Value)> queue, long nowMs)
    {
        if (queue.Count < 2 || queue.Peek().Ms > nowMs - _holdMs)
        {
            return null;
        }

        var min = float.MaxValue;
        foreach (var (_, v) in queue)
        {
            min = Math.Min(min, v);
        }

        return min;
    }

    private static long LastMs(Queue<(long Ms, float Value)> queue)
    {
        long last = 0;
        foreach (var (ms, _) in queue)
        {
            last = ms;
        }

        return last;
    }

    private static long SecondMs(Queue<(long Ms, float Value)> queue)
    {
        using var e = queue.GetEnumerator();
        e.MoveNext();
        e.MoveNext();
        return e.Current.Ms;
    }
}

/// <summary>
/// A fan's speed at full duty, learned while its control (duty %) sits at <see cref="FullDuty"/> or more: the average RPM
/// over <see cref="Window"/>. For fans FanControl hasn't calibrated this is a truer 100 % than the highest speed seen,
/// which sits above a steady fan's wobble, so a fan at 100 % duty read 96–98 % (owner, 2026-12-05).
/// Not thread-safe: the app calls it under its scales' lock.
/// </summary>
public sealed class FullSpeedLearner
{
    /// <summary>Duty from which a fan counts as at full speed.</summary>
    public const float FullDuty = 99;

    /// <summary>How long the duty must stay full (and the RPM is averaged over).</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, Queue<(long Ms, float Rpm)>> _samples = new(StringComparer.Ordinal);
    private readonly long _windowMs;

    public FullSpeedLearner()
        : this(DefaultWindow)
    {
    }

    public FullSpeedLearner(TimeSpan window)
    {
        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), window, "Window must be positive.");
        }

        Window = window;
        _windowMs = (long)window.TotalMilliseconds;
    }

    public TimeSpan Window { get; }

    /// <summary>
    /// Adds a reading of the fan with its duty and returns its average RPM once the duty has stayed full for the whole
    /// <see cref="Window"/>; null otherwise. A duty below <see cref="FullDuty"/>, an unknown duty or an unusable RPM
    /// (NaN, zero or below, above <paramref name="limit"/>) starts the fan over.
    /// </summary>
    public float? Add(string id, long nowMs, float? rpm, float? duty, float limit)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (duty is not { } d || !float.IsFinite(d) || d < FullDuty || !HighestSeen.IsUsable(rpm, limit))
        {
            _samples.Remove(id);
            return null;
        }

        if (!_samples.TryGetValue(id, out var queue))
        {
            queue = new Queue<(long, float)>();
            _samples[id] = queue;
        }

        long last = long.MinValue;
        foreach (var (ms, _) in queue)
        {
            last = ms;
        }

        if (nowMs > last)
        {
            queue.Enqueue((nowMs, rpm!.Value));
        }

        // Average the samples of the last window; keep them only that long.
        while (queue.Count > 0 && queue.Peek().Ms < nowMs - _windowMs)
        {
            queue.Dequeue();
        }

        if (queue.Count < 3 || nowMs - queue.Peek().Ms < _windowMs * 9 / 10)
        {
            return null;
        }

        double sum = 0;
        foreach (var (_, v) in queue)
        {
            sum += v;
        }

        return (float)(sum / queue.Count);
    }

    /// <summary>Starts a fan over (after its learned maximum was reset).</summary>
    public void Forget(string id) => _samples.Remove(id);

    /// <summary>
    /// The id of the duty (control) sensor that drives a fan sensor, by LibreHardwareMonitor's naming: the same chip and
    /// index, "/fan/N" → "/control/N" ("lhm:/lpc/nct6687d/0/fan/5" → "lhm:/lpc/nct6687d/0/control/5"); null for an id
    /// without a "/fan/" part.
    /// </summary>
    public static string? ControlIdFor(string fanId)
    {
        ArgumentNullException.ThrowIfNull(fanId);
        var at = fanId.LastIndexOf("/fan/", StringComparison.Ordinal);
        return at < 0 ? null : string.Concat(fanId.AsSpan(0, at), "/control/", fanId.AsSpan(at + "/fan/".Length));
    }
}
