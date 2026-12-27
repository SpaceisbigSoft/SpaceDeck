using LibreHardwareMonitor.Hardware;
using SpaceDeck.Core.Model;
using SpaceDeck.Sources.Lhm;
using SpaceDeck.Sources.Lhm.SystemChecks;

namespace SpaceDeck.Collector.Tests;

/// <summary>What a source passes on of made-up devices that behave as LibreHardwareMonitor's do.</summary>
public class LhmSourceReadingTests
{
    private static readonly LhmOptions CpuOnly = new() { Gpu = false, Motherboard = false, Memory = false, Psu = false, Battery = false };

    private readonly Clock _time = new();
    private PawnIoInfo _pawnIo = new(PawnIoState.Running, "PawnIO", null, new Version(2, 2));

    private LhmSource Open(params IHardware[] devices)
    {
        var source = new LhmSource(CpuOnly)
        {
            OpenComputer = static _ => { },
            HardwareOf = _ => devices,
            DetectPawnIo = () => _pawnIo,
            IsElevated = static () => true,
            Time = _time,
        };
        source.Open();
        return source;
    }

    private static Dictionary<string, float?> Read(LhmSource source)
    {
        source.Update();
        source.TryRefreshCatalog();
        var readings = new SensorReading[source.Catalog.Sensors.Count];
        source.Read(readings);
        return source.Catalog.Sensors.Zip(readings).ToDictionary(x => $"{x.First.Kind} {x.First.Name}", x => x.Second.Value);
    }

    /// <summary>A processor with these sensors; <paramref name="values"/> are written at every read.</summary>
    private static FakeHardware Cpu(string maker, params (SensorType Type, string Name, Func<float> Value)[] values)
    {
        var sensors = values.Select((v, i) => new FakeSensor(v.Type, v.Name, i, maker, "0")).ToArray();
        return new FakeHardware("Processor", maker, "0")
        {
            HardwareType = HardwareType.Cpu,
            Sensors = sensors,
            OnUpdate = () =>
            {
                for (var i = 0; i < sensors.Length; i++)
                {
                    sensors[i].Write(values[i].Value());
                }
            },
        };
    }

    [Theory]
    [InlineData("Core (Tctl/Tdie)", null, 0f)] // nearly every Ryzen
    [InlineData("Core (Tctl)", "Core (Tdie)", -10f)] // 2700X
    public void AnAmdProcessorTheDriverDoesntRead_IsBlank_ButItsLoad_AndADriverThatStartsLaterIsUsed(string tctl, string? tdie, float offset)
    {
        _pawnIo = new PawnIoInfo(PawnIoState.Stopped, "PawnIO", "stopped", new Version(2, 2));
        var temperature = 0f;
        var cpu = Cpu("amdcpu",
        [
            (SensorType.Temperature, tctl, () => temperature),
            .. tdie is null ? [] : new (SensorType, string, Func<float>)[] { (SensorType.Temperature, tdie, () => temperature + offset) },
            (SensorType.Power, "Package", () => temperature == 0 ? 0 : 88),
            (SensorType.Voltage, "Core #1 VID", () => temperature == 0 ? 1.55f : 1.1f),
            (SensorType.Clock, "Cores (Average)", () => temperature == 0 ? 0 : 4500),
            (SensorType.Load, "CPU Total", () => 20),
        ]);
        using var source = Open(cpu);

        var read = Read(source);
        Assert.Equal(20f, read["Load CPU Total"]);
        Assert.All(read.Where(r => r.Key != "Load CPU Total"), r => Assert.Null(r.Value));

        _time.Advance(HardwareGaps.SettledAfter);
        source.Update();
        Assert.Contains("the PawnIO driver is installed but isn't running", source.StatusMessage, StringComparison.Ordinal);
        Assert.False(source.WantsReopen);

        _pawnIo = _pawnIo with { State = PawnIoState.Running };
        _time.Advance(LhmSource.PawnIoRecheck);
        source.Update();
        Assert.True(source.WantsReopen);

        temperature = 55; // what the reopened hardware reads
        read = Read(source);
        Assert.Equal(55f, read[$"Temperature {tctl}"]);
        Assert.Equal(88f, read["Power Package"]);
        Assert.DoesNotContain(read, r => r.Value is null);
    }

    [Fact]
    public void AnIntelProcessor_IsPassedOnUnchanged_WhateverItReads()
    {
        var cpu = Cpu("intelcpu",
            (SensorType.Temperature, "CPU Package", () => 0),
            (SensorType.Temperature, "Core Max", () => 100),
            (SensorType.Temperature, "P-Core #1 Distance to TjMax", () => 0),
            (SensorType.Voltage, "CPU Core", () => 1.55f),
            (SensorType.Voltage, "P-Core #1", () => 0),
            (SensorType.Power, "CPU Package", () => 0),
            (SensorType.Clock, "P-Core #1", () => 6000),
            (SensorType.Load, "CPU Total", () => 100));
        using var source = Open(cpu);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(new float?[] { 1.55f, 0, 0, 6000, 0, 100, 0, 100 }, Read(source).Values); // in the list's order
        }
    }

    [Fact]
    public void AnSvi2Voltage_IsListedFromItsFirstRealReading_AndStaysThen()
    {
        float core = 1.55f;
        var cpu = Cpu("amdcpu",
            (SensorType.Temperature, "Core (Tctl/Tdie)", () => 50),
            (SensorType.Voltage, "Core (SVI2 TFN)", () => core),
            (SensorType.Voltage, "SoC (SVI2 TFN)", () => 1.55f),
            (SensorType.Voltage, "Core #1 VID", () => 1.1f));
        using var source = Open(cpu);
        Assert.Equal(["Voltage Core #1 VID", "Temperature Core (Tctl/Tdie)"], Read(source).Keys);
        Assert.Equal(1, source.Catalog.Version);

        core = 1.2f;
        Assert.Equal(1.2f, Read(source)["Voltage Core (SVI2 TFN)"]);
        core = 1.55f;
        cpu.Add(new FakeSensor(SensorType.Current, "TDC", 0, "amdcpu", "0")); // the list is made anew
        var read = Read(source);
        Assert.Equal(1.55f, read["Voltage Core (SVI2 TFN)"]);
        Assert.DoesNotContain("Voltage SoC (SVI2 TFN)", read.Keys);
        var version = source.Catalog.Version;
        Read(source);
        Assert.Equal(version, source.Catalog.Version);
    }

    [Fact]
    public void AProcessorWithMoreThan64Threads_ListsEachLoadIdOnce_AndHistoryAnswersMatch()
    {
        // As GenericCpu does it with 64 cores: 128 loads, numbered 0 to 63 twice, and only the second ones are written.
        var sensors = new List<FakeSensor>();
        for (var core = 1; core <= 64; core++)
        {
            sensors.Add(new FakeSensor(SensorType.Clock, $"Core #{core}", core, "amdcpu", "0"));
        }

        for (var load = 0; load < 128; load++)
        {
            sensors.Add(new FakeSensor(SensorType.Load, $"CPU Core #{load + 1}", (load % 64) + 2, "amdcpu", "0"));
        }

        var cpu = new FakeHardware("AMD Ryzen Threadripper 7980X", "amdcpu", "0") { HardwareType = HardwareType.Cpu, Sensors = [.. sensors] };
        cpu.OnUpdate = () =>
        {
            for (var i = 0; i < 64; i++)
            {
                sensors[128 + i].Write(i);
            }
        };
        using var source = Open(cpu);

        source.Update();
        var readings = new SensorReading[source.Catalog.Sensors.Count];
        source.Read(readings);
        var loads = source.Catalog.Sensors.Zip(readings).Where(x => x.First.Kind == SensorKind.Load).ToList();
        Assert.Equal(64, loads.Count);
        Assert.Equal(Enumerable.Range(0, 64).Select(i => (float?)i), loads.Select(l => l.Second.Value));
        Assert.Equal(("CPU Core #33 Thread #1", "CPU Core #64 Thread #2"), (loads[0].First.Name, loads[^1].First.Name));

        // The app matches the answer to its request by place.
        var hub = new SpaceDeck.Collector.Polling.SensorHub(10, 1000);
        var ids = source.Catalog.Sensors.Select(s => s.Id).ToArray();
        hub.History.SetSensors(ids);
        hub.History.Append(1000, readings.Select(r => r.Value).ToArray());
        var answer = SpaceDeck.Collector.Storage.HistoryQuery.Answer(hub, new SpaceDeck.Core.Protocol.HistoryRequest(1, ids[..], 60), 1000);
        Assert.Equal(readings.Select(r => r.Value), answer.Values.Select(v => v[0]));
    }

    private sealed class Clock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public override DateTimeOffset GetUtcNow() => new(_ticks, TimeSpan.Zero);

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }
}
