using Microsoft.Extensions.Logging.Abstractions;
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
    private readonly SensorHub _hub = new(60, 1000);
    private readonly PluginBridgeSource _bridge;
    private CoolerUsbRestarter _restarter;
    private long _sequence;
    private float? _pump = 2910;
    private float? _cpu = 41;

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

    private CoolerUsbRestarter Create() =>
        new(_hub, _bridge, _usb, new CoolerRestartLog(_folder), NullLogger<CoolerUsbRestarter>.Instance, _clock);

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

        _hub.RequestCoolerUsbRestart();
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
        _hub.RequestCoolerUsbRestart();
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
            _hub.RequestCoolerUsbRestart();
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
        _hub.RequestCoolerUsbRestart();
        Assert.Equal(CoolerRestartBlock.PumpNoReading, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void AnUnplugAfterALookup_IsNoticedAtThePress()
    {
        Hang();
        _usb.Present = []; // the list was read a moment ago
        _hub.RequestCoolerUsbRestart();
        Assert.Equal(CoolerRestartBlock.NotSeenByWindows, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void ASecondPress_WhileOneRuns_DoesNothing_AlsoWhenWindowsHangs()
    {
        Hang();
        _hub.RequestCoolerUsbRestart();
        _hub.RequestCoolerUsbRestart();
        WaitUntilAsked(1);
        Run(95);
        Assert.Equal(CoolerRestartStage.StillNoAnswer, State.Stage); // no longer waited for, and never stopped half-way

        Cooler(PluginDeviceState.NotAnswering, 2000);
        Run(660);
        Cooler(PluginDeviceState.NotAnswering, 2000);
        Run(1);
        _hub.RequestCoolerUsbRestart();
        Assert.Equal(CoolerRestartBlock.Running, State.Block);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void WhenWindowsRefuses_TwoMoreTries_ThenItSaysSo()
    {
        Hang();
        _hub.RequestCoolerUsbRestart();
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
        _hub.RequestCoolerUsbRestart();
        WaitUntilAsked(1);
        WindowsAnswers(3010);
        _pump = 1400;
        Run(30);
        Assert.Single(_usb.Asked);
        Assert.Equal(CoolerRestartStage.WindowsRefused, State.Stage);
    }

    [Fact]
    public void APumpThatDrops_IsAnAlarm_ThatStays()
    {
        Hang();
        _hub.RequestCoolerUsbRestart();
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
        _hub.RequestCoolerUsbRestart();
        WaitUntilAsked(1);
        WindowsAnswers(0);

        _restarter.Dispose();
        _restarter = Create();
        _hub.PublishCatalog(_hub.Snapshot().Catalog with { });
        Hang();
        _hub.RequestCoolerUsbRestart();
        Assert.Equal(CoolerRestartBlock.TooSoon, State.Block);
        Assert.Single(_usb.Asked);
    }

    [Fact]
    public void ARestartThatCantBeWrittenDown_DoesntHappen()
    {
        Assert.False(new CoolerRestartLog(null).TryAdd(1));
        Hang();
        Directory.CreateDirectory(Path.Combine(_folder, CoolerRestartLog.FileName)); // a folder where the file should go
        _hub.RequestCoolerUsbRestart();
        Assert.Equal(CoolerRestartBlock.CannotRecord, State.Block);
        Assert.Empty(_usb.Asked);
    }

    [Fact]
    public void AFailingLookup_RestartsNothing()
    {
        Hang();
        _usb.Fails = true;
        _hub.RequestCoolerUsbRestart();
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
