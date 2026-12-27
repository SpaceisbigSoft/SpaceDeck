using Microsoft.Extensions.Logging;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Cooling;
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
    private float? _wrongCpu;
    private bool _mayChange = true;
    private bool _board;
    private bool _frozen;
    private float _volts;
    private TimeSpan _asleep;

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

    private CoolerUsbRestarter Create() => new(_hub, _bridge, _usb, new CoolerRestartLog(_folder), _logged, _clock, () => _asleep);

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
            _hub.PublishValues(Poll());
            _restarter.Tick();
        }
    }

    private ValuesMessage Poll()
    {
        _volts = _frozen ? _volts : 1.2f + (++_sequence % 5 * 0.008f);
        float?[] values = _board ? [_pump, _cpu, 1480, _volts, 12.1f, 5.04f, 3.36f, 1.05f, 1.8f] : _wrongCpu is not null ? [_pump, _cpu, _wrongCpu] : [_pump, _cpu];
        return new ValuesMessage(1, ++_sequence, 0, values, new float?[values.Length], new float?[values.Length]);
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
    public void ARepeatedPumpSpeed_IsNoReading()
    {
        Hang();
        _hub.IsRepeating = true; // a hardware read is late: the poll shows the last speed again
        Run(3);
        Assert.Equal(CoolerRestartBlock.None, State.Block); // one late read is no gap
        Run(2);
        Assert.Equal(CoolerRestartBlock.PumpNoReading, State.Block);
        Press();
        Assert.Empty(_usb.Asked);

        _hub.IsRepeating = false;
        Run(5);
        Assert.Equal(CoolerRestartBlock.PumpNotSteady, State.Block);
        Run(10);
        Assert.Equal(CoolerRestartBlock.None, State.Block);
    }

    [Fact]
    public void DuringARestart_RepeatedPumpSpeedsDontHideThatNothingIsRead()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        Run(2);

        _hub.IsRepeating = true;
        Run(8);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        Run(3);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);

        WindowsAnswers(0);
        Assert.Single(_usb.Asked); // and nothing more is asked of Windows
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

    /// <summary>The slowest pump that still counts as running, steady all along: the pump keeps the CPU alive.</summary>
    [Theory]
    [InlineData(1499, false)]
    [InlineData(1500, true)]
    [InlineData(1501, true)]
    public void TheFirstPress_NeedsAPumpAt1500(float rpm, bool allowed)
    {
        _pump = rpm;
        Hang();
        Press();
        Assert.Equal(allowed ? CoolerRestartBlock.Running : CoolerRestartBlock.PumpSlow, State.Block);
        if (allowed)
        {
            WaitUntilAsked(1);
        }

        Run(5);
        Assert.Equal(allowed ? 1 : 0, _usb.Asked.Count);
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

    /// <summary>The service starts, and for this long no reading at all comes.</summary>
    private void RestartService_WithSlowHardware(int seconds)
    {
        _restarter.Dispose();
        _restarter = Create();
        for (var i = 0; i < seconds; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            _restarter.Tick();
        }

        _hub.PublishCatalog(_hub.Snapshot().Catalog with { });
    }

    [Fact]
    public void AfterAServiceStart_ALateFirstPumpReading_IsNoAlarm()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        RestartService_WithSlowHardware(100);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        Run(1);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);

        // It still gets its full minute from the first reading, and a slow pump in it is an alarm that stays.
        Run(50);
        _pump = 900;
        Run(2);
        _pump = 2910;
        Run(200);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void AfterAServiceStart_AnAlarmWithoutReadings_EndsOnlyWithAPumpThatRuns()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        RestartService_WithSlowHardware(129);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        RestartServiceContinues(200);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm); // silent for good is reported, and stays so

        _pump = 0;
        Run(1);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);
        _pump = 2910;
        Run(1);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm); // one could be a misread
        Run(1);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        Assert.Contains(_logged.Lines, l => l.Contains("can be read again", StringComparison.Ordinal));
        _pump = null;
        Run(10);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm); // still watched

        void RestartServiceContinues(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                _restarter.Tick();
            }
        }
    }

    [Fact]
    public void AfterAServiceStart_AStoppedPump_IsAnAlarmThatStays()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        _pump = 0;
        RestartService();
        Run(2);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
        _pump = 2910;
        Run(100);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
    }

    /// <summary>Without an interruption nothing changes: a pump that couldn't be read was in trouble.</summary>
    [Fact]
    public void WithoutAServiceStart_AnAlarmWithoutReadings_Stays()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        _pump = null;
        Run(11);
        _pump = 2910;
        Run(30);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);
    }

    /// <summary>The PC sleeps.</summary>
    private void Sleep(TimeSpan time)
    {
        _clock.Advance(time);
        _asleep += time;
        _restarter.Tick(); // before any poll: this is what raised the alarm
    }

    /// <summary>The hardware is closed and opened again: no polls meanwhile, only ticks.</summary>
    private void Reopen(int seconds)
    {
        _hub.AnnounceSourcesClosing();
        for (var i = 0; i < seconds; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            _restarter.Tick();
        }

        _hub.PublishCatalog(_hub.Snapshot().Catalog with { });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInterruptionWithinTheWatchedMinute_IsNoAlarm_AndThePumpGetsItsFullMinuteAfterIt(bool sleeps)
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        Run(50);
        if (sleeps)
        {
            Sleep(TimeSpan.FromHours(8));
        }
        else
        {
            Reopen(25);
        }

        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        (_pump, _cpu) = (null, null); // still waking up
        Run(5);
        (_pump, _cpu) = (2910, 41);
        Run(55);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        _pump = 0;
        Run(2);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
        _pump = 2910;
        Reopen(5);
        Run(30);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm); // and that one stays
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APumpThatIsNotReadAfterAnInterruption_IsAnAlarm_ThatEndsWithAPumpThatRuns(bool sleeps)
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        if (sleeps)
        {
            Sleep(TimeSpan.FromHours(8));
        }
        else
        {
            Reopen(5);
        }

        _pump = null; // the CPU is read
        Run(9);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        Run(3);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);
        Run(300);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm); // also after the minute
        _pump = 2910;
        Run(1);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);
        Run(1);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        _pump = 900;
        Run(2);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm); // still watched
    }

    [Fact]
    public void AnAlarmFromBeforeAnInterruption_Stays()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        _pump = null;
        Run(11);
        Reopen(5);
        _pump = 2910;
        Run(30);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);
    }

    /// <summary>What the real filter does with a pump that stops: the first 0 is held back, and the old speed returned.</summary>
    [Fact]
    public void APumpThatStops_NeverPassesOnItsOldSpeed()
    {
        var filter = new SpeedGlitchFilter();
        filter.SetSensors(_hub.Snapshot().Catalog.Sensors);
        _hub.IsHeldBack = filter.IsHeldBack;
        for (var i = 0; i < 3; i++)
        {
            filter.Filter(0, 2910);
        }

        Hang();
        _pump = filter.Filter(0, 0);
        Assert.Equal(2910, _pump);
        Run(1);
        Press();
        Assert.Equal(CoolerRestartBlock.PumpNoReading, State.Block);

        _pump = filter.Filter(0, 0);
        Run(1);
        Press();
        Assert.Equal(CoolerRestartBlock.PumpSlow, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void AMisreadDuringARestart_IsNoAlarm_AlsoAtTheSlowestInterval()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        var held = false;
        _hub.IsHeldBack = _ => held;
        for (var i = 1; i <= 8; i++)
        {
            held = i % 3 != 0; // two of three are held back
            for (var second = 0; second < 5; second++)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                _restarter.Tick();
            }

            _hub.PublishValues(Poll());
        }

        _restarter.Tick();
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
    }

    [Fact]
    public void AReadingHandedOutLate_CountsFromWhenItWasRead()
    {
        Hang();
        _clock.Advance(TimeSpan.FromSeconds(1));
        _hub.ReadAt = _clock.GetTimestamp() - TimeSpan.FromSeconds(4).Ticks;
        _hub.PublishValues(Poll());
        Press();
        Assert.Equal(CoolerRestartBlock.PumpNoReading, State.Block); // 4 s old: not "now"
        Assert.Empty(_usb.Asked);

        _hub.ReadAt = null;
        Run(15);
        Assert.Equal(CoolerRestartBlock.None, State.Block);
    }

    [Fact]
    public void AFileThatCantBeOpenedAtTheStart_StopsRestarts_UntilItCan()
    {
        OneRestart();
        _restarter.Dispose();
        using (File.Open(LogFile, FileMode.Open, FileAccess.Read, FileShare.None)) // a virus scanner
        {
            _restarter = Create();
            _hub.PublishCatalog(_hub.Snapshot().Catalog with { });
            Hang();
            Run(30);
            Press();
            Assert.Equal(CoolerRestartBlock.CannotReadTimes, State.Block);
            Assert.Contains("restart the PC", CoolerRestartText.Describe(new CoolerRestartInput(State), t => "").Body, StringComparison.Ordinal);
            Assert.Single(_logged.Lines, l => l.Contains("can't be opened right now", StringComparison.Ordinal));
        }

        Run(11);
        Assert.Equal(CoolerRestartBlock.TooSoon, State.Block); // the restart from before counts again
        Assert.Equal(CoolerRestartStage.None, State.Stage);
        Assert.Single(_usb.Asked);
        Run(600);
        Hang();
        Press();
        WaitUntilAsked(2);
    }

    /// <summary>The service ended during a restart, and learns that only later: the pump is watched from then.</summary>
    [Fact]
    public void AFileThatCantBeOpenedAtTheStart_LosesNoPumpWatch()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        _clock.Advance(TimeSpan.FromSeconds(100));
        _restarter.Dispose();
        using (File.Open(LogFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _restarter = Create();
            _hub.PublishCatalog(_hub.Snapshot().Catalog with { });
            Run(30); // more than two minutes since the restart by now, but it was cut off
        }

        Run(11);
        Assert.Equal((CoolerRestartStage.Working, CoolerRestartBlock.Running), (State.Stage, State.Block));
        _pump = 900;
        Run(2);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
        Assert.Single(_usb.Asked);
    }

    /// <summary>One restart, done and over; the cooler hangs again and everything else would allow the next.</summary>
    private void OneRestart(int asked = 1)
    {
        Hang();
        Press();
        WaitUntilAsked(asked);
        WindowsAnswers(0);
        Run(120);
        Hang();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(400, false)]
    [InlineData(-1, false)]
    [InlineData(-400, false)]
    [InlineData(1, true)]
    [InlineData(400, true)]
    [InlineData(-1, true)]
    [InlineData(-400, true)]
    public void AClockThatIsSet_NeitherLiftsNorStretchesTheTenMinutes(int days, bool whileTheServiceIsOff)
    {
        OneRestart();
        if (whileTheServiceIsOff)
        {
            _restarter.Dispose();
            _clock.Set(TimeSpan.FromDays(days));
            RestartService();
        }
        else
        {
            _clock.Set(TimeSpan.FromDays(days));
        }

        Hang();
        Press();
        Assert.Equal(CoolerRestartBlock.TooSoon, State.Block);
        var left = DateTimeOffset.FromUnixTimeMilliseconds(State.AvailableAtUnixMs!.Value) - _clock.GetUtcNow();
        Assert.InRange(left.TotalMinutes, 6, 8); // by the new clock, and it stays that time

        var at = State.AvailableAtUnixMs;
        Run(60);
        Assert.Equal(at, State.AvailableAtUnixMs);
        Run((int)left.TotalSeconds - 60 - 5);
        Hang();
        Assert.Single(_usb.Asked);
        Run(10);
        Press();
        WaitUntilAsked(2);
    }

    /// <summary>Ten minutes by this test's own count, not by the time the collector names.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(-1, false)]
    public void TheNextRestart_IsTenMinutesAfterTheLast_NotASecondEarlier(int clockDays, bool serviceRestarts)
    {
        Hang();
        var pressed = _clock.GetTimestamp();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        Run(200);
        _clock.Set(TimeSpan.FromDays(clockDays));
        if (serviceRestarts)
        {
            RestartService();
        }

        Run(588 - (int)TimeSpan.FromTicks(_clock.GetTimestamp() - pressed).TotalSeconds);
        Hang(); // eleven seconds
        Press();
        Assert.Equal(CoolerRestartBlock.TooSoon, State.Block);
        Run(1);
        Assert.Single(_usb.Asked);
        Assert.Equal(TimeSpan.FromMinutes(10).Ticks, _clock.GetTimestamp() - pressed);
        Press();
        WaitUntilAsked(2);
    }

    [Fact]
    public void TenADay_HoldWithAClockThatIsSet_AndEndAfterADay()
    {
        for (var i = 1; i <= CoolerRestartRules.PerDay; i++)
        {
            OneRestart(i);
            Run(600);
        }

        foreach (var days in new[] { 2, -5, 30 })
        {
            _clock.Set(TimeSpan.FromDays(days));
            Hang();
            Press();
            Assert.Equal(CoolerRestartBlock.TooManyToday, State.Block);
        }

        RestartService();
        Hang();
        Assert.Equal(CoolerRestartBlock.TooManyToday, State.Block);
        Assert.InRange((DateTimeOffset.FromUnixTimeMilliseconds(State.AvailableAtUnixMs!.Value) - _clock.GetUtcNow()).TotalHours, 20, 24);
        _clock.Advance(TimeSpan.FromHours(24));
        Hang();
        Assert.Equal(CoolerRestartBlock.None, State.Block);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)] // put forward while the PC was off: nobody can tell
    [InlineData(-300)] // an empty battery
    public void AfterAPcRestart_TenMinutesHoldFromTheStart(int days)
    {
        OneRestart();
        _restarter.Dispose();
        _clock.RestartPc(TimeSpan.FromMinutes(1) + TimeSpan.FromDays(days), on: TimeSpan.FromSeconds(30));
        RestartService();
        Hang();
        Press();
        Assert.Equal(CoolerRestartBlock.PcJustStarted, State.Block);
        Assert.InRange((DateTimeOffset.FromUnixTimeMilliseconds(State.AvailableAtUnixMs!.Value) - _clock.GetUtcNow()).TotalMinutes, 9, 10);
        Run(600);
        Hang();
        Press();
        WaitUntilAsked(2);
    }

    [Fact]
    public void AClockChangeThatCantBeWrittenDown_StopsRestarts_UntilItCan()
    {
        OneRestart();
        Run(700);
        Hang();
        Assert.Equal(CoolerRestartBlock.None, State.Block);
        Directory.CreateDirectory(LogFile + ".tmp");
        _clock.Set(TimeSpan.FromDays(1));
        Hang();
        Press();
        Assert.Equal(CoolerRestartBlock.CannotRecord, State.Block);
        Directory.Delete(LogFile + ".tmp");
        Run(61);
        Hang();
        Assert.Equal(CoolerRestartBlock.None, State.Block);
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
        const long Uptime = 7_200_000;
        var first = new CoolerRestartLog(_folder);
        first.Look(Earlier, Uptime);
        Assert.True(first.TryAdd());
        var log = new CoolerRestartLog(_folder);
        log.Look(Earlier + 1, Uptime + 1);
        Directory.CreateDirectory(LogFile + ".tmp"); // the new file can't be written, as on a full disk
        Assert.False(log.TryAdd());
        Assert.False(log.CanRecord);

        var next = new CoolerRestartLog(_folder);
        next.Look(Earlier + 2, Uptime + 2);
        Assert.Equal([Earlier], next.Times);
        Assert.True(next.CanRecord);
    }

    /// <summary>With an earlier restart in the file, it is only over once that file can be written again.</summary>
    [Fact]
    public void AFailedWriteAtThePress_StaysBlockedWhileItFails()
    {
        OneRestart();
        Run(700);
        Hang();
        Directory.CreateDirectory(LogFile + ".tmp");
        Press();
        Run(130);
        Hang();
        Assert.Equal(CoolerRestartBlock.CannotRecord, State.Block);
        Directory.Delete(LogFile + ".tmp");
        Run(61);
        Hang();
        Assert.Equal(CoolerRestartBlock.None, State.Block);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void ACoolerThatFailsAgainAtOnce_CanBeRestartedAfterTenMinutes()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        Cooler(PluginDeviceState.Ok, 0, coolant: 28);
        Run(1);
        Hang();
        Run(600);
        Hang();
        Assert.Equal((CoolerRestartStage.StillNoAnswer, CoolerRestartBlock.None), (State.Stage, State.Block));
        var offered = CoolerRestartText.Describe(new CoolerRestartInput(State), t => "");
        Assert.Equal((CoolerRestartText.AskButton, true), (offered.PrimaryText, offered.CanPressPrimary));
        Press();
        WaitUntilAsked(2);
    }

    /// <summary>After a minute the disk has room again, and nobody has to restart the service.</summary>
    [Fact]
    public void AFailedWriteAtThePress_IsTriedAgain()
    {
        Hang();
        Directory.CreateDirectory(LogFile + ".tmp");
        Press();
        Assert.Equal(CoolerRestartBlock.CannotRecord, State.Block);
        Directory.Delete(LogFile + ".tmp");
        Run(61);
        Assert.Equal(CoolerRestartBlock.None, State.Block);
        Assert.False(File.Exists(LogFile)); // a file without a restart would count as damaged
        Press();
        WaitUntilAsked(1);
    }

    /// <summary>The whole chip, so that a board that only repeats itself can be told from a steady pump.</summary>
    private void WholeBoard()
    {
        _board = true;
        _hub.PublishCatalog(new SensorCatalog(1,
            [new HardwareInfo("chip", "NCT6687D", HardwareKind.SuperIo, null, "lhm"), new HardwareInfo("cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
            [
                new SensorInfo("pump", "chip", "Pump Fan", SensorKind.Fan, "RPM", "lhm", null),
                new SensorInfo("package", "cpu", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo("cpufan", "chip", "CPU Fan", SensorKind.Fan, "RPM", "lhm", null),
                .. Enumerable.Range(1, 6).Select(i => new SensorInfo($"v{i}", "chip", $"Voltage #{i}", SensorKind.Voltage, "V", "lhm", null)),
            ]));
    }

    /// <summary>A Ryzen 9 7950X: its power controller says 111 °C now and then. Without the real temperature everything counts.</summary>
    [Fact]
    public void AWrongCpuTemperature_StopsNoRestart_WhileTheRealOneIsThere()
    {
        _wrongCpu = 111;
        _hub.PublishCatalog(new SensorCatalog(1,
            [new HardwareInfo("chip", "NCT6701D", HardwareKind.SuperIo, null, "lhm"), new HardwareInfo("cpu", "AMD Ryzen 9 7950X", HardwareKind.Cpu, null, "lhm")],
            [
                new SensorInfo("pump", "chip", "Pump Fan", SensorKind.Fan, "RPM", "lhm", null),
                new SensorInfo("tctl", "cpu", "Core (Tctl/Tdie)", SensorKind.Temperature, "°C", "lhm", null),
                new SensorInfo("package", "cpu", "Package", SensorKind.Temperature, "°C", "lhm", null),
            ]));
        Hang();
        Assert.Equal((CoolerRestartBlock.None, 41), (State.Block, State.CpuCelsius));
        _cpu = null;
        Run(1);
        Assert.Equal((CoolerRestartBlock.CpuHot, 111), (State.Block, State.CpuCelsius));
        _cpu = 82;
        Run(6); // numbers alone are sent every five seconds
        Assert.Equal((CoolerRestartBlock.CpuHot, 82), (State.Block, State.CpuCelsius));
    }

    [Fact]
    public void ABoardThatRepeatsOldValues_IsNoPumpReading_UntilItHasBeenReadForTenSeconds()
    {
        WholeBoard();
        Hang();
        Assert.Equal((CoolerRestartBlock.None, "Pump Fan"), (State.Block, State.PumpHeader)); // a steady pump, and voltages that move

        _frozen = true;
        Run(6);
        Press();
        Assert.Equal(CoolerRestartBlock.PumpNoReading, State.Block);
        _frozen = false;
        Run(5);
        Press();
        Assert.Equal(CoolerRestartBlock.PumpNotSteady, State.Block);
        Assert.Empty(_usb.Asked);
        Run(10);
        Press();
        WaitUntilAsked(1);
    }

    [Fact]
    public void ABoardThatRepeatsOldValues_DuringARestart_IsAnAlarm()
    {
        WholeBoard();
        Hang();
        Press();
        WaitUntilAsked(1);
        _frozen = true;
        Run(12);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
        Run(5);
        Assert.Equal(CoolerPumpAlarm.NoReading, State.PumpAlarm);
    }

    [Fact]
    public void AnUnusedPumpHeader_NamesTheOneThatTurns()
    {
        WholeBoard();
        _pump = 0;
        Hang();
        Assert.Equal((CoolerRestartBlock.PumpSlow, 0, "Pump Fan", "CPU Fan"), (State.Block, State.PumpRpm, State.PumpHeader, State.PumpElsewhere));

        _pump = 2910;
        Run(1);
        _pump = 0; // now it is a pump that stopped
        Run(6);
        Assert.Equal((CoolerRestartBlock.PumpSlow, null), (State.Block, State.PumpElsewhere));
    }

    [Theory]
    [InlineData(0, CoolerRestartStage.Working)] // the cooler gets its minute now
    [InlineData(5, CoolerRestartStage.WindowsRefused)]
    public void ALateAnswerOfWindows_IsTaken_AndThePumpWatchedForAMinuteMore(int exitCode, CoolerRestartStage stage)
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        Run(150);
        Assert.Equal((CoolerRestartStage.StillNoAnswer, null), (State.Stage, State.LastRun!.ExitCode));
        WindowsAnswers(exitCode);
        Assert.Equal(stage, State.Stage);
        Run(50);
        _pump = 900; // Windows had only just stopped or started the device
        Run(2);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void AnAnswerThatNeverComes_EndsTheWatchAfterTenMinutes()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        Run(670);
        _pump = 900;
        Run(5);
        Assert.Equal(CoolerPumpAlarm.None, State.PumpAlarm);
    }

    [Theory]
    [InlineData(PluginDeviceState.NotAnswering)]
    [InlineData(PluginDeviceState.Missing)]
    public void ACoolerThatFailsAgainAtOnce_IsNoSuccess_AndThePumpStaysWatched(PluginDeviceState state)
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        Cooler(PluginDeviceState.Ok, 0, coolant: 28);
        Run(1);
        Assert.Equal(CoolerRestartStage.AnsweringAgain, State.Stage);
        Cooler(state, 5);
        Run(1);
        Assert.Equal(CoolerRestartStage.StillNoAnswer, State.Stage);
        _pump = 900;
        Run(2);
        Assert.Equal(CoolerPumpAlarm.Slow, State.PumpAlarm);
    }

    [Fact]
    public void ACoolerThatIsUnpluggedAfterTheMinute_EndsTheSuccess()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        Cooler(PluginDeviceState.Ok, 0, coolant: 28);
        Run(65);
        Assert.Equal(CoolerRestartStage.AnsweringAgain, State.Stage);
        Cooler(PluginDeviceState.Missing, 5);
        Run(1);
        Assert.Equal(CoolerRestartStage.None, State.Stage);
    }

    /// <summary>FanControl closed: nobody says any more that the cooler answers. What the pump did is still shown.</summary>
    [Theory]
    [InlineData(false, CoolerRestartStage.None)]
    [InlineData(true, CoolerRestartStage.AnsweringAgain)]
    public void WithoutThePlugin_TheSuccessEnds_ButNotAPumpAlarm(bool isPumpSlow, CoolerRestartStage expected)
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        Cooler(PluginDeviceState.Ok, 0, coolant: 28);
        _pump = isPumpSlow ? 900 : 2910;
        Run(65);
        Assert.Equal(CoolerRestartStage.AnsweringAgain, State.Stage);
        _bridge.Disconnect(1);
        Run(1);
        Assert.Equal((expected, isPumpSlow ? CoolerPumpAlarm.Slow : CoolerPumpAlarm.None), (State.Stage, State.PumpAlarm));
        Assert.Single(_usb.Asked);
    }

    /// <summary>The checks take time (writing the press down does): what changes meanwhile still stops it.</summary>
    [Theory]
    [InlineData(CoolerRestartBlock.PumpSlow)]
    [InlineData(CoolerRestartBlock.CpuHot)]
    [InlineData(CoolerRestartBlock.Answering)]
    [InlineData(CoolerRestartBlock.NotSeenByWindows)]
    [InlineData(CoolerRestartBlock.NotAllowed)]
    [InlineData(CoolerRestartBlock.None)] // too late
    public void WhatChangesWhileAPressIsWrittenDown_StopsIt_AndThePressCounts(CoolerRestartBlock block)
    {
        Hang();
        _usb.OnLookup = () =>
        {
            if (!File.Exists(LogFile))
            {
                return; // the first look
            }

            switch (block)
            {
                case CoolerRestartBlock.PumpSlow: _pump = 1400; break;
                case CoolerRestartBlock.CpuHot: _cpu = 82; break;
                case CoolerRestartBlock.Answering: Cooler(PluginDeviceState.Ok, 0, coolant: 28); break;
                case CoolerRestartBlock.NotSeenByWindows: _usb.Present = [Device + "1"]; break;
                case CoolerRestartBlock.NotAllowed: _mayChange = false; break;
                default: _clock.Advance(CoolerUsbRestarter.PressLimit + TimeSpan.FromSeconds(1)); break;
            }

            _hub.PublishValues(Poll());
        };
        Press();
        _usb.OnLookup = null;
        Assert.True(File.Exists(LogFile));
        Assert.NotEqual(CoolerRestartStage.Working, State.Stage);
        Assert.Contains(_logged.Lines, l => l.Contains($"is not restarted: {(block == CoolerRestartBlock.None ? "TooLate" : block)}", StringComparison.Ordinal));

        (_pump, _cpu, _mayChange, _usb.Present) = (2910, 41, true, [Device]);
        Cooler(PluginDeviceState.NotAnswering, 300);
        Run(15);
        Press();
        Assert.Equal(CoolerRestartBlock.TooSoon, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void ThePumpsLastReadings_StillCount()
    {
        Hang();
        Press();
        WaitUntilAsked(1);
        WindowsAnswers(0);
        _logged.OnLine = line =>
        {
            if (line.Contains(nameof(CoolerRestartStage.StillNoAnswer), StringComparison.Ordinal))
            {
                // Two polls between the last look at the pump and the end of its watch, which come in the same second.
                _pump = 900;
                _hub.PublishValues(Poll());
                _hub.PublishValues(Poll());
            }
        };
        Run(60);
        Assert.Equal((CoolerRestartStage.StillNoAnswer, CoolerPumpAlarm.Slow, 900), (State.Stage, State.PumpAlarm, State.LastRun!.PumpLowestRpm));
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
        Assert.False(new CoolerRestartLog(null).TryAdd());
        Hang();
        Directory.CreateDirectory(Path.Combine(_folder, CoolerRestartLog.FileName)); // a folder where the file should go
        Press();
        Assert.Equal(CoolerRestartBlock.CannotRecord, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void TheCommand_IsWindowsOwn_ForOneCoolerOnly()
    {
        var command = WindowsCoolerUsb.Command(Device);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), command.FileName);
        Assert.Equal(["/restart-device", Device], command.ArgumentList);
        Assert.False(command.UseShellExecute);
        Assert.Throws<ArgumentException>(() => WindowsCoolerUsb.Command(@"USB\VID_0416&PID_8041\1"));
        Assert.Throws<ArgumentException>(() => WindowsCoolerUsb.Command(Device + "*"));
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

        public Action? OnLookup { get; set; }

        public List<string> Asked { get; } = [];

        public volatile TaskCompletionSource<int>? Pending;

        public IReadOnlyList<string> FindCoolers()
        {
            Lookups++;
            OnLookup?.Invoke();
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

        public Action<string>? OnLine { get; set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add(formatter(state, exception));
            }

            OnLine?.Invoke(formatter(state, exception));
        }
    }

    private sealed class Clock : TimeProvider
    {
        private static readonly DateTimeOffset Start = new(2026, 12, 23, 3, 14, 0, TimeSpan.Zero);
        private long _ticks = TimeSpan.FromHours(3).Ticks; // the PC has been on for a while
        private long _offset = -TimeSpan.FromHours(3).Ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public override DateTimeOffset GetUtcNow() => Start + TimeSpan.FromTicks(GetTimestamp() + Interlocked.Read(ref _offset));

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);

        /// <summary>Somebody, or Windows, sets the clock.</summary>
        public void Set(TimeSpan by) => Interlocked.Add(ref _offset, by.Ticks);

        /// <summary>The PC was off for a while and has been on for <paramref name="on"/>.</summary>
        public void RestartPc(TimeSpan off, TimeSpan on)
        {
            var wall = GetUtcNow() + off + on;
            Interlocked.Exchange(ref _ticks, on.Ticks);
            Interlocked.Exchange(ref _offset, (wall - Start).Ticks - on.Ticks);
        }
    }
}
