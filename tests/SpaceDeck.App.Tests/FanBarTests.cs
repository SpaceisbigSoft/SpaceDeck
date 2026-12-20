using SpaceDeck.App.Controls;

namespace SpaceDeck.App.Tests;

public class FanBarTests
{
    [Theory]
    [InlineData(0, 10, 0)] // stopped: nothing lit
    [InlineData(-0.5, 10, 0)]
    [InlineData(double.NaN, 10, 0)]
    [InlineData(0.001, 10, 1)] // turning, however slowly: never looks stopped
    [InlineData(0.14, 10, 1)]
    [InlineData(0.25, 10, 3)] // halves round up
    [InlineData(0.5, 20, 10)]
    [InlineData(0.94, 10, 9)]
    [InlineData(0.96, 10, 10)]
    [InlineData(1, 50, 50)]
    [InlineData(1.7, 10, 10)] // past the known maximum: full, never more segments than there are
    [InlineData(double.PositiveInfinity, 10, 10)]
    [InlineData(0.5, 0, 0)]
    [InlineData(0.5, -3, 0)]
    public void LitSegments_ShowsTheFraction(double fraction, int segments, int expected) =>
        Assert.Equal(expected, FanBar.LitSegments(fraction, segments));
}
