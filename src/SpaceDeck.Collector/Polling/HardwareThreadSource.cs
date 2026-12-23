using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Collector.Polling;

/// <summary>
/// Runs a source on its own thread, so a device that takes seconds to read (LibreHardwareMonitor's CPU update waiting for
/// one busy core) doesn't hold up the poll: the GPU reader, the cooler, alerts, history and clients go on every interval.
/// Every call into the source runs on that one thread, one at a time (LibreHardwareMonitor isn't thread-safe), and a new
/// read starts only once the last one returned. While a read runs late its old values are shown, and blank after
/// <see cref="DefaultHold"/> or when they are from before a sleep, which the app shows as a missed reading. A read stuck past <see cref="StuckAfter"/> is
/// logged with the device and the thread's state, and again when it returns.
/// </summary>
/// <remarks>Members are called from the poll thread, like any source; <see cref="CurrentDevice"/> from any thread.</remarks>
internal sealed partial class HardwareThreadSource : ISensorSource
{
    /// <summary>How long a poll waits for the read it started (not for one an earlier poll started); a normal one takes well under this.</summary>
    internal static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(1);

    /// <summary>A read running this long blanks the source's values until it returns.</summary>
    internal static readonly TimeSpan DefaultHold = TimeSpan.FromSeconds(3);

    /// <summary>How long closing waits for a running read before it leaves the hardware thread to finish by itself.</summary>
    internal static readonly TimeSpan DefaultDisposeWait = TimeSpan.FromSeconds(5);

    /// <summary>A read running this long is logged.</summary>
    internal static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(2);

    private readonly ISensorSource _inner;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly TimeSpan _wait;
    private readonly TimeSpan _hold;
    private readonly TimeSpan _disposeWait;
    private readonly BlockingCollection<Action> _jobs = new();
    private readonly PollTrace _trace;
    private readonly StuckPollWatch _watch;
    private readonly Lock _watchLock = new();
    private Thread? _thread;
    private Timer? _watchTimer;
    private volatile int _nativeThreadId;
    private bool _disposed;

    private Task<ReadResult>? _reading;
    private long _readingStarted;
    private int _resumes;
    private ReadResult? _shown; // the read _readings came from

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
        ExceptionDispatchInfo? UpdateError, ExceptionDispatchInfo? ReadError, SourceStatus Status, string? StatusMessage, int Resumes, long TakenAt);

    /// <param name="wait">How long a poll waits for its read (tests); null for <see cref="DefaultWait"/>.</param>
    /// <param name="hold">How long old values are shown while a read runs (tests); null for <see cref="DefaultHold"/>.</param>
    /// <param name="disposeWait">How long closing waits for a running read (tests); null for <see cref="DefaultDisposeWait"/>.</param>
    public HardwareThreadSource(ISensorSource inner, ILogger logger, TimeProvider? time = null, TimeSpan? wait = null, TimeSpan? hold = null,
        TimeSpan? disposeWait = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _logger = new Logging.SafeLogger(logger); // logs from a timer: a refused log line must not end the service
        _time = time ?? TimeProvider.System;
        _wait = wait ?? DefaultWait;
        _hold = hold ?? DefaultHold;
        _disposeWait = disposeWait ?? DefaultDisposeWait;
        _trace = new PollTrace(_time);
        _watch = new StuckPollWatch(_trace, _time, [StuckAfter]);
    }

    /// <summary>The source read on the hardware thread.</summary>
    public ISensorSource Inner => _inner;

    public string Name => _inner.Name;

    // Taken on the hardware thread with the readings: asking the source from here could pair a status with another's message.
    public SourceStatus Status => _statusFrom?.Status ?? _inner.Status;

    public string? StatusMessage => _statusFrom is { } from ? from.StatusMessage : _inner.StatusMessage;

    public SensorCatalog Catalog => _catalog;

    public string? CurrentDevice => _inner.CurrentDevice;

    /// <summary>Passed through: without it a PawnIO driver installed after the start would never reopen the sources.</summary>
    public bool WantsReopen => _inner.WantsReopen;

    public string? SlowDevices => _slowDevices;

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
            _thread = new Thread(RunJobs) { IsBackground = true, Name = "SpaceDeck hardware" };
            _thread.Start();
            _watchTimer = new Timer(_ => LookForStuckRead(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        // Opening waits as long as it takes, as before: the poll has nothing to publish without a catalog.
        var resumes = _resumes;
        var opened = Run(() =>
        {
            _inner.Open();
            return Snapshot(null, null, null, resumes);
        }).GetAwaiter().GetResult();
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

        if (_reading is { IsCompleted: true })
        {
            Adopt(TakeReading()); // came back after its poll had gone on
        }

        // Waits only for a read started here: one an earlier poll started is late already, and waiting for it again would
        // slow every poll (and every other source) by the wait for as long as it runs.
        if (_reading is null)
        {
            _readingStarted = _time.GetTimestamp();
            var resumes = _resumes;
            _reading = Run(() => ReadOnce(resumes));
            if (Task.WaitAny([_reading], _wait) == 0) // doesn't throw for a failed read; TakeReading does
            {
                Adopt(TakeReading());
            }
        }

        // Thrown here, as the source itself would have: the poll loop logs it.
        if (_updateError is { } error)
        {
            _updateError = null;
            error.Throw();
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

        return Snapshot(notice, _inner.SlowDevices, updateError, resumes);
    }

    /// <summary>The source's catalog and readings, taken on the hardware thread.</summary>
    private ReadResult Snapshot(string? notice, string? slowDevices, ExceptionDispatchInfo? updateError, int resumes)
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
            resumes, _time.GetTimestamp());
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
            if (_watch.Look() is { } report)
            {
                if (report.Stuck)
                {
                    LogReadStuck(_logger, report.Seconds, report.Step, ThreadProbe.Describe(_nativeThreadId));
                }
                else
                {
                    LogReadDone(_logger, report.Seconds, report.Step);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hardware read stuck for {Seconds} s in {Step}; the other sources go on, its values read blank until it returns. Thread: {Thread}.")]
    private static partial void LogReadStuck(ILogger logger, long seconds, string step, string thread);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hardware read still running after {Seconds} s of waiting to close ({Device}); it is left to finish on its own thread, which then closes the old source.")]
    private static partial void LogCloseLeft(ILogger logger, double seconds, string device);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hardware read returned after {Seconds} s in {Step}.")]
    private static partial void LogReadDone(ILogger logger, long seconds, string step);
}
