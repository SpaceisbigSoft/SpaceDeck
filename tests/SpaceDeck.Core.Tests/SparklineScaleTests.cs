using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public class SparklineScaleTests
{
    [Fact]
    public void Fit_WidensATemperatureWobbleToTenDegreesAroundItsMiddle()
    {
        var (low, high) = SparklineScale.Fit(40.5, 41, SparklineScale.For(SensorKind.Temperature));

        Assert.Equal(35.75, low, 6);
        Assert.Equal(45.75, high, 6);
    }

    [Fact]
    public void Fit_KeepsARangeThatIsAlreadyWideEnough()
    {
        var (low, high) = SparklineScale.Fit(35, 80, SparklineScale.For(SensorKind.Temperature));

        Assert.Equal(35, low);
        Assert.Equal(80, high);
    }

    [Fact]
    public void Fit_PumpUsesTheLargerOfTheAbsoluteAndFractionalMinimum()
    {
        // 10 % of 2,977 rpm (297.7) is below the 300 rpm minimum.
        var (low, high) = SparklineScale.Fit(2884, 2977, SparklineScale.For(SensorKind.Fan));
        Assert.Equal(300, high - low, 6);

        // A fast fan: 10 % of 6,000 rpm wins.
        (low, high) = SparklineScale.Fit(5950, 6000, SparklineScale.For(SensorKind.Fan));
        Assert.Equal(600, high - low, 6);
    }

    [Fact]
    public void Fit_StaysAboveTheFloor()
    {
        var (low, high) = SparklineScale.Fit(1, 3, SparklineScale.For(SensorKind.Load));

        Assert.Equal(0, low);
        Assert.Equal(25, high, 6);
    }

    [Fact]
    public void Fit_IgnoresTheFloorForDataAlreadyBelowIt()
    {
        var (low, high) = SparklineScale.Fit(-2, -1, new SparklineSpan(10, 0, 0));

        Assert.Equal(-6.5, low, 6);
        Assert.Equal(3.5, high, 6);
    }

    [Fact]
    public void Fit_TightSpanLeavesTheDataAlone()
    {
        var (low, high) = SparklineScale.Fit(1.488, 1.496, SparklineSpan.Tight);

        Assert.Equal(1.488, low);
        Assert.Equal(1.496, high);
    }

    [Fact]
    public void For_UnknownKindsFitTightly() =>
        Assert.Equal(SparklineSpan.Tight, SparklineScale.For(SensorKind.Data));

    [Fact]
    public void Smooth_RemovesOneSampleSpikesButKeepsSteps()
    {
        float[] values = [40, 40, 90, 40, 40, 50, 50, 50];
        var result = new float[values.Length];

        SparklineScale.Smooth(values, result);

        Assert.Equal(new float[] { 40, 40, 40, 40, 40, 50, 50, 50 }, result);
    }

    [Fact]
    public void Smooth_KeepsTheEndsAndPointsNextToGaps()
    {
        float[] values = [10, 30, 20, float.NaN, 70, 50, 99];
        var result = new float[values.Length];

        SparklineScale.Smooth(values, result);

        Assert.Equal(10, result[0]);
        Assert.Equal(20, result[1]);
        Assert.Equal(20, result[2]);
        Assert.True(float.IsNaN(result[3]));
        Assert.Equal(70, result[4]);
        Assert.Equal(70, result[5]);
        Assert.Equal(99, result[6]); // the newest reading is drawn as it is
    }

    [Fact]
    public void Smooth_RejectsAShortResult() =>
        Assert.Throws<ArgumentException>(() => SparklineScale.Smooth(new float[3], new float[2]));
}
