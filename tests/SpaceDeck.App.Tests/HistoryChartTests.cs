using SpaceDeck.App.Controls;

namespace SpaceDeck.App.Tests;

public class HistoryChartTests
{
    [Fact]
    public void NiceTicks_UsesRoundStepsAroundTheData()
    {
        var (ticks, lo, hi) = HistoryChart.NiceTicks(31, 68, 4);
        Assert.Equal([30, 40, 50, 60, 70], ticks);
        Assert.Equal(30, lo);
        Assert.Equal(70, hi);
    }

    [Fact]
    public void NiceTicks_HasNoRoundingErrorsInSmallSteps()
    {
        var (ticks, _, _) = HistoryChart.NiceTicks(1.1, 1.4, 3);
        Assert.Equal([1.1, 1.2, 1.3, 1.4], ticks);
    }

    [Theory]
    [InlineData(0, 100, 4)]
    [InlineData(-12.5, 3, 4)]
    [InlineData(0.998, 1.002, 4)]
    [InlineData(11.98, 12.04, 4)]
    [InlineData(1500, 1501, 4)]
    [InlineData(0, 5e9, 4)]
    [InlineData(45, 45, 4)] // a flat line
    [InlineData(0, 0, 4)]
    [InlineData(1e20, 1e20, 4)]
    [InlineData(-1e20, -1e20, 4)]
    [InlineData(3, 9, 0)]
    public void NiceTicks_CoversEveryReading(double lo, double hi, int count)
    {
        var (ticks, axisLo, axisHi) = HistoryChart.NiceTicks(lo, hi, count);
        Assert.True(axisLo <= lo && axisHi >= hi, $"{axisLo}..{axisHi} cuts off {lo}..{hi}");
        Assert.True(axisHi > axisLo); // the chart divides by this
        Assert.InRange(ticks.Length, 2, 8);
        Assert.All(ticks.Zip(ticks.Skip(1)), pair => Assert.True(pair.Second > pair.First));
    }

    [Theory]
    [InlineData(double.NaN, 5)]
    [InlineData(5, double.NaN)]
    [InlineData(double.NegativeInfinity, double.PositiveInfinity)]
    public void NiceTicks_WithoutARange_ShowsZeroToOne(double lo, double hi)
    {
        var (ticks, axisLo, axisHi) = HistoryChart.NiceTicks(lo, hi, 4);
        Assert.Equal(0, axisLo);
        Assert.Equal(1, axisHi);
        Assert.Equal([0, 0.25, 0.5, 0.75, 1], ticks);
    }
}
