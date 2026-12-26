using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Tests;

public class SensorAdvisoriesTests
{
    [Theory]
    [InlineData(0.0, 60.0, true)] // the stalled or unplugged fan driven at 60 %
    [InlineData(0.0, 30.0, true)]
    [InlineData(0.0, 20.0, false)] // parked on purpose (zero-rpm mode)
    [InlineData(0.0, 0.0, false)]
    [InlineData(850.0, 60.0, false)]
    [InlineData(0.0, null, false)] // no duty sensor: can't tell
    [InlineData(null, 60.0, false)]
    public void IsStalled_OnlyForZeroRpmWhileDriven(double? rpm, double? duty, bool expected) =>
        Assert.Equal(expected, SensorAdvisories.IsStalled(rpm, duty));

    [Theory]
    [InlineData(0.0, 0.0, true)]
    [InlineData(0.0, 29.0, true)]
    [InlineData(0.0, 30.0, false)] // stalled
    [InlineData(0.0, null, false)] // an empty header reads 0 too
    [InlineData(600.0, 20.0, false)]
    [InlineData(null, 0.0, false)]
    public void IsStoppedOnPurpose_NeedsALowDuty(double? rpm, double? duty, bool expected) =>
        Assert.Equal(expected, SensorAdvisories.IsStoppedOnPurpose(rpm, duty));

    [Fact]
    public void IsStalled_IgnoresNaN()
    {
        Assert.False(SensorAdvisories.IsStalled(double.NaN, 60));
        Assert.False(SensorAdvisories.IsStalled(0, double.NaN));
    }

    [Fact]
    public void CountMissed_ResetsOnAReadingAndSaturates()
    {
        Assert.Equal(1, SensorAdvisories.CountMissed(0, hasReading: false));
        Assert.Equal(3, SensorAdvisories.CountMissed(2, hasReading: false));
        Assert.Equal(0, SensorAdvisories.CountMissed(5, hasReading: true));
        Assert.Equal(int.MaxValue, SensorAdvisories.CountMissed(int.MaxValue, hasReading: false));
    }

    [Fact]
    public void IsStale_AfterThreeMissedReadingsOfASensorThatHadReadings()
    {
        var missed = 0;
        missed = SensorAdvisories.CountMissed(missed, hasReading: false);
        missed = SensorAdvisories.CountMissed(missed, hasReading: false);
        Assert.False(SensorAdvisories.IsStale(hadReading: true, missed));

        missed = SensorAdvisories.CountMissed(missed, hasReading: false);
        Assert.True(SensorAdvisories.IsStale(hadReading: true, missed));
    }

    [Fact]
    public void IsStale_NeverForASensorThatNeverReported() =>
        Assert.False(SensorAdvisories.IsStale(hadReading: false, 100));
}
