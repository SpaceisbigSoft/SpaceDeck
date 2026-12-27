using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Collector.Polling;

/// <summary>
/// Runs a source on its own thread, so a device that takes seconds to read (LibreHardwareMonitor's CPU update waiting for
/// one busy core) doesn't hold up the poll: the GPU reader, the cooler, alerts, history and clients go on every interval.
/// Every call into the source runs on that one thread, one at a time (LibreHardwareMonitor isn't thread-safe), and a new
/// read starts only once the last one returned. While a read runs late its old values are shown (marked by
/// <see cref="IsRepeating"/>), and blank after <see cref="DefaultHold"/> or when they are from before a sleep, which the app
/// shows as a missed reading. A read stuck past <see cref="StuckAfter"/> is logged with the device and the thread's state, and
/// again when it returns; past <see cref="ToldAfter"/> the status says so. Opening is a job on that thread like any other:
/// when it takes past <see cref="DefaultOpenWait"/> the poll goes on without this source, which joins in once it is open.
/// </summary>
/// <remarks>Members are called from the poll thread, like any source; <see cref="CurrentDevice"/> from any thread.</remarks>
internal sealed partial class HardwareThreadSource : ISensorSource
{
    /// <summary>How long a poll waits for the read it started (not for one an earlier poll started); a normal one takes well under this.</summary>
    internal static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(1);

    /// <summary>
    /// A read running this long blanks the source's values until it returns. Of 78 stuck reads logged in a week (December 2026,
    /// a 14900K) 75 returned within 8 s; blanking after 2 s made every tile drop out for a few seconds each time.
    /// Meanwhile the values are marked as repeated, so the history has a gap and no alert is raised or ended by them.
    /// Below <see cref="ToldAfter"/>: the numbers must be gone before the status says that the device doesn't answer.
    /// </summary>
    internal static readonly TimeSpan DefaultHold = TimeSpan.FromSeconds(8);

    /// <summary>How long an app that can't tell repeated values gets them: what the hold was up to 0.3.0.</summary>
    internal static readonly TimeSpan OldAppHold = TimeSpan.FromSeconds(2);

    /// <summary>How long the poll waits for the hardware to open; normally it takes a few seconds.</summary>
    internal static readonly TimeSpan DefaultOpenWait = TimeSpan.FromSeconds(30);

    /// <summary>A read running this long is told to the user.</summary>
    internal static readonly TimeSpan ToldAfter = TimeSpan.FromSeconds(10);

    /// <summary>How long closing waits for a running read before it leaves the hardware thread to finish by itself.</summary>
    internal static readonly TimeSpan DefaultDisposeWait = TimeSpan.FromSeconds(5);

    /// <summary>A wait that ends this much too late is logged: then the poll thread stood still too, not only the read.</summary>
    internal static readonly TimeSpan LongOverrun = TimeSpan.FromSeconds(1);

    internal const int OverrunLinesPerHour = 20;

    /// <summary>A read running this long is logged.</summary>
    internal static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(2);

    private readonly ISensorSource _inner;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly TimeSpan _wait;
    private readonly TimeSpan _hold;
    private readonly TimeSpan _disposeWait;
    private readonly TimeSpan _openWait;
    private readonly HardwareTurn? _turn;
    private readonly Func<TimeSpan> _sleepClock;
    private readonly HourlyLogLimit _overrunLines;
    private readonly BlockingCollection<Action> _jobs = new();
    private readonly PollTrace _trace;
    private readonly StuckPollWatch _watch;
    private readonly StuckReadClues _clues;
    private readonly Lock _watchLock = new();
    private Thread? _thread;
    private Timer? _watchTimer;
    private volatile int _nativeThreadId;
    private volatile bool _disposed; // also read by an open that waits on the hardware thread

    private Task<ReadResult>? _reading;
    private long _readingStarted;
    private long _awakeSince; // when the running read started, or the PC woke up during it
    private string? _notAnswering;
    private bool _opening; // _reading is the open, not a read
    private int _resumes;
    private ReadResult? _shown; // the read _readings came from
    private ReadResult? _handedOut; // the read the last Read showed

    // What the poll thread sees: the catalog and the readings that belong to it, and a newer pair until it takes it.
    private SensorCatalog _catalog = SensorCatalog.Empty;
    private SensorReading[] _readings = [];
    private ReadResult? _pending;
    private string? _notice;
    private string? _slowDevices;
    private ExceptionDispatchInfo? _readError;
    private ExceptionDispatchInfo? _updateError;
    private ReadResult? _statusFrom; // the status taken with the last read, on the hardware thread (null: ask the source)

    private sealed record ReadResult(SensorCatalog Catalog, SensorReading[] Readings, string? Notice, string? SlowDevices,
        ExceptionDispatchInfo? UpdateError, ExceptionDispatchInfo? ReadError, SourceStatus Status, string? StatusMessage, int Resumes, long StartedAt, long TakenAt);

    /// <param name="wait">How long a poll waits for its read (tests); null for <see cref="DefaultWait"/>.</param>
    /// <param name="hold">How long old values are shown while a read runs (tests); null for <see cref="DefaultHold"/>.</param>
    /// <param name="disposeWait">How long closing waits for a running read (tests); null for <see cref="DefaultDisposeWait"/>.</param>
    /// <param name="openWait">How long the poll waits for opening (tests); null for <see cref="DefaultOpenWait"/>.</param>
    /// <param name="sleepClock">Time the PC has been asleep (tests); null for <see cref="SleepClock"/>.</param>
    /// <param name="turn">Shared by all sources that open the same hardware one after another; null when there is only this one.</param>
    public HardwareThreadSource(ISensorSource inner, ILogger logger, TimeProvider? time = null, TimeSpan? wait = null, TimeSpan? hold = null,
        TimeSpan? disposeWait = null, TimeSpan? openWait = null, HardwareTurn? turn = null, Func<TimeSpan>? sleepClock = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _logger = new Logging.SafeLogger(logger); // logs from a timer: a refused log line must not end the service
        _time = time ?? TimeProvider.System;
        _wait = wait ?? DefaultWait;
        _hold = hold ?? DefaultHold;
        _disposeWait = disposeWait ?? DefaultDisposeWait;
        _openWait = openWait ?? DefaultOpenWait;
        _turn = turn;
        _sleepClock = sleepClock ?? SleepClock.Asleep;
        _overrunLines = new HourlyLogLimit(OverrunLinesPerHour, _time);
        _trace = new PollTrace(_time);
        _watch = new StuckPollWatch(_trace, _time, [StuckAfter]);
        _clues = new StuckReadClues(_time);
    }

    /// <summary>The source read on the hardware thread.</summary>
    public ISensorSource Inner => _inner;

    public string Name => _inner.Name;

    // Taken on the hardware thread with the readings: asking the source from here could pair a status with another's message.
    public SourceStatus Status => _notAnswering is not null ? SourceStatus.Error : _statusFrom?.Status ?? _inner.Status;

    public string? StatusMessage => _notAnswering ?? (_statusFrom is { } from ? from.StatusMessage : _inner.StatusMessage);

    /// <summary>
    /// What to tell the user while opening, or a read, doesn't return; null while all is well. Decided once a poll: the read can
    /// return between the poll asking for the status and for its message.
    /// </summary>
    private void LookIfAnswering()
    {
        if (!IsBusy || (!_opening && _time.GetElapsedTime(_awakeSince) < ToldAfter))
        {
            _notAnswering = null;
            return;
        }

        const string missing = "so the processor, motherboard and memory show no values until it does. If this stays, restart the PC.";
        _notAnswering = _opening && _turn is { IsOver: false }
            ? $"{_turn.Device ?? "A device"} still hasn't answered an earlier request, {missing}"
            : _opening ? $"The PC's hardware is taking long to answer at the start, {missing}"
            : $"{_inner.CurrentDevice ?? "A device"} hasn't answered for over {ToldAfter.TotalSeconds:0} seconds, {missing}";
    }

    public SensorCatalog Catalog => _catalog;

    public string? CurrentDevice => _inner.CurrentDevice;

    /// <summary>Passed through: without it a PawnIO driver installed after the start would never reopen the sources.</summary>
    public bool WantsReopen => _inner.WantsReopen;

    public string? SlowDevices => _slowDevices;

    /// <summary>The last <see cref="Read"/> showed an earlier read's values again.</summary>
    public bool IsRepeating { get; private set; }

    public bool IsRepeatingLong { get; private set; }

    /// <summary>Null also while the values are blank: those are of no time, and must not make other sources' look old.</summary>
    public long? ReadAt { get; private set; }

    /// <summary>A read is still running: closing now would wait for it.</summary>
    public bool IsBusy => _reading is { IsCompleted: false };

    /// <summary>
    /// The readings at hand are too old to pass on as new: the read after them has run longer than the hold time (also when
    /// it returned just now and wasn't taken yet), it was started before the PC slept, or no poll came for longer than any
    /// interval. Counted from the end of their read, so a computer whose reads always take long isn't blank for good.
    /// </summary>
    internal bool IsLate => (_reading is not null && _time.GetElapsedTime(_readingStarted) >= _hold)
        || (_shown is { } shown && (shown.Resumes != _resumes || _time.GetElapsedTime(shown.TakenAt) >= _hold + LongestInterval));

    private static readonly TimeSpan LongestInterval = TimeSpan.FromMilliseconds(CollectorOptions.MaxPollIntervalMs);

    public void Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread is null)
        {
            // A read visits every core in turn and takes a few milliseconds of each. At normal priority a program that keeps one
            // core busy made it wait there for 3 to 5 s, with the whole board's readings behind it.
            _thread = new Thread(RunJobs) { IsBackground = true, Name = "SpaceDeck hardware", Priority = ThreadPriority.Highest };
            _thread.Start();
            _watchTimer = new Timer(_ => LookForStuckRead(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        // One that takes too long goes on by itself, and a later poll takes its result like that of a late read. The poll (GPU,
        // cooler, history, alerts) must not hang with it.
        var resumes = _resumes;
        var before = _turn?.Last;
        var waitsForOld = _turn is { IsOver: false }; // the old read has hung for long already: no use in waiting for it here
        _opening = true;
        _readingStarted = _awakeSince = _time.GetTimestamp();
        _reading = Run(() =>
        {
            // LibreHardwareMonitor has state for the whole process: closing an old instance late would take the new one's locks
            // away. So one whose read hangs is closed before the next opens the same hardware.
            if (before is not null)
            {
                Task.WaitAny(before); // not Wait: one that failed to close is over too
            }

            var started = _time.GetTimestamp();
            if (!_disposed)
            {
                _inner.Open();
            }

            return Snapshot(null, null, null, resumes, started);
        });
        if (Task.WaitAny([_reading], waitsForOld ? TimeSpan.Zero : _openWait) != 0)
        {
            LookIfAnswering();
            if (waitsForOld)
            {
                LogOpenAfterOld(_logger, _turn?.Device ?? "unknown device");
            }
            else
            {
                LogOpenLate(_logger, _openWait.TotalSeconds);
            }

            return;
        }

        var opened = TakeReading();
        _catalog = opened.Catalog;
        _readings = opened.Readings;
        _shown = opened;
        _pending = null;
        _statusFrom = opened;
    }

    public void Update()
    {
        if (_thread is null || _disposed)
        {
            return;
        }

        try
        {
            TakeOrStartRead();
        }
        finally
        {
            LookIfAnswering();
        }

        // Thrown here, as the source itself would have: the poll loop logs it.
        if (_updateError is { } error)
        {
            _updateError = null;
            error.Throw();
        }
    }

    private void TakeOrStartRead()
    {
        if (_reading is { IsCompleted: true })
        {
            Adopt(TakeReading()); // came back after its poll had gone on
        }

        // Waits only for a read started here: one an earlier poll started is late already, and waiting for it again would
        // slow every poll (and every other source) by the wait for as long as it runs.
        if (_reading is null)
        {
            _readingStarted = _awakeSince = _time.GetTimestamp();
            var resumes = _resumes;
            var asleep = _sleepClock(); // before the read starts: a sleep during it counts whole
            _reading = Run(() => ReadOnce(resumes));
            var returned = Task.WaitAny([_reading], _wait) == 0; // doesn't throw for a failed read; TakeReading does
            LogIfOverran(_time.GetElapsedTime(_readingStarted) - (_sleepClock() - asleep));

            if (returned)
            {
                Adopt(TakeReading());
            }
        }
    }

    /// <param name="waited">Without time asleep.</param>
    private void LogIfOverran(TimeSpan waited)
    {
        if (_overrunLines.TakeLeftOut() is > 0 and var leftOut)
        {
            LogOverrunsLeftOut(_logger, leftOut);
        }

        // One this long is a sleep Windows doesn't count as such: the poll loop takes it for one too.
        if (waited - _wait >= LongOverrun && waited < PollingService.LongestOversleep && _overrunLines.TryTake())
        {
            LogWaitOverran(_logger, waited.TotalSeconds, _wait.TotalSeconds);
        }
    }

    public bool TryRefreshCatalog()
    {
        if (_pending is not { } pending)
        {
            return false;
        }

        _catalog = pending.Catalog;
        _readings = pending.Readings;
        _shown = pending;
        _pending = null;
        return true;
    }

    public void Read(Span<SensorReading> into)
    {
        if (into.Length != _readings.Length)
        {
            throw new ArgumentException($"Expected a span of {_readings.Length} readings, got {into.Length}.", nameof(into));
        }

        var late = IsLate;
        IsRepeating = !late && _shown is not null && ReferenceEquals(_shown, _handedOut);
        IsRepeatingLong = IsRepeating && _reading is not null && _time.GetElapsedTime(_readingStarted) >= OldAppHold;
        ReadAt = late ? null : _shown?.StartedAt;
        _handedOut = _shown;
        for (var i = 0; i < _readings.Length; i++)
        {
            into[i] = late ? _readings[i] with { Value = null } : _readings[i];
        }

        if (_readError is { } error)
        {
            _readError = null;
            error.Throw();
        }
    }

    public string? TakeNotice()
    {
        var notice = _notice;
        _notice = null;
        return notice;
    }

    public void OnResumed()
    {
        _resumes++; // what was read, or began to be read, before the sleep isn't a reading of now
        _awakeSince = _time.GetTimestamp();
        LookIfAnswering();
        if (_thread is null || _disposed)
        {
            _inner.OnResumed();
            return;
        }

        // Queued behind a running read; nothing waits for it.
        _ = Run<object?>(() =>
        {
            _inner.OnResumed();
            return null;
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watchTimer?.Dispose();
        if (_thread is null)
        {
            _inner.Dispose();
            _jobs.Dispose();
            return;
        }

        // Waits for a running read: the next open must not use the hardware while this one still does. But not without a
        // limit: a read hung in a driver would freeze the poll. Then the thread closes the source when the read returns.
        var closed = Run<object?>(() =>
        {
            _inner.Dispose();
            return null;
        });
        _turn?.Pass(closed, _inner.CurrentDevice);
        _jobs.CompleteAdding();
        if (Task.WaitAny([closed], _disposeWait) == 0)
        {
            closed.GetAwaiter().GetResult();
        }
        else
        {
            LogCloseLeft(_logger, _disposeWait.TotalSeconds, _inner.CurrentDevice ?? "unknown device");
        }
    }

    /// <summary>One read on the hardware thread, with the same steps and error handling as the poll loop's.</summary>
    private ReadResult ReadOnce(int resumes)
    {
        var started = _time.GetTimestamp();
        _trace.Start();
        _trace.Begin($"{_inner.Name}.update", () => _inner.CurrentDevice);
        ExceptionDispatchInfo? updateError = null;
        string? notice = null;
        try
        {
            _inner.Update();
            notice = _inner.TakeNotice();
            _inner.TryRefreshCatalog();
        }
        catch (Exception ex)
        {
            updateError = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            _trace.EndStep(null);
        }

        return Snapshot(notice, _inner.SlowDevices, updateError, resumes, started);
    }

    /// <summary>The source's catalog and readings, taken on the hardware thread.</summary>
    private ReadResult Snapshot(string? notice, string? slowDevices, ExceptionDispatchInfo? updateError, int resumes, long started)
    {
        var catalog = _inner.Catalog;
        var readings = new SensorReading[catalog.Sensors.Count];
        ExceptionDispatchInfo? readError = null;
        try
        {
            _inner.Read(readings);
        }
        catch (Exception ex)
        {
            Array.Clear(readings);
            readError = ExceptionDispatchInfo.Capture(ex);
        }

        return new ReadResult(catalog, readings, notice, slowDevices, updateError, readError, _inner.Status, _inner.StatusMessage,
            resumes, started, _time.GetTimestamp());
    }

    /// <summary>Takes a finished read: its values now, or with its new catalog once the poll asks for that.</summary>
    private void Adopt(ReadResult result)
    {
        _notice = _notice is null ? result.Notice : result.Notice is null ? _notice : $"{_notice} {result.Notice}";
        _slowDevices = result.SlowDevices;
        _readError = result.ReadError ?? _readError;
        _updateError = result.UpdateError ?? _updateError;
        _statusFrom = result;
        if (ReferenceEquals(result.Catalog, _catalog))
        {
            _readings = result.Readings;
            _shown = result;
            _pending = null;
        }
        else
        {
            _pending = result;
        }
    }

    private ReadResult TakeReading()
    {
        var reading = _reading!;
        _reading = null;
        _opening = false;
        return reading.GetAwaiter().GetResult();
    }

    private Task<T> Run<T>(Func<T> job)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _jobs.Add(() =>
        {
            try
            {
                done.TrySetResult(job());
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        return done.Task;
    }

    private void RunJobs()
    {
        _nativeThreadId = ThreadProbe.CurrentNativeId();
        foreach (var job in _jobs.GetConsumingEnumerable())
        {
            job();
        }

        _jobs.Dispose();
    }

    private void LookForStuckRead()
    {
        if (!_watchLock.TryEnter())
        {
            return;
        }

        try
        {
            if (_trace.Current is { } step)
            {
                _clues.Look(step, _nativeThreadId);
            }

            if (_watch.Look() is { } report)
            {
                if (report.Stuck)
                {
                    LogReadStuck(_logger, report.Seconds, report.Step, ThreadProbe.Describe(_nativeThreadId, _time));
                    _clues.StartCounting();
                }
                else
                {
                    LogReadDone(_logger, report.Seconds, report.Step, _clues.Take());
                }
            }
        }
        catch (Exception)
        {
            // Only a watch: anything thrown on a timer would end the service.
        }
        finally
        {
            _watchLock.Exit();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hardware read stuck for {Seconds} s in {Step}; the other sources go on; its last values are shown again until 8 s, then blank. Thread: {Thread}.")]
    private static partial void LogReadStuck(ILogger logger, long seconds, string step, string thread);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hardware read still running after {Seconds} s of waiting to close ({Device}); it is left to finish on its own thread, which then closes the old source.")]
    private static partial void LogCloseLeft(ILogger logger, double seconds, string device);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Opening the hardware hasn't finished after {Seconds} s; the other sources go on, and its sensors are added once it has.")]
    private static partial void LogOpenLate(ILogger logger, double seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The hardware is opened again once the old read returns ({Device}); the other sources go on until then.")]
    private static partial void LogOpenAfterOld(ILogger logger, string device);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hardware read returned after {Seconds} s in {Step}.{Clues}")]
    private static partial void LogReadDone(ILogger logger, long seconds, string step, string clues);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The poll waited {Waited:0.0} s for the hardware read instead of {Planned:0.0} s: this program's other threads didn't get to run either.")]
    private static partial void LogWaitOverran(ILogger logger, double waited, double planned);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} more polls that waited too long in the last hour weren't logged.")]
    private static partial void LogOverrunsLeftOut(ILogger logger, int count);
}

/// <summary>Whose turn it is with hardware that only one source may have open: the next one opens after the last one closed.</summary>
/// <remarks>Poll thread, except the task itself.</remarks>
internal sealed class HardwareTurn
{
    /// <summary>Done (or failed) once the last source closed.</summary>
    public Task Last { get; private set; } = Task.CompletedTask;

    public bool IsOver => Last.IsCompleted;

    /// <summary>What the last source was reading when it was told to close.</summary>
    public string? Device { get; private set; }

    /// <summary>A source was told to close; <paramref name="closed"/> ends when it has.</summary>
    public void Pass(Task closed, string? device)
    {
        // One that never got its turn says nothing about the device: the one before it still has it.
        Device = device ?? (IsOver ? null : Device);
        Last = closed;
    }
}
