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
/// honoured now is refused, not kept. Nothing here opens the cooler or sends it anything.</para>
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

    /// <summary>How long the cooler has to answer after the restart, and how long the pump is watched.</summary>
    internal static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(60);

    /// <summary>"The cooler is answering again" stays this long.</summary>
    internal static readonly TimeSpan ShowSuccessFor = TimeSpan.FromMinutes(10);

    /// <summary>A press that couldn't be looked at for this long is dropped: a restart must not come as a surprise.</summary>
    internal static readonly TimeSpan PressLimit = TimeSpan.FromSeconds(3);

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
    private readonly Lock _gate = new();
    private readonly Lock _readingLock = new();

    // Readings, from the poll thread, under _readingLock.
    private readonly PumpHistory _pump = new();
    private int[] _pumpHeaders = [];
    private int[] _cpuTemperatures = [];
    private int _catalogVersion = -1;
    private float? _cpu;
    private PumpWatch? _watch;

    // Under _gate.
    private Run? _run;
    private Task<int>? _windows; // the last request to Windows: a new one waits for it even when nobody watches it any more
    private IReadOnlyList<string> _coolers = [];
    private TimeSpan? _lookedAt;
    private bool _toldDevice;
    private string? _loggedError;
    private long? _silentSince;
    private volatile bool _answerDue; // a press was dropped: the next tick answers it, changed or not
    private CoolerRestartMessage? _sent;
    private TimeSpan _sentAt;

    /// <summary>One press, from the first request to Windows until its result is no longer shown.</summary>
    private sealed class Run(string device, long startedUnixMs, float? pumpBefore)
    {
        public string Device { get; } = device;

        public long StartedUnixMs { get; } = startedUnixMs;

        public float? PumpBefore { get; } = pumpBefore;

        public float? PumpLowest { get; set; }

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

        public TimeSpan? AnsweredAt { get; set; }

        /// <summary>The pump is watched until this is set.</summary>
        public bool IsPumpWatched { get; set; } = true;
    }

    public CoolerUsbRestarter(SensorHub hub, PluginBridgeSource bridge, ICoolerUsb usb, CoolerRestartLog log, ILogger<CoolerUsbRestarter> logger,
        TimeProvider? time = null)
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

        // Before any client can connect, so each learns right away that this collector can do it.
        Publish(new CoolerRestartMessage(CoolerRestartBlock.NoCooler));
        _hub.CatalogChanged += OnCatalog;
        _hub.ValuesPublished += OnValues;
        _hub.CoolerUsbRestartRequested += Request;
    }

    private TimeSpan Now => _time.GetElapsedTime(_origin);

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
        _hub.CoolerUsbRestartRequested -= Request;
        base.Dispose();
    }

    private void OnCatalog(SensorCatalog catalog)
    {
        lock (_readingLock)
        {
            _catalogVersion = catalog.Version;
            _pumpHeaders = CoolerRestartSensors.PumpHeaders(catalog);
            _cpuTemperatures = CoolerRestartSensors.CpuTemperatures(catalog);
        }
    }

    private void OnValues(ValuesMessage values)
    {
        lock (_readingLock)
        {
            var known = values.CatalogVersion == _catalogVersion;
            var rpm = known ? CoolerRestartSensors.Lowest(values.Values, _pumpHeaders) : null;
            _cpu = known ? CoolerRestartSensors.Highest(values.Values, _cpuTemperatures) : null;
            _pump.Add(Now, rpm);
            _watch?.Add(Now, rpm);
        }
    }

    /// <summary>The user pressed the button. Starts the restart if every check holds right now; the answer is a fresh message either way.</summary>
    internal void Request()
    {
        var pressedAt = Now;
        if (!_gate.TryEnter(PressLimit))
        {
            _answerDue = true;
            LogTooLate(_logger);
            return;
        }

        try
        {
            try
            {
                LookForCoolers(always: true);
                var decision = Decide();
                if (Now - pressedAt > PressLimit)
                {
                    LogTooLate(_logger);
                }
                else if (decision.Block != CoolerRestartBlock.None)
                {
                    LogRefused(_logger, decision.Block);
                }
                else if (_log.TryAdd(NowUnixMs))
                {
                    Start(_coolers[0]);
                }
                else
                {
                    LogNotRecorded(_logger);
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
    }

    private void Start(string device)
    {
        var run = new Run(device, NowUnixMs, Readings().Pump.NowRpm);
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
                LogWindowsSlow(_logger, WindowsLimit.TotalSeconds);
            }
        }
        else if (run.RetryAt is { } retry && now >= retry)
        {
            run.RetryAt = null;
            LookForCoolers(always: true);
            if (_coolers.Count == 1 && _coolers[0] == run.Device && PumpIsFine(run))
            {
                AskWindows(run);
            }
            else
            {
                Finish(run, CoolerRestartStage.WindowsRefused, now);
            }
        }

        var answers = cooler is { Coolers: > 0, State: PluginDeviceState.Ok, CoolantCelsius: not null };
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

            case CoolerRestartStage.AnsweringAgain when !run.IsPumpWatched
                && (cooler.State == PluginDeviceState.NotAnswering || now - run.AnsweredAt >= ShowSuccessFor):
                _run = null; // silent again: a new case
                return;
        }

        if (run is { IsPumpWatched: true, DoneAt: { } since } && now - since >= AnswerWithin)
        {
            run.IsPumpWatched = false;
            lock (_readingLock)
            {
                _watch = null;
            }

            LogPumpWatched(_logger, run.PumpBefore, run.PumpLowest, run.PumpAlarm);
        }
    }

    private void AskWindows(Run run)
    {
        run.Attempts++;
        run.IsAsking = true;
        run.AskedAt = Now;
        var (pump, cpu) = Readings();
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
        else if (run.Attempts < MaxAttempts && PumpIsFine(run))
        {
            run.RetryAt = now + RetryAfter;
        }
        else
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

    /// <summary>Another try only while the pump is as it must be before the first.</summary>
    private bool PumpIsFine(Run run) => run.PumpAlarm == CoolerPumpAlarm.None && Readings().Pump.NowRpm >= CoolerRestartRules.MinPumpRpm;

    /// <summary>What the poll thread saw of the pump since the restart started.</summary>
    private void TakePumpWatch(Run run, TimeSpan now)
    {
        var before = run.PumpAlarm;
        lock (_readingLock)
        {
            if (_watch is not { } watch)
            {
                return;
            }

            watch.Check(now);
            run.PumpLowest = watch.LowestRpm;
            run.PumpAlarm = watch.Alarm;
        }

        if (run.PumpAlarm != before)
        {
            LogPumpAlarm(_logger, run.PumpAlarm, run.PumpLowest);
        }
    }

    /// <summary>The pump header and the hottest CPU reading; both null when the last poll is too old.</summary>
    private (PumpCheck Pump, float? Cpu) Readings()
    {
        lock (_readingLock)
        {
            var pump = _pump.Check(Now, PumpHistory.MaxGap(_hub.PollIntervalMs));
            return (pump, pump.NowRpm is null ? null : _cpu);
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

    private CoolerRestartDecision Decide()
    {
        var cooler = _bridge.Cooler();
        var (pump, cpu) = Readings();
        var running = _run is { Stage: CoolerRestartStage.Working } || _windows is { IsCompleted: false };
        return CoolerRestartRules.Decide(new CoolerRestartFacts(cooler.Coolers, cooler.State, cooler.For, cooler.HasScreen, _coolers.Count,
            pump, cpu, running, _log.Times, NowUnixMs, _log.CanRecord));
    }

    private CoolerRestartMessage Describe()
    {
        var decision = Decide();
        var cooler = _bridge.Cooler();
        var (pump, cpu) = Readings();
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
                ? new CoolerRestartRun(run.StartedUnixMs, run.Attempts, run.ExitCode, (int?)run.PumpBefore, (int?)run.PumpLowest)
                : null);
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
            LastRun = sent.LastRun is { } run ? run with { PumpLowestRpm = message.LastRun?.PumpLowestRpm } : null,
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cooler's USB connection is not restarted: {Block}.")]
    private static partial void LogRefused(ILogger logger, CoolerRestartBlock block);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cooler's USB connection is not restarted: Windows' device list took too long.")]
    private static partial void LogTooLate(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cooler's USB connection is not restarted: the restart couldn't be written down.")]
    private static partial void LogNotRecorded(ILogger logger);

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cooler USB restart failed (logged once per reason).")]
    private static partial void LogError(ILogger logger, Exception ex);
}
