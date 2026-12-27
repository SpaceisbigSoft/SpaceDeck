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

    /// <summary>Rows that only mark a late read, every second one or three in a row all the time, and one long stall.</summary>
    [Fact]
    public void ShortMisses_DontBreakTheLine_LongOnesDo()
    {
        static float?[] Row(int count, Func<int, bool> isRead) => [.. Enumerable.Range(0, count).Select(i => isRead(i) ? 50f : (float?)null)];
        static int BreaksOf(float?[] values)
        {
            long[] times = [.. Enumerable.Range(0, values.Length).Select(i => i * 1000L)];
            var table = new HistoryTable(1);
            for (var i = 0; i < times.Length; i++)
            {
                table.Add(times[i], [values[i] ?? float.NaN]);
            }

            var lines = new HistoryLines();
            lines.Add(table, 0, false);
            var drawn = lines.Build(new HistorySources([new HistorySource("a")]), ["a"], 0, times[^1], 600).Lines[0].Points.Count(p => p.IsGap);
            var (joinedTimes, joined) = HistoryGaps.WithoutShortMisses(times, values);
            Assert.Equal((times[0], times[^1], joinedTimes.Length), (joinedTimes[0], joinedTimes[^1], joined.Length));
            Assert.Equal(drawn > 0, joined.Contains(null)); // the small graphs say the same
            return drawn;
        }

        Assert.Equal(0, BreaksOf(Row(301, i => i % 2 == 0)));
        Assert.Equal(0, BreaksOf(Row(301, i => i % 4 == 0)));
        Assert.Equal(0, BreaksOf(Row(301, i => i is < 100 or > 101)));
        Assert.Equal(1, BreaksOf(Row(301, i => i is < 100 or > 106)));
    }

    [Fact]
    public void SlowerUpdateRate_IsNotARowOfGaps() =>
        Assert.Equal([5], Breaks(0, 1000, 2000, 3000, 4000, 9000, 14_000, 19_000)); // only where it changed
}
