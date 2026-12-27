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

    /// <summary>45, 45, 62, 45 °C, one reading a second: the scale stays through the spike and after it.</summary>
    [Fact]
    public void RangeOf_ASpikeOfOneReading_LeavesTheScaleAlone()
    {
        float[] values = [45, 45, 45, 62, 45, 45];
        for (var count = 3; count <= values.Length; count++)
        {
            Assert.Equal((45, 45), RangeAfter(values, count));
        }
    }

    [Fact]
    public void RangeOf_ARealRise_CountsFromItsSecondReading()
    {
        float[] values = [45, 45, 45, 62, 63, 63];
        Assert.Equal((45, 45), RangeAfter(values, 4));
        Assert.Equal((45, 62), RangeAfter(values, 5));
        Assert.Equal((45, 63), RangeAfter(values, 6));
    }

    [Fact]
    public void RangeOf_AFirstReading_IsAllThereIs()
    {
        Assert.Equal((62, 62), SparklineScale.RangeOf([62]));
        Assert.Equal((62, 62), SparklineScale.RangeOf([float.NaN, 62]));
        Assert.Equal((45, 45), SparklineScale.RangeOf([45, float.NaN]));
        Assert.True(float.IsNaN(SparklineScale.RangeOf([float.NaN, float.NaN]).Min));
        Assert.True(float.IsNaN(SparklineScale.RangeOf([]).Max));
    }

    private static (float, float) RangeAfter(float[] values, int count)
    {
        var smooth = new float[count];
        SparklineScale.Smooth(values.AsSpan(0, count), smooth);
        return SparklineScale.RangeOf(smooth);
    }

    [Fact]
    public void Steady_HasRoundEnds_AndKeepsThemWhileTheReadingsStayInside()
    {
        var span = SparklineScale.For(SensorKind.Temperature);
        var first = SparklineScale.Steady(null, 36, 42, span);
        Assert.Equal((30, 45), first);
        for (var max = 42.0; max <= 45; max += 0.25)
        {
            Assert.Equal(first, SparklineScale.Steady(first, 35, max, span));
        }

        var wider = SparklineScale.Steady(first, 35, 88, span);
        Assert.Equal((20, 100), wider);
        Assert.Equal(wider, SparklineScale.Steady(wider, 35, 70, span)); // it cools down: not at once
        Assert.Equal(first, SparklineScale.Steady(wider, 36, 42, span)); // the peak has left the graph
    }

    [Theory]
    [InlineData(SensorKind.Fan, 0)]
    [InlineData(SensorKind.Load, 0)]
    [InlineData(SensorKind.Throughput, 0)]
    [InlineData(SensorKind.Throughput, 1.5e9)]
    [InlineData(SensorKind.Data, 7.1)]
    [InlineData(SensorKind.Voltage, 12.1)]
    [InlineData(SensorKind.Voltage, -12.1)]
    public void Steady_HasRoomForAFlatLine_AndNeverGoesBelowZeroForIt(SensorKind kind, double value)
    {
        var (low, high) = SparklineScale.Steady(null, value, value, SparklineScale.For(kind));
        Assert.True(low <= value && value < high, $"{low} {high}");
        Assert.True(value < 0 || low >= 0, $"{low} {high}");
    }
}
