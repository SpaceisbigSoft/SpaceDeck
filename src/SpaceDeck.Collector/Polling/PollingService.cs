using System.Diagnostics;
using Microsoft.Extensions.Options;
using SpaceDeck.Collector.Logging;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Polling;

/// <summary>
/// Reads every source on one dedicated thread (LibreHardwareMonitor is not thread-safe; it runs on its own thread
/// through <see cref="HardwareThreadSource"/>) and publishes catalog, values and status to the <see cref="SensorHub"/>.
/// </summary>
public sealed partial class PollingService : BackgroundService
{
    private readonly SensorHub _hub;
    private readonly ISensorSourceFactory _factory;
    private readonly SafeLogger _logger;
    private readonly CollectorOptions _settings;
    private readonly HashSet<string> _loggedErrors = new(StringComparer.Ordinal);
    private readonly string _configPath;
    private readonly string? _persistBlockedReason;
    private readonly Func<IEnumerable<SourceStatusEntry>>? _extraStatuses;

    private static readonly TimeSpan WaitSlice = TimeSpan.FromMilliseconds(100);

    private static readonly TimeSpan ShortestInterval = TimeSpan.FromMilliseconds(CollectorOptions.MinPollIntervalMs);

    /// <summary>
    /// Opening LibreHardwareMonitor is heavy (driver, WMI, SMART wakes drives), so sources are reopened at most this
    /// often however fast clients toggle the sensor groups; a later change waits for the next slot.
    /// </summary>
    private static readonly TimeSpan MinReopenInterval = TimeSpan.FromSeconds(5);

    /// <summary>How long a reopen is put off while a source's read still runs; then it goes on (closing waits a bounded time).</summary>
    internal static readonly TimeSpan ReopenBusyLimit = TimeSpan.FromSeconds(60);

    /// <summary>Right after a resume devices can read 0 until they are awake again: nothing is read or recorded this long.</summary>
    internal static readonly TimeSpan SettleAfterResume = TimeSpan.FromSeconds(5);

    /// <summary>Sleep shorter than this isn't a resume (and covers rounding of the two clocks).</summary>
    private static readonly TimeSpan ShortestSleep = TimeSpan.FromSeconds(2);

    /// <summary>A wait this much longer than planned means the PC stood still, whatever Windows says about sleep.</summary>
    internal static readonly TimeSpan LongestOversleep = TimeSpan.FromSeconds(30);

    /// <summary>After an unexpected error the sources are closed, and opened again after this long.</summary>
    private static readonly TimeSpan RecoverDelay = TimeSpan.FromSeconds(5);

    /// <summary>A second unexpected error this soon after the first ends the service (Windows restarts it).</summary>
    private static readonly TimeSpan RecoverWindow = TimeSpan.FromMinutes(10);

    /// <summary>A poll slower than this (or than twice the interval) is logged with its steps.</summary>
    private static readonly TimeSpan SlowPoll = TimeSpan.FromSeconds(2);

    private const int SlowPollLinesPerHour = 20;

    /// <summary>How often the misread fan speeds dropped since the last line are logged (only when there were any).</summary>
    private static readonly TimeSpan GlitchLogEvery = TimeSpan.FromHours(1);

    /// <summary>Disk history must fail this long before the app is told: a file locked for a moment isn't news.</summary>
    private static readonly TimeSpan DiskProblemShownAfter = TimeSpan.FromMinutes(1);

    /// <summary>Source name of the status entry for disk history that can't be written.</summary>
    internal const string HistoryStatusSource = "history";

    /// <summary>Source name of the status entry while the collector is in a restart loop (<see cref="RestartLoop"/>).</summary>
    internal const string RestartLoopStatusSource = "collector";

    /// <summary>In a restart loop: the wait before the hardware is opened, at the start and after each failure.</summary>
    internal static readonly TimeSpan RestartLoopDelay = TimeSpan.FromMinutes(2);

    private readonly Action? _fatalExit;
    private readonly Func<TimeSpan> _sleepClock;
    private readonly TimeSpan _recoverDelay;
    private readonly TimeSpan _restartLoopDelay;

    /// <summary>Unexpected ends that made this a restart loop; 0 when it isn't one (or no longer is).</summary>
    private volatile int _restartLoop;

    /// <summary>The collector still counts as being in a restart loop: over once it ran long enough. Any thread.</summary>
    internal bool IsInRestartLoop => _restartLoop > 0;
    private readonly PollTrace _trace = new(TimeProvider.System);
    private readonly HourlyLogLimit _slowLines = new(SlowPollLinesPerHour, TimeProvider.System);
    private TimeSpan _asleep;
    private long? _resumedAt;
    private long? _diskProblemSince;

    private bool _reopenDue;
    private long _lastReopenTimestamp;
    private readonly TimeSpan _reopenBusyLimit;
    private long? _reopenPutOffSince;

    private IReadOnlyList<ISensorSource> _sources = [];
    private int[] _offsets = [];
    private SensorReading[] _buffer = [];
    private int _catalogVersion;
    private long _sequence;
    private long _publishedAt;
    private int _publishedCatalog;
    private string[] _ids = [];
    private string[] _names = [];

    // Single misread fan and pump speeds are held back a reading and dropped when the next one snaps back.
    private readonly SpeedGlitchFilter _glitches = new();

    // Load readings that can't be real (below 0 %, or a D3D engine above 100 %) are replaced by the last good one.
    private readonly LoadRangeFilter _loads = new();

    // Temperatures and watts of processors and graphics cards that can't be: no reading.
    private readonly ImpossibleReadingFilter _impossible = new();

    // Just after a wake: fixed voltages that still read 0, and the first power reading.
    private readonly WakeFilter _wake = new();

    // Misread fan speeds of the last full hour, for Diagnostics; null when there were none.
    private string? _fanNote;
    private int _pollsThisHour;
    private readonly Dictionary<string, (string Name, int Count)> _misreadsThisHour = new(StringComparer.Ordinal);
    private long _fanNoteDueMs = Environment.TickCount64 + (long)GlitchLogEvery.TotalMilliseconds;

    /// <summary>Sensors whose lowest and highest are kept although they are gone, before the gone ones are let go.</summary>
    private const int MaxMinMax = 10_000;
    private long _glitchLogDueMs = Environment.TickCount64 + (long)GlitchLogEvery.TotalMilliseconds;

    // Lowest and highest of every sensor, from the published values: a source's own would keep what the filters leave out.
    // Restarted by a client ("reset min/max").
    private readonly Dictionary<string, (float Min, float Max)> _minMax = new(StringComparer.Ordinal);

    /// <summary>What each graphics card was called last: another name for an id is another card (<see cref="TiedHardware.IsAnother"/>).</summary>
    private readonly Dictionary<string, string> _cardNames = new(StringComparer.Ordinal);
    private readonly long _startedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private long? _minMaxResetUnixMs;

    /// <param name="configPath">collector.json to save settings to (tests pass a temp file).</param>
    /// <param name="persistBlockedReason">When set, saving settings is refused with this message (the data folder isn't safe).</param>
    /// <param name="extraStatuses">Status entries that aren't sensor sources, published with theirs every poll (the cooler
    /// screen pipe next to <c>lianli</c>).</param>
    /// <param name="fatalExit">Ends the process with an error code after the poll thread failed for good, so Windows restarts
    /// the service (a host that stops by itself looks like a clean stop to Windows). Null: the host stops.</param>
    /// <param name="sleepClock">Time the PC has been asleep (tests); null for <see cref="SleepClock"/>.</param>
    /// <param name="recoverDelay">Wait before the sources are opened again after an unexpected error (tests); in a restart
    /// loop also the longer wait.</param>
    /// <param name="restartLoop">Unexpected ends of the collector just before this start when they make a restart loop
    /// (<see cref="RestartLoop.IsLooping"/>), else 0. In a loop the service never ends itself: it waits
    /// <see cref="RestartLoopDelay"/> before opening the hardware and after each failure, and says so in a status entry.</param>
    /// <param name="reopenBusyLimit">How long a reopen waits for a busy source (tests); null for <see cref="ReopenBusyLimit"/>.</param>
    public PollingService(SensorHub hub, ISensorSourceFactory factory, IOptions<CollectorOptions> options, ILogger<PollingService> logger,
        string? configPath = null, string? persistBlockedReason = null, Func<IEnumerable<SourceStatusEntry>>? extraStatuses = null,
        Action? fatalExit = null, Func<TimeSpan>? sleepClock = null, TimeSpan? recoverDelay = null, int restartLoop = 0,
        TimeSpan? reopenBusyLimit = null)
    {
        _reopenBusyLimit = reopenBusyLimit ?? ReopenBusyLimit;
        _fatalExit = fatalExit;
        _sleepClock = sleepClock ?? SleepClock.Asleep;
        _recoverDelay = recoverDelay ?? RecoverDelay;
        _restartLoopDelay = recoverDelay ?? RestartLoopDelay;
        _restartLoop = restartLoop;
        _configPath = configPath ?? CollectorConfigFile.DefaultPath;
        _persistBlockedReason = persistBlockedReason;
        _extraStatuses = extraStatuses;
        ArgumentNullException.ThrowIfNull(options);
        _hub = hub;
        _hub.IsHeldBack = _glitches.IsHeldBack;
        _factory = factory;
        _logger = new SafeLogger(logger); // nothing on the poll thread, its crash path included, may stop at a log line

        // Copy so runtime changes (SetConfig) don't mutate the shared options instance.
        var o = options.Value;
        _settings = new CollectorOptions
        {
            PollIntervalMs = CollectorOptions.ClampInterval(o.PollIntervalMs),
            HistorySeconds = o.HistorySeconds,
            StorageEnabled = o.StorageEnabled,
            NetworkEnabled = o.NetworkEnabled,
            ControllersEnabled = o.ControllersEnabled,
            GpuReader = o.GpuReader,
            GpuEnabled = o.GpuEnabled,
            MemoryTemperaturesEnabled = o.MemoryTemperaturesEnabled,
            PipeName = o.PipeName,
            ReplayFile = o.ReplayFile,
        };
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Run(stoppingToken);
                done.TrySetResult();
            }
            catch (Exception ex)
            {
                LogPollThreadCrashed(_logger, ex);
                _fatalExit?.Invoke();
                done.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "SpaceDeck poll",
        };
        thread.Start();
        return done.Task;
    }

    private void Run(CancellationToken token)
    {
        var watch = new StuckPollWatch(_trace, TimeProvider.System);
        var watchLock = new Lock();
        using var watchTimer = new Timer(_ => LookForStuckPoll(watch, watchLock), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        if (_restartLoop > 0)
        {
            // The last starts all ended unexpectedly, maybe in the hardware itself: wait before touching it again, with
            // the pipe up so the app can say why.
            LogRestartLoop(_logger, _restartLoop, RestartLoop.Window.TotalMinutes, _restartLoopDelay.TotalSeconds);
            PublishCollectorStatus();
            PublishStatus();
            token.WaitHandle.WaitOne(_restartLoopDelay);
        }

        long? failedAt = null;
        while (!token.IsCancellationRequested)
        {
            try
            {
                PollUntilStopped(token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested
                && (_restartLoop > 0 || failedAt is not { } last || Stopwatch.GetElapsedTime(last) > RecoverWindow))
            {
                // One more try with fresh sources before the service gives up; in a restart loop, tries on and on, slowly.
                failedAt = Stopwatch.GetTimestamp();
                LogPollFailed(_logger, ex, (_restartLoop > 0 ? _restartLoopDelay : _recoverDelay).TotalSeconds);
            }
            catch (Exception ex) when (token.IsCancellationRequested)
            {
                LogOnce("poll", ex); // stopping anyway
            }
            finally
            {
                _trace.EndStep(null);
                CloseSources();
            }

            if (!token.IsCancellationRequested)
            {
                token.WaitHandle.WaitOne(_restartLoop > 0 ? _restartLoopDelay : _recoverDelay);
            }
        }
    }

    /// <summary>Opens the sources and polls them until the service stops (or something unexpected throws).</summary>
    private void PollUntilStopped(CancellationToken token)
    {
        _hub.SetPollInterval(_settings.PollIntervalMs);
        PublishCollectorStatus();
        _trace.Begin(StuckPollWatch.OpenStep, CurrentDevice);
        OpenSources();
        _trace.EndStep(null);
        _lastReopenTimestamp = Stopwatch.GetTimestamp();
        _asleep = _sleepClock();
        var openedAt = Stopwatch.GetTimestamp();

        var planned = TimeSpan.Zero;
        var waited = TimeSpan.Zero;
        while (!token.IsCancellationRequested)
        {
            var cpu = Environment.CpuUsage.TotalTime;
            var gc = GC.GetTotalPauseDuration();
            var resumedAt = _resumedAt;
            _trace.Start();

            NoticeResume(waited - planned);
            if (_restartLoop > 0 && Stopwatch.GetElapsedTime(openedAt) > RecoverWindow)
            {
                _restartLoop = 0; // ran long enough: no longer a loop, the status entry goes
                LogRestartLoopOver(_logger, RecoverWindow.TotalMinutes);
            }

            _trace.Begin("config");
            ApplyPendingConfig();
            ReopenIfDue();
            Tick();
            var elapsed = _trace.End();

            NoticeResume(TimeSpan.Zero);
            if (resumedAt == _resumedAt) // a poll the PC slept through isn't slow
            {
                LogIfSlow(elapsed, waited, planned, Environment.CpuUsage.TotalTime - cpu, GC.GetTotalPauseDuration() - gc);
            }

            planned = TimeSpan.FromMilliseconds(_hub.PollIntervalMs) - elapsed;
            planned = planned > TimeSpan.Zero ? planned : TimeSpan.Zero;
            var waitStarted = Stopwatch.GetTimestamp();
            var wait = planned;
            // Wait in short slices so a settings change from the app applies promptly even at a 5 s interval. But no poll sooner
            // than the shortest interval after the last: a client that sends changes on and on would make the collector read
            // the hardware and write collector.json without a pause.
            while (wait > TimeSpan.Zero && !token.IsCancellationRequested
                && !(_hub.HasPendingConfig && elapsed + Stopwatch.GetElapsedTime(waitStarted) >= ShortestInterval))
            {
                var slice = wait < WaitSlice ? wait : WaitSlice;
                token.WaitHandle.WaitOne(slice);
                wait -= slice;
            }

            waited = Stopwatch.GetElapsedTime(waitStarted);
        }
    }

    /// <summary>
    /// After the PC slept: logs it, tells the sources, and blanks the readings for <see cref="SettleAfterResume"/>, so a
    /// voltage or fan that reads 0 while its chip wakes up isn't shown, recorded or alerted on.
    /// </summary>
    private void NoticeResume(TimeSpan oversleep)
    {
        var asleep = _sleepClock();
        var slept = asleep - _asleep;
        _asleep = asleep;
        slept = slept >= ShortestSleep ? slept : oversleep >= LongestOversleep ? oversleep : TimeSpan.Zero;
        if (slept == TimeSpan.Zero || _settings.IsReplay)
        {
            return;
        }

        LogResumed(_logger, (long)slept.TotalSeconds, SettleAfterResume.TotalSeconds);
        _resumedAt = Stopwatch.GetTimestamp();
        _wake.Resumed();
        foreach (var source in _sources)
        {
            source.OnResumed();
        }
    }

    private bool IsSettling => _resumedAt is { } at && Stopwatch.GetElapsedTime(at) < SettleAfterResume;

    /// <summary>The device the sources are reading now (any thread).</summary>
    private string? CurrentDevice() => _sources.Select(s => s.CurrentDevice).FirstOrDefault(d => d is not null);

    private void LookForStuckPoll(StuckPollWatch watch, Lock watchLock)
    {
        if (!watchLock.TryEnter())
        {
            return; // the look before this one is still logging
        }

        try
        {
            if (watch.Look() is { } report)
            {
                if (report.Stuck)
                {
                    LogStuck(_logger, report.Seconds, report.Step);
                }
                else
                {
                    LogRunningAgain(_logger, report.Seconds, report.Step);
                }
            }
        }
        catch (Exception)
        {
            // Only a watch: anything thrown on a timer would end the service.
        }
        finally
        {
            watchLock.Exit();
        }
    }

    /// <summary>One line with the steps of a slow poll, or of one the PC was late for: which device or file it waited on.</summary>
    private void LogIfSlow(TimeSpan elapsed, TimeSpan waited, TimeSpan planned, TimeSpan cpu, TimeSpan gc)
    {
        if (_slowLines.TakeLeftOut() is > 0 and var leftOut)
        {
            LogSlowLeftOut(_logger, leftOut);
        }

        var twice = TimeSpan.FromMilliseconds(2L * _hub.PollIntervalMs);
        var limit = twice < SlowPoll ? twice : SlowPoll;
        if ((elapsed <= limit && waited - planned <= SlowPoll) || !_slowLines.TryTake())
        {
            return;
        }

        LogSlowPoll(_logger, (long)elapsed.TotalMilliseconds, _trace.Steps, (long)waited.TotalMilliseconds, (long)planned.TotalMilliseconds,
            (long)cpu.TotalMilliseconds, (long)gc.TotalMilliseconds,
            _sources.OfType<Plugins.PluginBridgeSource>().FirstOrDefault()?.DescribeLastValues() ?? "no plugin data");
    }

    private void Tick()
    {
        var readAt = Stopwatch.GetTimestamp();

        // Not read at all while the hardware wakes up: LibreHardwareMonitor would keep a 0 as the lowest value for good.
        if (!IsSettling)
        {
            ReadSources();
        }

        // Asked again after reading: the PC may have gone to sleep in the middle of it.
        NoticeResume(TimeSpan.Zero);
        if (IsSettling)
        {
            for (var i = 0; i < _buffer.Length; i++)
            {
                _buffer[i] = _buffer[i] with { Value = null };
            }
        }

        // The poll after one that waited its whole interval for the hardware comes at once: nothing new to say, and the reading
        // sent a moment ago would be followed by its own repeat.
        if (!IsSettling && IsHardwareRepeating && _publishedCatalog == _catalogVersion
            && Stopwatch.GetElapsedTime(_publishedAt) < TimeSpan.FromMilliseconds(_hub.PollIntervalMs / 4.0))
        {
            PublishStatus();
            return;
        }

        ApplyResetRequests();
        var values = new float?[_buffer.Length];
        var min = new float?[_buffer.Length];
        var max = new float?[_buffer.Length];
        float?[]? held = null;
        var tracked = _minMax.Count > 0 && _ids.Length == _buffer.Length;
        var sinceWake = _resumedAt is { } wokeAt ? Stopwatch.GetElapsedTime(wokeAt) : TimeSpan.MaxValue;
        _pollsThisHour++;
        var source = 0;
        for (var i = 0; i < _buffer.Length; i++)
        {
            while (source + 1 < _offsets.Length && i >= _offsets[source + 1])
            {
                source++;
            }

            var isRepeat = source < _sources.Count && _sources[source].IsRepeating;
            var raw = _buffer[i].Value is { } read && float.IsInfinity(read) ? null : _buffer[i].Value; // a division by zero somewhere
            values[i] = _loads.Filter(i, _glitches.Filter(i, _impossible.Filter(i, _wake.Filter(i, raw, sinceWake)), isRepeat));
            min[i] = _buffer[i].Min;
            max[i] = _buffer[i].Max;
            if (tracked && _minMax.TryGetValue(_ids[i], out var range))
            {
                if (values[i] is { } v && !float.IsNaN(v) && _glitches.IsSettled(i))
                {
                    range = (float.IsNaN(range.Min) ? v : Math.Min(range.Min, v), float.IsNaN(range.Max) ? v : Math.Max(range.Max, v));
                    _minMax[_ids[i]] = range;
                }

                min[i] = float.IsNaN(range.Min) ? null : range.Min;
                max[i] = float.IsNaN(range.Max) ? null : range.Max;
            }

            if (isRepeat && values[i] is not null)
            {
                (held ??= new float?[_buffer.Length])[i] = values[i];
                values[i] = _sources[source].IsRepeatingLong ? null : values[i];
            }
        }

        _hub.IsRepeating = !IsSettling && IsHardwareRepeating;
        _hub.ReadAt = _sources.Min(s => s.ReadAt) ?? readAt;
        _hub.PublishValues(new ValuesMessage(_catalogVersion, ++_sequence, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), values, min, max, held), _trace);
        (_publishedAt, _publishedCatalog) = (Stopwatch.GetTimestamp(), _catalogVersion);
        LogDroppedGlitches();
        if (_hub.Disk?.TakeNotice() is { } diskNotice)
        {
            LogSourceNotice(_logger, HistoryStatusSource, diskNotice);
        }

        _trace.Begin("status");
        PublishStatus();
    }

    /// <summary>Not the plugin: its values come by themselves (<see cref="SensorHub.IsRepeating"/>).</summary>
    private bool IsHardwareRepeating => _sources.Any(s => s.IsRepeating && s is not Plugins.PluginBridgeSource);

    /// <summary>Updates every source and copies its readings into the buffer.</summary>
    private void ReadSources()
    {
        var catalogChanged = false;
        foreach (var source in _sources)
        {
            try
            {
                _trace.Begin($"{source.Name}.update", CurrentDevice);
                source.Update();
                _trace.EndStep(source.SlowDevices);
                if (source.TakeNotice() is { } notice)
                {
                    LogSourceNotice(_logger, source.Name, notice);
                }

                _trace.Begin($"{source.Name}.catalog");
                catalogChanged |= source.TryRefreshCatalog();
            }
            catch (Exception ex)
            {
                LogOnce(source.Name, ex);
            }
        }

        if (catalogChanged)
        {
            _trace.Begin("catalog");
            PublishCatalog();
        }

        for (var i = 0; i < _sources.Count; i++)
        {
            var count = _sources[i].Catalog.Sensors.Count;
            var slice = _buffer.AsSpan(_offsets[i], count);
            try
            {
                _trace.Begin($"{_sources[i].Name}.read");
                _sources[i].Read(slice);
            }
            catch (Exception ex)
            {
                slice.Clear();
                LogOnce(_sources[i].Name, ex);
            }
        }

        _trace.EndStep(null);
    }

    /// <summary>Starts min/max over for the requested sensors (null = all, which also stamps the reset time).</summary>
    private void ApplyResetRequests()
    {
        var (all, ids) = _hub.TakeResetRequests();
        if (!all && ids.Length == 0)
        {
            return;
        }

        if (all)
        {
            _minMax.Clear();
            foreach (var id in _ids)
            {
                _minMax[id] = (float.NaN, float.NaN);
            }

            _minMaxResetUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            LogMinMaxReset(_logger, _ids.Length);
        }
        else
        {
            var known = _ids.ToHashSet(StringComparer.Ordinal);
            foreach (var id in ids.Where(known.Contains))
            {
                _minMax[id] = (float.NaN, float.NaN);
            }

            LogMinMaxReset(_logger, ids.Length);
        }

        PublishCollectorStatus();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Min/max reset for {Count} sensors.")]
    private static partial void LogMinMaxReset(ILogger logger, int count);

    private void ApplyPendingConfig()
    {
        // One at a time, in order: a change to save and one for now only are kept apart.
        while (_hub.TakeConfigRequest() is { } request)
        {
            ApplyConfig(request);
        }
    }

    private void ApplyConfig(SetConfigRequest request)
    {
        if (request.PollIntervalMs is { } interval)
        {
            _settings.PollIntervalMs = CollectorOptions.ClampInterval(interval);
            _hub.SetPollInterval(_settings.PollIntervalMs);
            _hub.History.Grow(_settings.HistoryCapacity());
            LogIntervalChanged(_logger, _settings.PollIntervalMs);
        }

        if (request.StorageEnabled is { } storage && storage != _settings.StorageEnabled)
        {
            _settings.StorageEnabled = storage;
            _reopenDue = true;
        }

        if (request.NetworkEnabled is { } network && network != _settings.NetworkEnabled)
        {
            _settings.NetworkEnabled = network;
            _reopenDue = true;
        }

        if (request.ControllersEnabled is { } controllers && controllers != _settings.ControllersEnabled)
        {
            _settings.ControllersEnabled = controllers;
            _reopenDue = true;
        }

        if (request.MemoryTemperaturesEnabled is { } memory && memory != _settings.MemoryTemperaturesEnabled)
        {
            _settings.MemoryTemperaturesEnabled = memory;
            _reopenDue = true;
        }

        if (request.GpuEnabled is { } gpus)
        {
            // Also when "GpuReader": "Off" already kept them off: the switch itself is what gets saved.
            var wereRead = _settings.ReadsGpus;
            _settings.SwitchGpus(gpus);
            _reopenDue |= _settings.ReadsGpus != wereRead;
        }

        string? configError = null;
        if (request.Persist && _settings.IsReplay)
        {
            configError = "Replay mode: settings aren't saved.";
        }
        else if (request.Persist && _persistBlockedReason is not null)
        {
            configError = _persistBlockedReason;
        }
        else if (request.Persist)
        {
            try
            {
                CollectorConfigFile.Save(_configPath, _settings, request);
                LogConfigSaved(_logger, _configPath);
            }
            catch (Exception ex)
            {
                // Anything (a hand-edited file with the same key twice, say): a file must not end the poll thread.
                configError = $"Couldn't save {_configPath}: {ex.Message}";
                LogConfigSaveFailed(_logger, ex, _configPath);
            }
        }

        PublishCollectorStatus(configError);
    }

    /// <summary>Reopens the sources for changed sensor groups, unless they were reopened less than <see cref="MinReopenInterval"/> ago.</summary>
    private void ReopenIfDue()
    {
        // "Restart sensors" from a client, or a source that can only start reading once reopened (PawnIO installed later).
        if (_hub.TakeRestartSensorsRequest())
        {
            LogRestartSensors(_logger, "a client asked");
            _reopenDue = true;
        }
        else if (!_reopenDue && _sources.FirstOrDefault(s => s.WantsReopen) is { } wants)
        {
            LogRestartSensors(_logger, $"source {wants.Name} asked");
            _reopenDue = true;
        }

        if (!_reopenDue || Stopwatch.GetElapsedTime(_lastReopenTimestamp) < MinReopenInterval)
        {
            return;
        }

        // Closing a source whose read hangs in a driver would wait for it on the poll thread: put the reopen off (it stays
        // due) until the read returns, for at most the limit.
        if (_sources.FirstOrDefault(s => s.IsBusy) is { } busy)
        {
            if (_reopenPutOffSince is null)
            {
                _reopenPutOffSince = Stopwatch.GetTimestamp();
                LogReopenPutOff(_logger, busy.Name);
            }

            if (Stopwatch.GetElapsedTime(_reopenPutOffSince.Value) < _reopenBusyLimit)
            {
                return;
            }
        }

        _reopenPutOffSince = null;
        _reopenDue = false;
        _trace.Begin(StuckPollWatch.OpenStep, CurrentDevice);
        LogReopening(_logger, _settings.StorageEnabled, _settings.NetworkEnabled, _settings.ControllersEnabled,
            _settings.MemoryTemperaturesEnabled, _settings.ReadsGpus);
        CloseSources();
        OpenSources();
        _trace.EndStep(null);
        _lastReopenTimestamp = Stopwatch.GetTimestamp();
    }

    /// <summary>Tells clients the current settings and how the collector is running.</summary>
    private void PublishCollectorStatus(string? configError = null) =>
        _hub.PublishCollectorStatus(new CollectorStatusMessage(
            _settings.PollIntervalMs,
            _settings.StorageEnabled,
            _settings.NetworkEnabled,
            _settings.ControllersEnabled,
            _settings.HistorySeconds,
            IsService: Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService(),
            IsElevated: SpaceDeck.Sources.Lhm.SystemChecks.Elevation.IsElevated(),
            ConfigPath: _configPath,
            ConfigError: configError,
            StartedUnixMs: _startedUnixMs,
            MinMaxResetUnixMs: _minMaxResetUnixMs,
            DiskHistory: _hub.Disk is not null,
            CanRestartSensors: !_settings.IsReplay, // a replay has no hardware to restart
            HourlyHistory: _hub.Disk is not null,
            MemoryTemperaturesEnabled: _settings.MemoryTemperaturesEnabled,
            GpuEnabled: _settings.ReadsGpus,
            CalculatedHistory: _hub.Disk is not null));

    [LoggerMessage(Level = LogLevel.Information, Message = "Restarting the sensors ({Why}).")]
    private static partial void LogRestartSensors(ILogger logger, string why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved settings to {Path}.")]
    private static partial void LogConfigSaved(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't save settings to {Path}.")]
    private static partial void LogConfigSaveFailed(ILogger logger, Exception ex, string path);

    private void OpenSources()
    {
        _sources = _factory.Create(_settings);
        foreach (var source in _sources)
        {
            try
            {
                source.Open();
                LogSourceOpened(_logger, source.Name, source.Status, source.Catalog.Sensors.Count, source.StatusMessage ?? "");
            }
            catch (Exception ex)
            {
                LogOnce(source.Name, ex);
            }
        }

        PublishCatalog();
        PublishStatus();
    }

    private void CloseSources()
    {
        _hub.AnnounceSourcesClosing();
        foreach (var source in _sources)
        {
            try
            {
                source.Dispose();
            }
            catch (Exception ex)
            {
                LogOnce(source.Name, ex);
            }
        }

        _sources = [];
    }

    /// <summary>Merges all source catalogs into one and resizes the read buffer to match.</summary>
    private void PublishCatalog()
    {
        var hardware = new List<HardwareInfo>();
        var sensors = new List<SensorInfo>();
        _offsets = new int[_sources.Count];

        for (var i = 0; i < _sources.Count; i++)
        {
            var catalog = _sources[i].Catalog;
            _offsets[i] = sensors.Count;
            hardware.AddRange(catalog.Hardware);
            sensors.AddRange(catalog.Sensors);
        }

        LogDroppedGlitches(force: true); // before the ids change: the counts are by the old catalog's order
        _buffer = new SensorReading[sensors.Count];
        _ids = [.. sensors.Select(s => s.Id)];
        _names = [.. sensors.Select(s => s.Name)];
        _glitches.SetSensors(sensors);
        _loads.SetSensors(sensors);
        _impossible.SetSensors(hardware, sensors);
        _wake.SetSensors(sensors);

        foreach (var device in hardware.Where(h => h.Kind == HardwareKind.Gpu))
        {
            if (_cardNames.TryGetValue(device.Id, out var before) && TiedHardware.IsAnother(before, device.Name))
            {
                // The number is another card's now: the old one's lowest and highest aren't its own.
                foreach (var id in _minMax.Keys.Where(id => id.StartsWith(device.Id + "/", StringComparison.Ordinal)).ToList())
                {
                    _minMax.Remove(id);
                }
            }

            if (before is null || !TiedHardware.IsBareName(device.Name))
            {
                _cardNames[device.Id] = device.Name;
            }
        }

        // A sensor that is gone keeps its lowest and highest: after "Restart sensors" some come back a few polls later.
        if (_minMax.Count > MaxMinMax)
        {
            var current = _ids.ToHashSet(StringComparer.Ordinal);
            foreach (var gone in _minMax.Keys.Where(id => !current.Contains(id)).ToList())
            {
                _minMax.Remove(gone);
            }
        }

        // Every sensor's min/max is kept here, from the filtered values: the source's own would keep a misread for as long as
        // it runs (a doubled fan speed, a load of -252,158 %, the power just after a wake).
        // A replay's come with the recording, but for the readings that are filtered.
        for (var i = 0; i < _ids.Length; i++)
        {
            if (!_settings.IsReplay || _minMaxResetUnixMs is not null || _glitches.Applies(i) || _loads.Applies(i))
            {
                _minMax.TryAdd(_ids[i], (float.NaN, float.NaN));
            }
        }

        var merged = new SensorCatalog(++_catalogVersion, hardware, sensors);
        _hub.PublishCatalog(merged);
        LogCatalogPublished(_logger, merged.Version, hardware.Count, sensors.Count);
    }

    private void PublishStatus()
    {
        var statuses = _sources.Select(s => new SourceStatusEntry(s.Name, s.Status, s.StatusMessage)).ToList();
        if (CheckDisk() is { } disk)
        {
            statuses.Add(disk);
        }

        if (_fanNote is { } fans)
        {
            statuses.Add(new SourceStatusEntry(FanMisreads.StatusSource, SourceStatus.Ok, fans));
        }

        if (_restartLoop > 0)
        {
            statuses.Add(new SourceStatusEntry(RestartLoopStatusSource, SourceStatus.Error, RestartLoop.Message(_restartLoop, _restartLoopDelay)));
        }

        if (_extraStatuses is not null)
        {
            try
            {
                statuses.AddRange(_extraStatuses());
            }
            catch (Exception ex)
            {
                LogOnce("status", ex);
            }
        }

        _hub.PublishStatus([.. statuses]);
    }

    /// <summary>Logs a disk history problem once per message; a status entry for the app once it has lasted.</summary>
    private SourceStatusEntry? CheckDisk()
    {
        if (_hub.DiskProblem is not { } problem)
        {
            _diskProblemSince = null;
            return null;
        }

        if (_loggedErrors.Count < 1000 && _loggedErrors.Add($"{HistoryStatusSource}|{problem}"))
        {
            LogDiskProblem(_logger, problem);
        }

        _diskProblemSince ??= Stopwatch.GetTimestamp();
        return Stopwatch.GetElapsedTime(_diskProblemSince.Value) < DiskProblemShownAfter
            ? null
            : new SourceStatusEntry(HistoryStatusSource, SourceStatus.Error, $"History isn't being saved to disk: {problem}");
    }

    /// <summary>Once an hour (or before the catalog changes), logs the misread fan speeds and impossible loads dropped, when there were any.</summary>
    private void LogDroppedGlitches(bool force = false)
    {
        var now = Environment.TickCount64;
        if (now >= _fanNoteDueMs)
        {
            CountMisreads(_glitches.TakeDropped());
            _fanNoteDueMs = now + (long)GlitchLogEvery.TotalMilliseconds;
            _fanNote = FanMisreads.Describe([.. _misreadsThisHour.Values], _pollsThisHour);
            _misreadsThisHour.Clear();
            _pollsThisHour = 0;
        }

        if (!force && now < _glitchLogDueMs)
        {
            return;
        }

        _glitchLogDueMs = now + (long)GlitchLogEvery.TotalMilliseconds;
        CountMisreads(_glitches.TakeDropped());

        var loads = _loads.TakeDropped();
        if (loads.Count > 0)
        {
            LogLoadsDropped(_logger, DescribeDropped(loads));
        }

        var impossible = _impossible.TakeDropped();
        if (impossible.Count > 0)
        {
            LogImpossibleDropped(_logger, DescribeDropped(impossible));
        }
    }

    /// <summary>Logs the misread speeds dropped and adds them to this hour's, which a change of the catalog doesn't interrupt.</summary>
    private void CountMisreads(IReadOnlyList<(int Index, int Count)> dropped)
    {
        foreach (var (index, count) in dropped)
        {
            var name = index < _names.Length ? _names[index] : "?";
            var id = index < _ids.Length ? _ids[index] : name; // two boards may both have a "Fan #1"
            _misreadsThisHour[id] = (name, _misreadsThisHour.GetValueOrDefault(id).Count + count);
        }

        if (dropped.Count > 0)
        {
            LogGlitchesDropped(_logger, DescribeDropped(dropped));
        }
    }

    private string DescribeDropped(IReadOnlyList<(int Index, int Count)> dropped) => string.Join(", ", dropped.Select(d =>
        $"{(d.Index < _names.Length ? _names[d.Index] : "?")} ({(d.Index < _ids.Length ? _ids[d.Index] : "?")}) {d.Count}"));

    /// <summary>Logs each distinct error once as a warning, so a failing sensor doesn't flood the log every second.</summary>
    private void LogOnce(string source, Exception ex)
    {
        var key = $"{source}|{ex.GetType().FullName}|{ex.Message}";
        if (_loggedErrors.Count < 1000 && _loggedErrors.Add(key))
        {
            LogSourceError(_logger, ex, source);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Source '{Source}' opened: {Status}, {SensorCount} sensors. {StatusMessage}")]
    private static partial void LogSourceOpened(ILogger logger, string source, SourceStatus status, int sensorCount, string statusMessage);

    [LoggerMessage(Level = LogLevel.Information, Message = "Source '{Source}': {Notice}")]
    private static partial void LogSourceNotice(ILogger logger, string source, string notice);

    [LoggerMessage(Level = LogLevel.Information, Message = "Catalog v{Version}: {HardwareCount} hardware, {SensorCount} sensors.")]
    private static partial void LogCatalogPublished(ILogger logger, int version, int hardwareCount, int sensorCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Fan and pump speeds: misreadings left out since the last such line: {Dropped}.")]
    private static partial void LogGlitchesDropped(ILogger logger, string dropped);

    [LoggerMessage(Level = LogLevel.Information, Message = "Loads: impossible readings (below 0 %, or a D3D engine far above 100 %) left out since the last such line: {Dropped}.")]
    private static partial void LogLoadsDropped(ILogger logger, string dropped);

    [LoggerMessage(Level = LogLevel.Information, Message = "Processor and graphics card: impossible temperatures (below -50 or above 150 °C) and watts (above 2,000) left out since the last such line: {Dropped}.")]
    private static partial void LogImpossibleDropped(ILogger logger, string dropped);

    [LoggerMessage(Level = LogLevel.Information, Message = "Poll interval set to {IntervalMs} ms.")]
    private static partial void LogIntervalChanged(ILogger logger, int intervalMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reopening sources (storage: {Storage}, network: {Network}, controllers: {Controllers}, memory temperatures: {Memory}, graphics cards: {Gpus}).")]
    private static partial void LogReopening(ILogger logger, bool storage, bool network, bool controllers, bool memory, bool gpus);

    [LoggerMessage(Level = LogLevel.Information, Message = "Restarting the sensors waits: source {Source} is still reading.")]
    private static partial void LogReopenPutOff(ILogger logger, string source);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Source '{Source}' error (further identical errors are not logged).")]
    private static partial void LogSourceError(ILogger logger, Exception ex, string source);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Long history can't be saved to disk: {Problem} (logged once per problem).")]
    private static partial void LogDiskProblem(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "The PC was asleep for {Seconds} s. Readings stay blank for {Settle} s while the hardware wakes up.")]
    private static partial void LogResumed(ILogger logger, long seconds, double settle);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Slow poll: {TotalMs} ms. {Steps}. Wait before it: {WaitedMs} of {PlannedMs} ms. Process CPU {CpuMs} ms, GC {GcMs} ms. Plugin: {Plugin}.")]
    private static partial void LogSlowPoll(ILogger logger, long totalMs, string steps, long waitedMs, long plannedMs, long cpuMs, long gcMs, string plugin);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} more slow polls in the last hour weren't logged.")]
    private static partial void LogSlowLeftOut(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Poll stuck for {Seconds} s in {Step}.")]
    private static partial void LogStuck(ILogger logger, long seconds, string step);

    [LoggerMessage(Level = LogLevel.Information, Message = "Poll running again after {Seconds} s in {Step}.")]
    private static partial void LogRunningAgain(ILogger logger, long seconds, string step);

    [LoggerMessage(Level = LogLevel.Error, Message = "The poll thread failed; opening the sensors again in {Seconds} s.")]
    private static partial void LogPollFailed(ILogger logger, Exception ex, double seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "The collector ended unexpectedly {Count} times in {Minutes} minutes. To stop a restart loop it stays on and waits {Seconds} s before each try to read the hardware.")]
    private static partial void LogRestartLoop(ILogger logger, int count, double minutes, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sensors read for {Minutes} minutes without a failure: no longer in a restart loop.")]
    private static partial void LogRestartLoopOver(ILogger logger, double minutes);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The poll thread crashed.")]
    private static partial void LogPollThreadCrashed(ILogger logger, Exception ex);
}
