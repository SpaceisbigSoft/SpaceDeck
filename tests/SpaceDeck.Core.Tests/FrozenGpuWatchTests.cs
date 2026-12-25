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
        var catalog = Catalog(SensorKind.Temperature, SensorKind.Power, SensorKind.Load, SensorKind.Fan);

        watch.Look(catalog, Values(45, 100, 50, 1000), S(0));
        Assert.Single(watch.Look(catalog, Values(45, 100, 50, 1234), S(60)));
    }

    [Fact]
    public void AnIdleIgpu_IsNeverFlagged()
    {
        // An unused UHD 770: 0 W and 0 % load, the same temperature and clock for minutes.
        var watch = new FrozenGpuWatch();
        var idle = Values(38, 300, 0, 0);

        watch.Look(TempClockPowerLoad, idle, S(0));
        Assert.Empty(watch.Look(TempClockPowerLoad, idle, S(600)));
    }

    [Fact]
    public void AnIdleAmdCardWithWholeNumbers_IsNeverFlagged()
    {
        // Whole-number power and temperature that sit still at idle; load reads 0.
        var watch = new FrozenGpuWatch();
        var idle = Values(41, 500, 9, 0);

        watch.Look(TempClockPowerLoad, idle, S(0));
        Assert.Empty(watch.Look(TempClockPowerLoad, idle, S(600)));
    }

    [Fact]
    public void ABusyCardWhoseValuesAllStop_IsFlagged()
    {
        var watch = new FrozenGpuWatch();
        watch.Look(TempClockPowerLoad, Values(70, 2500, 280.3f, 97), S(0));
        watch.Look(TempClockPowerLoad, Values(71, 2505, 281.1f, 98), S(1));

        Assert.Empty(watch.Look(TempClockPowerLoad, Values(71, 2505, 281.1f, 98), S(60)));
        Assert.Single(watch.Look(TempClockPowerLoad, Values(71, 2505, 281.1f, 98), S(61)));
    }

    [Fact]
    public void BlankValues_AreNotFrozen()
    {
        var watch = new FrozenGpuWatch();
        var blank = Values(null, null, null, null); // no reader runs

        watch.Look(TempClockPowerLoad, blank, S(0));
        Assert.Empty(watch.Look(TempClockPowerLoad, blank, S(120)));
    }

    [Fact]
    public void ASensorTheReaderNoLongerLists_DoesntHideAFrozenGpu()
    {
        var watch = new FrozenGpuWatch();
        var same = Values(null, 1800, 120.5f, 30);

        watch.Look(TempClockPowerLoad, same, S(0));
        Assert.Single(watch.Look(TempClockPowerLoad, same, S(60)));

        Assert.Empty(watch.Look(TempClockPowerLoad, Values(45, 1800, 120.5f, 30), S(61))); // it came back: a change
    }

    [Theory]
    [InlineData("lhm:/gpu-nvidia/0", "lhm:/gpu-intel-integrated/8086_a780")]
    [InlineData("lhm:/gpu-amd/0", "lhm:/gpu-nvidia/0")]
    [InlineData("lhm:/gpu-intel/56a0", "lhm:/gpu-amd/0")]
    public void OfTwoCards_OnlyTheOneThatStopped_IsNamed(string stopped, string live)
    {
        SensorKind[] kinds = [SensorKind.Temperature, SensorKind.Clock, SensorKind.Power, SensorKind.Load];
        var catalog = new SensorCatalog(1, [], [.. new[] { live, stopped }.SelectMany(id => kinds.Select(k => new SensorInfo($"{id}/{k}", id, k.ToString(), k, "", "lhm", null)))]);
        var watch = new FrozenGpuWatch();
        for (var t = 0; t <= 60; t++)
        {
            // The live one changes in one value a second, each kind in its turn.
            var values = new float?[] { 45, 1800, 120.5f, 30, 71, 2505, 281.1f, 98 };
            values[t % 4] += t;
            Assert.Equal(t < 60 ? [] : [stopped], watch.Look(catalog, Values(values), S(t)));
        }

        // Another list: the one that stopped still has nothing new, the live one starts over.
        Assert.Equal([stopped], watch.Look(catalog with { Version = 2 }, Values(45, 1800, 120.5f, 30, 71, 2505, 281.1f, 98), S(61)));
    }

    [Fact]
    public void Forget_StartsOver()
    {
        var watch = new FrozenGpuWatch(S(10));
        var same = Values(45, 1800, 120.5f, 30);
        watch.Look(TempClockPowerLoad, same, S(0));
        Assert.Empty(watch.Look(TempClockPowerLoad, same, S(9)));

        watch.Forget(); // the reader was restarted
        Assert.Empty(watch.Look(TempClockPowerLoad, same, S(11)));
        Assert.Empty(watch.Look(TempClockPowerLoad, same, S(20)));
        Assert.Single(watch.Look(TempClockPowerLoad, same, S(21)));
    }

    [Fact]
    public void AFrozenGpu_StaysFrozenWithANewReader_UntilAValueDiffers()
    {
        var watch = new FrozenGpuWatch(S(10));
        var same = Values(45, 1800, 120.5f, 30);
        watch.Look(TempClockPowerLoad, same, S(0));
        Assert.Single(watch.Look(TempClockPowerLoad, same, S(10)));

        for (var restart = 1; restart <= 2; restart++)
        {
            watch.Forget();
            Assert.Empty(watch.Look(TempClockPowerLoad, Values(null, null, null, null), S(20 * restart))); // no answer yet
            Assert.True(watch.IsWaiting);
            Assert.Single(watch.Look(TempClockPowerLoad, Values(45, null, 120.5f, 30), S((20 * restart) + 1))); // the old values again
            Assert.Single(watch.Look(TempClockPowerLoad, same, S((20 * restart) + 2)));
        }

        Assert.False(watch.IsWaiting);
        Assert.Empty(watch.Look(TempClockPowerLoad, Values(45, 1800, 121, 30), S(70)));
        Assert.Empty(watch.Look(TempClockPowerLoad, Values(45, 1800, 121, 30), S(79)));
        Assert.Single(watch.Look(TempClockPowerLoad, Values(45, 1800, 121, 30), S(80)));
    }

    [Fact]
    public void AFrozenGpu_StaysFrozen_WhenTheCatalogChanges()
    {
        var watch = new FrozenGpuWatch(S(10));
        watch.Look(TempClockPowerLoad, Values(45, 1800, 120.5f, 30), S(0));
        Assert.Single(watch.Look(TempClockPowerLoad, Values(45, 1800, 120.5f, 30), S(10)));

        // A new reader lists one sensor more, and the others in another place.
        watch.Forget();
        var old = TempClockPowerLoad.Sensors;
        var more = new SensorCatalog(2, TempClockPowerLoad.Hardware, [old[0] with { Id = $"{Gpu}/hot-spot" }, .. old]);
        Assert.Empty(watch.Look(more, Values(null, null, null, null, null), S(11)));
        Assert.True(watch.IsWaiting);
        Assert.Single(watch.Look(more, Values(50, 45, 1800, 120.5f, 30), S(12)));

        Assert.Empty(watch.Look(more, Values(50, 45, 1800, 121, 30), S(13)));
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
