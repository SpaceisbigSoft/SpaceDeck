using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class LoadRangeFilterTests
{
    // 0: a D3D engine load, 1: a load that may pass 100 %, 2: a temperature.
    private static LoadRangeFilter Filter()
    {
        var filter = new LoadRangeFilter();
        filter.SetSensors(
        [
            new SensorInfo("lhm:/gpu-nvidia/0/load/7", "lhm:/gpu-nvidia/0", "D3D 3D", SensorKind.Load, "%", "lhm", null),
            new SensorInfo("lhm:/gpu-nvidia/0/load/4", "lhm:/gpu-nvidia/0", "GPU Power", SensorKind.Load, "%", "lhm", null),
            new SensorInfo("lhm:/gpu-nvidia/0/temperature/0", "lhm:/gpu-nvidia/0", "GPU Core", SensorKind.Temperature, "°C", "lhm", null),
        ]);
        return filter;
    }

    private static void Shows(float?[] expected, float?[] actual) => Assert.Equal(expected, actual);

    private static float?[] Run(LoadRangeFilter filter, int index, params float?[] values) =>
        [.. values.Select(v => filter.Filter(index, v))];

    [Fact]
    public void ANegativeLoadIsReplacedByTheLastGoodOne()
    {
        // The tester's RTX 4080: "D3D 3D" recorded -252,158 %.
        Shows([0.4f, 0.4f, 0.5f], Run(Filter(), 0, 0.4f, -252158.125f, 0.5f));
    }

    [Fact]
    public void ABadFirstReadingGivesNoReading()
    {
        Shows([null, 3f], Run(Filter(), 0, -5f, 3f));
    }

    [Fact]
    public void AD3DLoadFarAbove100IsHeldBack_OtherLoadsMayPassIt()
    {
        var filter = Filter();
        Shows([40f, 40f], Run(filter, 0, 40f, 250f));
        Shows([95f, 112f], Run(filter, 1, 95f, 112f));
    }

    [Fact]
    public void ABusyEngineALittleOver100Shows100_NotTheReadingBeforeIt()
    {
        Shows([5f, 100f, 100f, 99.9f], Run(Filter(), 0, 5f, 100.2f, 110f, 99.9f));
    }

    [Fact]
    public void AfterAGapABadReadingDoesNotBringTheOldLoadBack()
    {
        Shows([80f, null, null], Run(Filter(), 0, 80f, null, -5000f));
    }

    [Fact]
    public void BadReadingsWithoutEndGoBlank()
    {
        Shows([80f, 80f, 80f, 80f, null, null, 7f], Run(Filter(), 0, 80f, -1f, -1f, -1f, -1f, -1f, 7f));
    }

    [Fact]
    public void ZeroAndExactly100AreKept()
    {
        Shows([0f, 100f], Run(Filter(), 0, 0f, 100f));
    }

    [Fact]
    public void OtherKindsAndMissingReadingsPassThrough()
    {
        var filter = Filter();
        Assert.False(filter.Applies(2));
        Shows([-40f, null], Run(filter, 2, -40f, null));
        Shows([null], Run(filter, 0, (float?)null));
    }

    [Fact]
    public void DroppedReadingsAreCounted_ThenTheCountStartsOver()
    {
        var filter = Filter();
        Run(filter, 0, 1f, -1f, 300f, 2f);
        Assert.Equal((0, 2), Assert.Single(filter.TakeDropped()));
        Assert.Empty(filter.TakeDropped());
    }

    [Fact]
    public void AnIndexOutsideTheCatalogPassesThrough()
    {
        Assert.Equal((float?)-1f, Filter().Filter(7, -1f));
    }
}
