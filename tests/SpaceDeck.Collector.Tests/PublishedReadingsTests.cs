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
