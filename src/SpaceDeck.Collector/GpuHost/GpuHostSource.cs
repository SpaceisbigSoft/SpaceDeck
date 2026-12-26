using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.GpuHost;

/// <summary>
/// The GPUs, read by the GPU reader child process (<c>SpaceDeck.GpuHost.exe</c>, <c>docs/GPU-READER.md</c>) so a crash in
/// a vendor library (NVIDIA's NVML) ends that process instead of the collector. Supervises it: starts it, asks it for
/// values once per poll, and starts it again after a crash or a hang, with growing delays and then every few minutes
/// (<see cref="ChildRestartPolicy"/>). Also starts it again, not counted as a crash, when it found no GPU (a reader started
/// before the display driver was ready never finds one: LibreHardwareMonitor lists GPUs only when it opens) or one is
/// missing (<see cref="MissingGpuWatch"/>), after the PC resumed, and when the GPU's values stopped changing (<see cref="FrozenGpuWatch"/>; frozen again soon after, they read blank).
/// </summary>
/// <remarks>
/// <para>Sensor ids are LibreHardwareMonitor's, exactly as if the collector read the GPUs itself (<c>lhm:/gpu-nvidia/0/…</c>;
/// the reader builds them with the same <c>LhmSource</c>), so dashboards and history don't notice where they come from. The
/// catalog outlives the reader (<see cref="GpuHostFeed"/>): while it is down its sensors stay listed and read blank.</para>
/// <para>Threads: every <see cref="ISensorSource"/> member runs on the poll thread, which alone starts and stops the
/// process. One task per run reads the reader's frames into the feed. The process is started by full path from the
/// collector's own folder (never looked up on PATH), with that folder as its working directory, and inherits the
/// collector's account (LocalSystem as a service). Windows ends it with the collector (<see cref="ChildJob"/>), also when that is
/// killed while the reader hangs in a driver and can't notice.</para>
/// </remarks>
public sealed partial class GpuHostSource : ISensorSource
{
    /// <summary>The source's name in status entries (Diagnostics shows "Sensor source: gpu"); its sensors keep <c>lhm</c>.</summary>
    public const string SourceName = "gpu";

    /// <summary><see cref="Open"/> waits this long for the reader's first catalog, so the first catalog clients get lists the GPUs.</summary>
    internal static readonly TimeSpan OpenWait = TimeSpan.FromSeconds(20);

    /// <summary>A reader that hasn't sent its first catalog this long after starting is taken for hung (opening the GPUs takes seconds).</summary>
    internal static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);

    /// <summary>A request unanswered this long means the reader hung (inside a driver call, say): it is ended and started again.</summary>
    internal static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// <see cref="Read"/> waits up to this long for the answer to this poll's request, so values are as fresh as when the
    /// collector read the GPUs itself; a slower answer is read on the next poll.
    /// </summary>
    internal static readonly TimeSpan AnswerWait = TimeSpan.FromMilliseconds(250);

    /// <summary>How long a reader may take to close LHM and exit after its input is closed, before it is ended.</summary>
    private static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(2);

    /// <summary>If the frame reader ended but the process hasn't (yet), how long to wait for it to exit before ending it.</summary>
    private static readonly TimeSpan ExitWait = TimeSpan.FromMilliseconds(500);

    private static readonly TimeSpan WaitSlice = TimeSpan.FromMilliseconds(50);

    /// <summary>A reader that found no GPU, on a PC where one was seen before (a driver update), is started again this often.</summary>
    internal static readonly TimeSpan LostGpuRetry = TimeSpan.FromMinutes(2);

    /// <summary>Values frozen again this soon after the reader was restarted for it read blank instead of another restart.</summary>
    internal static readonly TimeSpan FrozenRestartWindow = TimeSpan.FromMinutes(10);

    /// <summary>While too many old readers won't end, it is looked this often whether one did.</summary>
    internal static readonly TimeSpan StuckRecheck = TimeSpan.FromSeconds(10);

    /// <summary>Standard-error lines logged per run (a crash's stack trace is a few dozen); the rest are dropped.</summary>
    private const int MaxErrorLinesPerRun = 60;

    private readonly string _exePath;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly long _origin;
    private readonly ChildRestartPolicy _policy;
    private readonly StuckReaders _stuck;
    private readonly GpuHostFeed _feed = new();
    private readonly FrozenGpuWatch _frozen = new();

    /// <summary>Looks again for a card that is missing beside another one.</summary>
    private readonly MissingGpuWatch _missing = new();

    /// <summary>Looks for a GPU again at 10 s, 30 s and 2 min, while none was ever found (<see cref="RedetectSchedule"/>).</summary>
    private readonly RedetectSchedule _noGpuLooks = new();

    // Set by the frame reader after every frame and when it ends. Never disposed: a reader task of an ended run may
    // still set it, and without a WaitHandle (never asked for) it holds no kernel object.
    private readonly ManualResetEventSlim _signal = new(false);

    // Poll thread only.
    private Process? _process;
    private long _run;
    private TimeSpan _runStartedAt;

    /// <summary>Answers (<see cref="GpuHostFeed.Answers"/>) expected once the last request is answered; ≤ Answers = none outstanding.</summary>
    private long _awaiting;
    private TimeSpan _requestedAt;
    private TimeSpan? _restartAt;
    private bool _stuckLogged;
    private bool _opened;
    private bool _disposed;

    /// <summary>Why the running reader is to be started again at the next <see cref="Update"/> (not a crash); null for no.</summary>
    private string? _restartDue;

    /// <summary>When the reader was last restarted because the values stopped changing.</summary>
    private TimeSpan? _frozenRestartedAt;

    /// <summary>The GPU's values are frozen and read blank (status); null otherwise.</summary>
    private volatile string? _frozenMessage;

    /// <summary>The reader found no GPU (status); null when it found one.</summary>
    private volatile string? _noGpuMessage;
    private volatile bool _noGpuIsError;

    /// <summary>Why no reader runs (crashed, waiting to restart), for the status; null while one runs.</summary>
    private volatile string? _downMessage;

    /// <summary>Why the frame reader of a run stopped reading, when it wasn't the end of the stream.</summary>
    private volatile ReaderEnd? _readerEnd;

    /// <param name="exePath">Full path of <c>SpaceDeck.GpuHost.exe</c> (next to the collector).</param>
    /// <param name="logger">Starts, crashes, restarts and the reader's standard-error lines go here.</param>
    /// <param name="timeProvider">Clock for timeouts and the restart schedule.</param>
    /// <param name="policy">Restart delays and the give-up rule; null for the defaults.</param>
    /// <param name="stuck">Readers that wouldn't end, shared by all sources of a collector; null for this source's own.</param>
    internal GpuHostSource(string exePath, ILogger logger, TimeProvider? timeProvider = null, ChildRestartPolicy? policy = null, StuckReaders? stuck = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
        ArgumentNullException.ThrowIfNull(logger);
        if (!Path.IsPathFullyQualified(exePath))
        {
            throw new ArgumentException("The GPU reader must be started by its full path.", nameof(exePath));
        }

        _exePath = exePath;
        _logger = logger;
        _time = timeProvider ?? TimeProvider.System;
        _origin = _time.GetTimestamp();
        _policy = policy ?? new ChildRestartPolicy();
        _stuck = stuck ?? new StuckReaders();
    }

    private sealed record ReaderEnd(long Run, string Problem);

    public string Name => SourceName;

    public SourceStatus Status => !_opened ? SourceStatus.NotOpened
        : _downMessage is not null || _frozenMessage is not null || (_noGpuMessage is not null && _noGpuIsError) ? SourceStatus.Error
        : _feed.Status is { Status: not SourceStatus.Ok } reported ? reported.Status
        : _missing.Message is not null ? SourceStatus.DeviceNotFound
        : SourceStatus.Ok;

    public string? StatusMessage => !_opened ? null
        : _downMessage ?? _frozenMessage
            ?? (_feed.Status is { Status: not SourceStatus.Ok } reported ? reported.Message : null) ?? _missing.Message ?? _noGpuMessage ?? _feed.Status?.Message;

    public SensorCatalog Catalog => _feed.Catalog;

    public void Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_opened)
        {
            return;
        }

        _opened = true;
        Start();
        var run = _run;
        WaitUntil(() => _process is null || _feed.HasCatalog || _feed.Run != run, OpenWait);
        _feed.TryRefreshCatalog();
    }

    public void Update()
    {
        if (!_opened || _disposed)
        {
            return;
        }

        if (_restartDue is { } why)
        {
            _restartDue = null;
            if (_process is not null)
            {
                Restart(why);
            }
            else if (_restartAt is not null)
            {
                _restartAt = Now(); // waiting after crashes: try now
            }
        }

        if (_process is { } process)
        {
            Supervise(process);
        }

        if (_process is null && _restartAt is { } restartAt && Now() >= restartAt)
        {
            _restartAt = null;
            Start();
        }
    }

    public bool TryRefreshCatalog() => _feed.TryRefreshCatalog();

    /// <summary>
    /// The reader slept too: its timeouts start over, or a healthy one would be ended as hung. It is also started again at
    /// the next update (not a crash): a GPU driver can come back from sleep in a state an open reader never recovers from.
    /// </summary>
    public void OnResumed()
    {
        _runStartedAt = Now();
        _requestedAt = Now();
        _restartDue = "the PC resumed";
    }

    public void Read(Span<SensorReading> into)
    {
        if (_process is not null && _awaiting > _feed.Answers)
        {
            var run = _run;
            WaitUntil(() => _awaiting <= _feed.Answers || _feed.Run != run, AnswerWait);
        }

        var now = Now();
        _feed.Read(into, now, _awaiting > _feed.Answers ? _requestedAt : null);
        var frozen = _frozen.Look(_feed.Catalog, into, now);
        if (frozen.Count == 0)
        {
            // Kept while a new reader hasn't answered yet, but not over a card that is gone: that has its own message.
            if (!_frozen.IsWaiting || _noGpuMessage is not null || _missing.Message is not null)
            {
                _frozenMessage = null;
            }

            return;
        }

        // Blank from the first moment, also in the poll that asks for the restart: not a calm false number.
        var sensors = _feed.Catalog.Sensors;
        for (var i = 0; i < into.Length; i++)
        {
            if (frozen.Contains(sensors[i].HardwareId))
            {
                into[i] = into[i] with { Value = null };
            }
        }

        if (_frozenRestartedAt is not { } at || now - at > FrozenRestartWindow)
        {
            // First time: a new reader opens the driver afresh, which may be all it takes.
            _frozenRestartedAt = now;
            _restartDue = $"read the same GPU values for {FrozenGpuWatch.DefaultFrozenAfter.TotalSeconds:0} s";
            return;
        }

        // Still frozen with a new reader: the driver itself has stopped answering.
        if (_frozenMessage is null)
        {
            LogFrozen(_logger);
        }

        _frozenMessage = "The GPU's values stopped changing (its driver may have stopped answering), so they read blank. Try \"Restart sensors\" in Diagnostics; if that doesn't help, restart the PC.";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _restartAt = null;
        Stop(graceful: true);
        _feed.EndRun(_run);
    }

    /// <summary>One poll's look at the running reader: ended, hung, or ready for the next request.</summary>
    private void Supervise(Process process)
    {
        if (process.HasExited)
        {
            Ended(process.ExitCode == 0 ? "exited" : $"crashed (exit code {ChildExitCodes.Describe(process.ExitCode)})");
            return;
        }

        if (_feed.Run != _run)
        {
            // The frame reader stopped: the end of the stream (the process is exiting), or something unreadable.
            if (process.WaitForExit(ExitWait))
            {
                Ended(process.ExitCode == 0 ? "exited" : $"crashed (exit code {ChildExitCodes.Describe(process.ExitCode)})");
            }
            else
            {
                var problem = _readerEnd is { } end && end.Run == _run ? end.Problem : "closed its output";
                Ended($"sent something unreadable ({problem})");
            }

            return;
        }

        var now = Now();
        if (!_feed.HasCatalog)
        {
            if (now - _runStartedAt > StartTimeout)
            {
                Ended($"didn't open the GPUs within {StartTimeout.TotalSeconds:0} s");
            }

            return;
        }

        if (_feed.RunHardware == 0)
        {
            if (NoGpuRestartDue(now))
            {
                Restart("found no GPU");
                return;
            }
        }
        else
        {
            var wasMissing = _noGpuMessage is not null || _missing.Message is not null;
            _noGpuMessage = null;
            var again = _missing.Look(_feed.Missing, _feed.OnlyBuiltIn, now - _runStartedAt, now);
            if (wasMissing && _missing.Message is null)
            {
                LogGpuFound(_logger);
            }
            else if (!wasMissing && _missing.Message is { } missing)
            {
                LogCardMissing(_logger, missing);
            }

            if (again)
            {
                Restart(_missing.Message is null ? "found only the processor's own graphics" : "is missing a graphics card");
                return;
            }
        }

        if (_awaiting > _feed.Answers)
        {
            if (now - _requestedAt > AnswerTimeout)
            {
                Ended($"stopped answering for {AnswerTimeout.TotalSeconds:0} s");
            }

            return;
        }

        try
        {
            // Counted before asking: an answer that arrives before the next line runs must not make this wait for a second
            // one, which would end a healthy reader after AnswerTimeout.
            var expected = _feed.Answers + 1;
            var input = process.StandardInput.BaseStream;
            input.WriteByte(GpuHostProtocol.ReadRequest);
            input.Flush();
            _awaiting = expected;
            _requestedAt = now;
        }
        catch (IOException)
        {
            // Its input is closed: the reader is exiting. The next poll sees it end.
        }
    }

    /// <summary>
    /// The run found no GPU: whether to start the reader again now. Never found one: at 10 s, 30 s and 2 min, then this PC
    /// has none LibreHardwareMonitor reads. Found one before (a driver update or reset took it away): every <see cref="LostGpuRetry"/>.
    /// </summary>
    private bool NoGpuRestartDue(TimeSpan now)
    {
        if (_feed.Catalog.Hardware.Count == 0)
        {
            var due = _noGpuLooks.IsDue(now, missing: true);
            _noGpuIsError = false;
            _noGpuMessage = _noGpuLooks.IsFinished && !due
                ? "No GPU found. If this PC has one, try \"Restart sensors\" in Diagnostics once its driver is installed."
                : "No GPU found yet; looking again shortly.";
            return due;
        }

        if (_noGpuMessage is null)
        {
            LogGpuLost(_logger, LostGpuRetry.TotalMinutes);
        }

        _noGpuIsError = true;
        _noGpuMessage = $"The GPU isn't found any more (a driver update or reset?). Looking again every {LostGpuRetry.TotalMinutes:0} minutes; GPU sensors read blank until then.";
        return now - _runStartedAt >= LostGpuRetry;
    }

    /// <summary>Starts the running reader again now, not counted as a crash.</summary>
    private void Restart(string why)
    {
        LogRestartingFor(_logger, why);
        Stop(graceful: true);
        _feed.EndRun(_run);
        _signal.Set();
        _frozen.Forget();
        Start();
    }

    private void Start()
    {
        if (_stuck.IsFull)
        {
            if (!_stuckLogged)
            {
                _stuckLogged = true;
                LogReadersStuck(_logger, StuckReaders.Max);
            }

            _restartAt = Now() + StuckRecheck;
            _downMessage = "The last GPU readers can't be ended (the graphics driver has probably stopped answering), so no new one is started and GPU sensors read blank. If this stays, restart the PC.";
            return;
        }

        _stuckLogged = false;
        _run++;
        var run = _run;
        _feed.StartRun(run);
        _awaiting = 0;
        _runStartedAt = Now();

        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                // By full path, so Windows never searches for it; the reader restricts its own DLL search first thing.
                FileName = _exePath,
                WorkingDirectory = Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };

        var errorLines = 0;
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data) && Interlocked.Increment(ref errorLines) <= MaxErrorLinesPerRun)
            {
                LogReaderOutput(_logger, e.Data);
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            process.Dispose();
            _feed.EndRun(run);
            Ended($"couldn't be started ({ex.Message})");
            return;
        }

        _process = process;
        if (ChildJob.TryAdd(process) is { } jobProblem)
        {
            LogNoJob(_logger, jobProblem);
        }

        _downMessage = null;
        process.BeginErrorReadLine();
        var output = process.StandardOutput.BaseStream;
        _ = Task.Run(() => ReadFramesAsync(output, run));
        LogStarted(_logger, process.Id);
    }

    /// <summary>The run ended (or must end): stop the process and start another after the policy's delay, or give up.</summary>
    private void Ended(string what)
    {
        Stop(graceful: false);
        _feed.EndRun(_run);
        _signal.Set();
        var delay = _policy.RecordCrash(Now());
        _restartAt = Now() + delay;
        if (!_policy.BackingOff)
        {
            var seconds = delay.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture);
            _downMessage = $"The GPU reader {what}; it restarts in {seconds} s. GPU sensors read blank until then.";
            LogRestarting(_logger, what, seconds);
        }
        else
        {
            var minutes = _policy.Window.TotalMinutes.ToString("0", CultureInfo.InvariantCulture);
            var wait = delay.TotalMinutes.ToString("0.#", CultureInfo.InvariantCulture);
            _downMessage = $"The GPU reader {what}. It ended {_policy.RecentCrashes} times in {minutes} minutes, so it tries again every {wait} minutes; GPU sensors read blank until then. \"Restart sensors\" in Diagnostics tries now.";
            LogBackingOff(_logger, what, _policy.RecentCrashes, minutes, wait);
        }
    }

    /// <summary>Stops the running process: gracefully closes its input first (it closes LHM and exits), else ends it.</summary>
    private void Stop(bool graceful)
    {
        if (_process is not { } process)
        {
            return;
        }

        _process = null;
        try
        {
            if (graceful && !process.HasExited)
            {
                process.StandardInput.Close();
                if (process.WaitForExit(CloseWait))
                {
                    return;
                }
            }

            if (!process.HasExited)
            {
                process.Kill();
                if (!process.WaitForExit(ExitWait))
                {
                    _stuck.Add(process.Id); // before its handle is closed: the id stays its own until then
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException or NotSupportedException)
        {
            LogStopFailed(_logger, ex);
        }
        finally
        {
            // Also closes our ends of its pipes, which ends the frame reader of this run.
            process.Dispose();
        }
    }

    /// <summary>Reads the frames of run <paramref name="run"/> into the feed until its output ends. Never throws.</summary>
    private async Task ReadFramesAsync(Stream output, long run)
    {
        try
        {
            while (await FrameCodec.ReadAsync(output, GpuHostProtocol.MaxFrameBytes).ConfigureAwait(false) is { } message)
            {
                switch (message)
                {
                    case CatalogMessage catalog when catalog.Catalog is not null:
                        _feed.ApplyCatalog(run, catalog.Catalog);
                        break;
                    case ValuesMessage values:
                        _feed.ApplyValues(run, values, Now());
                        break;
                    case SourceStatusMessage { Sources: [var status, ..] } when status is not null:
                        _feed.ApplyStatus(run, status);
                        break;
                }

                _signal.Set();
            }
        }
        catch (Exception ex)
        {
            // Whatever the reader sent (or a pipe closed under us) must not reach the collector: this run is over, and the
            // poll thread ends the process and restarts it like after a crash.
            _readerEnd = new ReaderEnd(run, ex.Message);
        }
        finally
        {
            _feed.EndRun(run);
            _signal.Set();
        }
    }

    /// <summary>
    /// Waits (on the poll thread) until <paramref name="done"/> or <paramref name="timeout"/>, waking on every frame. Real
    /// time, not <see cref="_time"/>: this blocks the thread, and a test's hand-moved clock would never let it go.
    /// </summary>
    private void WaitUntil(Func<bool> done, TimeSpan timeout)
    {
        var started = Stopwatch.GetTimestamp();
        while (!done())
        {
            var left = timeout - Stopwatch.GetElapsedTime(started);
            if (left <= TimeSpan.Zero)
            {
                return;
            }

            _signal.Wait(left < WaitSlice ? left : WaitSlice);
            _signal.Reset();
        }
    }

    private TimeSpan Now() => _time.GetElapsedTime(_origin);

    [LoggerMessage(Level = LogLevel.Information, Message = "GPU reader started (process {ProcessId}).")]
    private static partial void LogStarted(ILogger logger, int processId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GPU reader {What}, restarting in {Seconds} s.")]
    private static partial void LogRestarting(ILogger logger, string what, string seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "GPU reader {What}. It ended {Count} times in {Minutes} minutes, so it is started again only every {Wait} minutes; if this keeps happening, set GpuReader to Off in collector.json.")]
    private static partial void LogBackingOff(ILogger logger, string what, int count, string minutes, string wait);

    [LoggerMessage(Level = LogLevel.Information, Message = "GPU reader {Why}: starting it again (not counted as a crash).")]
    private static partial void LogRestartingFor(ILogger logger, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GPU values stopped changing again after the GPU reader was restarted: they read blank until they change.")]
    private static partial void LogFrozen(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} GPU readers were ended but are still there, stuck in the graphics driver: no other is started until one is gone.")]
    private static partial void LogReadersStuck(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The GPU reader found no GPU, though one was there before; looking again every {Minutes} minutes.")]
    private static partial void LogGpuLost(ILogger logger, double minutes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GPU reader: {Missing}")]
    private static partial void LogCardMissing(ILogger logger, string missing);

    [LoggerMessage(Level = LogLevel.Information, Message = "Windows won't end the GPU reader by itself if the collector is killed: {Problem}")]
    private static partial void LogNoJob(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "The GPU reader found the GPU again.")]
    private static partial void LogGpuFound(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GPU reader: {Line}")]
    private static partial void LogReaderOutput(ILogger logger, string? line);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't stop the GPU reader cleanly.")]
    private static partial void LogStopFailed(ILogger logger, Exception ex);
}
