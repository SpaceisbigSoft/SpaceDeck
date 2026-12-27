using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SpaceDeck.Collector.Logging;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>The poll loop without a pipe: sleep and resume, unexpected errors, disk problems, slow polls.</summary>
public sealed class PollingServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-poll-").FullName;
    private readonly SensorHub _hub = new(100, 250);
    private readonly ConcurrentQueue<ValuesMessage> _values = new();
    private readonly FakeSource _source = new();

    public PollingServiceTests() => _hub.ValuesPublished += _values.Enqueue;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string ConfigPath => Path.Combine(_dir, "collector.json");

    private PollingService Service(ISensorSourceFactory? factory = null, Action? fatalExit = null, Func<TimeSpan>? sleepClock = null, ILogger<PollingService>? logger = null,
        int restartLoop = 0, TimeSpan? reopenBusyLimit = null, GpuReaderMode gpuReader = GpuReaderMode.SeparateProcess) =>
        new(_hub, factory ?? new Factory(_ => [_source]), Options.Create(new CollectorOptions { PollIntervalMs = 250, GpuReader = gpuReader }),
            logger ?? NullLogger<PollingService>.Instance, ConfigPath, fatalExit: fatalExit, sleepClock: sleepClock ?? (() => TimeSpan.Zero),
            recoverDelay: TimeSpan.FromMilliseconds(50), restartLoop: restartLoop, reopenBusyLimit: reopenBusyLimit);

    private static async Task Until(Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!done())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    [Fact]
    public async Task AfterAResume_NothingIsReadOrRecordedUntilTheHardwareIsAwake()
    {
        // The chip reads 0 V for longer than the pause, as measured: neither the pause nor what follows may record it.
        long asleep = 0;
        using var service = Service(sleepClock: () => TimeSpan.FromSeconds(Interlocked.Read(ref asleep)));
        await service.StartAsync(CancellationToken.None);
        await Until(() => _values.Count >= 2);

        Interlocked.Exchange(ref asleep, 3600);
        await Until(() => _source.Resumes == 1);
        _source.Value = 0; // what a chip reads while it wakes up
        var reads = _source.Updates;
        _values.Clear();
        await Until(() => _values.Count >= 3);
        Assert.InRange(_source.Updates, reads, reads + 1); // at most the one that was running
        await Until(() => _source.Updates >= reads + 4); // the pause is over, the chip isn't awake
        Assert.All(_values, v => Assert.Null(v.Values[0]));
        Assert.All(_values, v => Assert.Equal(12f, v.Min[0]));

        _source.Value = 12;
        await Until(() => _values.Last().Values[0] is not null);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(12f, _values.Last().Values[0]);
        Assert.Equal(12f, _values.Last().Min[0]);
        Assert.Equal(1, _source.Resumes);
        Assert.DoesNotContain(_values, v => v.Values[0] == 0f);
        var history = _hub.History.Query(["fake:/board/voltage/0"], 3600, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Assert.DoesNotContain(0f, history.Values[0].OfType<float>());
    }

    [Fact]
    public async Task ASettingForNowOnly_IsNotSavedWithAnotherOne()
    {
        using var service = Service();
        _hub.RequestConfig(new SetConfigRequest(null, true, null)); // drives, for now
        _hub.RequestConfig(new SetConfigRequest(300, null, null, Persist: true));
        await service.StartAsync(CancellationToken.None);
        await Until(() => _hub.CollectorStatus is { PollIntervalMs: 300, StorageEnabled: true } && File.Exists(ConfigPath));
        await service.StopAsync(CancellationToken.None);

        var saved = File.ReadAllText(ConfigPath);
        Assert.Contains("300", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("StorageEnabled", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsChangesWithoutAPause_DontMakeItReadMoreOften()
    {
        using var service = Service();
        _hub.RequestConfig(new SetConfigRequest(5000, null, null));
        await service.StartAsync(CancellationToken.None);
        await Until(() => !_values.IsEmpty);

        var before = _source.Updates;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(1.5))
        {
            _hub.RequestConfig(new SetConfigRequest(4000, null, null));
            await Task.Delay(1);
        }

        var reads = _source.Updates - before;
        var most = (watch.ElapsedMilliseconds / CollectorOptions.MinPollIntervalMs) + 2;
        await service.StopAsync(CancellationToken.None);
        Assert.InRange(reads, 1, most); // 1: they are applied soon, not after the interval
        Assert.Equal(4000, _hub.CollectorStatus?.PollIntervalMs);
    }

    [Fact]
    public async Task AFailedService_EndsTheCollector_ButNotInARestartLoop()
    {
        using var failed = new FailingService();
        await failed.StartAsync(CancellationToken.None);
        await Until(() => failed.ExecuteTask!.IsFaulted);
        using var looping = Service(restartLoop: 4);
        using var fine = Service(); // also what a loop that is over looks like

        Assert.Null(FailedServices.FindToRestartFor([failed, looping]));
        Assert.Equal(nameof(FailingService), FailedServices.FindToRestartFor([failed, fine])?.Name);
        Assert.Null(FailedServices.FindToRestartFor([fine]));
    }

    private sealed class FailingService : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await Task.Yield();
            throw new InvalidOperationException("odd");
        }
    }

    [Fact]
    public async Task MemoryTemperaturesAndGraphics_AreSwitched_Saved_AndReported()
    {
        using var service = Service();
        await service.StartAsync(CancellationToken.None);
        await Until(() => _hub.CollectorStatus is { MemoryTemperaturesEnabled: true, GpuEnabled: true }); // both on by default
        _hub.RequestConfig(new SetConfigRequest(null, null, null, Persist: true, MemoryTemperaturesEnabled: false));
        _hub.RequestConfig(new SetConfigRequest(null, null, null, Persist: true, GpuEnabled: false)); // merged or not, both count
        await Until(() => _hub.CollectorStatus is { MemoryTemperaturesEnabled: false, GpuEnabled: false } && File.Exists(ConfigPath));
        await service.StopAsync(CancellationToken.None);

        var saved = File.ReadAllText(ConfigPath);
        Assert.Contains("\"MemoryTemperaturesEnabled\": false", saved, StringComparison.Ordinal);
        Assert.Contains("\"GpuEnabled\": false", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("StorageEnabled", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GraphicsSwitchedOff_IsSaved_AlsoWhenTheReaderWasOff()
    {
        using var service = Service(gpuReader: GpuReaderMode.Off);
        await service.StartAsync(CancellationToken.None);
        await Until(() => _hub.CollectorStatus is { GpuEnabled: false });
        _hub.RequestConfig(new SetConfigRequest(null, null, null, Persist: true, GpuEnabled: false));
        await Until(() => File.Exists(ConfigPath));
        await service.StopAsync(CancellationToken.None);

        Assert.Contains("\"GpuEnabled\": false", File.ReadAllText(ConfigPath), StringComparison.Ordinal);
    }

    [Fact]
    public void MemoryAndGraphics_ToSave_WinOverForNow()
    {
        _hub.RequestConfig(new SetConfigRequest(null, null, null, MemoryTemperaturesEnabled: false, GpuEnabled: false));
        _hub.RequestConfig(new SetConfigRequest(null, null, null, Persist: true, GpuEnabled: true));

        Assert.Equal(new SetConfigRequest(null, null, null, Persist: true, GpuEnabled: true), _hub.TakeConfigRequest());
        Assert.Equal(new SetConfigRequest(null, null, null, MemoryTemperaturesEnabled: false), _hub.TakeConfigRequest());
        Assert.Null(_hub.TakeConfigRequest());
    }

    [Fact]
    public void SettingsChanges_ToSaveAndForNow_StayApart_HoweverMany()
    {
        for (var i = 0; i < 100; i++)
        {
            _hub.RequestConfig(new SetConfigRequest(500, null, true, Persist: true));
            _hub.RequestConfig(new SetConfigRequest(300 + i, true, null));
        }

        _hub.RequestConfig(new SetConfigRequest(null, false, null, Persist: true)); // this one wins over "for now"

        Assert.Equal(new SetConfigRequest(500, false, true, Persist: true), _hub.TakeConfigRequest());
        Assert.Equal(new SetConfigRequest(399, null, null), _hub.TakeConfigRequest());
        Assert.Null(_hub.TakeConfigRequest());
        Assert.False(_hub.HasPendingConfig);
    }

    /// <summary>What the cooler restart asks of a poll: how old its values are, and when the sources go.</summary>
    [Fact]
    public async Task ThePoll_SaysWhenItRead_AndWhenTheSourcesClose()
    {
        var closing = 0;
        _hub.SourcesClosing += () => Interlocked.Increment(ref closing);
        var ages = new ConcurrentQueue<TimeSpan>();
        _hub.ValuesPublished += _ => ages.Enqueue(System.Diagnostics.Stopwatch.GetElapsedTime(_hub.ReadAt!.Value));
        _source.Delay = TimeSpan.FromMilliseconds(100);
        using var service = Service();
        await service.StartAsync(CancellationToken.None);
        await Until(() => ages.Count >= 2);
        Assert.All(ages, a => Assert.True(a >= TimeSpan.FromMilliseconds(90), $"{a}")); // from before the read, not after it

        _source.ReadAt = 5;
        await Until(() => _hub.ReadAt == 5);
        Assert.Equal(0, Volatile.Read(ref closing));
        _hub.RequestRestartSensors();
        await Until(() => Volatile.Read(ref closing) == 1);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ARepeatedValue_IsSentAndMarked_ButNotRecorded()
    {
        using var service = Service();
        await service.StartAsync(CancellationToken.None);
        await Until(() => _values.Count >= 2);
        Assert.All(_values, v => Assert.Null(v.Held));

        _source.IsRepeating = true;
        await Until(() => _values.Last().Held is not null);
        await service.StopAsync(CancellationToken.None);

        var last = _values.Last();
        Assert.True(last.IsRepeated(0));
        Assert.Equal((12f, 12f, null), (last.Shown(0), last.Values[0], last.ReadValues()[0])); // an older app still gets it at first
        var history = _hub.History.Query(["fake:/board/voltage/0"], 3600, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).Values[0];
        Assert.Equal((12f, null), (history[0], history[^1]));
    }

    /// <summary>An app from 0.3.0 would take a number held for longer as eight readings.</summary>
    [Fact]
    public async Task AValueRepeatedForLong_IsMissingForAnOlderApp()
    {
        _source.IsRepeating = _source.IsRepeatingLong = true;
        using var service = Service();
        await service.StartAsync(CancellationToken.None);
        await Until(() => !_values.IsEmpty);
        await service.StopAsync(CancellationToken.None);
        Assert.Equal((null, 12f, true), (_values.Last().Values[0], _values.Last().Shown(0), _values.Last().IsRepeated(0)));
    }

    /// <summary>Every read slower than the interval: a poll sent a reading and the next one, at once, its repeat.</summary>
    [Fact]
    public async Task SlowReadsInARow_SendNoRepeatRightAfterAReading_AndAlertsStillCome()
    {
        var at = new ConcurrentQueue<long>();
        _hub.ValuesPublished += _ => at.Enqueue(System.Diagnostics.Stopwatch.GetTimestamp());
        _source.Delay = TimeSpan.FromMilliseconds(375);
        using var slow = new HardwareThreadSource(_source, NullLogger.Instance, wait: TimeSpan.FromMilliseconds(250));
        using var service = Service(new Factory(_ => [slow]));
        await service.StartAsync(CancellationToken.None);
        await Until(() => _values.Count(v => v.Held is null) >= 8);
        await service.StopAsync(CancellationToken.None);

        // Those a little slow in between can't count on each other: 40 ms is far from both 0 and an interval.
        var times = at.ToArray();
        Assert.All(times.Zip(times.Skip(1)), t => Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(t.First, t.Second) > TimeSpan.FromMilliseconds(40)));
    }

    [Fact]
    public async Task AnInfiniteReading_IsNoReading()
    {
        using var service = Service();
        await service.StartAsync(CancellationToken.None);
        await Until(() => _values.Count >= 2);
        _source.Value = float.PositiveInfinity;
        await Until(() => _values.Last().Values[0] is null);
        await service.StopAsync(CancellationToken.None);
        Assert.Equal(12f, _values.Last().Max[0]);
    }

    [Fact]
    public async Task RestartSensors_ReopensTheSources_AndTheStatusSaysTheCollectorCan()
    {
        var factory = new Factory(_ => [_source]);
        using var service = Service(factory);
        await service.StartAsync(CancellationToken.None);
        await Until(() => !_values.IsEmpty);
        Assert.True(_hub.CollectorStatus?.CanRestartSensors);
        Assert.False(_hub.CollectorStatus?.HourlyHistory); // no history on disk here

        _hub.RequestRestartSensors();
        _hub.RequestRestartSensors(); // twice before the reopen: once
        await Until(() => factory.Calls == 2); // at most every 5 s after the last open
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None);
        Assert.Equal(2, factory.Calls);
        Assert.False(_hub.TakeRestartSensorsRequest());
    }

    [Fact]
    public async Task ARestart_WaitsWhileASourceIsStillReading()
    {
        // Closing a source whose read hangs would freeze the poll: the reopen stays due and is tried again each poll.
        var factory = new Factory(_ => [_source]);
        var logger = new ListLogger();
        using var service = Service(factory, logger: logger);
        await service.StartAsync(CancellationToken.None);
        await Until(() => !_values.IsEmpty);

        _source.IsBusy = true;
        _hub.RequestRestartSensors();
        await Until(() => logger.Lines.Any(l => l.Contains("waits", StringComparison.Ordinal)));
        await Task.Delay(TimeSpan.FromSeconds(5.5)); // past the 5 s between reopens
        Assert.Equal(1, factory.Calls);
        _values.Clear();
        await Until(() => _values.Count >= 2); // the poll goes on meanwhile

        _source.IsBusy = false;
        await Until(() => factory.Calls == 2);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ARestart_GoesOnAfterTheLimit_EvenWhileASourceIsBusy()
    {
        var factory = new Factory(_ => [_source]);
        using var service = Service(factory, reopenBusyLimit: TimeSpan.FromMilliseconds(200));
        await service.StartAsync(CancellationToken.None);
        await Until(() => !_values.IsEmpty);

        _source.IsBusy = true;
        _hub.RequestRestartSensors();
        await Until(() => factory.Calls == 2);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AReplay_SaysItCantRestartSensors()
    {
        using var service = new PollingService(_hub, new Factory(_ => [_source]),
            Options.Create(new CollectorOptions { PollIntervalMs = 250, ReplayFile = "demo.sdrec" }), NullLogger<PollingService>.Instance, ConfigPath);
        await service.StartAsync(CancellationToken.None);
        await Until(() => !_values.IsEmpty);
        await service.StopAsync(CancellationToken.None);
        Assert.False(_hub.CollectorStatus?.CanRestartSensors);
    }

    [Fact]
    public async Task ASourceThatWantsToBeReopened_IsReopened()
    {
        var factory = new Factory(_ => [_source]);
        using var service = Service(factory);
        await service.StartAsync(CancellationToken.None);
        await Until(() => !_values.IsEmpty);

        _source.WantsReopen = true; // PawnIO installed after it opened
        await Until(() => factory.Calls == 2);
        await service.StopAsync(CancellationToken.None);
        Assert.False(_source.WantsReopen);
    }

    [Fact]
    public async Task OneUnexpectedError_OpensTheSourcesAgain()
    {
        var factory = new Factory(n => n == 1 ? throw new InvalidOperationException("odd") : [_source]);
        var exits = 0;
        using var service = Service(factory, () => Interlocked.Increment(ref exits));
        await service.StartAsync(CancellationToken.None);

        await Until(() => !_values.IsEmpty);
        await service.StopAsync(CancellationToken.None);
        Assert.Equal((2, 0), (factory.Calls, exits));
    }

    [Fact]
    public async Task ASecondError_EndsTheProcess_SoWindowsRestartsIt()
    {
        var exits = 0;
        var factory = new Factory(_ => throw new InvalidOperationException("odd"));
        using var service = Service(factory, () => Interlocked.Increment(ref exits));
        await service.StartAsync(CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal((2, 1), (factory.Calls, exits));
    }

    [Fact]
    public async Task InARestartLoop_ErrorsDontEndTheProcess_AndTheAppIsTold()
    {
        var exits = 0;
        var factory = new Factory(_ => throw new InvalidOperationException("odd"));
        using var service = Service(factory, () => Interlocked.Increment(ref exits), restartLoop: 4);
        await service.StartAsync(CancellationToken.None);

        await Until(() => factory.Calls >= 4);
        var status = Assert.Single(_hub.Snapshot().Statuses, s => s.Source == PollingService.RestartLoopStatusSource);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(0, exits);
        Assert.False(service.ExecuteTask!.IsFaulted);
        Assert.Equal(SourceStatus.Error, status.Status);
        Assert.Contains("4 times in 10 minutes", status.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASettingsFileWithADuplicateKey_IsAConfigError_NotTheEnd()
    {
        File.WriteAllText(ConfigPath, """{"Collector":{"PollIntervalMs":500,"PollIntervalMs":500}}""");
        using var service = Service();
        await service.StartAsync(CancellationToken.None);
        _hub.RequestConfig(new SetConfigRequest(300, null, null, Persist: true));

        await Until(() => _hub.CollectorStatus?.ConfigError is not null);
        _values.Clear();
        await Until(() => !_values.IsEmpty); // still polling
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ASlowPoll_IsLoggedWithTheDeviceItWaitedFor()
    {
        var logger = new ListLogger();
        using var service = Service(logger: logger);
        await service.StartAsync(CancellationToken.None);
        await Until(() => _values.Count >= 2);

        _source.Delay = TimeSpan.FromMilliseconds(700); // over twice the 250 ms interval
        await Until(() => logger.Lines.Any(l => l.StartsWith("Slow poll:", StringComparison.Ordinal)));
        await service.StopAsync(CancellationToken.None);

        Assert.Matches(@"^Slow poll: \d+ ms\. (open \d+, )?fake\.update \d+ \[DIMM #1 700\].* Plugin: no plugin data\.$",
            logger.Lines.First(l => l.StartsWith("Slow poll:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AStuckPollThatCantBeLogged_DoesntEndTheProcess()
    {
        // Windows' event log can refuse a line; thrown from the watch's timer, that would end the service.
        var logger = new ListLogger { ThrowOn = "Poll stuck" };
        using var service = Service(logger: logger);
        await service.StartAsync(CancellationToken.None);
        await Until(() => _values.Count >= 2);

        _source.Delay = TimeSpan.FromSeconds(7);
        await Until(() => logger.Lines.Any(l => l.StartsWith("Poll stuck", StringComparison.Ordinal)));
        _source.Delay = TimeSpan.Zero;
        _values.Clear();
        await Until(() => _values.Count >= 2); // still polling
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ALoggerThatAlwaysThrows_DoesntStopThePolling()
    {
        long asleep = 0;
        var logger = new ListLogger { ThrowOn = "" }; // every line
        var factory = new Factory(n => n == 1 ? throw new InvalidOperationException("odd") : [_source]);
        var exits = 0;
        using var service = Service(factory, () => Interlocked.Increment(ref exits), () => TimeSpan.FromSeconds(Interlocked.Read(ref asleep)), logger);
        await service.StartAsync(CancellationToken.None);
        await Until(() => _values.Count >= 2); // past the failed start

        _source.Delay = TimeSpan.FromMilliseconds(700);
        await Until(() => logger.Lines.Any(l => l.StartsWith("Slow poll:", StringComparison.Ordinal)));
        _source.Delay = TimeSpan.Zero;
        Interlocked.Exchange(ref asleep, 3600);
        await Until(() => logger.Lines.Any(l => l.StartsWith("The PC was asleep", StringComparison.Ordinal)));
        _values.Clear();
        await Until(() => _values.Count >= 2); // still polling
        await service.StopAsync(CancellationToken.None);
        Assert.Equal((2, 0), (factory.Calls, exits));
    }

    [Fact]
    public async Task ACrashThatCantBeLogged_StillEndsTheProcessForARestart()
    {
        var exits = 0;
        var factory = new Factory(_ => throw new InvalidOperationException("odd"));
        using var service = Service(factory, () => Interlocked.Increment(ref exits), logger: new ListLogger { ThrowOn = "" });
        await service.StartAsync(CancellationToken.None);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(("odd", 1), (error.Message, exits));
    }

    [Fact]
    public void ALogThatRefusesALine_IsNoErrorForAnyPart_AndTheOtherLogsGetIt()
    {
        var refusing = new ListLogger { ThrowOn = "" };
        var other = new ListLogger();
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new OneLogger(refusing)).AddProvider(new OneLogger(other));
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        SafeLoggerFactory.Register(builder.Services);
        using var host = builder.Build();

        var logger = host.Services.GetRequiredService<ILogger<PollingServiceTests>>();
        logger.Log(LogLevel.Debug, default, "filtered", null, (s, _) => s);
        logger.Log(LogLevel.Warning, default, "kept", null, (s, _) => s);

        Assert.Equal(["kept"], refusing.Lines);
        Assert.Equal(["kept"], other.Lines);
    }

    private sealed class OneLogger(ILogger logger) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => logger;

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task TheLogFile_IsTriedAgainAfterAFailure()
    {
        // A folder in the log file's place: it can't be opened, as if it were locked.
        var file = Path.Combine(_dir, $"collector-{DateTime.Now:yyyyMMdd}.log");
        Directory.CreateDirectory(file);
        using (var provider = new FileLoggerProvider(_dir, retryAfter: TimeSpan.FromMilliseconds(50)))
        {
            var logger = provider.CreateLogger("test");
            Write(logger, "lost");
            await Task.Delay(2000); // the first try has failed by then, on a slow machine too
            Directory.Delete(file);
            await Until(() =>
            {
                Write(logger, "kept"); // a line within the pause after a failure is lost too, and only a line starts a new try
                return File.Exists(file);
            });
        }

        var text = File.ReadAllText(file);
        Assert.Contains("lines are missing here", text, StringComparison.Ordinal);
        Assert.Contains("kept", text, StringComparison.Ordinal);

        static void Write(ILogger logger, string text) => logger.Log(LogLevel.Information, default, text, null, (s, _) => s);
    }

    private sealed class Factory(Func<int, IReadOnlyList<ISensorSource>> create) : ISensorSourceFactory
    {
        public int Calls { get; private set; }

        public IReadOnlyList<ISensorSource> Create(CollectorOptions options) => create(++Calls);
    }

    private sealed class ListLogger : ILogger<PollingService>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public string? ThrowOn { get; init; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = formatter(state, exception);
            Lines.Enqueue(line);
            if (ThrowOn is { } start && line.StartsWith(start, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The event log doesn't answer.");
            }
        }
    }

    /// <summary>One voltage that keeps its lowest value, like LibreHardwareMonitor's sensors.</summary>
    private sealed class FakeSource : ISensorSource
    {
        private float _read;
        private float _min = float.MaxValue;
        private volatile float _value = 12;
        private int _resumes;

        public float Value { get => _value; set => _value = value; }

        public TimeSpan Delay { get; set; }

        public long? ReadAt { get; set; }

        public bool IsRepeating { get => _isRepeating; set => _isRepeating = value; }

        private volatile bool _isRepeating;

        public bool IsRepeatingLong { get => _isRepeatingLong; set => _isRepeatingLong = value; }

        private volatile bool _isRepeatingLong;

        public int Resumes => Volatile.Read(ref _resumes);

        public int Updates => Volatile.Read(ref _updates);

        private int _updates;

        /// <summary>Set by a test; closing the source (a reopen) clears it, as a new LhmSource starts without.</summary>
        public bool WantsReopen { get => _wantsReopen; set => _wantsReopen = value; }

        private volatile bool _wantsReopen;

        /// <summary>Set by a test: a read still running on the source's own thread.</summary>
        public bool IsBusy { get => _busy; set => _busy = value; }

        private volatile bool _busy;

        public string Name => "fake";

        public SourceStatus Status => SourceStatus.Ok;

        public string? StatusMessage => null;

        public string? SlowDevices => Delay > TimeSpan.Zero ? "DIMM #1 700" : null;

        public SensorCatalog Catalog { get; } = new(1,
            [new HardwareInfo("fake:/board", "Board", HardwareKind.Motherboard, null, "fake")],
            [new SensorInfo("fake:/board/voltage/0", "fake:/board", "+12V", SensorKind.Voltage, "V", "fake", 12.0)]);

        public void Open()
        {
        }

        public void Update()
        {
            Thread.Sleep(Delay);
            Interlocked.Increment(ref _updates);
            _read = _value;
            _min = Math.Min(_min, _read);
        }

        public bool TryRefreshCatalog() => false;

        public void Read(Span<SensorReading> into) => into[0] = new SensorReading(_read, _min, 12);

        public void OnResumed() => Interlocked.Increment(ref _resumes);

        public void Dispose() => _wantsReopen = false;
    }
}
