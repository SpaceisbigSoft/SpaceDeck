using Microsoft.Extensions.Logging.Abstractions;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Sources.Lhm;

namespace SpaceDeck.Collector.Tests;

public class PluginBridgeSourceTests
{
    private static readonly PluginCatalog Galahad = new(
        [
            new PluginHardware("LianLi/0", "Lian Li Galahad II LCD", PluginHardwareKind.Cooler),
            new PluginHardware("LianLi/w1", "Lian Li TL Wireless (3 fans)", PluginHardwareKind.Fans),
        ],
        [
            new PluginSensor("LianLi/0/coolant/temp", "LianLi/0", "Coolant", PluginSensorKind.Temperature),
            new PluginSensor("LianLi/0/ch1/fan", "LianLi/0", "Pump", PluginSensorKind.Fan),
            new PluginSensor("LianLi/w1/f0/control", "LianLi/w1", "Fan 1 duty", PluginSensorKind.Control),
        ]);

    private static (PluginBridgeSource Source, ManualTimeProvider Time) Opened()
    {
        var time = new ManualTimeProvider();
        var source = new PluginBridgeSource(time);
        source.Open();
        return (source, time);
    }

    private static SensorReading[] Read(PluginBridgeSource source)
    {
        var readings = new SensorReading[source.Catalog.Sensors.Count];
        source.Read(readings);
        return readings;
    }

    [Fact]
    public void Cooler_TheWorstOneCounts_WithItsAge_UntilTheReportIsOld()
    {
        var (source, time) = Opened();
        source.ApplyCatalog(1, new PluginCatalog(
            [
                new PluginHardware("LianLi/0", "Cooler", PluginHardwareKind.Cooler, new ScreenInfo(480, 480)),
                new PluginHardware("LianLi/1", "Cooler", PluginHardwareKind.Cooler),
                new PluginHardware("LianLi/w1", "Fans", PluginHardwareKind.Fans),
            ],
            [new PluginSensor("LianLi/0/coolant/temp", "LianLi/0", "Coolant", PluginSensorKind.Temperature)]));
        Assert.Equal(default, source.Cooler()); // a plugin that doesn't send its devices' state

        source.ApplyHealth(1, new PluginHealth([new PluginDeviceHealth("LianLi/w1", PluginDeviceState.NotAnswering, 9, null), new PluginDeviceHealth("LianLi/0", PluginDeviceState.Ok, 1, null)]));
        source.ApplyValues(1, [28.5]);
        Assert.Equal(new CoolerReport(1, PluginDeviceState.Ok, TimeSpan.FromSeconds(1), true, 28.5f), source.Cooler());

        source.ApplyHealth(1, new PluginHealth([new PluginDeviceHealth("LianLi/0", PluginDeviceState.Missing, 1, null), new PluginDeviceHealth("LianLi/1", PluginDeviceState.NotAnswering, 100, null)]));
        time.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(new CoolerReport(2, PluginDeviceState.NotAnswering, TimeSpan.FromSeconds(120), false, null), source.Cooler());

        time.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(default, source.Cooler());
    }

    [Fact]
    public void BeforeAnyPlugin_DeviceNotFound()
    {
        var source = new PluginBridgeSource(new ManualTimeProvider());
        Assert.Equal("lianli", source.Name);
        Assert.Equal(SourceStatus.NotOpened, source.Status);

        source.Open();
        Assert.Equal(SourceStatus.DeviceNotFound, source.Status);
        Assert.Equal("FanControl's Lian Li plugin isn't connected", source.StatusMessage);
        Assert.Empty(source.Catalog.Sensors);
        Assert.False(source.TryRefreshCatalog());
        source.Read([]);
    }

    [Fact]
    public void Catalog_IsPublishedWithPrefixedIdsKindsAndUnits()
    {
        var (source, _) = Opened();
        source.ApplyCatalog(1, Galahad);

        Assert.Equal(SourceStatus.Ok, source.Status);
        Assert.Null(source.StatusMessage);

        // The poll loop's catalog changes only when it asks.
        Assert.Empty(source.Catalog.Sensors);
        Assert.True(source.TryRefreshCatalog());
        Assert.False(source.TryRefreshCatalog());

        var catalog = source.Catalog;
        Assert.Equal(2, catalog.Hardware.Count);
        Assert.Equal(new HardwareInfo("lianli:/LianLi/0", "Lian Li Galahad II LCD", HardwareKind.Cooler, null, "lianli"), catalog.Hardware[0]);
        Assert.Equal(new HardwareInfo("lianli:/LianLi/w1", "Lian Li TL Wireless (3 fans)", HardwareKind.Other, null, "lianli"), catalog.Hardware[1]);
        Assert.Equal(new SensorInfo("lianli:/LianLi/0/coolant/temp", "lianli:/LianLi/0", "Coolant", SensorKind.Temperature, "°C", "lianli", null),
            catalog.Sensors[0]);
        Assert.Equal((SensorKind.Fan, "RPM"), (catalog.Sensors[1].Kind, catalog.Sensors[1].Unit));
        Assert.Equal((SensorKind.Control, "%"), (catalog.Sensors[2].Kind, catalog.Sensors[2].Unit));
        Assert.Equal("lianli:/LianLi/w1", catalog.Sensors[2].HardwareId);
    }

    [Fact]
    public void Values_AreNewForThreeSeconds_ThenRepeated_ThenBlank()
    {
        var (source, time) = Opened();
        source.ApplyCatalog(1, Galahad);
        source.TryRefreshCatalog();

        // Blank until the first values line.
        Assert.All(Read(source), r => Assert.Null(r.Value));

        source.ApplyValues(1, [31.5, 2900, null]);
        var readings = Read(source);
        Assert.Equal(31.5f, readings[0].Value);
        Assert.Equal(2900f, readings[1].Value);
        Assert.Null(readings[2].Value);

        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(31.5f, Read(source)[0].Value);

        Assert.False(source.IsRepeating);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(31.5f, Read(source)[0].Value);
        Assert.True(source.IsRepeating);

        time.Advance(TimeSpan.FromSeconds(5));
        Assert.All(Read(source), r => Assert.Null(r.Value));
        Assert.False(source.IsRepeating);
        Assert.Equal(SourceStatus.Ok, source.Status); // still connected, just quiet

        source.ApplyValues(1, [32, 2950, 40]);
        Assert.Equal(32f, Read(source)[0].Value);
    }

    /// <summary>What FanControl's plugin sends while the PC holds FanControl up (2026-12-26 00:00:19: "data 93 ms old, 7 of 7 blank").</summary>
    [Fact]
    public void ALineWithoutAnyValue_RepeatsTheLastOnes_ButNotForADeviceThatDoesntAnswer()
    {
        var (source, time) = Opened();
        source.ApplyCatalog(1, Galahad);
        source.TryRefreshCatalog();
        source.ApplyValues(1, [31.5, 2900, null]);
        time.Advance(TimeSpan.FromSeconds(1));
        source.ApplyValues(1, [null, null, null]);
        Assert.Equal([31.5f, 2900f, null], Read(source).Select(r => r.Value));
        Assert.True(source.IsRepeating);
        Assert.Null(source.Cooler().CoolantCelsius); // the cooler's restart asks for a real one

        source.ApplyValues(1, [null, 2900, null]); // one that is gone alone is gone
        Assert.Null(Read(source)[0].Value);
        Assert.False(source.IsRepeating);

        source.ApplyValues(1, [null, null, null]);
        source.ApplyHealth(1, new PluginHealth([new PluginDeviceHealth("LianLi/0", PluginDeviceState.NotAnswering, 1, null)]));
        Assert.All(Read(source), r => Assert.Null(r.Value));

        source.ApplyHealth(1, new PluginHealth([new PluginDeviceHealth("LianLi/0", PluginDeviceState.Ok, 1, null)]));
        Assert.Equal(2900f, Read(source)[1].Value);
        source.Disconnect(1);
        Assert.All(Read(source), r => Assert.Null(r.Value));
    }

    [Fact]
    public void MinMax_AreKeptPerSensor()
    {
        var (source, _) = Opened();
        source.ApplyCatalog(1, Galahad);
        source.TryRefreshCatalog();

        source.ApplyValues(1, [30, 2900, 40]);
        Read(source);
        source.ApplyValues(1, [34, 2800, null]);
        var readings = Read(source);

        Assert.Equal(new SensorReading(34, 30, 34), readings[0]);
        Assert.Equal(new SensorReading(2800, 2800, 2900), readings[1]);
        Assert.Equal(new SensorReading(null, 40, 40), readings[2]);
    }

    [Fact]
    public void Disconnect_BlanksValuesAndKeepsTheCatalog()
    {
        var (source, _) = Opened();
        source.ApplyCatalog(1, Galahad);
        source.TryRefreshCatalog();
        source.ApplyValues(1, [30, 2900, 40]);

        source.Disconnect(1);

        Assert.Equal(SourceStatus.DeviceNotFound, source.Status);
        Assert.Equal(PluginBridgeSource.NotConnectedMessage, source.StatusMessage);
        Assert.False(source.TryRefreshCatalog());
        Assert.Equal(3, source.Catalog.Sensors.Count);
        Assert.All(Read(source), r => Assert.Null(r.Value));

        // Values from the gone connection are ignored.
        source.ApplyValues(1, [30, 2900, 40]);
        Assert.All(Read(source), r => Assert.Null(r.Value));
    }

    [Fact]
    public void NewCatalog_ExtendsButNeverShrinks()
    {
        var (source, _) = Opened();
        source.ApplyCatalog(1, Galahad);
        source.TryRefreshCatalog();
        var first = source.Catalog;

        // A plugin restart (new connection) with the pump gone and a new fan: ids stay, the new one is appended.
        var next = new PluginCatalog(
            [new PluginHardware("LianLi/0", "Lian Li Galahad II LCD", PluginHardwareKind.Cooler),
             new PluginHardware("LianLi/w2", "Lian Li TL Wireless (1 fan)", PluginHardwareKind.Fans)],
            [new PluginSensor("LianLi/w2/f0/fan", "LianLi/w2", "Fan A", PluginSensorKind.Fan),
             new PluginSensor("LianLi/0/coolant/temp", "LianLi/0", "Coolant", PluginSensorKind.Temperature)]);
        source.ApplyCatalog(2, next);

        Assert.True(source.TryRefreshCatalog());
        var catalog = source.Catalog;
        Assert.True(catalog.Version > first.Version);
        Assert.Equal(first.Sensors, catalog.Sensors.Take(3));
        Assert.Equal("lianli:/LianLi/w2/f0/fan", catalog.Sensors[3].Id);
        Assert.Equal(3, catalog.Hardware.Count);

        // Values follow the new connection's order and land on the kept ids; the pump reads blank.
        source.ApplyValues(2, [1200, 29]);
        var readings = Read(source);
        Assert.Equal(29f, readings[0].Value);
        Assert.Null(readings[1].Value);
        Assert.Null(readings[2].Value);
        Assert.Equal(1200f, readings[3].Value);

        // The replaced connection no longer feeds, and its disconnect doesn't blank the new one.
        source.ApplyValues(1, [50, 3000, 60]);
        source.Disconnect(1);
        Assert.Equal(SourceStatus.Ok, source.Status);
        Assert.Equal(29f, Read(source)[0].Value);
    }

    [Fact]
    public void SameCatalogAgain_DoesNotChangeTheCatalog()
    {
        var (source, _) = Opened();
        source.ApplyCatalog(1, Galahad);
        Assert.True(source.TryRefreshCatalog());

        source.Disconnect(1);
        source.ApplyCatalog(2, Galahad);
        Assert.False(source.TryRefreshCatalog());
        Assert.Equal(SourceStatus.Ok, source.Status);
    }

    [Fact]
    public void Catalog_IsCappedOverTheCollectorsLifetime()
    {
        var (source, _) = Opened();
        for (var round = 0; round < 6; round++)
        {
            var hardwareId = $"h{round}";
            var sensors = Enumerable.Range(0, PluginPipeProtocol.MaxSensors)
                .Select(i => new PluginSensor($"r{round}/s{i}", hardwareId, "S", PluginSensorKind.Fan))
                .ToArray();
            source.ApplyCatalog(round + 1, new PluginCatalog([new PluginHardware(hardwareId, "H", PluginHardwareKind.Fans)], sensors));
        }

        source.TryRefreshCatalog();
        Assert.Equal(PluginBridgeSource.MaxSensors, source.Catalog.Sensors.Count);

        // The latest connection's sensors are over the cap: its values are accepted but show nowhere.
        source.ApplyValues(6, Enumerable.Repeat<double?>(1000, PluginPipeProtocol.MaxSensors).ToArray());
        Assert.All(Read(source), r => Assert.Null(r.Value));
    }

    [Fact]
    public void Reopen_KeepsCatalogAndConnection()
    {
        var (source, _) = Opened();
        source.ApplyCatalog(1, Galahad);
        source.TryRefreshCatalog();
        source.ApplyValues(1, [30, 2900, 40]);

        // What PollingService does when sensor groups change: dispose every source, then open the new set.
        source.Dispose();
        source.Open();

        Assert.Equal(SourceStatus.Ok, source.Status);
        Assert.Equal(3, source.Catalog.Sensors.Count);
        Assert.Equal(30f, Read(source)[0].Value);
    }

    [Fact]
    public void Read_RejectsAWrongSpanLength()
    {
        var (source, _) = Opened();
        source.ApplyCatalog(1, Galahad);
        source.TryRefreshCatalog();
        Assert.Throws<ArgumentException>(() => source.Read(new SensorReading[2]));
    }

    [Fact]
    public void Factory_AddsTheSameBridgeAfterLhm_EveryTime()
    {
        var bridge = new PluginBridgeSource();
        var factory = new DefaultSensorSourceFactory(bridge);

        var first = factory.Create(new CollectorOptions());
        var second = factory.Create(new CollectorOptions { StorageEnabled = true });

        Assert.Collection(first, s => Assert.IsType<LhmSource>(Assert.IsType<HardwareThreadSource>(s).Inner), s => Assert.Same(bridge, s));
        Assert.Same(bridge, second[1]);
        foreach (var source in first.Concat(second))
        {
            source.Dispose();
        }
    }

    [Fact]
    public void Factory_ReplayHasNoBridge()
    {
        var sources = new DefaultSensorSourceFactory(new PluginBridgeSource()).Create(new CollectorOptions { ReplayFile = @"C:\demo\laptop.sdrec" });
        Assert.Equal("replay", Assert.Single(sources).Name);
    }

    [Theory]
    [InlineData(@"C:\Program Files\FanControl\FanControl.exe", true)]
    [InlineData(@"C:\Program Files\FanControl\fancontrol.service.exe", true)]
    [InlineData(@"C:\Program Files\FanControl\FanControl.Evil.exe", false)]
    [InlineData(@"C:\Tools\NotFanControl.exe", false)]
    [InlineData(@"\\server\share\FanControl\FanControl.exe", false)]
    public void Verifier_AcceptsOnlyFanControlImageNames(string path, bool expected)
    {
        Assert.Equal(expected, FanControlClientVerifier.IsFanControlImage(path));
    }

    [Fact]
    public void Verifier_RejectsUnknownOrOtherPrograms()
    {
        // A SYSTEM token, so only the program decides here (the token rules are tested in PipeAccessTests).
        var verifier = new FanControlClientVerifier();
        var system = new PipeClientToken(PipeClientRules.LocalSystemSid, false, 0);
        Assert.NotNull(verifier.Check(1234, null, system));
        Assert.NotNull(verifier.Check(1234, Environment.ProcessPath, system));
    }
}

/// <summary>A clock tests move by hand (Microsoft.Extensions.TimeProvider.Testing isn't referenced).</summary>
public class PluginHealthTests
{
    private static readonly PluginCatalog Cooler = new(
        [
            new PluginHardware("LianLi/1", "Lian Li GA II LCD", PluginHardwareKind.Cooler, new ScreenInfo(480, 480)),
            new PluginHardware("LianLi/2", "Lian Li SL-INF", PluginHardwareKind.Fans),
        ],
        []);

    private readonly ManualTimeProvider _time = new();
    private readonly PluginBridgeSource _source;

    public PluginHealthTests()
    {
        _source = new PluginBridgeSource(_time);
        _source.Open();
        _source.ApplyCatalog(1, Cooler);
    }

    private static PluginHealth Health(string id, PluginDeviceState state, long seconds = 0) => new([new PluginDeviceHealth(id, state, seconds, null)]);

    [Fact]
    public void ACoolerThatDoesntAnswer_IsAnError_UntilItDoes()
    {
        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.Recovering, 3));
        Assert.Equal(SourceStatus.Ok, _source.Status); // a normal wake stays quiet

        Assert.Single(_source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.NotAnswering, 420)));
        Assert.Equal(SourceStatus.Error, _source.Status);
        Assert.Equal("The cooler stopped answering 7 minutes ago. Its temperature and screen are off. Check the pump speed in FanControl.", _source.StatusMessage);

        _time.Advance(TimeSpan.FromMinutes(1)); // the age goes on between lines
        Assert.Contains("8 minutes ago", _source.StatusMessage, StringComparison.Ordinal);
        Assert.Empty(_source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.NotAnswering, 480))); // repeated: not logged again

        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.Ok));
        Assert.Equal(SourceStatus.Ok, _source.Status);
        Assert.Null(_source.StatusMessage);
    }

    [Fact]
    public void AProblemThePluginToldLongAgo_StaysTheStatus_ButIsNoGroundForARestart()
    {
        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.NotAnswering, 420));
        _time.Advance(PluginBridgeSource.HealthStaleAfter);
        Assert.Equal(SourceStatus.Error, _source.Status);
        Assert.Equal(1, _source.Cooler().Coolers);

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(SourceStatus.Error, _source.Status); // silence isn't a recovery
        Assert.Contains("stopped answering", _source.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, _source.Cooler().Coolers);
        Assert.Equal(PluginDeviceState.NotAnswering, _source.ScreenHealth());

        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.Ok));
        Assert.Equal(SourceStatus.Ok, _source.Status);
        Assert.Equal(PluginDeviceState.Ok, _source.ScreenHealth());
    }

    [Fact]
    public void ACoolerWindowsNoLongerLists_IsAnError_UntilItIsBack()
    {
        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.Missing, 120));
        Assert.Equal(SourceStatus.Error, _source.Status);
        Assert.Equal("Windows stopped seeing the cooler 2 minutes ago. Its readings are off. Check its USB cable and the pump speed in FanControl.", _source.StatusMessage);

        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.Ok));
        Assert.Equal(SourceStatus.Ok, _source.Status);
        Assert.Null(_source.StatusMessage);
    }

    [Theory]
    [InlineData(20, "less than a minute ago")]
    [InlineData(60, "1 minute ago")]
    [InlineData(7200, "2 hours ago")]
    [InlineData(200_000, "2 days ago")]
    public void TheAge_IsInPlainWords(long seconds, string expected)
    {
        _source.ApplyHealth(1, Health("LianLi/2", PluginDeviceState.NotAnswering, seconds));
        Assert.Equal($"Lian Li SL-INF stopped answering {expected}. Check its fans in FanControl.", _source.StatusMessage);
    }

    [Fact]
    public void OnlyTheFeedingConnection_Counts_AndItsStateGoesWithIt()
    {
        Assert.Empty(_source.ApplyHealth(2, Health("LianLi/1", PluginDeviceState.NotAnswering)));
        Assert.Equal(SourceStatus.Ok, _source.Status);

        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.NotAnswering));
        _source.ApplyCatalog(1, Cooler); // the same connection's new catalog keeps it
        Assert.Equal(SourceStatus.Error, _source.Status);

        _source.ApplyCatalog(2, Cooler); // another plugin takes over
        Assert.Equal(SourceStatus.Ok, _source.Status);
        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.NotAnswering));
        Assert.Equal(SourceStatus.Ok, _source.Status);

        _source.ApplyHealth(2, Health("LianLi/1", PluginDeviceState.NotAnswering));
        _source.Disconnect(2);
        Assert.Equal(PluginBridgeSource.NotConnectedMessage, _source.StatusMessage);
        _source.ApplyCatalog(3, Cooler);
        Assert.Equal(SourceStatus.Ok, _source.Status);
    }

    [Fact]
    public void TheScreenStatus_IsntOkWhileItsCoolerIsAway()
    {
        var relay = new ScreenRelay(_source, NullLogger<ScreenRelay>.Instance);
        relay.SetConnected(true);
        Assert.Equal(SourceStatus.Ok, Assert.Single(relay.StatusEntries()).Status);

        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.NotAnswering));
        var entry = Assert.Single(relay.StatusEntries());
        Assert.Equal(SourceStatus.Error, entry.Status);
        Assert.Equal("The cooler isn't answering: nothing is being shown on its screen · 0 frames sent · 0 dropped · 0.0 frames/s", entry.Message);

        _source.ApplyHealth(1, Health("LianLi/1", PluginDeviceState.Missing));
        Assert.Equal(SourceStatus.DeviceNotFound, Assert.Single(relay.StatusEntries()).Status);

        _source.ApplyHealth(1, Health("LianLi/2", PluginDeviceState.NotAnswering)); // a fan hub has no screen
        Assert.Equal(SourceStatus.Ok, Assert.Single(relay.StatusEntries()).Status);
    }
}

internal sealed class ManualTimeProvider : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}
