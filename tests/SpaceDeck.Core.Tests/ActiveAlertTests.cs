using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Tests;

/// <summary>An alert that is on: only readings that are clearly back end it.</summary>
public sealed class ActiveAlertTests
{
    private static readonly AlertRule Temperature = new() { SensorId = "t", WarningAbove = 80, CriticalAbove = 90 };
    private static readonly AlertRule Rail = new() { SensorId = "v", WarningBelow = 11.4, CriticalBelow = 11.04, WarningAbove = 12.6, CriticalAbove = 12.96 };
    private static readonly AlertRule Pump = new() { SensorId = "p", CriticalBelow = 200 };

    private static AlertTracker Raised(AlertRule rule, double value, AlertLevel level)
    {
        var tracker = new AlertTracker(rule.SensorId);
        for (var i = 0; i < AlertTracker.DefaultRaiseSamples; i++)
        {
            tracker.Update(rule, value, i);
        }

        Assert.Equal(level, tracker.Level);
        return tracker;
    }

    [Theory]
    [InlineData(85, AlertLevel.Warning)]
    [InlineData(95, AlertLevel.Critical)]
    public void MissingReadings_NeverEndIt(double value, AlertLevel level)
    {
        var tracker = Raised(Temperature, value, level);
        foreach (var missing in Enumerable.Repeat(new double?[] { null, double.NaN, double.PositiveInfinity, double.NegativeInfinity }, 50).SelectMany(m => m))
        {
            Assert.Null(tracker.Update(Temperature, missing, 100));
            Assert.Equal(level, tracker.Level);
        }

        // Good readings end it, but only as many in a row as without the gap: a gap among them starts the count again.
        for (var i = 0; i < AlertTracker.DefaultClearSamples - 1; i++)
        {
            Assert.Null(tracker.Update(Temperature, 60, 200));
        }

        Assert.Null(tracker.Update(Temperature, null, 201));
        for (var i = 0; i < AlertTracker.DefaultClearSamples - 1; i++)
        {
            Assert.Null(tracker.Update(Temperature, 60, 202));
        }

        Assert.Equal(new AlertTransition("t", level, AlertLevel.Normal, 60, 203), tracker.Update(Temperature, 60, 203));
    }

    [Fact]
    public void AStoppedPump_StaysCritical_WhenItsReadingIsLostToo()
    {
        var tracker = Raised(Pump, 0, AlertLevel.Critical);
        for (var i = 0; i < 600; i++)
        {
            Assert.Null(tracker.Update(Pump, null, 10 + i));
        }

        Assert.Equal(AlertLevel.Critical, tracker.Level);
    }

    /// <summary>A voltage that is too low: the way back has its margin above the limit, not below it.</summary>
    [Fact]
    public void ALowVoltage_EndsOnlyClearlyAboveItsLimit()
    {
        var tracker = Raised(Rail, 11.0, AlertLevel.Critical);
        for (var i = 0; i < 20; i++)
        {
            Assert.Null(tracker.Update(Rail, 11.2, 10)); // above 11.04, but within 2 % of it
        }

        Assert.Equal(AlertLevel.Critical, tracker.Level);
        for (var i = 0; i < 20; i++)
        {
            tracker.Update(Rail, 11.5, 20); // clearly no longer critical, but within 2 % of the warning at 11.4
        }

        Assert.Equal(AlertLevel.Warning, tracker.Level);
        for (var i = 0; i < 20; i++)
        {
            tracker.Update(Rail, 12.0, 30);
        }

        Assert.Equal(AlertLevel.Normal, tracker.Level);
    }
}
