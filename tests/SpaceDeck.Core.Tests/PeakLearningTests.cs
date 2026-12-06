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

    [Theory]
    [InlineData("lhm:/lpc/nct6687d/0/fan/5", "lhm:/lpc/nct6687d/0/control/5")]
    [InlineData("lhm:/gpu-nvidia/0/fan/1", "lhm:/gpu-nvidia/0/control/1")]
    [InlineData("lhm:/lpc/nct6687d/0/temperature/1", null)]
    public void ControlIdFor_SameChipAndIndex(string fan, string? control) =>
        Assert.Equal(control, FullSpeedLearner.ControlIdFor(fan));
}
