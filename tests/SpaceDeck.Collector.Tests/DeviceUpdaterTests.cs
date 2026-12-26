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

    [Fact]
    public void AnAmdCpuWhoseTemperaturesWerentWritten_IsBlank_AndItsLockIsFreeWhileItIsRead()
    {
        var pci = new FakeLock();
        var updater = new DeviceUpdater(type => type == HardwareType.Cpu ? pci : null);
        var tctl = new FakeSensor(SensorType.Temperature, "Core (Tctl/Tdie)");
        var ccd = new FakeSensor(SensorType.Temperature, "CCD1 (Tdie)");
        var load = new FakeSensor(SensorType.Load, "CPU Total");
        var cpu = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [tctl, ccd, load] };
        var written = true;
        cpu.OnUpdate = () =>
        {
            Assert.Equal(0, pci.Held); // FanControl waits only 10 ms for it
            if (written)
            {
                tctl.Write(60);
            }
        };

        updater.Update([cpu]);
        updater.Update([cpu]); // the same value again is a reading too
        Assert.False(updater.HasFailed(cpu));

        written = false; // another program had the bus: LHM kept the old ones
        for (var i = 0; i < DeviceUpdater.BusyShown; i++)
        {
            Assert.Null(updater.Problem);
            updater.Update([cpu]);
            Assert.True(updater.IsBlank(cpu, tctl) && updater.IsBlank(cpu, ccd));
            Assert.False(updater.HasFailed(cpu) || updater.IsBlank(cpu, load)); // Windows' own, and new
        }

        Assert.StartsWith("Another program (such as FanControl) keeps Ryzen busy, so its temperature and total power show no value.", updater.Problem, StringComparison.Ordinal);

        written = true;
        updater.Update([cpu]);
        Assert.False(updater.HasFailed(cpu));
        Assert.Null(updater.Problem);

        var reads = cpu.Updates;
        pci.Free = false;
        updater.Update([cpu]);
        Assert.Equal(reads, cpu.Updates);
        Assert.True(updater.HasFailed(cpu));
        Assert.Contains("held the processor's sensors for over", updater.TakeNotice(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Package")] // 7950X
    [InlineData("SoC")] // 3600, 5950X
    public void AnAmdCpusOldTemperature_IsSeen_AlsoWhenThePowerControllersIsNew(string table)
    {
        var tctl = new FakeSensor(SensorType.Temperature, "Core (Tctl/Tdie)");
        var other = new FakeSensor(SensorType.Temperature, table);
        var watts = new FakeSensor(SensorType.Power, "Package");
        var volts = new FakeSensor(SensorType.Voltage, "Core (SVI2 TFN)");
        var cpu = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [tctl, other, watts, volts] };
        cpu.OnUpdate = () =>
        {
            tctl.Write(60);
            other.Write(50);
            watts.Write(88);
            volts.Write(1.2f);
        };
        _updater.Update([cpu]);
        Assert.False(_updater.IsBlank(cpu, tctl) || _updater.IsBlank(cpu, watts) || _updater.IsBlank(cpu, volts));

        cpu.OnUpdate = () =>
        {
            other.Write(51);
            volts.Write(1.55f); // the register LHM didn't read
        };
        _updater.Update([cpu]);
        Assert.True(_updater.IsBlank(cpu, tctl) && _updater.IsBlank(cpu, watts) && _updater.IsBlank(cpu, volts));
        Assert.False(_updater.IsBlank(cpu, other));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutTheLock_OnlyWhatWasWrittenNowIsNew(bool isEveryCoreRead)
    {
        FakeSensor tctl = new(SensorType.Temperature, "Core (Tctl/Tdie)"), load = new(SensorType.Load, "CPU Total");
        FakeSensor[] table = [new(SensorType.Temperature, "SoC"), new(SensorType.Power, "SOC Power"), new(SensorType.Current, "TDC"), new(SensorType.Clock, "Fabric")];
        FakeSensor[] always = [new(SensorType.Voltage, "Core #1 VID"), new(SensorType.Clock, "Bus Speed")];
        FakeSensor[] core1 = [new(SensorType.Clock, "Core #1"), new(SensorType.Factor, "Core #1")];
        FakeSensor core2 = new(SensorType.Clock, "Core #2");
        FakeSensor[] derived = [new(SensorType.Clock, "Core #1 (Effective)"), new(SensorType.Clock, "Cores (Average)"), new(SensorType.Clock, "Cores (Average Effective)")];
        FakeSensor[] all = [tctl, load, .. table, .. always, .. core1, core2, .. derived];
        var cpu = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = all, OnUpdate = () => Array.ForEach(all, s => s.Write(50)) };
        _updater.Update([cpu]);
        Assert.All(all, s => Assert.False(_updater.IsBlank(cpu, s)));

        cpu.OnUpdate = () => Array.ForEach([.. always, .. isEveryCoreRead ? core1 : [], core2, .. derived], s => s.Write(50)); // no Tctl, no table
        _updater.Update([cpu]);

        FakeSensor[] shown = [load, .. always, .. isEveryCoreRead ? [.. core1, core2, .. derived] : Array.Empty<FakeSensor>()];
        Assert.Equal(shown.ToHashSet(), all.Where(s => !_updater.IsBlank(cpu, s)).ToHashSet());
    }

    [Fact]
    public void AnAmdCpusTemperatureThatAloneReadsZero_BlanksOnlyWhatIsReadWithIt()
    {
        var tctl = new FakeSensor(SensorType.Temperature, "Core (Tctl/Tdie)");
        var ccd = new FakeSensor(SensorType.Temperature, "CCD1 (Tdie)");
        FakeSensor[] others =
        [
            new(SensorType.Voltage, "Core #1 VID"), new(SensorType.Clock, "Core #1"), new(SensorType.Factor, "Core #1"),
            new(SensorType.Power, "Package"), new(SensorType.Power, "Core #1 (SMU)"), new(SensorType.Load, "CPU Total"),
        ];
        var cpu = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [tctl, ccd, .. others], OnUpdate = () => tctl.Write(0) };
        ccd.Write(60);
        foreach (var other in others)
        {
            other.Write(1.1f);
        }

        _updater.Update([cpu]);

        Assert.True(_updater.IsBlank(cpu, tctl) && _updater.IsBlank(cpu, ccd));
        Assert.All(others, s => Assert.False(_updater.IsBlank(cpu, s)));
    }

    [Fact]
    public void AChipletThatIsntRead_IsBlank_AndNotInTheHighest()
    {
        var names = new[] { "Core (Tctl/Tdie)", "CCD1 (Tdie)", "CCD2 (Tdie)", "CCDs Max (Tdie)", "CCDs Average (Tdie)" };
        var sensors = names.Select(n => new FakeSensor(SensorType.Temperature, n)).ToArray();
        var cpu = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = sensors };
        float?[] Read(params float?[] written) // null: LHM doesn't write it
        {
            cpu.OnUpdate = () =>
            {
                for (var i = 0; i < written.Length; i++)
                {
                    if (written[i] is { } v)
                    {
                        sensors[i].Write(v);
                    }
                }
            };
            _updater.Update([cpu]);
            return [.. sensors.Select(s => _updater.ValueOf(cpu, s))];
        }

        Assert.Equal([97, 96, 80, 96, 88], Read(97, 96, 80, 96, 88));
        Assert.Equal([56, null, 55, 55, 55], Read(56, null, 55, 96, 75.5f)); // LHM still counts the 96
        Assert.Equal([56, null, null, null, null], Read(56, null, null, 96, 75.5f));
        Assert.Equal([57, 50, 54, 54, 52], Read(57, 50, 54, 54, 52));
    }

    [Fact]
    public void AnAmdCpusVoltage_IsBlank_WhenTheVeryFirstReadMissedTheLock()
    {
        var volts = new FakeSensor(SensorType.Voltage, "SoC (SVI2 TFN)");
        var load = new FakeSensor(SensorType.Load, "CPU Total");
        var cpu = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [volts, load], OnUpdate = () => volts.Write(1.55f) };

        _updater.Update([cpu]);

        Assert.True(_updater.IsBlank(cpu, volts));
        Assert.False(_updater.IsBlank(cpu, load));
    }

    [Fact]
    public void AnAmdCpusVoltage_ThatWasNeverAnythingBut1550_IsNoReading()
    {
        var tctl = new FakeSensor(SensorType.Temperature, "Core (Tctl/Tdie)");
        var core = new FakeSensor(SensorType.Voltage, "Core (SVI2 TFN)");
        var soc = new FakeSensor(SensorType.Voltage, "SoC (SVI2 TFN)");
        var vid = new FakeSensor(SensorType.Voltage, "Core #1 VID");
        var cpu = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [tctl, core, soc, vid] };
        void Update(float volts)
        {
            cpu.OnUpdate = () =>
            {
                tctl.Write(60);
                core.Write(volts);
                soc.Write((float)1.550); // as LHM works it out from a register that holds 0
                vid.Write(1.55f);
            };
            _updater.Update([cpu]);
        }

        Update(1.55f);
        Assert.True(_updater.IsBlank(cpu, core) && _updater.IsBlank(cpu, soc));
        Update(1.1f);
        Assert.False(_updater.IsBlank(cpu, core));
        Update(1.55f); // the register works, so this is a voltage
        Assert.False(_updater.IsBlank(cpu, core));
        Assert.True(_updater.IsBlank(cpu, soc));
        Assert.False(_updater.IsBlank(cpu, vid) || _updater.IsBlank(cpu, tctl));
    }

    [Fact]
    public void AnAmdCpuWithoutTemperatures_AndAnIntelOne_AreNeverTakenForOld()
    {
        var amd = new FakeHardware("Ryzen", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [new FakeSensor(SensorType.Load)] };
        var old = new FakeSensor(SensorType.Temperature);
        old.Write(50);
        var intel = new FakeHardware("Core", "intelcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [old] };

        _updater.Update([amd, intel]);

        Assert.False(_updater.HasFailed(amd) || _updater.HasFailed(intel));
        Assert.Equal(50, old.Min);
    }

    /// <summary>What <see cref="DeviceUpdater"/> relies on to tell an old temperature from a new one, in LibreHardwareMonitor's own class.</summary>
    [Fact]
    public void LhmSetsTheMinimumAgain_WheneverItWritesASensor()
    {
        var lhm = typeof(Computer).Assembly;
        var hardware = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(lhm.GetType("LibreHardwareMonitor.Hardware.Cpu.GenericCpu", throwOnError: true)!);
        var settings = lhm.GetTypes().First(t => t.Name == "Settings" && typeof(ISettings).IsAssignableFrom(t));
        var type = lhm.GetType("LibreHardwareMonitor.Hardware.Sensor", throwOnError: true)!;
        hardware.GetType().BaseType!.GetField("_identifier", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(hardware, new Identifier("amdcpu", "0"));
        var constructor = type.GetConstructors().Single(c => c.GetParameters().Length == 5);
        var sensor = (ISensor)constructor.Invoke(["Core (Tctl/Tdie)", 0, SensorType.Temperature, hardware, Activator.CreateInstance(settings, nonPublic: true)]);
        void Write(float value) => type.GetProperty(nameof(ISensor.Value))!.SetValue(sensor, value);

        Write(60);
        sensor.ResetMin();
        Assert.Equal((60f, null), (sensor.Value, sensor.Min));
        Write(60);
        Assert.Equal(60f, sensor.Min);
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
}
