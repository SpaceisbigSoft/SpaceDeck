using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class SpeedGlitchFilterTests
{
    private static SpeedGlitchFilter FanAndTemperature()
    {
        var filter = new SpeedGlitchFilter();
        filter.SetSensors(
        [
            new SensorInfo("lhm:/lpc/nct6687d/0/fan/6", "lhm:/lpc/nct6687d/0", "System Fan #5", SensorKind.Fan, "RPM", "lhm", null),
            new SensorInfo("lhm:/cpu/0/temperature/0", "lhm:/cpu/0", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
        ]);
        return filter;
    }

    private static void Shows(float?[] expected, float?[] actual) => Assert.Equal(expected, actual);

    private static float?[] Run(SpeedGlitchFilter filter, int index, params float?[] values) =>
        [.. values.Select(v => filter.Filter(index, v))];

    [Fact]
    public void ASingleDoubledReadingIsNeverShown()
    {
        var shown = Run(FanAndTemperature(), 0, 1791, 1788, 3571, 1791, 1788);
        Shows([1791f, 1788f, 1788f, 1791f, 1788f], shown);
    }

    [Fact]
    public void ASingleLowReadingIsNeverShown()
    {
        var shown = Run(FanAndTemperature(), 0, 1791, 1170, 1793);
        Shows([1791f, 1791f, 1793f], shown);
    }

    [Fact]
    public void ADroppedMisreadIsCounted_ThenTheCountStartsOver()
    {
        var filter = FanAndTemperature();
        Run(filter, 0, 1791, 3571, 1791, 1170, 1790);
        Assert.Equal((0, 2), Assert.Single(filter.TakeDropped()));
        Assert.Empty(filter.TakeDropped());
    }

    [Fact]
    public void ARealStepIsShownOneReadingLate()
    {
        var filter = FanAndTemperature();
        var shown = Run(filter, 0, 900, 1800, 1805, 1800);
        Shows([900f, 900f, 1805f, 1800f], shown);
        Assert.Empty(filter.TakeDropped());
    }

    [Fact]
    public void ARampThatKeepsGoingIsFollowed()
    {
        var shown = Run(FanAndTemperature(), 0, 800, 1000, 1250, 1500, 1500);
        Shows([800f, 800f, 1250f, 1250f, 1500f], shown);
    }

    [Fact]
    public void WobbleAndTachStepsPassStraightThrough()
    {
        float?[] pump = [3000, 3060, 3000, 3060, 2910];
        Shows(pump, Run(FanAndTemperature(), 0, pump));
    }

    [Fact]
    public void AFanStoppingAndStartingGetsThroughAfterOneReading()
    {
        var shown = Run(FanAndTemperature(), 0, 1200, 0, 0, 0, 600, 650);
        Shows([1200f, 1200f, 0f, 0f, 0f, 650f], shown);
    }

    [Fact]
    public void SmallSpeedsUseTheRpmFloor_NotTheShare()
    {
        // 100 RPM is 50 % of 200 but under the 150 RPM floor: an ordinary step at low speed.
        Shows([200f, 300f], Run(FanAndTemperature(), 0, 200, 300));
    }

    [Fact]
    public void ABlankReadingStartsOver()
    {
        var shown = Run(FanAndTemperature(), 0, 1791, null, 3571, 3560);
        Shows([1791f, null, 3571f, 3560f], shown);
    }

    [Fact]
    public void NaNIsPassedOnAndStartsOver()
    {
        var filter = FanAndTemperature();
        Assert.Equal(1791f, filter.Filter(0, 1791));
        Assert.True(float.IsNaN(filter.Filter(0, float.NaN)!.Value));
        Assert.Equal(900f, filter.Filter(0, 900));
    }

    [Fact]
    public void OtherKindsAreUntouched()
    {
        float?[] temps = [40, 95, 40, 41];
        Shows(temps, Run(FanAndTemperature(), 1, temps));
        Assert.False(FanAndTemperature().Applies(1));
    }

    [Fact]
    public void IndexesOutsideTheCatalogPassThrough()
    {
        var filter = FanAndTemperature();
        Assert.Equal(5000f, filter.Filter(7, 5000));
        Assert.Equal(-1f, filter.Filter(-1, -1));
    }

    [Fact]
    public void NewSensorsForgetEverySpeed()
    {
        var filter = FanAndTemperature();
        filter.Filter(0, 1791);
        filter.SetSensors([new SensorInfo("lianli:/LianLi/1/fan/0", "lianli:/LianLi/1", "Pump", SensorKind.Fan, "RPM", "lianli", null)]);
        Assert.Equal(3000f, filter.Filter(0, 3000));
    }
}
