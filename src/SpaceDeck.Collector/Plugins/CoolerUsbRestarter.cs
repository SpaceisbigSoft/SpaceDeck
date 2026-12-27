using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Plugins;

/// <summary>
/// "Restart cooler USB": when the user presses it and every check of <see cref="CoolerRestartRules"/> holds, asks Windows to
/// restart the USB device of a cooler that stopped answering, watches the motherboard's pump header meanwhile, and tells the
/// clients how it went (<see cref="CoolerRestartMessage"/>).
/// </summary>
/// <remarks>
/// <para>Never by itself: only <see cref="Request"/> starts one, and only for a press that just came in. A press that can't be
/// honoured now is refused, not kept; when Windows refuses it, each further try passes every check again. Nothing here opens the
/// cooler or sends it anything.</para>
/// <para>Three kinds of threads: the poll thread adds readings, client sessions call <see cref="Request"/>, and
/// <see cref="Tick"/> runs once a second. <see cref="_readingLock"/> guards the readings and is only ever held for a moment, so
/// the poll thread never waits for Windows' device list. <see cref="_gate"/> (taken first) guards the rest; publishing happens
/// inside it, so messages leave in order (the hub only queues them).</para>
/// </remarks>
internal sealed partial class CoolerUsbRestarter : BackgroundService
{
    /// <summary>Tries per press; more than one only when Windows refuses (a program holds the cooler open).</summary>
    internal const int MaxAttempts = 3;

    internal static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>Windows normally needs a second or two. After this long it is no longer waited for, but not stopped either.</summary>
    internal static readonly TimeSpan WindowsLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// An answer of Windows that comes later than <see cref="WindowsLimit"/> is still taken, and the pump watched until then and a
    /// minute more; but no longer than this, so that a request that never ends doesn't blame it for a slow pump days later.
    /// </summary>
    internal static readonly TimeSpan LateAnswerLimit = TimeSpan.FromMinutes(10);

    /// <summary>How long the cooler has to answer after the restart, and how long the pump is watched.</summary>
    internal static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(60);

    /// <summary>"The cooler is answering again" stays this long.</summary>
    internal static readonly TimeSpan ShowSuccessFor = TimeSpan.FromMinutes(10);

    /// <summary>A press this old, counted from the click, is refused: a restart must not come as a surprise.</summary>
    internal static readonly TimeSpan PressLimit = TimeSpan.FromSeconds(3);

    /// <summary>Presses closer together than this are one: no program can keep the service busy or fill its log.</summary>
    internal static readonly TimeSpan PressesApart = TimeSpan.FromSeconds(1);

    /// <summary>The same refusal is logged again only after this long.</summary>
    internal static readonly TimeSpan LogSameAfter = TimeSpan.FromMinutes(10);

    /// <summary>A restart this recent at the service's start was cut off by its end (Windows goes on by itself): the pump is watched again.</summary>
    internal static readonly TimeSpan ResumeWithin = TimeSpan.FromMinutes(2);

    /// <summary>The service normally needs this long at most to open the hardware: only then is a missing pump speed an alarm.</summary>
    internal static readonly TimeSpan OpeningTakes = TimeSpan.FromSeconds(30);

    /// <summary>While nothing at all can be read, opening may take this long before the missing pump speed is an alarm.</summary>
    internal static readonly TimeSpan OpeningLimit = TimeSpan.FromMinutes(2);

    /// <summary>Less isn't sleep (and covers rounding of the two clocks), as in <see cref="PollingService"/>.</summary>
    private static readonly TimeSpan ShortestSleep = TimeSpan.FromSeconds(2);

    /// <summary>Changed numbers alone are sent at most this often.</summary>
    private static readonly TimeSpan NumbersEvery = TimeSpan.FromSeconds(5);

    /// <summary>How often Windows' device list is read again while the cooler is silent (a press always reads it).</summary>
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(10);

    private readonly SensorHub _hub;
    private readonly PluginBridgeSource _bridge;
    private readonly ICoolerUsb _usb;
    private readonly CoolerRestartLog _log;
    private readonly Logging.SafeLogger _logger;
    private readonly TimeProvider _time;
    private readonly long _origin;
    private readonly Func<TimeSpan> _sleepClock;
    private readonly Lock _gate = new();
    private readonly Lock _readingLock = new();

    // Readings, from the poll thread, under _readingLock.
    private readonly PumpHistory _pump = new();
    private readonly PumpHeaders _headers = new();
    private int[] _cpuTemperatures = [];
    private (int Misleading, int Real)[] _misleading = [];
    private int _catalogVersion = -1;
    private float? _cpu;
    private PumpWatch? _watch;
    private TimeSpan _asleep;

    // Under _gate.
    private bool _wasUnread;
    private bool _toldDamaged;
    private Run? _run;
    private Task<int>? _windows; // the last request to Windows: a new one waits for it even when nobody watches it any more
    private IReadOnlyList<string> _coolers = [];
    private TimeSpan? _lookedAt;
    private bool _toldDevice;
    private string? _loggedError;
    private long? _silentSince;
    private TimeSpan? _pressedAt; // the last press that was looked at
    private string? _loggedRefusal;
    private TimeSpan _loggedRefusalAt;
    private volatile bool _pressDropped; // it couldn't even be looked at: the next tick logs that
    private volatile bool _answerDue; // a press was dropped: the next tick answers it, changed or not
    private CoolerRestartMessage? _sent;
    private TimeSpan _sentAt;

    /// <summary>One press, from the first request to Windows until its result is no longer shown.</summary>
    private sealed class Run(string device, long startedUnixMs, float? pumpBefore, Func<bool> mayChange)
    {
        /// <summary>Whether the client that asked may (still) change things.</summary>
        public Func<bool> MayChange { get; } = mayChange;

        /// <summary>The check that ended the tries.</summary>
        public CoolerRestartBlock StoppedBy { get; set; }

        public string Device { get; } = device;

        public long StartedUnixMs { get; } = startedUnixMs;

        public float? PumpBefore { get; } = pumpBefore;

        public float? PumpLowest { get; set; }

        /// <summary>The header <see cref="PumpLowest"/> or the alarm is from: with several it needn't be the one shown now.</summary>
        public string? PumpHeader { get; set; }

        public CoolerPumpAlarm PumpAlarm { get; set; }

        public CoolerRestartStage Stage { get; set; } = CoolerRestartStage.Working;

        public int Attempts { get; set; }

        public int? ExitCode { get; set; }

        public TimeSpan AskedAt { get; set; }

        /// <summary>Windows is working on it.</summary>
        public bool IsAsking { get; set; }

        public TimeSpan? RetryAt { get; set; }

        /// <summary>Windows is done: from here the cooler has <see cref="AnswerWithin"/>.</summary>
        public TimeSpan? DoneAt { get; set; }

        /// <summary>Windows is no longer waited for, but still works on it.</summary>
        public bool IsLate { get; set; }

        /// <summary>When Windows was done after all: the pump's last minute counts from here.</summary>
        public TimeSpan? LateDoneAt { get; set; }

        public TimeSpan? AnsweredAt { get; set; }

        /// <summary>The pump is watched while this is set.</summary>
        public bool IsPumpWatched { get; set; } = true;

        /// <summary>The service started in the middle of it, the sensors were opened again, or the PC slept.</summary>
        public bool WasInterrupted { get; set; }

        /// <summary>When the watch had its first pump speed (after the interruption).</summary>
        public TimeSpan? PumpSeenAt { get; set; }

        /// <summary>The alarm is only that an interruption hasn't ended.</summary>
        public bool MayAlarmEnd { get; set; }
    }

    /// <param name="sleepClock">Time the PC has been asleep (tests); null for <see cref="SleepClock"/>.</param>
    public CoolerUsbRestarter(SensorHub hub, PluginBridgeSource bridge, ICoolerUsb usb, CoolerRestartLog log, ILogger<CoolerUsbRestarter> logger,
        TimeProvider? time = null, Func<TimeSpan>? sleepClock = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(usb);
        ArgumentNullException.ThrowIfNull(log);
        _hub = hub;
        _bridge = bridge;
        _usb = usb;
        _log = log;
        _logger = new Logging.SafeLogger(logger);
        _time = time ?? TimeProvider.System;
        _origin = _time.GetTimestamp();
        _sleepClock = sleepClock ?? SleepClock.Asleep;
        _asleep = _sleepClock();

        // Before any client can connect, so each learns right away that this collector can do it.
        Publish(new CoolerRestartMessage(CoolerRestartBlock.NoCooler));
        if (log.IsUnread)
        {
            _wasUnread = true;
            LogUnread(_logger, CoolerRestartLog.FileName);
        }

        LookAtLog();
        ResumeWatch();
        _hub.CatalogChanged += OnCatalog;
        _hub.ValuesPublished += OnValues;
        _hub.SourcesClosing += OnSourcesClosing;
        _hub.CoolerUsbRestartRequested += Request;
    }

    /// <summary>Takes the time for the limits, and notices when the file with the restarts could be read after all.</summary>
    private void LookAtLog()
    {
        _log.Look(NowUnixMs, UptimeMs);
        if (_log.IsDamaged && !_toldDamaged)
        {
            _toldDamaged = true;
            LogDamaged(_logger, CoolerRestartLog.FileName);
        }

        if (_wasUnread && !_log.IsUnread)
        {
            _wasUnread = false;
            LogReadAgain(_logger, CoolerRestartLog.FileName);
            ResumeWatch(); // only now it is known that one was cut off
        }
    }

    /// <summary>The service ended during a restart: watch the pump and wait for the cooler as if Windows had just finished. Asks for nothing.</summary>
    private void ResumeWatch()
    {
        if (_run is not null || Now >= LateAnswerLimit || _log.Times is not [.., var last]
            || _log.NowUnixMs - last - (long)Now.TotalMilliseconds >= (long)ResumeWithin.TotalMilliseconds // its age when the service started
            || _log.UptimeMs - (_log.NowUnixMs - last) is >= 0 and < 1000) // only put at the PC's start, because the clock can't be right
        {
            return;
        }

        var from = Now + OpeningTakes;
        lock (_readingLock)
        {
            _watch = new PumpWatch(from, opensBy: Now + OpeningLimit);
        }

        _run = new Run("", last, pumpBefore: null, () => false) { Attempts = 1, DoneAt = from, WasInterrupted = true };
        LogResumed(_logger);
    }

    private TimeSpan Now => _time.GetElapsedTime(_origin);

    /// <summary>Since the PC started, sleep included, on Windows. Nobody can set it.</summary>
    private long UptimeMs => (long)_time.GetElapsedTime(0).TotalMilliseconds;

    private long NowUnixMs => _time.GetUtcNow().ToUnixTimeMilliseconds();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                Tick();
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping. A request Windows already has goes on by itself.
        }
    }

    public override void Dispose()
    {
        _hub.CatalogChanged -= OnCatalog;
        _hub.ValuesPublished -= OnValues;
        _hub.SourcesClosing -= OnSourcesClosing;
        _hub.CoolerUsbRestartRequested -= Request;
        base.Dispose();
    }

    private void OnCatalog(SensorCatalog catalog)
    {
        lock (_readingLock)
        {
            _catalogVersion = catalog.Version;
            _headers.SetSensors(catalog);
            _cpuTemperatures = CoolerRestartSensors.CpuTemperatures(catalog);
            _misleading = CoolerRestartSensors.MisleadingCpuTemperatures(catalog);
        }
    }

    /// <summary>"Restart sensors", another choice of sensor groups, or an error: for some seconds nothing can be read.</summary>
    private void OnSourcesClosing()
    {
        lock (_readingLock)
        {
            _watch?.Interrupted(Now, OpeningLimit);
        }
    }

    /// <summary>The pump wasn't unreadable while the PC slept. Under <see cref="_readingLock"/>, before the watch is asked.</summary>
    private void NoticeSleep()
    {
        var asleep = _sleepClock();
        if (asleep - _asleep >= ShortestSleep)
        {
            _watch?.Interrupted(Now, OpeningTakes, slept: true);
        }

        _asleep = asleep;
    }

    private void OnValues(ValuesMessage values)
    {
        lock (_readingLock)
        {
            NoticeSleep();
            if (_hub.IsRepeating)
            {
                _watch?.Check(Now); // an old pump speed says nothing about now; a new one is due within 3 s or the check fails
                return;
            }

            var known = values.CatalogVersion == _catalogVersion;
            if (known)
            {
                _headers.Look(values.Values, Now, _hub.IsHeldBack);
            }
            else
            {
                _headers.Miss();
            }

            var rpm = _headers.Rpm; // null also while the board only repeats old values, or a jump waits to be confirmed
            _cpu = known ? CoolerRestartSensors.HottestCpu(values.Values, _cpuTemperatures, _misleading) : null;
            _pump.Add(rpm is null ? Now : ReadAt(), rpm);
            if (_cpu is not null)
            {
                _watch?.Opened(Now);
            }

            if (_headers.IsHeldBack)
            {
                _watch?.HeldBack(Now, _headers.Name);
            }
            else
            {
                _watch?.Add(Now, rpm, _headers.Name);
            }
        }
    }

    /// <summary>When the values being published were read: a late read can be seconds old when it is handed out.</summary>
    private TimeSpan ReadAt()
    {
        var now = Now;
        return _hub.ReadAt is { } at && _time.GetElapsedTime(_origin, at) is var read && read < now ? read : now;
    }

    /// <summary>The user pressed the button. Starts the restart if every check holds right now; the answer is a fresh message either way.</summary>
    internal void Request(CoolerRestartPress press)
    {
        ArgumentNullException.ThrowIfNull(press);
        var arrived = Now;
        var age = press.SentUnixMs is { } sent ? NowUnixMs - sent : (long?)null;
        if (!_gate.TryEnter(PressLimit))
        {
            _pressDropped = true;
            _answerDue = true;
            return;
        }

        try
        {
            if (Now - _pressedAt < PressesApart)
            {
                _answerDue = true;
                return;
            }

            _pressedAt = Now;
            try
            {
                if (IsTooLate())
                {
                    LogRefusal("TooLate", press.Client);
                    Publish(Describe());
                    return;
                }

                LookForCoolers(always: true);
                var decision = Decide();
                if (IsTooLate()) // Windows' device list took long
                {
                    LogRefusal("TooLate", press.Client);
                }
                else if (decision.Block != CoolerRestartBlock.None)
                {
                    LogRefusal(decision.Block.ToString(), press.Client);
                }
                else if (_log.TryAdd())
                {
                    // Writing it down can take seconds on a busy disk, and the pump goes on meanwhile: everything is checked once
                    // more. What was written stays, so a press that ends here counts as a restart: rather one too few.
                    var run = new Run(_coolers[0], NowUnixMs, Readings().Pump.NowRpm, press.MayChange);
                    var block = BlockOfTry(run);
                    if (IsTooLate())
                    {
                        LogRefusal("TooLate", press.Client);
                    }
                    else if (block != CoolerRestartBlock.None)
                    {
                        LogRefusal(block.ToString(), press.Client);
                    }
                    else
                    {
                        LogPressed(_logger, press.Client);
                        _loggedRefusal = null;
                        Start(run);
                    }
                }
                else
                {
                    LogRefusal("NotRecorded", press.Client);
                }
            }
            catch (Exception ex)
            {
                LogFailed(ex);
            }

            Publish(Describe());
        }
        finally
        {
            _gate.Exit();
        }

        // By the PC's clock from the click (a clock that was set meanwhile, or no time at all: can't tell), then by ours.
        bool IsTooLate() => age is not { } ms || Math.Abs(ms) > PressLimit.TotalMilliseconds
            || TimeSpan.FromMilliseconds(Math.Max(0, ms)) + (Now - arrived) > PressLimit;
    }

    private void LogRefusal(string reason, string client)
    {
        if (reason != _loggedRefusal || Now - _loggedRefusalAt >= LogSameAfter)
        {
            _loggedRefusal = reason;
            _loggedRefusalAt = Now;
            LogRefused(_logger, reason, client);
        }
    }

    private void Start(Run run)
    {
        lock (_readingLock)
        {
            _watch = new PumpWatch(Now);
        }

        _run = run;
        AskWindows(run);
    }

    /// <summary>Moves a running restart on and tells the clients what changed.</summary>
    internal void Tick()
    {
        lock (_gate)
        {
            try
            {
                if (_pressDropped)
                {
                    _pressDropped = false;
                    LogRefusal("TooLate", "unknown");
                }

                var cooler = _bridge.Cooler();
                if (cooler.Coolers > 0 && (!_toldDevice || cooler.State == PluginDeviceState.NotAnswering))
                {
                    LookForCoolers(always: false);
                }

                if (_run is { } run)
                {
                    Advance(run, cooler);
                }

                PublishIfChanged(Describe());
            }
            catch (Exception ex)
            {
                LogFailed(ex); // the button isn't worth ending the service for
            }
        }
    }

    private void Advance(Run run, CoolerReport cooler)
    {
        var now = Now;
        TakePumpWatch(run, now);

        if (run.IsAsking)
        {
            if (_windows is { IsCompleted: true } finished)
            {
                run.IsAsking = false;
                TakeAnswer(run, finished, now);
            }
            else if (now - run.AskedAt >= WindowsLimit)
            {
                run.IsAsking = false;
                run.DoneAt = now;
                run.IsLate = true;
                LogWindowsSlow(_logger, WindowsLimit.TotalSeconds);
            }
        }
        else if (run.IsLate)
        {
            if (_windows is not { IsCompleted: false })
            {
                TakeLateAnswer(run, _windows, now);
            }
            else if (now - run.AskedAt >= LateAnswerLimit)
            {
                run.IsLate = false;
                run.LateDoneAt = now;
            }
        }
        else if (run.RetryAt is { } retry && now >= retry)
        {
            run.RetryAt = null;
            switch (BlockOfTry(run))
            {
                case CoolerRestartBlock.None:
                    AskWindows(run);
                    break;

                case CoolerRestartBlock.Answering:
                    run.DoneAt = now; // it came back by itself: only wait for its coolant reading
                    break;

                case var block:
                    run.StoppedBy = block;
                    LogNoRetry(_logger, block);
                    Finish(run, CoolerRestartStage.WindowsRefused, now);
                    break;
            }
        }

        var answers = cooler is { Coolers: > 0, State: PluginDeviceState.Ok, CoolantCelsius: not null };
        var isGone = cooler is { Coolers: > 0, State: PluginDeviceState.NotAnswering or PluginDeviceState.Missing };
        switch (run.Stage)
        {
            case CoolerRestartStage.Working when run.DoneAt is { } done:
                if (answers)
                {
                    Finish(run, CoolerRestartStage.AnsweringAgain, now);
                }
                else if (now - done >= AnswerWithin)
                {
                    Finish(run, CoolerRestartStage.StillNoAnswer, now);
                }

                break;

            case CoolerRestartStage.StillNoAnswer or CoolerRestartStage.WindowsRefused when answers:
                Finish(run, CoolerRestartStage.AnsweringAgain, now); // late, or fixed by hand
                break;

            case CoolerRestartStage.AnsweringAgain when run.IsPumpWatched && isGone:
                Finish(run, CoolerRestartStage.StillNoAnswer, now); // it didn't last; the pump is still watched
                break;

            case CoolerRestartStage.AnsweringAgain when !run.IsPumpWatched
                && (isGone || now - run.AnsweredAt >= ShowSuccessFor
                    || (cooler.Coolers == 0 && run.PumpAlarm == CoolerPumpAlarm.None)): // a pump alarm outlasts FanControl
                _run = null; // silent again: a new case; or nobody says any more that it answers
                return;
        }

        // After an interruption the minute counts from the first speed, and an alarm that it can't be read may still end.
        var windowsDone = run.LateDoneAt ?? run.DoneAt;
        var since = run.IsLate || run.MayAlarmEnd ? null : run.WasInterrupted ? Later(windowsDone, run.PumpSeenAt) : windowsDone;
        if (run.IsPumpWatched && now - since >= AnswerWithin)
        {
            run.IsPumpWatched = false;
            TakePumpWatch(run, now, isLast: true);
            LogPumpWatched(_logger, run.PumpBefore, run.PumpLowest, run.PumpAlarm);
        }

        static TimeSpan? Later(TimeSpan? a, TimeSpan? b) => a > b ? a : a is null ? null : b;
    }

    private void AskWindows(Run run)
    {
        run.Attempts++;
        run.IsAsking = true;
        run.AskedAt = Now;
        var (pump, cpu, _, _) = Readings();
        LogAsking(_logger, CoolerUsbDevice.Product(run.Device), run.Attempts, pump.NowRpm, cpu);
        var device = run.Device;
        _windows = Task.Run(() => _usb.RestartAsync(device));
    }

    private void TakeAnswer(Run run, Task<int> finished, TimeSpan now)
    {
        run.ExitCode = finished.IsCompletedSuccessfully ? finished.Result : null;
        LogAnswer(_logger, finished.Exception?.InnerException, run.ExitCode);
        if (run.ExitCode == 0)
        {
            run.DoneAt = now;
        }
        else if (run.Attempts < MaxAttempts)
        {
            run.RetryAt = now + RetryAfter; // if every check still holds then
        }
        else
        {
            Finish(run, CoolerRestartStage.WindowsRefused, now);
        }
    }

    /// <summary>
    /// Windows' answer came after <see cref="WindowsLimit"/>. If it was a refusal, that is no reason to try again: the user was
    /// told long ago that nothing happened.
    /// </summary>
    private void TakeLateAnswer(Run run, Task<int>? finished, TimeSpan now)
    {
        run.IsLate = false;
        run.LateDoneAt = now;
        run.ExitCode = finished is { IsCompletedSuccessfully: true } ? finished.Result : null;
        LogAnswer(_logger, finished?.Exception?.InnerException, run.ExitCode);
        if (run.ExitCode == 0)
        {
            run.DoneAt = now; // the cooler gets its full minute, also if it was given up already
            if (run.Stage == CoolerRestartStage.StillNoAnswer)
            {
                run.Stage = CoolerRestartStage.Working;
            }
        }
        else if (run.Stage is CoolerRestartStage.Working or CoolerRestartStage.StillNoAnswer)
        {
            Finish(run, CoolerRestartStage.WindowsRefused, now);
        }
    }

    private void Finish(Run run, CoolerRestartStage stage, TimeSpan now)
    {
        run.Stage = stage;
        run.DoneAt ??= now;
        run.AnsweredAt = stage == CoolerRestartStage.AnsweringAgain ? now : null;
        LogFinished(_logger, stage, run.Attempts, run.PumpLowest);
    }

    /// <summary>
    /// A try, the first one too, only if every check of the press holds again, right before it, and for the same device and client.
    /// The restart is written down already: its own entry doesn't count.
    /// </summary>
    private CoolerRestartBlock BlockOfTry(Run run)
    {
        try
        {
            LookForCoolers(always: true);
        }
        catch (Exception ex)
        {
            LogFailed(ex); // no device then, which is a check that fails
        }

        return Decide(run).Block switch
        {
            CoolerRestartBlock.None when run.PumpAlarm == CoolerPumpAlarm.Slow => CoolerRestartBlock.PumpSlow,
            CoolerRestartBlock.None when run.PumpAlarm != CoolerPumpAlarm.None => CoolerRestartBlock.PumpNoReading,
            CoolerRestartBlock.None when _coolers[0] != run.Device => CoolerRestartBlock.NotSeenByWindows,
            CoolerRestartBlock.None when !run.MayChange() => CoolerRestartBlock.NotAllowed,
            var block => block,
        };
    }

    /// <summary>What the poll thread saw of the pump since the restart started.</summary>
    /// <param name="isLast">Ends the watch, in the same step: a reading that came since the last look still counts.</param>
    private void TakePumpWatch(Run run, TimeSpan now, bool isLast = false)
    {
        var before = run.PumpAlarm;
        lock (_readingLock)
        {
            if (_watch is not { } watch)
            {
                return;
            }

            NoticeSleep();
            watch.Check(now);
            run.PumpLowest = watch.LowestRpm;
            run.PumpAlarm = watch.Alarm;
            run.PumpHeader = watch.Header;
            run.PumpSeenAt = watch.FirstReadingAt;
            run.WasInterrupted = watch.WasInterrupted;
            run.MayAlarmEnd = watch.MayEnd;
            if (isLast)
            {
                _watch = null;
            }
        }

        if (run.PumpAlarm == CoolerPumpAlarm.None && before != CoolerPumpAlarm.None)
        {
            LogPumpBack(_logger, run.PumpLowest);
        }
        else if (run.PumpAlarm != before)
        {
            LogPumpAlarm(_logger, run.PumpAlarm, run.PumpLowest);
        }
    }

    /// <summary>The pump header and the hottest CPU reading; both null when the last poll is too old.</summary>
    private (PumpCheck Pump, float? Cpu, string? Header, string? Elsewhere) Readings()
    {
        lock (_readingLock)
        {
            var pump = _pump.Check(Now, PumpHistory.MaxGap(_hub.PollIntervalMs));
            return (pump, pump.NowRpm is null ? null : _cpu, _headers.Name, _headers.Elsewhere);
        }
    }

    /// <summary>Reads Windows' device list (nothing is opened) and says once which device it is.</summary>
    private void LookForCoolers(bool always)
    {
        var now = Now;
        if (!always && now - _lookedAt < LookEvery)
        {
            return;
        }

        _lookedAt = now;
        _coolers = []; // stays so if the lookup fails: an unknown device is never restarted
        _coolers = _usb.FindCoolers();
        if (!_toldDevice)
        {
            _toldDevice = true;
            LogDevices(_logger, _coolers.Count, string.Join(", ", _coolers.Select(CoolerUsbDevice.Product).Distinct()));
        }
    }

    /// <param name="retry">The restart whose next try is decided: it doesn't stand in its own way, all others do.</param>
    private CoolerRestartDecision Decide(Run? retry = null)
    {
        LookAtLog();
        var cooler = _bridge.Cooler();
        var (pump, cpu, _, _) = Readings();
        var running = (retry is null && _run is { Stage: CoolerRestartStage.Working }) || _windows is { IsCompleted: false };
        return CoolerRestartRules.Decide(new CoolerRestartFacts(cooler.Coolers, cooler.State, cooler.For, cooler.HasScreen, _coolers.Count,
            pump, cpu, running, retry is null ? _log.Times : [.. _log.Times.SkipLast(1)], _log.NowUnixMs, _log.UptimeMs, _log.CanRecord, _log.IsUnread));
    }

    private CoolerRestartMessage Describe()
    {
        var decision = Decide();
        var cooler = _bridge.Cooler();
        var (pump, cpu, header, elsewhere) = Readings();
        var silent = cooler.Coolers > 0 && cooler.State is PluginDeviceState.NotAnswering or PluginDeviceState.Missing;
        if (!silent)
        {
            _silentSince = null;
        }
        else if (NowUnixMs - (long)cooler.For.TotalMilliseconds is var since && !(Math.Abs(since - (_silentSince ?? long.MinValue / 2)) < 5000))
        {
            _silentSince = since; // the plugin counts whole seconds: the time shown mustn't wobble
        }

        // Numbers only while they matter: the app has the readings itself, and nothing should be sent all day for a cooler that works.
        var numbers = silent || _run is not null;
        return new CoolerRestartMessage(decision.Block, _run?.Stage ?? CoolerRestartStage.None, _silentSince,
            numbers && pump.NowRpm is { } rpm ? (int)Math.Floor(rpm) : null,
            numbers && cpu is { } celsius ? (int)Math.Ceiling(celsius) : null,
            decision.AvailableAtUnixMs,
            _run?.PumpAlarm ?? CoolerPumpAlarm.None,
            _run?.Stage == CoolerRestartStage.AnsweringAgain ? cooler.CoolantCelsius : null,
            _run is { } run
                ? new CoolerRestartRun(run.StartedUnixMs, run.Attempts, run.ExitCode, (int?)run.PumpBefore, (int?)run.PumpLowest, run.StoppedBy, run.PumpHeader)
                : null,
            numbers ? header : null,
            numbers ? elsewhere : null);
    }

    private void PublishIfChanged(CoolerRestartMessage message)
    {
        if (_answerDue)
        {
            _answerDue = false;
            Publish(message);
            return;
        }

        if (message == _sent)
        {
            return;
        }

        var onlyNumbers = _sent is { } sent && message == sent with
        {
            PumpRpm = message.PumpRpm,
            CpuCelsius = message.CpuCelsius,
            CoolantCelsius = message.CoolantCelsius,
            PumpHeader = message.PumpHeader, // with several, the lowest one changes all the time
            LastRun = sent.LastRun is { } run ? run with { PumpLowestRpm = message.LastRun?.PumpLowestRpm, PumpHeader = message.LastRun?.PumpHeader } : null,
        };
        if (!onlyNumbers || Now - _sentAt >= NumbersEvery)
        {
            Publish(message);
        }
    }

    private void Publish(CoolerRestartMessage message)
    {
        _sent = message;
        _sentAt = Now;
        _hub.PublishCoolerRestart(message);
    }

    private void LogFailed(Exception ex)
    {
        if (_loggedError != ex.Message)
        {
            _loggedError = ex.Message;
            LogError(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Cooler USB devices Windows lists: {Count} ({Products}).")]
    private static partial void LogDevices(ILogger logger, int count, string products);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cooler's USB connection is not restarted: {Reason} (asked by {Client}; the same refusal is logged at most every 10 minutes).")]
    private static partial void LogRefused(ILogger logger, string reason, string client);

    [LoggerMessage(Level = LogLevel.Information, Message = "Restart of the cooler's USB connection asked by {Client}.")]
    private static partial void LogPressed(ILogger logger, string client);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Windows refused the cooler restart, and it is not tried again: {Block}.")]
    private static partial void LogNoRetry(ILogger logger, CoolerRestartBlock block);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The service ended during a cooler USB restart; watching the pump again.")]
    private static partial void LogResumed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{File} in the data folder can't be read, so it is unknown how often the cooler's USB connection was restarted, and it won't be. Delete the file and restart the service to allow it again.")]
    private static partial void LogDamaged(ILogger logger, string file);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{File} in the data folder can't be opened right now, so it is unknown how often the cooler's USB connection was restarted. It won't be until the file can be read; that is tried again every few seconds.")]
    private static partial void LogUnread(ILogger logger, string file);

    [LoggerMessage(Level = LogLevel.Information, Message = "{File} could be opened after all.")]
    private static partial void LogReadAgain(ILogger logger, string file);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Asking Windows to restart {Product} (try {Attempt}). Pump {PumpRpm} RPM, CPU {Cpu} °C.")]
    private static partial void LogAsking(ILogger logger, string product, int attempt, float? pumpRpm, float? cpu);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Windows' answer to the cooler restart: exit code {ExitCode} (0 = done).")]
    private static partial void LogAnswer(ILogger logger, Exception? ex, int? exitCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Windows hasn't finished restarting the cooler after {Seconds} s; no longer waiting for it.")]
    private static partial void LogWindowsSlow(ILogger logger, double seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cooler USB restart: {Stage} after {Attempts} tries. Lowest pump speed so far {LowestRpm} RPM.")]
    private static partial void LogFinished(ILogger logger, CoolerRestartStage stage, int attempts, float? lowestRpm);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pump during the cooler USB restart and the minute after: {Before} RPM before, lowest {LowestRpm} RPM, alarm {Alarm}.")]
    private static partial void LogPumpWatched(ILogger logger, float? before, float? lowestRpm, CoolerPumpAlarm alarm);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Pump alarm since the cooler USB restart: {Alarm}. Lowest {LowestRpm} RPM.")]
    private static partial void LogPumpAlarm(ILogger logger, CoolerPumpAlarm alarm, float? lowestRpm);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The pump can be read again after the service started, the sensors were opened again or the PC slept, so that alarm is over. Lowest {LowestRpm} RPM.")]
    private static partial void LogPumpBack(ILogger logger, float? lowestRpm);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cooler USB restart failed (logged once per reason).")]
    private static partial void LogError(ILogger logger, Exception ex);
}
