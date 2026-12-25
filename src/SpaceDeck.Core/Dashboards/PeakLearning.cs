namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The level a reading has <em>held</em> for a while, per sensor: the lowest sample of the last <see cref="Hold"/>,
/// once the samples cover that long. A highest-seen scale (<see cref="HighestSeen"/>) learns from this instead of from
/// single readings, so a one-off misread (a fan header reporting double for one poll, a power spike of one sample) can't
/// become a bar's 100 % (2026-12-05: a board fan running ~1,790 RPM had learned ~3,600 and showed half full).
/// Voltages don't learn from this but from every reading (<see cref="SeenRange"/>).
/// Not thread-safe: the app calls it under its scales' lock.
/// </summary>
public sealed class SustainedLevel
{
    /// <summary>How long a reading must hold before it can become a new highest (5 s).</summary>
    public static readonly TimeSpan DefaultHold = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Samples needed, however far apart: at the slowest update rate (5 s) two would cover the hold, and a header that
    /// misreads one reading in 100 misreads two in a row every day or two.
    /// </summary>
    private const int MinSamples = 3;

    /// <summary>
    /// Samples closer together than this are one reading seen by several bars: they ask one after the other, and the fastest
    /// update rate is 250 ms.
    /// </summary>
    internal const long SameReadingMs = 100;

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

        if (queue.Count > 0 && nowMs - LastMs(queue) < SameReadingMs)
        {
            return Held(queue, nowMs);
        }

        // Nothing for a while (sleep, a restarted collector): what is older says nothing about a level that held. The slowest
        // update rate is 5 s.
        if (queue.Count > 0 && nowMs - LastMs(queue) > Math.Max(_holdMs * 2, 10_000))
        {
            queue.Clear();
        }

        queue.Enqueue((nowMs, value!.Value));

        // Keep one sample at or before the window's start: it proves the window is covered and its value held until the next.
        var start = nowMs - _holdMs;
        while (queue.Count > MinSamples && SecondMs(queue) <= start)
        {
            queue.Dequeue();
        }

        return Held(queue, nowMs);
    }

    /// <summary>Starts a sensor over (after its learned maximum was reset).</summary>
    public void Forget(string id) => _samples.Remove(id);

    private float? Held(Queue<(long Ms, float Value)> queue, long nowMs)
    {
        if (queue.Count < MinSamples || queue.Peek().Ms > nowMs - _holdMs)
        {
            return null;
        }

        var held = queue.Peek().Value;
        foreach (var (_, v) in queue)
        {
            held = Math.Min(held, v);
        }

        return held;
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
/// over <see cref="Window"/> (longer at a slow update rate), leaving out readings far from the window's median. For fans FanControl hasn't calibrated
/// this is a truer 100 % than the highest speed seen, which sits above a steady fan's wobble, so a fan at 100 % duty read
/// 96–98 % (owner, 2026-12-05).
/// </summary>
/// <remarks>
/// Some headers misread single samples: a fan at a steady 1,791 RPM reported double about once in 100 readings, and one
/// such sample in a plain 10-second average taught a "full speed" 10 % too high (the bar then showed 91 %).
/// Not thread-safe: the app calls it under its scales' lock.
/// </remarks>
public sealed class FullSpeedLearner
{
    /// <summary>Duty from which a fan counts as at full speed.</summary>
    public const float FullDuty = 99;

    /// <summary>How long the duty must stay full (and the RPM is averaged over).</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Full-duty readings after which a stored full speed that is too high is corrected (<see cref="Learn"/>): 5 minutes
    /// at one reading a second.
    /// </summary>
    public const int CorrectAfter = 300;

    /// <summary>
    /// Readings needed, however far apart: with the three that a 5-second update rate gives in 10 s, two misreads would be
    /// the median and teach a doubled full speed.
    /// </summary>
    private const int MinSamples = 7;

    /// <summary>Readings further than this share from the window's median are misreads, left out of the average.</summary>
    private const float Outlier = 0.15f;

    /// <summary>A single reading this much above both of its neighbours is a misreading tachometer, not a changed speed.</summary>
    private const float Spike = 1.5f;

    private readonly Dictionary<string, Queue<(long Ms, float Rpm)>> _samples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Evidence> _evidence = new(StringComparer.Ordinal);
    private readonly long _windowMs;

    /// <summary>What a fan's readings at full duty showed since its full speed was last stored.</summary>
    private sealed class Evidence
    {
        public int Readings { get; set; }

        public float Highest { get; set; }

        public bool Misreads { get; set; }
    }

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

        if (queue.Count > 0 && nowMs - last > _windowMs)
        {
            queue.Clear(); // no readings for a while (sleep, collector restarted): who knows what the duty did meanwhile
        }

        if (queue.Count == 0 || nowMs - last >= SustainedLevel.SameReadingMs)
        {
            queue.Enqueue((nowMs, rpm!.Value));
        }

        // The samples of the last window, and one at or before its start: it proves the window is covered, also when a
        // reading comes only every 5 seconds.
        var start = nowMs - _windowMs;
        while (queue.Count > MinSamples && queue.ElementAt(1).Ms <= start)
        {
            queue.Dequeue();
        }

        if (queue.Count < MinSamples || nowMs - queue.Peek().Ms < _windowMs * 9 / 10)
        {
            return null;
        }

        var sorted = queue.Select(s => s.Rpm).Order().ToArray();
        var median = sorted[(sorted.Length - 1) / 2]; // the lower middle: misreads are too high
        return sorted.Where(v => Math.Abs(v - median) <= median * Outlier).Average();
    }

    /// <summary>
    /// Adds a reading (as <see cref="Add"/>) and returns the fan's full speed to store, or null to keep
    /// <paramref name="stored"/>. It is kept as the highest average, raised only by more than 0.5 %: a header whose duty
    /// stays at 100 % while something else sets the speed (the pump, driven over USB) then learns its top speed, not
    /// whatever it runs at now, and the wobble of a steady fan doesn't rewrite the setting.
    /// <para>It is lowered only for a fan caught misreading (single readings far above their neighbours), once
    /// <see cref="CorrectAfter"/> readings at full duty never came near the stored speed: that one was learned from such
    /// misreads. A fan without them keeps its stored speed, because it may simply be turned down by something else.</para>
    /// </summary>
    /// <param name="stored">The full speed stored for this fan; 0 = none.</param>
    public float? Learn(string id, long nowMs, float? rpm, float? duty, float limit, float stored)
    {
        var before = LastMs(id);
        if (Add(id, nowMs, rpm, duty, limit) is not { } full || LastMs(id) == before)
        {
            return null; // the same reading for another bar isn't more evidence
        }

        if (!_evidence.TryGetValue(id, out var evidence))
        {
            evidence = new Evidence();
            _evidence[id] = evidence;
        }

        evidence.Readings++;
        evidence.Highest = Math.Max(evidence.Highest, full);
        evidence.Misreads |= EndsWithSpike(_samples[id]);

        var raise = full > stored * 1.005f;
        var lower = evidence is { Misreads: true, Readings: >= CorrectAfter } && stored > evidence.Highest * 1.02f;
        if (!raise && !lower)
        {
            return null;
        }

        var result = MathF.Round(raise ? full : evidence.Highest);
        _evidence.Remove(id);
        return result;
    }

    /// <summary>Starts a fan over (after its learned maximum was reset).</summary>
    public void Forget(string id)
    {
        _samples.Remove(id);
        _evidence.Remove(id);
    }

    private long? LastMs(string id) => _samples.TryGetValue(id, out var queue) && queue.Count > 0 ? queue.Last().Ms : null;

    /// <summary>The last sample but one is far above the samples on both sides of it.</summary>
    private static bool EndsWithSpike(Queue<(long Ms, float Rpm)> queue)
    {
        var last = queue.Skip(Math.Max(0, queue.Count - 3)).ToArray();
        return last.Length == 3 && last[1].Rpm > Math.Max(last[0].Rpm, last[2].Rpm) * Spike;
    }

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
