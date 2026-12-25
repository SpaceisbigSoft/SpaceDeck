using LibreHardwareMonitor.Hardware;
using SpaceDeck.Sources.Lhm;

namespace SpaceDeck.Collector.Tests;

/// <summary>Reading LibreHardwareMonitor's devices one by one: a failing one must not freeze the others.</summary>
public class DeviceUpdaterTests
{
    private readonly DeviceUpdater _updater = new();

    [Fact]
    public void AFailingDevice_DoesntStopTheOthers_AndWorksAgainLater()
    {
        var first = new FakeHardware("Drive", "ssd", "0") { Failure = new InvalidOperationException("gone.") };
        var chip = new FakeHardware("Nuvoton", "lpc", "0");
        var board = new FakeHardware("Board", "motherboard", "0") { SubHardware = [chip], Failure = new IOException("busy.") };
        var last = new FakeHardware("CPU", "cpu", "0");

        for (var i = 0; i < DeviceUpdater.FailuresShown - 1; i++)
        {
            _updater.Update([first, board, last]);
        }

        Assert.Equal((2, 2), (chip.Updates, last.Updates));
        Assert.True(_updater.HasFailed(first));
        Assert.True(_updater.HasFailed(board));
        Assert.False(_updater.HasFailed(chip));
        Assert.False(_updater.HasFailed(last));
        Assert.Null(_updater.Problem); // not worth a banner yet

        var notice = _updater.TakeNotice();
        Assert.Contains("Drive (/ssd/0) couldn't be read: InvalidOperationException: gone.", notice, StringComparison.Ordinal);
        Assert.Contains("Board (/motherboard/0)", notice, StringComparison.Ordinal);

        _updater.Update([first, board, last]);
        Assert.Equal("Drive, Board can't be read right now, so their sensors show no value. Other devices are read normally.", _updater.Problem);
        Assert.Null(_updater.TakeNotice()); // once per device

        first.Failure = null;
        _updater.Update([first, board, last]);
        Assert.False(_updater.HasFailed(first));
        Assert.Equal("Board can't be read right now, so its sensors show no value. Other devices are read normally.", _updater.Problem);

        _updater.Keep(new HashSet<IHardware> { first, last }); // the board is gone
        Assert.Null(_updater.Problem);
    }

    [Fact]
    public void WhenReadingFailsAsAWhole_EveryDeviceIsBlankUntilItWorksAgain()
    {
        var first = new FakeHardware("CPU", "cpu", "0");
        var last = new FakeHardware("Drive", "ssd", "0");
        IEnumerable<IHardware> Breaking()
        {
            yield return first;
            throw new InvalidOperationException("list changed.");
        }

        _updater.Update([first, last]);
        Assert.False(_updater.HasFailed(last));

        Assert.Throws<InvalidOperationException>(() => _updater.Update(Breaking()));
        Assert.True(_updater.HasFailed(first));
        Assert.True(_updater.HasFailed(last));

        _updater.Update([first, last]);
        Assert.False(_updater.HasFailed(first) || _updater.HasFailed(last));

        _updater.FailAll(); // it failed before the devices' turn
        Assert.True(_updater.HasFailed(first) && _updater.HasFailed(last));
    }

    [Fact]
    public void SlowDevices_AreNamed()
    {
        var slow = new FakeHardware("DIMM #1", "memory", "dimm", "1") { Delay = DeviceUpdater.SlowDevice + TimeSpan.FromMilliseconds(50) };
        slow.OnUpdate = () => Assert.Equal("DIMM #1", _updater.CurrentDevice);

        _updater.Update([slow, new FakeHardware("CPU", "cpu", "0")]);
        Assert.Matches("^DIMM #1 [0-9]+$", _updater.SlowDevices);
        Assert.Null(_updater.CurrentDevice);

        slow.Delay = TimeSpan.Zero;
        _updater.Update([slow]);
        Assert.Null(_updater.SlowDevices);
    }

    [Fact]
    public void MemoryModules_CanBeLeftOut_TheMemoryLoadNot()
    {
        var module = new FakeHardware("DIMM #1", "memory", "dimm", "1");
        var total = new FakeHardware("Total Memory", "ram");

        _updater.Update([module, total], LhmSource.IsMemoryModule);

        Assert.Equal((0, 1), (module.Updates, total.Updates));
    }

    [Fact]
    public void ABusyChip_IsNotRead_AndBlankUntilItsLockIsFree()
    {
        // LHM would skip the read by itself and leave its old values: a pump speed from seconds ago that looks new.
        var isa = new FakeLock { Free = false };
        var updater = new DeviceUpdater(type => type == HardwareType.SuperIO ? isa : null);
        var chip = new FakeHardware("Nuvoton", "lpc", "0") { HardwareType = HardwareType.SuperIO };
        var second = new FakeHardware("Nuvoton 2", "lpc", "1") { HardwareType = HardwareType.SuperIO };
        var cpu = new FakeHardware("CPU", "cpu", "0") { HardwareType = HardwareType.Cpu };

        updater.Update([chip, second, cpu]);

        Assert.Equal((0, 0, 1), (chip.Updates, second.Updates, cpu.Updates));
        Assert.True(updater.HasFailed(chip) && updater.HasFailed(second));
        Assert.False(updater.HasFailed(cpu));
        Assert.Equal([DeviceUpdater.ChipWait, TimeSpan.Zero], isa.Waits); // both chips together wait once
        Assert.Contains("this reading is blank", updater.TakeNotice(), StringComparison.Ordinal);
        Assert.Null(updater.TakeNotice());

        isa.Free = true;
        chip.OnUpdate = () => Assert.Equal(1, isa.Held); // LHM reads while we hold it
        updater.Update([chip, second, cpu]);
        Assert.False(updater.HasFailed(chip) || updater.HasFailed(second));
        Assert.Equal((1, 0), (chip.Updates, isa.Held));
        Assert.Equal(DeviceUpdater.ChipWait, isa.Waits[^1]);
    }

    [Fact]
    public void AChipKeptBusy_IsToldOnlyAfterManyMisses()
    {
        var isa = new FakeLock { Free = false };
        var updater = new DeviceUpdater(_ => isa);
        var chip = new FakeHardware("Nuvoton", "lpc", "0") { HardwareType = HardwareType.SuperIO };
        for (var i = 0; i < DeviceUpdater.BusyShown - 1; i++)
        {
            updater.Update([chip]);
        }

        Assert.Null(updater.Problem);
        updater.Update([chip]);
        Assert.Equal("Another program (such as FanControl) keeps Nuvoton busy, so its sensors show no value. Other devices are read normally.", updater.Problem);

        updater.Keep(new HashSet<IHardware>());
        Assert.Null(updater.Problem);
    }

    [Fact]
    public void TwoChipsBehindOneLock_CountAsOneRead_AndAnotherLockByItself()
    {
        var time = new ManualTimeProvider();
        var isa = new FakeLock { Free = false };
        var ec = new FakeLock();
        var updater = new DeviceUpdater(type => type == HardwareType.SuperIO ? isa : ec, time);
        IHardware[] devices =
        [
            new FakeHardware("Nuvoton", "lpc", "0") { HardwareType = HardwareType.SuperIO },
            new FakeHardware("EC", "lpc", "ec") { HardwareType = HardwareType.EmbeddedController },
            new FakeHardware("Nuvoton 2", "lpc", "1") { HardwareType = HardwareType.SuperIO },
        ];

        updater.Update(devices);
        updater.Update(devices);
        updater.TakeNotice(); // the first miss
        time.Advance(ChipWaitLog.Every);

        var line = updater.TakeNotice();
        Assert.Contains("The motherboard chip, 2 reads in the last hour", line, StringComparison.Ordinal);
        Assert.Contains("2 gave up and are blank (most in a row: 2)", line, StringComparison.Ordinal);
    }

    [Fact]
    public void AChipWhoseReadThrows_GivesEverythingBack()
    {
        var isa = new FakeLock();
        var updater = new DeviceUpdater(_ => isa);
        var chip = new FakeHardware("Nuvoton", "lpc", "0")
        {
            HardwareType = HardwareType.SuperIO,
            OnUpdate = () => isa.Held++, // LHM's own hold, which it doesn't give back when it throws
            Failure = new IOException("bus error."),
        };

        updater.Update([chip]);

        Assert.True(updater.HasFailed(chip));
        Assert.Equal(0, isa.Held);
    }

    private sealed class FakeLock : IChipLock
    {
        public bool Free { get; set; } = true;

        public int Held { get; set; }

        public List<TimeSpan> Waits { get; } = [];

        public bool TryEnter(TimeSpan wait)
        {
            Waits.Add(wait);
            Held += Free ? 1 : 0;
            return Free;
        }

        public void Exit() => Held--;

        public void ExitAll() => Held = 0;

        public void Dispose()
        {
        }
    }

    private sealed class FakeHardware(string name, params string[] identifier) : IHardware
    {
        public int Updates { get; private set; }

        public Exception? Failure { get; set; }

        public TimeSpan Delay { get; set; }

        public Action? OnUpdate { get; set; }

        public HardwareType HardwareType { get; init; } = HardwareType.Memory;

        public Identifier Identifier { get; } = new(identifier);

        public string Name { get; set; } = name;

        public IHardware Parent => null!;

        public ISensor[] Sensors => [];

        public IHardware[] SubHardware { get; init; } = [];

        public IDictionary<string, string> Properties => new Dictionary<string, string>();

        public event SensorEventHandler SensorAdded { add { } remove { } }

        public event SensorEventHandler SensorRemoved { add { } remove { } }

        public string GetReport() => "";

        public void Update()
        {
            Updates++;
            OnUpdate?.Invoke();
            if (Delay > TimeSpan.Zero)
            {
                Thread.Sleep(Delay);
            }

            if (Failure is not null)
            {
                throw Failure;
            }
        }

        public void Accept(IVisitor visitor)
        {
        }

        public void Traverse(IVisitor visitor)
        {
        }
    }
}
