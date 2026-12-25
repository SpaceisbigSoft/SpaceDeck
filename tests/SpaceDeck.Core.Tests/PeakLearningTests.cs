using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class PeakLearningTests
{
    private const float Limit = 30_000;

    [Fact]
    public void SustainedLevel_NothingUntilTheHoldIsCovered()
    {
        var level = new SustainedLevel(TimeSpan.FromSeconds(5));
        for (var t = 0; t < 5; t++)
        {
            Assert.Null(level.Add("fan", t * 1000, 1800, Limit));
        }

        Assert.Equal(1800, level.Add("fan", 5000, 1800, Limit));
    }

    [Fact]
    public void SustainedLevel_OneSampleSpikeNeverWins()
    {
        var level = new SustainedLevel(TimeSpan.FromSeconds(5));
        float? held = null;
        for (var t = 0; t <= 20; t++)
        {
            var value = t == 10 ? 3600f : 1790f;
            if (level.Add("fan", t * 1000, value, Limit) is { } h)
            {
                held = Math.Max(held ?? 0, h);
            }
        }

        Assert.Equal(1790, held);
    }

    [Fact]
    public void SustainedLevel_ALevelHeldForTheWholeWindowCounts()
    {
        var level = new SustainedLevel(TimeSpan.FromSeconds(5));
        for (var t = 0; t <= 10; t++)
        {
            level.Add("power", t * 1000, 80, 5000);
        }

        float? last = null;
        for (var t = 11; t <= 17; t++)
        {
            last = level.Add("power", t * 1000, 210, 5000);
        }

        Assert.Equal(210, last);
    }

    [Fact]
    public void SustainedLevel_DuplicateTimesAndUnusableReadings()
    {
        var level = new SustainedLevel(TimeSpan.FromSeconds(2));
        level.Add("a", 0, 100, Limit);
        level.Add("a", 0, 9999, Limit); // a second bar showing the same sensor: ignored
        level.Add("a", 1000, 100, Limit);
        Assert.Equal(100, level.Add("a", 2000, 100, Limit));
        Assert.Null(level.Add("a", 3000, float.NaN, Limit)); // starts over
        Assert.Null(level.Add("a", 4000, 100, Limit));
        Assert.Null(level.Add("a", 5000, 65535 * 1f, 30_000));
    }

    [Fact]
    public void FullSpeed_AverageOnceDutyHeldFullForTheWindow()
    {
        var learner = new FullSpeedLearner(TimeSpan.FromSeconds(10));
        float? full = null;
        for (var t = 0; t <= 10; t++)
        {
            full = learner.Add("fan", t * 1000, t % 2 == 0 ? 1780 : 1800, 100, Limit);
        }

        Assert.NotNull(full);
        Assert.InRange(full!.Value, 1789, 1791);
    }

    [Fact]
    public void FullSpeed_DutyBelowFullOrUnknownStartsOver()
    {
        var learner = new FullSpeedLearner(TimeSpan.FromSeconds(10));
        for (var t = 0; t < 9; t++)
        {
            learner.Add("fan", t * 1000, 1800, 100, Limit);
        }

        Assert.Null(learner.Add("fan", 9000, 1500, 80, Limit));
        Assert.Null(learner.Add("fan", 10_000, 1800, 100, Limit));
        Assert.Null(learner.Add("fan", 11_000, 1800, null, Limit));
    }

    /// <summary>A fan at 1,791 RPM whose header reports double for one reading in <paramref name="every"/>.</summary>
    private static float Misreading(int t, int every) => t % every == every / 2 ? 3582 : 1791;

    private static float Run(FullSpeedLearner learner, float stored, int seconds, Func<int, float> rpm)
    {
        for (var t = 0; t <= seconds; t++)
        {
            stored = learner.Learn("fan", t * 1000, rpm(t), 100, Limit, stored) ?? stored;
        }

        return stored;
    }

    [Fact]
    public void FullSpeed_ConstantReading_IsLearned() =>
        Assert.Equal(1791, Run(new FullSpeedLearner(), 0, 10, _ => 1791));

    [Fact]
    public void FullSpeed_OneReadingEvery5Seconds_IsLearned()
    {
        var learner = new FullSpeedLearner();
        float? full = null;
        for (var i = 0; i < 7; i++)
        {
            full = learner.Add("fan", i * 5010, 1791, 100, Limit);
        }

        Assert.Equal(1791, full);
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(5000)]
    public void SlowUpdateRate_TwoMisreadsInARow_TeachNothing(int pollMs)
    {
        var learner = new FullSpeedLearner();
        var level = new SustainedLevel();
        float stored = 0, highest = 0;
        for (var i = 0; i < 100; i++)
        {
            var rpm = i % 50 is 20 or 21 ? 3582f : 1791f;
            stored = learner.Learn("fan", i * (pollMs + 10L), rpm, 100, Limit, stored) ?? stored;
            highest = Math.Max(highest, level.Add("fan", i * (pollMs + 10L), rpm, Limit) ?? 0);
        }

        Assert.Equal(1791, stored);
        Assert.Equal(1791, highest);
    }

    [Fact]
    public void FullSpeed_LongPause_StartsOver()
    {
        var learner = new FullSpeedLearner();
        learner.Add("fan", 0, 1791, 100, Limit);
        learner.Add("fan", 1000, 1791, 100, Limit);
        Assert.Null(learner.Add("fan", 3_600_000, 1791, 100, Limit));
        Assert.Null(learner.Add("fan", 3_601_000, 1791, 100, Limit));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(5)]
    public void FullSpeed_SingleDoubledReadings_DontCount(int every) =>
        Assert.Equal(1791, Run(new FullSpeedLearner(), 0, 2157, t => Misreading(t, every)));

    [Fact]
    public void FullSpeed_WrongStoredSpeed_CorrectsItselfForAMisreadingFan()
    {
        Assert.Equal(1970, Run(new FullSpeedLearner(), 1970, 250, t => Misreading(t, 100))); // not enough readings yet
        Assert.Equal(1791, Run(new FullSpeedLearner(), 1970, 400, t => Misreading(t, 100)));
    }

    [Fact]
    public void FullSpeed_SteadyButSlower_KeepsItsStoredSpeed() // the pump: duty always 100 %, its speed set over USB
        => Assert.Equal(3300, Run(new FullSpeedLearner(), 3300, 2000, _ => 2000));

    [Fact]
    public void FullSpeed_FasterThanStored_IsRaised() =>
        Assert.Equal(3300, Run(new FullSpeedLearner(), 2000, 60, t => t < 20 ? 2000 : 3300));

    [Theory]
    [InlineData("lhm:/lpc/nct6687d/0/fan/5", "lhm:/lpc/nct6687d/0/control/5")]
    [InlineData("lhm:/gpu-nvidia/0/fan/1", "lhm:/gpu-nvidia/0/control/1")]
    [InlineData("lhm:/lpc/nct6687d/0/temperature/1", null)]
    public void ControlIdFor_SameChipAndIndex(string fan, string? control) =>
        Assert.Equal(control, FullSpeedLearner.ControlIdFor(fan));

    [Fact]
    public void Held_NotAcrossAGap()
    {
        var level = new SustainedLevel();
        level.Add("f", 1_000, 1500, 30_000);
        level.Add("f", 60_000, 1500, 30_000); // asleep in between
        Assert.Null(level.Add("f", 120_000, 1500, 30_000));

        var slow = new SustainedLevel();
        slow.Add("f", 5_000, 1500, 30_000);
        slow.Add("f", 10_000, 1500, 30_000);
        Assert.Equal(1500, slow.Add("f", 15_000, 1500, 30_000)); // the slowest update rate
    }

    [Fact]
    public void Held_BarsThatAskOneAfterTheOther_AreOneReading()
    {
        var level = new SustainedLevel();
        level.Add("f", 1_000, 1500, 30_000);
        level.Add("f", 1_004, 1500, 30_000);
        level.Add("f", 1_009, 1500, 30_000);
        Assert.Null(level.Add("f", 6_020, 1500, 30_000)); // two readings, not four
    }
}
