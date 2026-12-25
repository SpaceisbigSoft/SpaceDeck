using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

public class GpuHostFeedTests
{
    private const string Gpu = "lhm:/gpu-nvidia/0";
    private const string Temp = Gpu + "/temperature/0";
    private const string Load = Gpu + "/load/0";
    private const string Power = Gpu + "/power/0";

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static SensorCatalog Catalog(int version, params string[] sensorIds) => new(
        version,
        [new HardwareInfo(Gpu, "NVIDIA GeForce RTX 4090", HardwareKind.Gpu, null, "lhm")],
        [.. sensorIds.Select(id => new SensorInfo(id, Gpu, id[(id.LastIndexOf('/') + 1)..], SensorKind.Other, "", "lhm", null))]);

    private static ValuesMessage Values(int catalogVersion, params float?[] values) =>
        new(catalogVersion, 1, 0, values, new float?[values.Length], new float?[values.Length]);

    private static SensorReading[] Read(GpuHostFeed feed, TimeSpan now)
    {
        var readings = new SensorReading[feed.Catalog.Sensors.Count];
        feed.Read(readings, now);
        return readings;
    }

    [Fact]
    public void ARun_FeedsItsCatalogAndValues_WithTheReadersIds()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);

        Assert.True(feed.ApplyCatalog(1, Catalog(1, Temp, Load)));
        Assert.True(feed.HasCatalog);
        Assert.True(feed.TryRefreshCatalog());
        Assert.Equal(new[] { Temp, Load }, feed.Catalog.Sensors.Select(s => s.Id));
        Assert.Equal(Gpu, Assert.Single(feed.Catalog.Hardware).Id);

        Assert.True(feed.ApplyValues(1, Values(1, 61f, 97f), S(1)));
        var readings = Read(feed, S(1.5));

        Assert.Equal(61f, readings[0].Value);
        Assert.Equal(97f, readings[1].Value);
        Assert.Equal(1, feed.Answers);
    }

    [Fact]
    public void RunHardware_CountsTheGpusOfThisRunOnly()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        Assert.Equal(0, feed.RunHardware);
        feed.ApplyCatalog(1, Catalog(1, Temp));
        Assert.Equal(1, feed.RunHardware);

        // A new run that found no GPU (started before the driver was ready): the kept catalog still lists the old one.
        feed.StartRun(2);
        feed.ApplyCatalog(2, new SensorCatalog(1, [], []));
        feed.TryRefreshCatalog();
        Assert.Equal(0, feed.RunHardware);
        Assert.Single(feed.Catalog.Hardware);

        feed.EndRun(2);
        Assert.Equal(0, feed.RunHardware);
    }

    [Fact]
    public void BetweenRuns_TheCatalogStays_AndValuesReadBlank()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp, Load));
        feed.ApplyValues(1, Values(1, 61f, 97f), S(1));
        feed.TryRefreshCatalog();

        feed.EndRun(1);

        Assert.False(feed.TryRefreshCatalog());
        Assert.Equal(2, feed.Catalog.Sensors.Count);
        Assert.Equal(0, feed.Run);
        Assert.All(Read(feed, S(1)), r => Assert.Null(r.Value));
    }

    [Fact]
    public void ARestartedReader_KeepsIdsAndMinMax_AndAddsOnlyNewSensors()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp, Load));
        feed.TryRefreshCatalog();
        feed.ApplyValues(1, Values(1, 80f, 50f), S(1));
        Read(feed, S(1));
        feed.EndRun(1);

        // The new process numbers its catalog from 1 again, in another order, with one more sensor.
        feed.StartRun(2);
        feed.ApplyCatalog(2, Catalog(1, Power, Load, Temp));
        Assert.True(feed.TryRefreshCatalog());
        Assert.Equal(new[] { Temp, Load, Power }, feed.Catalog.Sensors.Select(s => s.Id));

        feed.ApplyValues(2, Values(1, 320f, 99f, 60f), S(10));
        var readings = Read(feed, S(10));

        Assert.Equal(new float?[] { 60f, 99f, 320f }, readings.Select(r => r.Value));
        Assert.Equal(60f, readings[0].Min);
        Assert.Equal(80f, readings[0].Max); // from the first run
    }

    [Fact]
    public void FramesOfAnotherRun_AreIgnored()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp));
        feed.StartRun(2);

        Assert.False(feed.ApplyCatalog(1, Catalog(2, Temp, Load)));
        Assert.False(feed.ApplyValues(1, Values(1, 61f), S(1)));
        feed.ApplyStatus(1, new SourceStatusEntry("lhm", SourceStatus.Error, "old"));
        feed.EndRun(1);

        Assert.Equal(2, feed.Run);
        Assert.False(feed.HasCatalog);
        Assert.Null(feed.Status);
        Assert.Equal(0, feed.Answers);
    }

    [Fact]
    public void Values_MustFollowTheRunsLastCatalog()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);

        Assert.False(feed.ApplyValues(1, Values(1, 61f), S(1))); // no catalog yet
        feed.ApplyCatalog(1, Catalog(3, Temp, Load));
        Assert.False(feed.ApplyValues(1, Values(2, 61f, 97f), S(1))); // an older catalog's order
        Assert.False(feed.ApplyValues(1, Values(3, 61f), S(1))); // wrong count
        Assert.True(feed.ApplyValues(1, Values(3, 61f, 97f), S(1)));
        Assert.Equal(1, feed.Answers);
    }

    [Fact]
    public void OldValues_ReadBlank()
    {
        var feed = new GpuHostFeed(staleAfter: S(12));
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp));
        feed.TryRefreshCatalog();
        feed.ApplyValues(1, Values(1, 61f), S(1));

        Assert.Equal(61f, Read(feed, S(13))[0].Value);
        Assert.Null(Read(feed, S(13.5))[0].Value);
        Assert.Equal(61f, Read(feed, S(13.5))[0].Max); // min/max stay
    }

    [Fact]
    public void ANewCatalogInARun_BlanksValuesUntilTheNextValuesFrame()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp));
        feed.TryRefreshCatalog();
        feed.ApplyValues(1, Values(1, 61f), S(1));

        feed.ApplyCatalog(1, Catalog(2, Temp, Load));

        Assert.True(feed.TryRefreshCatalog());
        Assert.All(Read(feed, S(1)), r => Assert.Null(r.Value));
        Assert.True(feed.ApplyValues(1, Values(2, 62f, 40f), S(2)));
        Assert.Equal(62f, Read(feed, S(2))[0].Value);
    }

    [Fact]
    public void TheStatus_IsTheRunsLatest_AndClearsWhenItEnds()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);

        feed.ApplyStatus(1, new SourceStatusEntry("lhm", SourceStatus.DriverMissing, "PawnIO is not installed."));
        Assert.Equal(SourceStatus.DriverMissing, feed.Status?.Status);

        feed.EndRun(1);
        Assert.Null(feed.Status);
    }

    [Fact]
    public void SensorsOfUnknownHardware_AndOverTheCap_AreLeftOut()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        var stray = new SensorInfo("lhm:/elsewhere/0/temperature/0", "lhm:/elsewhere/0", "Stray", SensorKind.Temperature, "°C", "lhm", null);
        var many = Enumerable.Range(0, GpuHostProtocol.MaxSensors + 10)
            .Select(i => new SensorInfo($"{Gpu}/load/{i}", Gpu, $"Load {i}", SensorKind.Load, "%", "lhm", null));
        var catalog = new SensorCatalog(1, [new HardwareInfo(Gpu, "GPU", HardwareKind.Gpu, null, "lhm")], [stray, .. many]);

        feed.ApplyCatalog(1, catalog);
        feed.TryRefreshCatalog();

        Assert.Equal(GpuHostProtocol.MaxSensors, feed.Catalog.Sensors.Count);
        Assert.DoesNotContain(feed.Catalog.Sensors, s => s.Id == stray.Id);
        var values = new float?[catalog.Sensors.Count];
        values[^1] = 5f; // a sensor over the cap
        values[1] = 7f;
        Assert.True(feed.ApplyValues(1, new ValuesMessage(1, 1, 0, values, values, values), S(1)));
        var readings = Read(feed, S(1));
        Assert.Equal(7f, readings[0].Value);
        Assert.Null(readings[^1].Value);
    }

    [Fact]
    public void Read_RequiresASpanOfTheCatalogsSize()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp));
        feed.TryRefreshCatalog();

        Assert.Throws<ArgumentException>(() => feed.Read(new SensorReading[2], S(1)));
    }

    [Fact]
    public void ARequestWithoutAnAnswer_BlanksTheValuesAfterThreeSeconds()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp));
        feed.TryRefreshCatalog();
        feed.ApplyValues(1, Values(1, 61f), S(1));
        var readings = new SensorReading[1];

        feed.Read(readings, S(4.9), askedAt: S(2));
        Assert.Equal(61f, readings[0].Value);
        feed.Read(readings, S(5), askedAt: S(2));
        Assert.Null(readings[0].Value);
        feed.Read(readings, S(6), askedAt: S(5.9)); // asked again: still no new value, so not the old one either
        Assert.Null(readings[0].Value);
        feed.Read(readings, S(6));
        Assert.Null(readings[0].Value);
        feed.ApplyValues(1, Values(1, 62f), S(7));
        feed.Read(readings, S(7));
        Assert.Equal(62f, readings[0].Value);
    }

    [Fact]
    public void WithASlowInterval_TheLastAnswerIsShown_WhileTheNextIsUnderWay()
    {
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, Catalog(1, Temp));
        feed.TryRefreshCatalog();
        feed.ApplyValues(1, Values(1, 61f), S(1));
        var readings = new SensorReading[1];
        feed.Read(readings, S(6), askedAt: S(5.8));
        Assert.Equal(61f, readings[0].Value);
    }

    [Fact]
    public void Missing_NamesTheCardsTheRunDoesntList()
    {
        var builtIn = new HardwareInfo("lhm:/gpu-intel-integrated/8086_a780", "Intel UHD Graphics 770", HardwareKind.Gpu, null, "lhm");
        var card = new HardwareInfo(Gpu, "NVIDIA GeForce RTX 4090", HardwareKind.Gpu, null, "lhm");
        var feed = new GpuHostFeed();
        feed.StartRun(1);
        feed.ApplyCatalog(1, new SensorCatalog(1, [builtIn], []));
        Assert.True(feed.OnlyBuiltIn);
        Assert.Empty(feed.Missing);

        feed.StartRun(2);
        Assert.False(feed.OnlyBuiltIn);
        feed.ApplyCatalog(2, new SensorCatalog(1, [builtIn, card], []));
        Assert.False(feed.OnlyBuiltIn);
        Assert.Empty(feed.Missing);

        feed.StartRun(3);
        Assert.Empty(feed.Missing); // not known yet
        feed.ApplyCatalog(3, new SensorCatalog(1, [builtIn], []));
        Assert.Equal(["NVIDIA GeForce RTX 4090"], feed.Missing);
    }

    [Fact]
    public void RunIds_StartAtOne()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GpuHostFeed().StartRun(0));
    }
}
