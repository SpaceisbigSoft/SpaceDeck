using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class FrozenGpuWatchTests
{
    private const string Gpu = "lhm:/gpu-nvidia/0";

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static SensorCatalog Catalog(params SensorKind[] kinds) => new(1,
        [new HardwareInfo(Gpu, "GPU", HardwareKind.Gpu, null, "lhm")],
        [.. kinds.Select((k, i) => new SensorInfo($"{Gpu}/{k}/{i}", Gpu, k.ToString(), k, "", "lhm", null))]);

    private static SensorReading[] Values(params float?[] values) => [.. values.Select(v => new SensorReading(v, null, null))];

    private static readonly SensorCatalog TempClockPowerLoad = Catalog(SensorKind.Temperature, SensorKind.Clock, SensorKind.Power, SensorKind.Load);

    [Fact]
    public void ValuesThatDontChangeForAMinute_AreFrozen()
    {
        var watch = new FrozenGpuWatch();
        var same = Values(45, 1800, 120.5f, 30);

        for (var t = 0; t < 60; t++)
        {
            Assert.Empty(watch.Look(TempClockPowerLoad, same, S(t)));
        }

        Assert.Equal(Gpu, Assert.Single(watch.Look(TempClockPowerLoad, same, S(60))));
    }

    [Fact]
    public void AnyChange_StartsTheMinuteOver()
    {
        var watch = new FrozenGpuWatch();
        watch.Look(TempClockPowerLoad, Values(45, 1800, 120.5f, 30), S(0));
        watch.Look(TempClockPowerLoad, Values(45, 1800, 120.6f, 30), S(50)); // power moved

        Assert.Empty(watch.Look(TempClockPowerLoad, Values(45, 1800, 120.6f, 30), S(100)));
        Assert.Single(watch.Look(TempClockPowerLoad, Values(45, 1800, 120.6f, 30), S(110)));
    }

    [Fact]
    public void AGpuWithoutAPowerSensor_IsNeverFlagged()
    {
        // An idle card can hold one temperature, clock and load for minutes.
        var watch = new FrozenGpuWatch();
        var catalog = Catalog(SensorKind.Temperature, SensorKind.Clock, SensorKind.Load);

        watch.Look(catalog, Values(35, 210, 0), S(0));
        Assert.Empty(watch.Look(catalog, Values(35, 210, 0), S(600)));
    }

    [Fact]
    public void OtherKinds_AreNotCompared()
    {
        // Fan, memory and the like don't count either way: only temperature, clock, power and load.
        var watch = new FrozenGpuWatch();
        var catalog = Catalog(SensorKind.Temperature, SensorKind.Power, SensorKind.Fan);

        watch.Look(catalog, Values(45, 100, 1000), S(0));
        Assert.Single(watch.Look(catalog, Values(45, 100, 1234), S(60)));
    }

    [Fact]
    public void BlankValues_AreNotFrozen()
    {
        var watch = new FrozenGpuWatch();
        var blank = Values(null, 1800, 120.5f, 30);

        watch.Look(TempClockPowerLoad, blank, S(0));
        Assert.Empty(watch.Look(TempClockPowerLoad, blank, S(120)));
    }

    [Fact]
    public void Forget_StartsOver()
    {
        var watch = new FrozenGpuWatch(S(10));
        var same = Values(45, 1800, 120.5f, 30);
        watch.Look(TempClockPowerLoad, same, S(0));
        Assert.Single(watch.Look(TempClockPowerLoad, same, S(10)));

        watch.Forget(); // the reader was restarted
        Assert.Empty(watch.Look(TempClockPowerLoad, same, S(11)));
        Assert.Empty(watch.Look(TempClockPowerLoad, same, S(20)));
        Assert.Single(watch.Look(TempClockPowerLoad, same, S(21)));
    }

    [Fact]
    public void ReadingsOfAnotherLength_AreIgnored()
    {
        var watch = new FrozenGpuWatch(S(1));
        Assert.Empty(watch.Look(TempClockPowerLoad, Values(45), S(0)));
        Assert.Empty(watch.Look(TempClockPowerLoad, Values(45), S(5)));
    }

    [Fact]
    public void BadSettings_AreRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrozenGpuWatch(TimeSpan.Zero));
}
