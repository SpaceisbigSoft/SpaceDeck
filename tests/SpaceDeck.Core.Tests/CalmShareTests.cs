using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public sealed class CalmShareTests
{
    [Fact]
    public void TheFirstReadingAndTheOneAfterAGap_AreShownAtOnce()
    {
        var calm = new CalmShare();
        Assert.True(double.IsNaN(calm.Value));
        Assert.Equal(0.6, calm.Update(0.6, 1_000));
        Assert.True(double.IsNaN(calm.Update(double.NaN, 2_000)));
        Assert.Equal(0.3, calm.Update(0.3, 3_000));
        Assert.Equal(0.5, calm.Update(0.5, 60_000)); // after sleep
        Assert.Equal(0.4, calm.Update(0.4, 50_000)); // the clock was set back
    }

    [Fact]
    public void AWobble_HardlyMovesIt()
    {
        var calm = new CalmShare();
        calm.Update(0.5, 0);
        double low = 1, high = 0;
        for (var s = 1; s <= 60; s++)
        {
            var shown = calm.Update(s % 2 == 0 ? 0.55 : 0.45, s * 1000L);
            if (s > 10)
            {
                (low, high) = (Math.Min(low, shown), Math.Max(high, shown));
            }
        }

        Assert.InRange(high - low, 0, 0.03); // of a tenth
    }

    [Theory]
    [InlineData(0.1, 1.0, 5)]
    [InlineData(0.9, 0.0, 5)]
    [InlineData(0.5, 0.6, 4)]
    public void ARealChange_IsNearlyThereWithinSeconds(double from, double to, int seconds)
    {
        var calm = new CalmShare();
        calm.Update(from, 0);
        for (var s = 1; s <= seconds; s++)
        {
            calm.Update(to, s * 1000L);
        }

        Assert.InRange(Math.Abs(calm.Value - to), 0, 0.15);
        for (var s = seconds + 1; s <= seconds + 15; s++)
        {
            calm.Update(to, s * 1000L);
        }

        Assert.Equal(to, calm.Value); // and gets there
    }

    [Fact]
    public void TheSameTimeTwice_ChangesNothing()
    {
        var calm = new CalmShare();
        calm.Update(0.2, 0);
        var once = calm.Update(0.4, 1000);
        Assert.Equal(once, calm.Update(0.4, 1000), 10);
    }
}
