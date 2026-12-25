using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class SpeedGlitchFilterTests
{
    private static SpeedGlitchFilter FanAndTemperature()
    {
        var filter = new SpeedGlitchFilter();
        filter.SetSensors(Sensors);
        return filter;
    }

    private static readonly SensorInfo[] Sensors =
        [
            new SensorInfo("lhm:/lpc/nct6687d/0/fan/6", "lhm:/lpc/nct6687d/0", "System Fan #5", SensorKind.Fan, "RPM", "lhm", null),
            new SensorInfo("lhm:/cpu/0/temperature/0", "lhm:/cpu/0", "CPU Package", SensorKind.Temperature, "°C", "lhm", null),
        ];

    /// <summary>What is shown once the filter knows the speed: <paramref name="known"/> was read three times before.</summary>
    private static float?[] After(float known, params float?[] values)
    {
        var filter = FanAndTemperature();
        Run(filter, 0, known, known, known);
        return Run(filter, 0, values);
    }

    /// <summary>The lowest and highest the collector would keep.</summary>
    private static (float Min, float Max) Range(SpeedGlitchFilter filter, params float?[] values)
    {
        var (min, max) = (float.MaxValue, float.MinValue);
        foreach (var value in values)
        {
            if (filter.Filter(0, value) is { } v && filter.IsSettled(0))
            {
                (min, max) = (Math.Min(min, v), Math.Max(max, v));
            }
        }

        return (min, max);
    }

    private static void Shows(float?[] expected, float?[] actual) => Assert.Equal(expected, actual);

    private static float?[] Run(SpeedGlitchFilter filter, int index, params float?[] values) =>
        [.. values.Select(v => filter.Filter(index, v))];

    [Fact]
    public void ASingleDoubledReadingIsNeverShown()
    {
        Shows([1788f, 1788f, 1791f, 1788f], After(1791, 1788, 3571, 1791, 1788));
    }

    /// <summary>An older speed shown in place of a reading says so: nothing may take it for the speed now.</summary>
    [Fact]
    public void AnOlderSpeed_IsMarked()
    {
        var filter = FanAndTemperature();
        Run(filter, 0, 2910, 2910, 2910);
        Assert.False(filter.IsHeldBack(0));
        foreach (var (value, shown, held) in new (float?, float?, bool)[]
            { (0, 2910, true), (0, 0, false), (2910, 0, true), (0, 0, false), (99_999, 0, true), (99_999, null, false), (null, null, false) })
        {
            Assert.Equal((shown, held), (filter.Filter(0, value), filter.IsHeldBack(0)));
        }

        Assert.False(filter.IsHeldBack(1)); // a temperature
        Assert.False(filter.IsHeldBack(9));
    }

    [Fact]
    public void ASingleLowReadingIsNeverShown()
    {
        Shows([1791f, 1793f], After(1791, 1170, 1793));
    }

    [Theory]
    [InlineData(1791f, 3582f, 900f, 1791f)] // two misreads that don't agree
    [InlineData(1791f, 900f, 3582f, 1791f)]
    [InlineData(1800f, 1200f, 3600f, 1200f)] // a real change, then a misread: the real speed is the third
    public void TwoOddReadingsInARow_AreNotShown(float known, float first, float second, float third)
    {
        Shows([known, known, third], After(known, first, second, third));
    }

    [Theory]
    [InlineData(3582f, 3571f)] // agree with each other
    [InlineData(900f, 910f)]
    [InlineData(2600f, 3582f)] // look like a fan speeding up
    [InlineData(3582f, 900f)]
    [InlineData(-5f, 65535f)]
    public void TwoOddReadingsInARow_NeverStayAsLowestOrHighest(float first, float second)
    {
        Assert.Equal((1788f, 1793f), Range(FanAndTemperature(), 1791, 1788, 1791, 1793, first, second, 1791, 1788, 1791, 1788));
    }

    [Fact]
    public void ARealChange_CountsForTheHighest_OnceThreeReadingsAgree()
    {
        var filter = FanAndTemperature();
        Assert.Equal((900f, 900f), Range(filter, 900, 900, 900, 1800, 1805));
        Assert.Equal((1800f, 1800f), Range(filter, 1800));
        Assert.True(filter.IsSettled(1)); // not filtered: every reading counts
    }

    [Fact]
    public void AfterTheStartOrAGap_TwoAgreeingReadings_DontCountForTheHighestYet()
    {
        var filter = FanAndTemperature();
        foreach (var gap in new float?[] { null, null })
        {
            Run(filter, 0, gap, 3571, 3560);
            Assert.False(filter.IsSettled(0));
            Run(filter, 0, 3565);
            Assert.True(filter.IsSettled(0));
        }
    }

    [Fact]
    public void AReadingHandedOutAgain_DoesntConfirmItself()
    {
        var filter = FanAndTemperature();
        Run(filter, 0, 1791, 1791, 1791);
        Assert.Equal(1791f, filter.Filter(0, 3582));
        Assert.Equal(1791f, filter.Filter(0, 3582, isRepeat: true));
        Assert.Equal(1791f, filter.Filter(0, 3582, isRepeat: true));
        Assert.Equal(1788f, filter.Filter(0, 1788));
        Assert.Null(filter.Filter(0, null, isRepeat: true)); // too old to show
    }

    [Fact]
    public void ReadingsThatNeverAgree_ShowTheMiddleOneAfterTwo()
    {
        Shows([1800f, 1800f, 3000f], After(1800, 3600, 900, 3000));
    }

    [Fact]
    public void ImpossibleSpeeds_AreLeftOut_AndBlankFromTheSecondOn()
    {
        Shows([1800f, null, null, null, 1800f], After(1800, -1, 40000, float.PositiveInfinity, 40000, 1800));
    }

    [Fact]
    public void ADroppedMisreadIsCounted_ThenTheCountStartsOver()
    {
        var filter = FanAndTemperature();
        Run(filter, 0, 1791, 1791, 3571, 1791, 1170, 1790);
        Assert.Equal((0, 2), Assert.Single(filter.TakeDropped()));
        Assert.Empty(filter.TakeDropped());
    }

    [Fact]
    public void ARealStepIsShownOneReadingLate()
    {
        var filter = FanAndTemperature();
        var shown = Run(filter, 0, 900, 900, 1800, 1805, 1800);
        Shows([null, 900f, 900f, 1805f, 1800f], shown);
        Assert.Empty(filter.TakeDropped());
    }

    [Fact]
    public void ARampThatKeepsGoingIsFollowed()
    {
        Shows([800f, 1250f, 1250f, 1500f], After(800, 1000, 1250, 1500, 1500));
    }

    [Fact]
    public void WobbleAndTachStepsPassStraightThrough()
    {
        float?[] pump = [3000, 3060, 3000, 3060, 2910];
        Shows(pump, After(3000, pump));
    }

    [Fact]
    public void AFanStoppingAndStartingGetsThroughAfterOneReading()
    {
        Shows([1200f, 0f, 0f, 0f, 650f], After(1200, 0, 0, 0, 600, 650));
    }

    [Fact]
    public void SmallSpeedsUseTheRpmFloor_NotTheShare()
    {
        // 100 RPM is 50 % of 200 but under the 150 RPM floor: an ordinary step at low speed.
        Shows([300f], After(200, 300));
    }

    [Fact]
    public void AfterABlankReading_ASpeedIsShownOnceTwoReadingsAgree_OrAtOnceWhenItIsTheOldOne()
    {
        Shows([null, null, 3560f], After(1791, null, 3571, 3560));
        Shows([null, null, 1791f], After(1791, null, 3571, 1791)); // the doubled one never
        Shows([null, 1788f], After(1791, null, 1788));
    }

    [Fact]
    public void TheVeryFirstReading_WaitsForASecondOne()
    {
        Shows([null, null, 1788f], Run(FanAndTemperature(), 0, 3582, 1791, 1788));
        Shows([null, 1791f], Run(FanAndTemperature(), 0, 1788, 1791));
    }

    [Fact]
    public void NaNIsPassedOnAndStartsOver()
    {
        var filter = FanAndTemperature();
        Shows([null, 1791f], Run(filter, 0, 1791, 1791));
        Assert.True(float.IsNaN(filter.Filter(0, float.NaN)!.Value));
        Shows([null, 900f], Run(filter, 0, 900, 900));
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
    public void ACatalogThatOnlyGrew_DoesntBlankTheFans()
    {
        var filter = FanAndTemperature();
        Run(filter, 0, 1791, 1791);
        filter.SetSensors([Sensors[1], Sensors[0]]);
        Shows([1788f, 1788f, 1791f], Run(filter, 1, 1788, 3571, 1791));
    }

    [Fact]
    public void NewSensorsForgetEverySpeed()
    {
        var filter = FanAndTemperature();
        Run(filter, 0, 1791, 1791);
        filter.SetSensors([new SensorInfo("lianli:/LianLi/1/fan/0", "lianli:/LianLi/1", "Pump", SensorKind.Fan, "RPM", "lianli", null)]);
        Shows([null, 3000f], Run(filter, 0, 3000, 3000));
    }
}
