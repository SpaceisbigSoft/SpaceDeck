using SpaceDeck.Core.History;

namespace SpaceDeck.Core.Tests;

public class HourRollupTests
{
    private const long Hour = HourRollup.HourMs;

    [Fact]
    public void Build_KeepsLowestAverageHighestPerHour()
    {
        var minutes = new HistoryTable(2, withRange: true);
        minutes.Add(0, [10, float.NaN], [5, float.NaN], [12, float.NaN]);
        minutes.Add(60_000, [20, 7], [8, 6], [30, 9]);
        minutes.Add(Hour + 60_000, [1, 2], [1, 2], [1, 2]);

        var hours = HourRollup.Build(minutes);

        Assert.Equal(new[] { 0L, Hour }, hours.Times);
        Assert.Equal(5f, hours.Min![0][0]);
        Assert.Equal(15f, hours.Values[0][0]);
        Assert.Equal(30f, hours.Max![0][0]);
        Assert.Equal(7f, hours.Values[0][1]); // a minute without a reading is skipped, not averaged as 0
        Assert.Equal(6f, hours.Min![0][1]);
        Assert.Equal(9f, hours.Max![0][1]);
        Assert.Equal(1f, hours.Values[1][0]);
    }

    [Fact]
    public void Build_NoReadingInAnHour_IsNaN()
    {
        var minutes = new HistoryTable(1, withRange: true);
        minutes.Add(5 * Hour, [float.NaN], [float.NaN], [float.NaN]);

        var hours = HourRollup.Build(minutes);

        Assert.Equal(5 * Hour, Assert.Single(hours.Times));
        Assert.True(float.IsNaN(hours.Values[0][0]));
        Assert.True(float.IsNaN(hours.Min![0][0]));
        Assert.True(float.IsNaN(hours.Max![0][0]));
    }

    [Fact]
    public void Build_UnsortedOrValueOnlyRows()
    {
        var minutes = new HistoryTable(1);
        minutes.Add(Hour + 1000, [4]);
        minutes.Add(Hour, [2]);

        var hours = HourRollup.Build(minutes);

        Assert.Equal(Hour, Assert.Single(hours.Times));
        Assert.Equal(3f, hours.Values[0][0]);
        Assert.Equal(2f, hours.Min![0][0]);
        Assert.Equal(4f, hours.Max![0][0]);
    }

    [Fact]
    public void Missing_IsOnlyWhatIsNotSaved()
    {
        var built = new HistoryTable(2, withRange: true);
        built.Add(0, [1, 2], [0, 1], [2, 3]);
        built.Add(Hour, [3, 4], [2, 3], [4, 5]);
        built.Add(2 * Hour, [5, float.NaN]);
        var saved = new HistoryTable(2, withRange: true);
        saved.Add(0, [1, float.NaN]);
        saved.Add(2 * Hour, [5, float.NaN]);

        var missing = HourRollup.Missing(built, saved);

        Assert.Equal(new[] { 0L, Hour }, missing.Times);
        Assert.Equal(new[] { float.NaN, 2f }, missing.Values[0]);
        Assert.Equal(new[] { float.NaN, 1f }, missing.Min![0]);
        Assert.Equal(new[] { 4f, 5f }, missing.Max![1]);
    }

    [Fact]
    public void Build_Empty() => Assert.Equal(0, HourRollup.Build(new HistoryTable(3, withRange: true)).Count);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3_599_999, 0)]
    [InlineData(3_600_000, 3_600_000)]
    [InlineData(-1, -3_600_000)]
    public void HourStart_FloorsToTheHour(long time, long expected) => Assert.Equal(expected, HourRollup.HourStart(time));

    [Fact]
    public void AMinuteGivenTwice_AfterAClockSetBack_CountsOnce()
    {
        var minutes = new HistoryTable(2, withRange: false);
        minutes.Add(0, [1, float.NaN]);
        minutes.Add(60_000, [2, 5]);
        minutes.Add(60_000, [3, float.NaN]);
        Assert.Equal([2, 1], Assert.Single(HourRollup.MinuteCounts(minutes)));
    }
}
