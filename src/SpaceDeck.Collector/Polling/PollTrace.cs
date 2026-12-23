using System.Globalization;

namespace SpaceDeck.Collector.Polling;

/// <summary>
/// Which step the poll thread is in and how long the steps of this poll took, for the log lines about slow and stuck
/// polls. Written by the poll thread; <see cref="Current"/> may be read by any thread.
/// </summary>
internal sealed class PollTrace(TimeProvider time)
{
    /// <summary>Steps shorter than this aren't listed.</summary>
    private static readonly TimeSpan ListedStep = TimeSpan.FromMilliseconds(20);

    private readonly List<string> _steps = [];
    private volatile Step? _current;
    private long _started;

    /// <summary>The step running now; a new object per step, so two looks can tell whether it is still the same one.</summary>
    internal sealed record Step(string Name, long Started, Func<string?>? Device)
    {
        /// <summary>"lhm.update (DIMM #1)".</summary>
        public string Describe() => Device?.Invoke() is { } device ? $"{Name} ({device})" : Name;
    }

    /// <summary>Null between polls.</summary>
    public Step? Current => _current;

    /// <summary>"lhm.update 6790 [DIMM #1 3388, DIMM #3 3394], gpu.read 41": the steps of this poll so far, in ms.</summary>
    public string Steps => _steps.Count == 0 ? "no slow step" : string.Join(", ", _steps);

    public void Start()
    {
        _steps.Clear();
        _started = time.GetTimestamp();
    }

    /// <summary>Ends the running step and starts <paramref name="name"/>.</summary>
    /// <param name="device">The device being read in this step, for a stuck poll (any thread).</param>
    public void Begin(string name, Func<string?>? device = null)
    {
        EndStep(null);
        _current = new Step(name, time.GetTimestamp(), device);
    }

    /// <summary>Ends the running step, with the slow devices in it.</summary>
    public void EndStep(string? detail)
    {
        if (_current is not { } step)
        {
            return;
        }

        _current = null;
        var took = time.GetElapsedTime(step.Started);
        if (took >= ListedStep)
        {
            var ms = ((long)took.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
            _steps.Add(detail is null ? $"{step.Name} {ms}" : $"{step.Name} {ms} [{detail}]");
        }
    }

    /// <summary>Ends the poll; returns how long it took.</summary>
    public TimeSpan End()
    {
        EndStep(null);
        return time.GetElapsedTime(_started);
    }
}

/// <summary>
/// Looks at the poll thread from outside (a timer, about once a second) and says when one step has been running for too
/// long, and when it goes on: a read that never returns would otherwise leave no trace in the log.
/// </summary>
/// <param name="reports">When a stuck step is reported (then every 10 minutes); null for 5 s and 30 s.</param>
internal sealed class StuckPollWatch(PollTrace trace, TimeProvider time, TimeSpan[]? reports = null)
{
    /// <summary>Opening the hardware takes many seconds on a healthy PC, so it is reported later.</summary>
    public const string OpenStep = "open";

    private readonly TimeSpan[] _reports = reports is { Length: > 0 } ? reports : [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];
    private static readonly TimeSpan Repeat = TimeSpan.FromMinutes(10);

    /// <summary>A gap between two looks this long means the PC slept; that time isn't the step's.</summary>
    private static readonly TimeSpan SleepGap = TimeSpan.FromSeconds(15);

    private PollTrace.Step? _step;
    private TimeSpan _asleep;
    private TimeSpan _next;
    private string? _reported;
    private long? _lastLook;

    /// <param name="Stuck">True while stuck; false once when it runs again.</param>
    internal readonly record struct Report(bool Stuck, long Seconds, string Step);

    /// <summary>One look; null when there is nothing to log.</summary>
    public Report? Look()
    {
        var now = time.GetTimestamp();
        var gap = _lastLook is { } last ? time.GetElapsedTime(last, now) : TimeSpan.Zero;
        _lastLook = now;
        if (gap > SleepGap)
        {
            _asleep += gap;
        }

        var current = trace.Current;
        if (_step is not null && ReferenceEquals(current, _step))
        {
            var elapsed = time.GetElapsedTime(_step.Started, now) - _asleep;
            if (elapsed < _next)
            {
                return null;
            }

            _reported = _step.Describe();
            _next = _reports.FirstOrDefault(r => r > elapsed, elapsed + Repeat);
            return new Report(true, (long)elapsed.TotalSeconds, _reported);
        }

        Report? over = _step is not null && _reported is not null
            ? new Report(false, (long)(time.GetElapsedTime(_step.Started, now) - _asleep).TotalSeconds, _reported)
            : null;
        _step = current;
        _reported = null;
        _asleep = TimeSpan.Zero;
        _next = current?.Name == OpenStep ? _reports[^1] : _reports[0];
        return over;
    }
}

/// <summary>Lets <paramref name="perHour"/> log lines an hour through and counts the rest.</summary>
internal sealed class HourlyLogLimit(int perHour, TimeProvider time)
{
    private long? _hourStarted;
    private int _taken;
    private int _leftOut;

    /// <summary>True if this line may be logged.</summary>
    public bool TryTake()
    {
        _hourStarted ??= time.GetTimestamp();
        if (_taken < perHour)
        {
            _taken++;
            return true;
        }

        _leftOut++;
        return false;
    }

    /// <summary>When an hour is over: starts the next one and returns how many lines were left out (0 = none).</summary>
    public int TakeLeftOut()
    {
        if (_hourStarted is not { } started || time.GetElapsedTime(started) < TimeSpan.FromHours(1))
        {
            return 0;
        }

        var leftOut = _leftOut;
        _hourStarted = null;
        _taken = 0;
        _leftOut = 0;
        return leftOut;
    }
}
