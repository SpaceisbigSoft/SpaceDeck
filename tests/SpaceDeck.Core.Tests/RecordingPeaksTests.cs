using SpaceDeck.Core.Replay;

namespace SpaceDeck.Core.Tests;

public class RecordingPeaksTests
{
    private sealed record Stat(string Name, double? Min, double? Max);

    private static string[] Names(IEnumerable<Stat> stats, int count = 3) =>
        RecordingPeaks.Highest(stats, s => s.Min, s => s.Max, count).Select(s => s.Name).ToArray();

    [Fact]
    public void Highest_LeavesOutSensorsThatNeverChanged()
    {
        Stat[] stats =
        [
            new("Thermal Sensor Critical High Limit", 85, 85),
            new("Thermal Sensor High Limit", 80, 80),
            new("CPU Package", 41, 78.5),
            new("GPU Core", 35, 66),
        ];

        Assert.Equal(new[] { "CPU Package", "GPU Core" }, Names(stats));
    }

    [Fact]
    public void Highest_OrdersByMaximumAndTakesCount()
    {
        Stat[] stats =
        [
            new("A", 30, 50),
            new("B", 30, 90),
            new("C", 30, 70),
            new("D", 30, 60),
        ];

        Assert.Equal(new[] { "B", "C", "D" }, Names(stats));
        Assert.Equal(new[] { "B" }, Names(stats, 1));
        Assert.Empty(Names(stats, 0));
    }

    [Fact]
    public void Highest_LeavesOutSensorsWithoutReadings()
    {
        Stat[] stats =
        [
            new("No data", null, null),
            new("NaN", double.NaN, double.NaN),
            new("Real", 40, 41),
        ];

        Assert.Equal(new[] { "Real" }, Names(stats));
    }

    [Fact]
    public void Highest_IsEmptyWhenEverySensorWasConstant() =>
        Assert.Empty(Names(new Stat[] { new("Limit", 85, 85), new("Other limit", 100, 100) }));

    [Theory]
    [InlineData(40.0, 40.5, true)]
    [InlineData(85.0, 85.0, false)]
    [InlineData(null, 50.0, false)]
    [InlineData(50.0, null, false)]
    public void Changed_IsTrueOnlyForARealRange(double? min, double? max, bool expected) =>
        Assert.Equal(expected, RecordingPeaks.Changed(min, max));
}
