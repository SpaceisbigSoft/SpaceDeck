using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public sealed class ExtremeTimesTests
{
    [Fact]
    public void NotesWhenAnExtremeIsReached()
    {
        var times = new ExtremeTimes();
        times.Update(40, 40, 40, 1000);
        times.Update(50, 40, 50, 2000);
        times.Update(45, 40, 50, 3000);
        times.Update(50, 40, 50, 4000);
        Assert.Equal((1000, 2000), (times.MinAt, times.MaxAt));

        times.Update(44, 40, 61, 5000); // the frame with the 61 was skipped a moment ago
        Assert.Equal(5000, times.MaxAt);
    }

    [Fact]
    public void ReachedWhileTheAppWasClosed_ComesFromTheHistory()
    {
        var times = new ExtremeTimes();
        Assert.True(times.Update(45, 30, 71, 100_000));
        Assert.False(times.Update(46, 30, 71, 101_000)); // told once
        Assert.Equal((null, null), (times.MinAt, times.MaxAt));

        times.Fill(null, 90_000);
        times.Fill(80_000, 95_000);
        Assert.Equal((80_000, 90_000), (times.MinAt, times.MaxAt));

        // Away for a minute, and a new maximum meanwhile.
        Assert.True(times.Update(46, 30, 80, 200_000));
        Assert.Null(times.MaxAt);
        Assert.Equal(80_000, times.MinAt);
    }

    [Fact]
    public void AResetStartsBothOver()
    {
        var times = new ExtremeTimes();
        times.Update(40, 40, 40, 1000);
        times.Update(60, 40, 60, 2000);
        times.Update(50, 50, 50, 3000);
        Assert.Equal((3000, 3000), (times.MinAt, times.MaxAt));

        // Reset while at its highest: the number stays, the time doesn't.
        times.Update(60, 50, 60, 4000);
        times.Update(60, 60, 60, 5000);
        Assert.Equal((5000, 5000), (times.MinAt, times.MaxAt));

        // A reading that never changes: only the app knows about the reset.
        times.Restart();
        times.Update(60, 60, 60, 6000);
        Assert.Equal((6000, 6000), (times.MinAt, times.MaxAt));
        times.Update(60, 60, 60, 7000);
        Assert.Equal((6000, 6000), (times.MinAt, times.MaxAt));

        // The reset's frame came before the app was told that its request went out: its times stay.
        times.Update(50, 50, 60, 8000);
        times.Restart();
        times.Update(55, 50, 60, 9000);
        Assert.Equal((8000, 6000), (times.MinAt, times.MaxAt));
    }

    [Fact]
    public void AResetThatKeepsTheLowest_AsksForItsTimeAgain()
    {
        var times = new ExtremeTimes();
        times.Update(40, 40, 40, 1000);
        times.Update(60, 40, 60, 2000);
        Assert.True(times.Update(50, 40, 50, 3000)); // the 40 came again after the reset, in a frame that was skipped
        Assert.Equal((null, 3000), (times.MinAt, times.MaxAt));
        Assert.False(times.Update(50, 40, 50, 4000)); // told once
    }

    [Fact]
    public void NoRangeNoTimes_AndACorrectionKeepsThem()
    {
        var times = new ExtremeTimes();
        times.Update(null, float.NaN, null, 1000);
        times.Fill(1, 2);
        Assert.Equal((null, null), (times.MinAt, times.MaxAt));

        times.Update(10, 10, 10, 2000);
        times.Update(20, 10, 20, 3000);
        var copy = times.Copy();
        times.Convert(-20, -10, swapped: true);
        times.Update(-20, -20, -10, 4000);
        Assert.Equal((3000, 2000), (times.MinAt, times.MaxAt));
        Assert.Equal((2000, 3000), (copy.MinAt, copy.MaxAt));
    }

    [Fact]
    public void ATimeLostByAReset_IsLookedUpOnce()
    {
        var times = new ExtremeTimes();
        times.Update(40, 40, 40, 1000);
        times.Update(60, 40, 60, 2000);
        Assert.True(times.Update(45, 40, 50, 3000)); // the lowest stays, but since when?
        Assert.Null(times.MinAt);
        Assert.False(times.Update(46, 40, 50, 4000));
    }
}
