using SpaceDeck.Core.History;

namespace SpaceDeck.Core.Tests;

public class HistoryBucketsTests
{
    private static HistoryTable Ramp(int rows, int start = 0)
    {
        var table = new HistoryTable(2);
        for (var i = 0; i < rows; i++)
        {
            table.Add(i * 1000L, [start + i, i % 2 == 0 ? float.NaN : 10]);
        }

        return table;
    }

    [Fact]
    public void Bucket_AveragesAndKeepsRange()
    {
        var result = HistoryBuckets.Bucket(Ramp(100), 0, 99_000, 10);

        Assert.Equal(10, result.Count);
        Assert.Equal(4.5f, result.Values[0][0]);
        Assert.Equal(0f, result.Min![0][0]);
        Assert.Equal(9f, result.Max![0][0]);
        Assert.Equal(10f, result.Values[0][1]); // NaN samples are skipped, not averaged as 0
        Assert.Equal(4500, result.Times[0]);
    }

    [Fact]
    public void Bucket_SmallTable_IsReturnedWithRange()
    {
        var result = HistoryBuckets.Bucket(Ramp(5), 0, 4000, 10);
        Assert.Equal(5, result.Count);
        Assert.NotNull(result.Min);
    }

    [Fact]
    public void Bucket_ZeroMaxPoints_ReturnsEverySample()
    {
        var table = Ramp(50);
        Assert.Same(table, HistoryBuckets.Bucket(table, 0, 49_000, 0));
    }

    [Fact]
    public void Bucket_CombinesExistingMinMax()
    {
        var table = new HistoryTable(1, withRange: true);
        table.Add(0, [5], [1], [9]);
        table.Add(1000, [7], [6], [20]);
        table.Add(5000, [3], [3], [3]);

        var result = HistoryBuckets.Bucket(table, 0, 5000, 2);
        Assert.Equal(2, result.Count);
        Assert.Equal(6f, result.Values[0][0]);
        Assert.Equal(1f, result.Min![0][0]);
        Assert.Equal(20f, result.Max![0][0]);
    }

    [Fact]
    public void Bucket_NothingCombined_StillMarksGaps()
    {
        var samples = new HistoryTable(1);
        foreach (var t in new long[] { 0, 1000, 2000, 60_000, 61_000 })
        {
            samples.Add(t, [1]);
        }

        var result = HistoryBuckets.Bucket(samples, 0, 61_000, 100);
        Assert.Equal(new long[] { 0, 1000, 2000, 3000, 60_000, 61_000 }, result.Times);
        Assert.True(float.IsNaN(result.Values[3][0]));
        Assert.True(float.IsNaN(result.Max![3][0]));
    }

    [Fact]
    public void Bucket_OneMissingHourIsAGap()
    {
        const long Hour = HourRollup.HourMs;
        var hours = new HistoryTable(1, withRange: true);
        hours.Add(0, [1], [0], [2]);
        hours.Add(2 * Hour, [1], [0], [2]);

        var result = HistoryBuckets.Bucket(hours, 0, 2 * Hour, 100, Hour);
        Assert.Equal(new[] { 0, Hour, 2 * Hour }, result.Times);
        Assert.True(float.IsNaN(result.Values[1][0]));
        Assert.Equal(2f, result.Max![2][0]);
    }

    [Fact]
    public void Bucket_UnevenSamples_AreNoGap()
    {
        // As many points as samples: a late sample skips a point, but the PC was on.
        var samples = new HistoryTable(1);
        for (var i = 0; i < 200; i++)
        {
            samples.Add((i * 1000) + (i % 7 * 90), [1]);
        }

        Assert.DoesNotContain(HistoryBuckets.Bucket(samples, 0, 199_300, 190).Values, row => float.IsNaN(row[0]));
    }

    [Fact]
    public void MergeSameTimes_PutsHalvesTogether()
    {
        var table = new HistoryTable(2, withRange: true);
        table.Add(0, [1, float.NaN]);
        table.Add(60, [2, float.NaN], [1, float.NaN], [3, float.NaN]);
        table.Add(60, [4, 7], [4, 6], [9, 8]);
        table.Add(120, [5, 5]);
        table.MergeSameTimes();

        Assert.Equal(new long[] { 0, 60, 120 }, table.Times);
        Assert.Equal(new[] { 3f, 7f }, table.Values[1]);
        Assert.Equal(new[] { 1f, 6f }, table.Min![1]);
        Assert.Equal(new[] { 9f, 8f }, table.Max![1]);
        Assert.Equal(new[] { 5f, 5f }, table.Max![2]);
    }

    [Fact]
    public void MergeSameTimes_OfThree_IsTheirMean_InAnyOrder()
    {
        foreach (var order in new float[][] { [1, 2, 9], [9, 1, 2], [2, 9, 1] })
        {
            var table = new HistoryTable(2, withRange: true);
            foreach (var value in order)
            {
                table.Add(60, [value, value == 9 ? float.NaN : value]);
            }

            table.MergeSameTimes();
            Assert.Equal(new[] { 4f, 1.5f }, Assert.Single(table.Values));
            Assert.Equal((1f, 9f), (table.Min![0][0], table.Max![0][0]));
        }
    }

    [Fact]
    public void MergeSameTimes_Empty()
    {
        var table = new HistoryTable(1, withRange: true);
        table.MergeSameTimes();
        Assert.Equal(0, table.Count);
    }

    [Fact]
    public void SortByTime_KeepsRowsTogether()
    {
        var table = new HistoryTable(1);
        table.Add(3, [3]);
        table.Add(1, [1]);
        table.Add(2, [2]);
        table.SortByTime();
        Assert.Equal(new long[] { 1, 2, 3 }, table.Times);
        Assert.Equal(new[] { 1f, 2f, 3f }, table.Values.Select(v => v[0]));
    }

    [Fact]
    public void ToColumns_TurnsNaNIntoNull()
    {
        var columns = HistoryTable.ToColumns([[1, float.NaN], [2, 4]], 2);
        Assert.Equal(new float?[] { 1, 2 }, columns[0]);
        Assert.Equal(new float?[] { null, 4 }, columns[1]);
    }
}
