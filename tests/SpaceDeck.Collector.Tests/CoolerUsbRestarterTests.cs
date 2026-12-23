using Microsoft.Extensions.Logging;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>"Restart cooler USB" in the collector, against a fake Windows: no test touches a device.</summary>
public sealed class CoolerUsbRestarterTests : IDisposable
{
    private const string Device = @"USB\VID_0416&PID_7395\6&1&0&3";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "SpaceDeck.Tests." + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new();
    private readonly FakeUsb _usb = new();
    private readonly ListLogger _logged = new();
    private readonly SensorHub _hub = new(60, 1000);
    private readonly PluginBridgeSource _bridge;
    private CoolerUsbRestarter _restarter;
    private long _sequence;
    private float? _pump = 2910;
    private float? _cpu = 41;
    private bool _mayChange = true;

    public CoolerUsbRestarterTests()
    {
        Directory.CreateDirectory(_folder);
        _bridge = new PluginBridgeSource(_clock);
        _bridge.Open();
        _restarter = Create();
        _hub.PublishCatalog(new SensorCatalog(1,
            [new HardwareInfo("chip", "NCT6687D", HardwareKind.SuperIo, null, "lhm"), new HardwareInfo("cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
            [
                new SensorInfo("pump", "chip", "Pump Fan", SensorKind.Fan, "RPM", "lhm", null),
                new SensorInfo("package", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
            ]));
        _bridge.ApplyCatalog(1, new PluginCatalog(
            [new PluginHardware("LianLi/1", "Lian Li GA II LCD", PluginHardwareKind.Cooler, new ScreenInfo(480, 480))],
            [new PluginSensor("LianLi/1/coolant/temp", "LianLi/1", "Coolant", PluginSensorKind.Temperature)]));
    }

    public void Dispose()
    {
        _restarter.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private CoolerRestartMessage State => _hub.CoolerRestart!;

    private CoolerUsbRestarter Create() => new(_hub, _bridge, _usb, new CoolerRestartLog(_folder), _logged, _clock);

    private string LogFile => Path.Combine(_folder, CoolerRestartLog.FileName);

    private void Press(long secondsAgo = 0) =>
        _hub.RequestCoolerUsbRestart(new CoolerRestartPress(_clock.GetUtcNow().ToUnixTimeMilliseconds() - (secondsAgo * 1000), "test", () => _mayChange));

    /// <summary>The service ends and starts again; its hardware is there at once.</summary>
    private void RestartService()
    {
        _restarter.Dispose();
        _restarter = Create();
        _hub.PublishCatalog(_hub.Snapshot().Catalog with { });
    }

    private void Cooler(PluginDeviceState state, long seconds, double? coolant = null)
    {
        _bridge.ApplyHealth(1, new PluginHealth([new PluginDeviceHealth("LianLi/1", state, seconds, null)]));
        _bridge.ApplyValues(1, [coolant]);
    }

    /// <summary>Seconds go by: a poll and a tick each.</summary>
    private void Run(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            _hub.PublishValues(new ValuesMessage(1, ++_sequence, 0, [_pump, _cpu], [null, null], [null, null]));
            _restarter.Tick();
        }
    }

    /// <summary>A cooler that hung five minutes ago, and a pump that was watched for long enough.</summary>
    private void Hang()
    {
        Cooler(PluginDeviceState.NotAnswering, 300);
        Run(11);
    }

    /// <summary>Lets Windows' answer reach the restarter.</summary>
    private void WindowsAnswers(int exitCode)
    {
        var asked = _usb.Asked.Count;
        _usb.Pending!.SetResult(exitCode);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            _restarter.Tick();
            return State.LastRun?.ExitCode == exitCode || _usb.Asked.Count > asked;
        }, TimeSpan.FromSeconds(10)));
    }

    private void WaitUntilAsked(int times) => Assert.True(SpinWait.SpinUntil(() => _usb.Asked.Count == times, TimeSpan.FromSeconds(10)));

    [Fact]
    public void BeforeAnything_ClientsLearnThatThisCollectorCanDoIt()
    {
        using var hub = Create(); // publishes in its constructor
        Assert.Equal(new CoolerRestartMessage(CoolerRestartBlock.NoCooler), State);
    }

    [Fact]
    public void NeverByItself()
    {
        Hang();
        for (var minute = 0; minute < 60; minute++)
        {
            Cooler(PluginDeviceState.NotAnswering, 300 + (60 * minute));
            Run(60);
        }

        Assert.Equal(CoolerRestartBlock.None, State.Block); // it could, but nobody pressed
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void APress_RestartsTheCooler_AndSaysWhenItAnswers()
    {
        Hang();
        Assert.Equal((CoolerRestartBlock.None, 2910, 41), (State.Block, State.PumpRpm, State.CpuCelsius));
        Assert.InRange(_clock.GetUtcNow().ToUnixTimeMilliseconds() - State.SilentSinceUnixMs!.Value, 295_000, 320_000);

        Press();
        WaitUntilAsked(1);
        Assert.Equal([Device], _usb.Asked);
        Assert.Equal((CoolerRestartStage.Working, CoolerRestartBlock.Running), (State.Stage, State.Block));

        WindowsAnswers(0);
        Run(20);
        Assert.Equal(CoolerRestartStage.Working, State.Stage); // restarted, but the cooler hasn't answered yet
        Cooler(PluginDeviceState.Ok, 0, coolant: 28.4);
        Run(1);
        Assert.Equal((CoolerRestartStage.AnsweringAgain, 28.4f, CoolerPumpAlarm.None), (State.Stage, State.CoolantCelsius, State.PumpAlarm));
        Assert.Equal((1, 0, 2910, 2910), (State.LastRun!.Attempts, State.LastRun.ExitCode, State.LastRun.PumpBeforeRpm, State.LastRun.PumpLowestRpm));
        Assert.Null(State.SilentSinceUnixMs);
    }

    [Fact]
    public void NoAnswerWithinAMinute_SaysSo_AndALateAnswerStillCounts()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        Run(61);
        Assert.Equal((CoolerRestartStage.StillNoAnswer, CoolerRestartBlock.TooSoon), (State.Stage, State.Block));
        Assert.NotNull(State.AvailableAtUnixMs);

        Cooler(PluginDeviceState.Ok, 0, coolant: 30);
        Run(1);
        Assert.Equal(CoolerRestartStage.AnsweringAgain, State.Stage);
    }

    [Fact]
    public void EachBlock_StopsAPress()
    {
        Hang();
        Refused(CoolerRestartBlock.PumpSlow, () => _pump = 900, () => _pump = 2910);
        Refused(CoolerRestartBlock.PumpNoReading, () => _pump = null, () => _pump = 2910);
        Refused(CoolerRestartBlock.CpuHot, () => _cpu = 82, () => _cpu = 41);
        Refused(CoolerRestartBlock.NotSeenByWindows, () => _usb.Present = [], () => _usb.Present = [Device]);
        Refused(CoolerRestartBlock.SeveralCoolers, () => _usb.Present = [Device, Device + "1"], () => _usb.Present = [Device]);
        Refused(CoolerRestartBlock.Answering, () => Cooler(PluginDeviceState.Ok, 5), () => Cooler(PluginDeviceState.NotAnswering, 300));
        Refused(CoolerRestartBlock.SilentTooShort, () => Cooler(PluginDeviceState.NotAnswering, 30), () => Cooler(PluginDeviceState.NotAnswering, 300));

        void Refused(CoolerRestartBlock block, Action breaks, Action repairs)
        {
            breaks();
            Run(1);
            Press();
            Assert.Equal(block, State.Block);
            Assert.Empty(_usb.Asked);
            repairs();
            Run(11);
            Assert.Equal(CoolerRestartBlock.None, State.Block); // and the refused press isn't made up for later
            Assert.Empty(_usb.Asked);
        }
    }

    [Fact]
    public void WithoutPolls_ThereIsNoPumpReading()
    {
        Hang();
        _clock.Advance(TimeSpan.FromSeconds(4)); // the poll thread hangs: the last speed isn't "now"
        Press();
        Assert.Equal(CoolerRestartBlock.PumpNoReading, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void AnUnplugAfterALookup_IsNoticedAtThePress()
    {
        Hang();
        _usb.Present = []; // the list was read a moment ago
        Press();
        Assert.Equal(CoolerRestartBlock.NotSeenByWindows, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void ASecondPress_WhileOneRuns_DoesNothing_AlsoWhenWindowsHangs()
    {
        Hang();
        Press();
        Press();
        WaitUntilAsked(1);
        Run(95);
        Assert.Equal(CoolerRestartStage.StillNoAnswer, State.Stage); // no longer waited for, and never stopped half-way

        Cooler(PluginDeviceState.NotAnswering, 2000);
        Run(660);
        Cooler(PluginDeviceState.NotAnswering, 2000);
        Run(1);
        Press();
        Assert.Equal(CoolerRestartBlock.Running, State.Block);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void WhenWindowsRefuses_TwoMoreTries_ThenItSaysSo()
    {
        Hang();
        Press();
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            WaitUntilAsked(attempt);
            Assert.Equal(CoolerRestartStage.Working, State.Stage);
            WindowsAnswers(3010);
            Run(5);
        }

        Run(30);
        Assert.Equal(3, _usb.Asked.Count);
        Assert.Equal((CoolerRestartStage.WindowsRefused, 3, 3010), (State.Stage, State.LastRun!.Attempts, State.LastRun.ExitCode));
    }

    [Fact]
    public void WhenWindowsRefuses_AndThePumpSlows_NoMoreTries()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(3010);
        _pump = 1400;
        Run(30);
        Assert.Single(_usb.Asked);
        Assert.Equal(CoolerRestartStage.WindowsRefused, State.Stage);
    }

    /// <summary>Everything a press is refused for also stops the tries after it.</summary>
    [Theory]
    [InlineData(CoolerRestartBlock.PumpSlow)]
    [InlineData(CoolerRestartBlock.PumpNoReading)]
    [InlineData(CoolerRestartBlock.PumpNotSteady)]
    [InlineData(CoolerRestartBlock.CpuHot)]
    [InlineData(CoolerRestartBlock.CpuNoReading)]
    [InlineData(CoolerRestartBlock.NoCooler)]
    [InlineData(CoolerRestartBlock.SilentTooShort)]
    [InlineData(CoolerRestartBlock.SeveralCoolers)]
    [InlineData(CoolerRestartBlock.NotSeenByWindows)]
    [InlineData(CoolerRestartBlock.NotAllowed)]
    public void WhenWindowsRefuses_AndACheckFails_NoMoreTries(CoolerRestartBlock block)
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(3010);
        switch (block)
        {
            case CoolerRestartBlock.PumpSlow: _pump = 1400; break;
            case CoolerRestartBlock.PumpNoReading: _pump = null; break;
            case CoolerRestartBlock.PumpNotSteady: _pump = 1499; Run(1); _pump = 2910; break;
            case CoolerRestartBlock.CpuHot: _cpu = 70; break;
            case CoolerRestartBlock.CpuNoReading: _cpu = null; break;
            case CoolerRestartBlock.NoCooler: _bridge.Disconnect(1); break;
            case CoolerRestartBlock.SilentTooShort: Cooler(PluginDeviceState.NotAnswering, 5); break;
            case CoolerRestartBlock.SeveralCoolers: _usb.Present = [Device, Device + "1"]; break;
            case CoolerRestartBlock.NotSeenByWindows: _usb.Fails = true; break;
            case CoolerRestartBlock.NotAllowed: _mayChange = false; break;
        }

        Run(6);
        Assert.Equal((CoolerRestartStage.WindowsRefused, block), (State.Stage, State.LastRun!.StoppedBy));
        (_pump, _cpu, _mayChange, _usb.Fails, _usb.Present) = (2910, 41, true, false, [Device]);
        Run(60);
        Assert.Single(_usb.Asked); // ended, not put off
    }

    [Fact]
    public void WhenWindowsRefuses_AndAnotherCoolerIsThere_NoMoreTries()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(3010);
        _usb.Present = [Device + "1"];
        Run(60);
        Assert.Single(_usb.Asked);
        Assert.Equal((CoolerRestartStage.WindowsRefused, CoolerRestartBlock.NotSeenByWindows), (State.Stage, State.LastRun!.StoppedBy));
    }

    [Theory]
    [InlineData(PluginDeviceState.Ok)]
    [InlineData(PluginDeviceState.Recovering)]
    public void WhenWindowsRefuses_AndTheCoolerAnswersByItself_ItIsLeftAlone(PluginDeviceState state)
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(3010);
        Cooler(state, 1, state == PluginDeviceState.Ok ? 28 : null);
        Run(10);
        Cooler(PluginDeviceState.Ok, 0, coolant: 28);
        Run(1);
        Assert.Equal((CoolerRestartStage.AnsweringAgain, CoolerRestartBlock.None), (State.Stage, State.LastRun!.StoppedBy));
        Run(60);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void WhenTheServiceEndsHalfWay_ThePumpIsWatchedAgain_AndNothingIsAsked()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        _clock.Advance(TimeSpan.FromSeconds(5));
        RestartService();
        Assert.Equal(CoolerRestartBlock.NoCooler, State.Block);
        for (var i = 0; i < 25; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1)); // opening the hardware: no readings yet, and no alarm for that
            _restarter.Tick();
        }

        Assert.Equal((CoolerRestartStage.Working, CoolerPumpAlarm.None), (State.Stage, State.PumpAlarm));
        _pump = 900;
        Run(2);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
        Cooler(PluginDeviceState.Ok, 0, coolant: 28);
        Run(1);
        Assert.Equal((CoolerRestartStage.AnsweringAgain, CoolerPumpAlarm.Slow), (State.Stage, State.PumpAlarm));
        Run(120);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void WhenTheServiceEndsHalfWay_AndThePumpNeverShows_ThatIsAnAlarm()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        RestartService();
        _pump = null;
        Run(45);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);
    }

    [Fact]
    public void AnOlderRestart_IsNotWatchedAgain()
    {
        File.WriteAllLines(LogFile, [_clock.GetUtcNow().AddMinutes(-2).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        RestartService();
        Hang();
        Assert.Equal((CoolerRestartStage.None, CoolerRestartBlock.TooSoon), (State.Stage, State.Block));
    }

    [Fact]
    public void APressThatWaitedTooLong_IsRefused()
    {
        Hang();
        Press(secondsAgo: 4);
        Run(2);
        Press(secondsAgo: -60); // the clock was set meanwhile: can't tell
        Run(2);
        _hub.RequestCoolerUsbRestart(new CoolerRestartPress(null, "test", () => true)); // doesn't say
        Run(2);
        Assert.Empty(_usb.Asked);
        Assert.Equal((CoolerRestartStage.None, CoolerRestartBlock.None), (State.Stage, State.Block));
        Assert.False(File.Exists(LogFile));

        Press(secondsAgo: 2);
        WaitUntilAsked(1);
    }

    [Fact]
    public void AFloodOfPresses_FillsNeitherTheLogNorThePipe()
    {
        Hang();
        _cpu = 82;
        Run(1);
        var (sent, lines, lookups) = (0, _logged.Lines.Count, _usb.Lookups);
        _hub.CoolerRestartChanged += _ => sent++;
        for (var i = 0; i < 1000; i++)
        {
            Press();
        }

        Assert.Equal((1, lines + 1, lookups + 1), (sent, _logged.Lines.Count, _usb.Lookups));
        Run(1);
        Assert.Equal(2, sent); // the others get one answer together
        for (var i = 0; i < 60; i++)
        {
            Press();
            Run(1);
        }

        Assert.Equal(lines + 1, _logged.Lines.Count);
        Assert.Empty(_usb.Asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0\0\0\0\0\0")]
    [InlineData("1766")] // cut off
    [InlineData("1766000000000\n17660")]
    [InlineData("1766000000000\nx\n")]
    public void ADamagedFile_LiftsNoLimit(string content)
    {
        File.WriteAllText(LogFile, content);
        RestartService();
        Assert.Contains(_logged.Lines, l => l.Contains(CoolerRestartLog.FileName, StringComparison.Ordinal));
        Hang();
        Press();
        Assert.Equal(CoolerRestartBlock.CannotRecord, State.Block);
        Assert.Empty(_usb.Asked);
        Assert.Equal(content, File.ReadAllText(LogFile));
    }

    [Fact]
    public void AFailedWrite_KeepsTheTimesThatWereThere()
    {
        const long Earlier = 1_766_000_000_000;
        Assert.True(new CoolerRestartLog(_folder).TryAdd(Earlier));
        var log = new CoolerRestartLog(_folder);
        Directory.CreateDirectory(LogFile + ".tmp"); // the new file can't be written, as on a full disk
        Assert.False(log.TryAdd(Earlier + 1));
        Assert.False(log.CanRecord);

        var next = new CoolerRestartLog(_folder);
        Assert.Equal([Earlier], next.Times);
        Assert.True(next.CanRecord);
    }

    [Fact]
    public void APumpThatDrops_IsAnAlarm_ThatStays()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        _pump = 900;
        Run(2);
        _pump = 2910;
        Cooler(PluginDeviceState.Ok, 0, coolant: 28);
        Run(10);
        Assert.Equal((CoolerRestartStage.AnsweringAgain, CoolerPumpAlarm.Slow, 900), (State.Stage, State.PumpAlarm, State.LastRun!.PumpLowestRpm));
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void TheLimits_AlsoHoldAfterTheServiceRestarts()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);

        RestartService();
        Hang();
        Press();
        Assert.Equal(CoolerRestartBlock.Running, State.Block); // watched again
        Run(90);
        Hang();
        Press();
        Assert.Equal(CoolerRestartBlock.TooSoon, State.Block);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void ARestartThatCantBeWrittenDown_DoesntHappen()
    {
        Assert.False(new CoolerRestartLog(null).TryAdd(1));
        Hang();
        Directory.CreateDirectory(Path.Combine(_folder, CoolerRestartLog.FileName)); // a folder where the file should go
        Press();
        Assert.Equal(CoolerRestartBlock.CannotRecord, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void AFailingLookup_RestartsNothing()
    {
        Hang();
        _usb.Fails = true;
        Press();
        Run(1);
        Assert.Equal(CoolerRestartBlock.NotSeenByWindows, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void AWorkingCooler_SendsNothingAllDay()
    {
        Cooler(PluginDeviceState.Ok, 100, coolant: 28);
        Run(1);
        var sent = 0;
        _hub.CoolerRestartChanged += _ => sent++;
        for (var i = 0; i < 20; i++)
        {
            _pump = 2900 + (i * 10);
            Cooler(PluginDeviceState.Ok, 100 + (30 * i), coolant: 28 + (i * 0.1));
            Run(30);
        }

        Assert.Equal(0, sent);
        Assert.True(_usb.Lookups <= 1); // told the log once which device it is
    }

    private sealed class FakeUsb : ICoolerUsb
    {
        public string[] Present { get; set; } = [Device];

        public bool Fails { get; set; }

        public int Lookups { get; private set; }

        public List<string> Asked { get; } = [];

        public volatile TaskCompletionSource<int>? Pending;

        public IReadOnlyList<string> FindCoolers()
        {
            Lookups++;
            return Fails ? throw new System.ComponentModel.Win32Exception(5) : Present;
        }

        public Task<int> RestartAsync(string instanceId)
        {
            var pending = new TaskCompletionSource<int>();
            Pending = pending;
            Asked.Add(instanceId); // last: tests wait for it
            return pending.Task;
        }
    }

    private sealed class ListLogger : ILogger<CoolerUsbRestarter>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add(formatter(state, exception));
            }
        }
    }

    private sealed class Clock : TimeProvider
    {
        private static readonly DateTimeOffset Start = new(2026, 12, 23, 3, 14, 0, TimeSpan.Zero);
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public override DateTimeOffset GetUtcNow() => Start + TimeSpan.FromTicks(GetTimestamp());

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }
}
