using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

public sealed class FullLoadTrackerTests
{
    private static bool Run(FullLoadTracker tracker, double? share, int fromSecond, int toSecond, int percent = 90)
    {
        var full = tracker.IsFull;
        for (var s = fromSecond; s <= toSecond; s++)
        {
            full = tracker.Update(share, percent, s * 1000L);
        }

        return full;
    }

    [Fact]
    public void OnAfterTenSeconds_OffAfterTenSecondsBelow85()
    {
        var tracker = new FullLoadTracker();
        Assert.False(Run(tracker, 0.9, 0, 9));
        Assert.True(Run(tracker, 0.9, 10, 10));
        Assert.True(Run(tracker, 0.85, 11, 60)); // between the two: stays
        Assert.True(Run(tracker, 0.84, 61, 70));
        Assert.False(Run(tracker, 0.84, 71, 71));
        Assert.False(Run(tracker, 0.89, 72, 120));
    }

    /// <summary>A game at 84, 87, 83 and 88 % showed "Full load" and "peak 100" in turns.</summary>
    [Fact]
    public void TheWords_ComeWithFullLoad_GoAtOnce_AndReturnOnlyAfterSecondsAtTheThreshold()
    {
        var tracker = new FullLoadTracker();
        Run(tracker, 0.95, 0, 9);
        Assert.False(tracker.HasWords);
        Run(tracker, 0.95, 10, 10);
        Assert.True(tracker.HasWords);

        var second = 11;
        bool Words(double? share)
        {
            var shown = tracker.HasWordsAt(share, 90); // the row asks before the reading is added
            tracker.Update(share, 90, second++ * 1000L);
            Assert.True(tracker.IsFull);
            Assert.True(!shown || tracker.HasWordsAt(share, 90));
            return shown;
        }

        Assert.Equal([true, false, false, false, false, false, false], new double?[] { 0.86, 0.84, 0.87, 0.83, 0.89, 0.91, 0.84 }.Select(Words));
        for (var i = 0; i < 60; i++)
        {
            Assert.False(Words(i % 2 == 0 ? 0.84 : 0.91));
        }

        Assert.Equal([false, false, false, false, false, false, true], new double?[] { 0.86, 0.9, 0.95, 0.9, 0.95, 0.9, 0.86 }.Select(Words)); // four seconds
        Assert.Equal([false, true], new double?[] { null, 0.86 }.Select(Words)); // one missed reading
        Run(tracker, 0.2, second, second + 10);
        Assert.False(tracker.IsFull || tracker.HasWords);
    }

    [Fact]
    public void AFanThatSlowsDown_IsNoLongerFullAfterFourSeconds()
    {
        var tracker = new FullLoadTracker();
        for (var s = 0; s <= 10; s++)
        {
            tracker.Update(1, 90, s * 1000L, isFan: true);
        }

        Assert.True(tracker.Update(0.89, 90, 11_000, isFan: true)); // a wobble
        Assert.True(tracker.Update(0.86, 90, 12_000, isFan: true)); // System Fan #3 on 2026-12-23: stayed blue for good
        Assert.True(tracker.Update(0.86, 90, 15_000, isFan: true));
        Assert.False(tracker.Update(0.86, 90, 16_000, isFan: true));
    }

    [Fact]
    public void ADipStartsTheTimeOver()
    {
        var tracker = new FullLoadTracker();
        Run(tracker, 1, 0, 9);
        Run(tracker, 0.89, 10, 10);
        Assert.False(Run(tracker, 1, 11, 20));
        Assert.True(Run(tracker, 1, 21, 21));

        Run(tracker, 0.2, 22, 31);
        Run(tracker, 0.86, 32, 32);
        Assert.True(Run(tracker, 0.2, 33, 42));
        Assert.False(Run(tracker, 0.2, 43, 43));
    }

    [Fact]
    public void TheSectionsThresholdMovesBoth()
    {
        var tracker = new FullLoadTracker();
        Assert.True(Run(tracker, 0.7, 0, 10, percent: 70));
        Assert.True(Run(tracker, 0.65, 11, 40, percent: 70));
        Assert.False(Run(tracker, 0.64, 41, 51, percent: 70));
    }

    [Fact]
    public void MissingReadings_EndItOnlyAfterTenSeconds()
    {
        var tracker = new FullLoadTracker();
        Run(tracker, 1, 0, 10);
        Assert.True(Run(tracker, null, 11, 20));
        Assert.False(Run(tracker, double.NaN, 21, 21));
        Assert.False(Run(tracker, 1, 22, 31));
        Assert.True(Run(tracker, 1, 32, 32));
    }

    [Fact]
    public void SleepStartsOver_AndAClockSetBackDoesNotEndIt()
    {
        var tracker = new FullLoadTracker();
        Run(tracker, 1, 0, 10);
        Assert.True(Run(tracker, 1, 5, 5));
        Assert.False(Run(tracker, 1, 5000, 5000));
        Assert.True(Run(tracker, 1, 5001, 5010));
    }

    [Fact]
    public void WorksAtTheSlowestUpdateRate_AndIgnoresTheSameTime()
    {
        var tracker = new FullLoadTracker();
        tracker.Update(1, 90, 0);
        Assert.False(tracker.Update(1, 90, 5000));
        Assert.False(tracker.Update(1, 90, 5000));
        Assert.True(tracker.Update(1, 90, 10_000));
    }

    [Fact]
    public void MissingAndLowReadingsInTurn_EndItToo()
    {
        var tracker = new FullLoadTracker();
        Run(tracker, 1, 0, 10);
        for (var s = 11; s <= 20; s++)
        {
            Assert.True(tracker.Update(s % 2 == 0 ? 0.1 : null, 90, s * 1000L));
        }

        Assert.False(tracker.Update(0.1, 90, 21_000));
    }

    [Fact]
    public void AStoppedFan_EndsItAtOnce_AndItStartsOver()
    {
        var tracker = new FullLoadTracker();
        Run(tracker, 1, 0, 10);
        Assert.False(tracker.Update(0, 90, 11_000, isStopped: true));
        Assert.False(Run(tracker, 1, 12, 21));
        Assert.True(Run(tracker, 1, 22, 22));
    }
}
