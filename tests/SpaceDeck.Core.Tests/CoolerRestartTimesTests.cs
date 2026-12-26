using SpaceDeck.Core.Cooling;

namespace SpaceDeck.Core.Tests;

/// <summary>The restarts' ages, whatever happens to the PC's clock.</summary>
public class CoolerRestartTimesTests
{
    private const long Minute = 60_000;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;
    private const long Wall = 1_766_000_000_000;

    /// <summary>One restart after three hours of the PC being on, and the file it leaves.</summary>
    private static CoolerRestartTimes One()
    {
        var times = new CoolerRestartTimes();
        times.Look(Wall, 3 * Hour);
        times.Add();
        return times;
    }

    private static CoolerRestartTimes Reopened(CoolerRestartTimes times) => CoolerRestartTimes.Parse([.. times.Lines()])!;

    private static long Age(CoolerRestartTimes times) => times.NowUnixMs - Assert.Single(times.Restarts);

    [Theory]
    [InlineData(400 * Day)]
    [InlineData(-400 * Day)]
    [InlineData(6000)]
    [InlineData(-6000)]
    public void InOneRunOfThePc_OnlyRealTimeCounts(long jump)
    {
        foreach (var times in new[] { One(), Reopened(One()) })
        {
            Assert.True(times.Look(Wall + (5 * Minute) + jump, (3 * Hour) + (5 * Minute))); // to be written down
            Assert.Equal(5 * Minute, Age(times));
            Assert.Equal(Wall + (5 * Minute) + jump, times.NowUnixMs);
            Assert.False(times.Look(Wall + (6 * Minute) + jump, (3 * Hour) + (6 * Minute)));
            Assert.Equal(6 * Minute, Age(times));
        }
    }

    [Fact]
    public void ManySmallSteps_AreNoWayRound()
    {
        var times = One();
        for (var i = 1; i <= 1000; i++)
        {
            times.Look(Wall + (i * 5000), (3 * Hour) + (i * 1000)); // four seconds too much, a thousand times
            Assert.Equal(i * 1000, Age(times));
        }
    }

    [Fact]
    public void OverAPcRestart_TheClockCounts()
    {
        var times = Reopened(One());
        Assert.True(times.Look(Wall + (10 * Hour), 30_000));
        Assert.Equal(10 * Hour, Age(times));

        // A longer run later isn't taken for this one: it was written down again after ten minutes.
        times.Look(Wall + (10 * Hour) + (10 * Minute), 30_000 + (10 * Minute));
        times = Reopened(times);
        times.Look(Wall + (34 * Hour), 45_000);
        Assert.Equal(34 * Hour, Age(times));
    }

    /// <summary>An empty battery: Windows starts in 2021 and learns the time a minute later.</summary>
    [Fact]
    public void AClockThatStartsWrong_AndIsPutRight()
    {
        var times = Reopened(One());
        var wrong = Wall - (5 * 365 * Day);
        times.Look(wrong, 30_000);
        Assert.Equal(30_000, Age(times)); // before the PC started: more isn't known
        times.Look(Wall + (30 * Hour), 90_000);
        Assert.Equal(90_000, Age(times)); // it may as well be wrong now
        times.Look(Wall + (30 * Hour) + (10 * Minute), 90_000 + (10 * Minute));
        times = Reopened(times);
        times.Look(Wall + (55 * Hour), 30_000);
        Assert.InRange(Age(times), 24 * Hour, 26 * Hour);
    }

    /// <summary>It was wrong when the restart was written down, or stays wrong: from the PC's start on, real time counts.</summary>
    [Fact]
    public void AClockThatStaysEarlier_HoldsForADayAtMost()
    {
        var times = Reopened(One());
        var earlier = Wall - (400 * Day);
        times.Look(earlier, 30_000);
        Assert.True(times.Look(earlier + (10 * Minute), 30_000 + (10 * Minute)));
        times = Reopened(times);
        times.Look(earlier + (25 * Hour), 20_000);
        Assert.InRange(Age(times), 24 * Hour, 26 * Hour);
    }

    /// <summary>The PC started five hours ahead (another system set its clock) and Windows corrects it: the shorter age counts.</summary>
    [Fact]
    public void AClockThatStartsAhead_AndIsPutRight()
    {
        var times = Reopened(One());
        times.Look(Wall + (7 * Hour), 30_000);
        times.Look(Wall + (2 * Hour) + Minute, 30_000 + Minute);
        Assert.Equal((2 * Hour) + Minute, Age(times));
    }

    [Fact]
    public void OnlyADaysWorthIsKept()
    {
        var times = One();
        for (var i = 1; i <= CoolerRestartRules.PerDay + 2; i++)
        {
            times.Look(Wall + (i * Hour), (3 + i) * Hour);
            times.Add();
        }

        var last = Enumerable.Range(3, CoolerRestartRules.PerDay).Select(i => Wall + (i * Hour));
        var next = CoolerRestartRules.PerDay + 3;
        Assert.Equal(last, Reopened(times) is var r && r.Look(Wall + (next * Hour), (3 + next) * Hour) is false ? r.Restarts : []);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1766000000000\nx")]
    [InlineData("1766")]
    [InlineData("looked 1766000000000 5")]
    [InlineData("1766000000000\nlooked 1766000000000")]
    [InlineData("1766000000000\nlooked 1766000000000 -5")]
    [InlineData("1766000000000\nlooked 1766000000000 5\nlooked 1766000000000 5")]
    public void AnythingElseInTheFile_IsRefused(string file) => Assert.Null(CoolerRestartTimes.Parse(file.Split('\n')));

    /// <summary>
    /// Whatever the clock does while the service runs, and over PC restarts with a clock that is right by then, no age is
    /// ever longer than the real one, and after a day of the PC being on none is short any more.
    /// </summary>
    [Fact]
    public void AgesAreNeverTooLong()
    {
        var random = new Random(11);
        for (var round = 0; round < 300; round++)
        {
            var times = One();
            long real = 0, uptime = 3 * Hour, offset = 0;
            for (var step = 0; step < 200; step++)
            {
                switch (random.Next(12))
                {
                    case 0: // the clock is set
                        offset = random.Next(3) == 0 ? 0 : random.NextInt64(-900, 900) * Day / 10;
                        break;
                    case 1: // the service starts again
                        times = Reopened(times);
                        break;
                    case 2: // the PC was off, and Windows' clock is as wrong as before
                        var off = random.NextInt64(10 * Hour);
                        times.Look(Wall + real + offset, uptime);
                        times = Reopened(times);
                        (real, uptime) = (real + off + 30_000, 30_000);
                        break;
                    default:
                        var time = random.NextInt64(1000, 20 * Minute);
                        (real, uptime) = (real + time, uptime + time);
                        break;
                }

                times.Look(Wall + real + offset, uptime);
                Assert.InRange(Age(times), 0, real + CoolerRestartTimes.JumpMs);
            }

            real += Day;
            times.Look(Wall + real + offset, uptime + Day);
            Assert.True(Age(times) >= Day);
        }
    }
}
