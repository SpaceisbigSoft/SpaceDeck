using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Tests;

/// <summary>Alerts while hardware reads are late: never later than in 0.3.0, which took repeats for readings.</summary>
public sealed class AlertRepeatTests
{
    private static readonly AlertRule Rule = new() { WarningAbove = 80, CriticalAbove = 95 };
    private readonly AlertTracker _tracker = new("cpu");

    [Fact]
    public void AStuckReadAfterTheFirstHotOne_RaisesWithItsFirstRepeat()
    {
        _tracker.Update(Rule, 60, 0, 1000);
        _tracker.Update(Rule, 99, 1000, 1000);
        Assert.Equal(AlertLevel.Critical, _tracker.Repeat(Rule, 99, 2600)?.To);
    }

    [Fact]
    public void ReadsSlowerThanTheInterval_RaiseWithTheSecond_OthersWithTheThird()
    {
        _tracker.Update(Rule, 99, 0, 1000);
        Assert.Equal(AlertLevel.Critical, _tracker.Update(Rule, 99, 2000, 1000)?.To);

        var quick = new AlertTracker("gpu");
        quick.Update(Rule, 99, 0, 1000);
        Assert.Null(quick.Update(Rule, 99, 1100, 1000));
        Assert.NotNull(quick.Update(Rule, 99, 2200, 1000));

        var slowRate = new AlertTracker("board");
        slowRate.Update(Rule, 99, 0, 5000);
        Assert.Null(slowRate.Update(Rule, 99, 5100, 5000));
    }

    [Fact]
    public void ARepeat_EndsNothing_AndTakesNoCountAway()
    {
        Assert.Null(_tracker.Repeat(Rule, 99, 0)); // one alone is one
        _tracker.Repeat(Rule, 60, 1000);
        _tracker.Repeat(Rule, null, 1500);
        Assert.Equal(AlertLevel.Critical, _tracker.Repeat(Rule, 99, 2000)?.To);
        for (var i = 0; i < 50; i++)
        {
            Assert.Null(_tracker.Repeat(Rule, 60, 3000 + (i * 1000)));
        }

        Assert.Equal(AlertLevel.Critical, _tracker.Level);
    }
}
