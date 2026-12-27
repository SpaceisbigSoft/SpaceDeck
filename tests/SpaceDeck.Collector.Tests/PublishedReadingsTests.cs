using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>What the poll loop publishes of a source's readings: values, lowest and highest.</summary>
public sealed class PublishedReadingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-published").FullName;
    private readonly SensorHub _hub = new(1000, 250);
    private readonly ConcurrentQueue<ValuesMessage> _published = new();

    public PublishedReadingsTests() => _hub.ValuesPublished += _published.Enqueue;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Polls until <paramref name="polls"/> frames came after each of the steps, which run between polls.</summary>
    private async Task<ValuesMessage> Poll(Source source, int polls = 4, params Action[] steps)
    {
        using var service = new PollingService(_hub, new Factory(source), Options.Create(new CollectorOptions { PollIntervalMs = 250 }),
            NullLogger<PollingService>.Instance, Path.Combine(_dir, "collector.json"), sleepClock: () => TimeSpan.Zero);
        await service.StartAsync(CancellationToken.None);
        foreach (var step in (Action[])[() => { }, .. steps])
        {
            step();
            _published.Clear();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (_published.Count < polls)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        await service.StopAsync(CancellationToken.None);
        return _published.Last();
    }

    private static Source Of(params (HardwareKind Kind, string Device, SensorKind Sensor, string Name, float Value)[] readings) => new(readings);

    [Fact]
    public async Task ACardWithAnothersNumber_StartsWithItsOwnLowestAndHighest()
    {
        var source = Of(
            (HardwareKind.Gpu, "AMD Radeon RX 7900 XTX", SensorKind.Temperature, "GPU Core", 78),
            (HardwareKind.Cpu, "AMD Ryzen 9 7950X", SensorKind.Temperature, "Core (Tctl/Tdie)", 60));

        var last = await Poll(source, 4, () => source.Change(("AMD Radeon(TM) Graphics", 41), ("AMD Ryzen 9 7950X", 65)));

        Assert.Equal(new float?[] { 41, 65 }, last.Values);
        Assert.Equal(new float?[] { 41, 60 }, last.Min);
        Assert.Equal(new float?[] { 41, 65 }, last.Max);
    }

    [Fact]
    public async Task ImpossibleTemperaturesAndWatts_OfProcessorAndCard_AreNoReading_AndNoLowestOrHighest()
    {
        var source = Of(
            (HardwareKind.Cpu, "AMD Ryzen 9 7950X", SensorKind.Temperature, "CCD2 (Tdie)", -305),
            (HardwareKind.Cpu, "AMD Ryzen 9 7950X", SensorKind.Power, "Package", 65000),
            (HardwareKind.Gpu, "AMD Radeon RX 7900 XTX", SensorKind.Temperature, "GPU Hot Spot", 4294967295),
            (HardwareKind.Gpu, "AMD Radeon RX 7900 XTX", SensorKind.Factor, "Fullscreen FPS", -1),
            (HardwareKind.SuperIo, "Nuvoton NCT6798D", SensorKind.Temperature, "Temperature #6", 216));

        var last = await Poll(source);

        Assert.Equal(new float?[] { null, null, null, null, 216 }, last.Values);
        Assert.Equal(last.Values, last.Min);
        Assert.Equal(last.Values, last.Max);
    }

    /// <summary>An Intel and NVIDIA PC at full load and at its edges: nothing of it is left out or changed.</summary>
    [Fact]
    public async Task EveryReadingOfAnIntelAndNvidiaPc_IsPublishedAsItWasRead()
    {
        const string cpu = "Intel Core i9-14900K", gpu = "NVIDIA GeForce RTX 4090", board = "Nuvoton NCT6798D";
        (HardwareKind Kind, string Device, SensorKind Sensor, string Name, float Value)[] readings =
        [
            (HardwareKind.Cpu, cpu, SensorKind.Voltage, "CPU Core", 1.55f),
            (HardwareKind.Cpu, cpu, SensorKind.Voltage, "P-Core #1", 0),
            (HardwareKind.Cpu, cpu, SensorKind.Power, "CPU Package", 420),
            (HardwareKind.Cpu, cpu, SensorKind.Power, "CPU Graphics", 0),
            (HardwareKind.Cpu, cpu, SensorKind.Clock, "P-Core #1", 6000),
            (HardwareKind.Cpu, cpu, SensorKind.Temperature, "CPU Package", 115),
            (HardwareKind.Cpu, cpu, SensorKind.Temperature, "P-Core #1", 0),
            (HardwareKind.Cpu, cpu, SensorKind.Temperature, "P-Core #1 Distance to TjMax", -15),
            (HardwareKind.Cpu, cpu, SensorKind.Load, "CPU Total", 100),
            (HardwareKind.Gpu, gpu, SensorKind.Temperature, "GPU Core", 90),
            (HardwareKind.Gpu, gpu, SensorKind.Temperature, "GPU Memory Junction", 110),
            (HardwareKind.Gpu, gpu, SensorKind.Power, "GPU Package", 600),
            (HardwareKind.Gpu, gpu, SensorKind.Load, "GPU Power", 133),
            (HardwareKind.Gpu, gpu, SensorKind.Load, "D3D 3D", 97),
            (HardwareKind.Gpu, gpu, SensorKind.Fan, "GPU Fan 1", 0),
            (HardwareKind.Gpu, gpu, SensorKind.SmallData, "GPU Memory Used", 24564),
            (HardwareKind.Gpu, gpu, SensorKind.Throughput, "GPU PCIe Rx", 3.1e10f),
            (HardwareKind.SuperIo, board, SensorKind.Temperature, "Temperature #5", -62),
            (HardwareKind.SuperIo, board, SensorKind.Temperature, "Temperature #6", 216),
            (HardwareKind.SuperIo, board, SensorKind.Voltage, "Vcore", 1.55f),
            (HardwareKind.Memory, "DIMM #1", SensorKind.Temperature, "DIMM #1", 48),
            (HardwareKind.Cooler, "Lian Li", SensorKind.Temperature, "Coolant", 38),
            (HardwareKind.Psu, "Corsair", SensorKind.Power, "Total", 2100),
        ];

        var last = await Poll(Of([.. readings]));

        var read = readings.Select(r => (float?)r.Value).ToArray();
        Assert.Equal(read, last.Values);
        Assert.Equal(read, last.Min);
        Assert.Equal(read, last.Max);
    }

    private sealed class Factory(ISensorSource source) : ISensorSourceFactory
    {
        public IReadOnlyList<ISensorSource> Create(CollectorOptions options) => [source];
    }

    /// <summary>Gives the readings it was made with, one device per kind of hardware.</summary>
    private sealed class Source : ISensorSource
    {
        private readonly (HardwareKind Kind, string Device, SensorKind Sensor, string Name, float Value)[] _readings;
        private volatile (string Device, float Value)[]? _change;

        public Source((HardwareKind Kind, string Device, SensorKind Sensor, string Name, float Value)[] readings)
        {
            _readings = readings;
            Catalog = Build(1);
        }

        public string Name => "fake";

        public SourceStatus Status => SourceStatus.Ok;

        public string? StatusMessage => null;

        public SensorCatalog Catalog { get; private set; }

        /// <summary>From the next poll on: another device name and value for each reading.</summary>
        public void Change(params (string Device, float Value)[] now) => _change = now;

        public void Open()
        {
        }

        public void Update()
        {
        }

        public bool TryRefreshCatalog()
        {
            if (_change is not { } change)
            {
                return false;
            }

            _change = null;
            for (var i = 0; i < _readings.Length; i++)
            {
                _readings[i] = _readings[i] with { Device = change[i].Device, Value = change[i].Value };
            }

            Catalog = Build(Catalog.Version + 1);
            return true;
        }

        public void Read(Span<SensorReading> into)
        {
            for (var i = 0; i < into.Length; i++)
            {
                into[i] = new SensorReading(_readings[i].Value, null, null);
            }
        }

        public void Dispose()
        {
        }

        private SensorCatalog Build(int version) => new(version,
            [.. _readings.DistinctBy(r => r.Kind).Select(r => new HardwareInfo($"fake:/{r.Kind}/0", r.Device, r.Kind, null, "fake"))],
            [.. _readings.Select((r, i) => new SensorInfo($"fake:/{r.Kind}/0/{r.Sensor}/{i}", $"fake:/{r.Kind}/0", r.Name, r.Sensor, "", "fake", null))]);
    }
}
