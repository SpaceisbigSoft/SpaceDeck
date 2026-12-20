using SpaceDeck.Core.History;

namespace SpaceDeck.Core.Tests;

public sealed class HistoryGapsTests
{
    private static int[] Breaks(params long[] times)
    {
        var usual = HistoryGaps.UsualStep(times);
        return [.. Enumerable.Range(0, times.Length).Where(i => HistoryGaps.IsBefore(times, i, usual))];
    }

    [Fact]
    public void SteadySamples_NoGap()
    {
        Assert.Empty(Breaks());
        Assert.Empty(Breaks(0));
        Assert.Empty(Breaks(0, 60_000));
        Assert.Empty(Breaks(0, 1000, 2100, 3000, 5000, 6000)); // one missed reading
    }

    [Fact]
    public void ANightOff_BreaksTheLineOnce() =>
        Assert.Equal([3], Breaks(0, 60_000, 120_000, 30_000_000, 30_060_000, 30_120_000));

    [Fact]
    public void JustOverThreeSteps_IsAGap()
    {
        Assert.Empty(Breaks(0, 60_000, 120_000, 300_000, 360_000));
        Assert.Equal([3], Breaks(0, 60_000, 120_000, 301_000, 361_000));
    }

    [Fact]
    public void SlowerUpdateRate_IsNotARowOfGaps() =>
        Assert.Equal([5], Breaks(0, 1000, 2000, 3000, 4000, 9000, 14_000, 19_000)); // only where it changed
}
