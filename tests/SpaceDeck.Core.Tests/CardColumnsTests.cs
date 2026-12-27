using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class CardColumnsTests
{
    [Theory]
    [InlineData(1624, 4)] // a 1920 px window
    [InlineData(1057, 3)] // 1356 px
    [InlineData(1027, 3)]
    [InlineData(1026, 2)]
    [InlineData(824, 2)] // 960 px
    [InlineData(676, 2)]
    [InlineData(675, 1)]
    [InlineData(200, 1)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(double.NaN, 1)]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(1e30, 100)] // never more
    public void Columns_AreAsManyAsFit(double width, int expected) => Assert.Equal(expected, CardColumns.CountFor(width));

    [Fact]
    public void ACard_GoesToTheShortestColumn_TheLeftOneWhenEqual()
    {
        var columns = CardColumns.Flow([400, 200, 300, 100, 100], 3);
        Assert.Equal([[0], [1, 3], [2, 4]], columns);
    }

    [Fact]
    public void OneColumn_KeepsTheOrder_AndNoCardsAreNoTrouble()
    {
        Assert.Equal([0, 1, 2], Assert.Single(CardColumns.Flow([10, 300, 20], 1)));
        Assert.Equal([0, 1], Assert.Single(CardColumns.Flow([10, 300], 0)));
        Assert.Equal(3, CardColumns.Flow([], 3).Count);
    }

    /// <summary>Heights that differ by rounding alone must not move a card.</summary>
    [Fact]
    public void RoundingNeverDecides() => Assert.Equal([[0, 2], [1]], CardColumns.Flow([100.2, 100, 50], 2));

    /// <summary>Within a column the device order stays, and every card is somewhere once.</summary>
    [Fact]
    public void EveryCard_IsThereOnce_InOrder()
    {
        var heights = Enumerable.Range(0, 40).Select(i => (double)((i * 137) % 400) + 60).ToList();
        for (var n = 1; n <= 6; n++)
        {
            var columns = CardColumns.Flow(heights, n);
            Assert.Equal(Enumerable.Range(0, 40), columns.SelectMany(c => c).Order());
            Assert.All(columns, c => Assert.Equal(c.Order(), c));
            var filled = columns.Select(c => c.Sum(i => heights[i] + CardColumns.Gap)).ToList();
            Assert.True(filled.Max() - filled.Min() <= heights.Max() + CardColumns.Gap);
        }
    }

    private static double Longest(IReadOnlyList<double> heights, IReadOnlyList<IReadOnlyList<int>> columns) => columns.Max(c => c.Sum(i => heights[i] + CardColumns.Gap));

    /// <summary>A Ryzen PC: with the flow the tall motherboard lands under another card, and two columns end halfway.</summary>
    [Fact]
    public void UntilTheUserMovesACard_TheColumnsAreAsEvenAsCanBe()
    {
        double[] heights = [470, 480, 330, 830, 200]; // processor, card, integrated graphics, motherboard, memory
        var columns = CardColumns.Balance(heights, 3);
        Assert.Equal(1178, Longest(heights, CardColumns.Flow(heights, 3)) - 30, 60.0);
        Assert.Equal(854, Longest(heights, columns)); // the motherboard alone
        Assert.Equal(0, columns[0][0]);
        Assert.Equal(columns.Select(c => c[0]).Order(), columns.Select(c => c[0]));
        Assert.All(columns, c => Assert.Equal(c.Order(), c));
        Assert.Equal([0, 1, 2, 3, 4], columns.SelectMany(c => c).Order());
    }

    /// <summary>A heading that wraps or a reading that is hidden moves no card; a better place by more than a row does.</summary>
    [Fact]
    public void ASmallChange_MovesNothing()
    {
        double[] heights = [470, 480, 330, 830, 200];
        var columns = CardColumns.Balance(heights, 3);
        for (var i = 0; i < heights.Length; i++)
        {
            foreach (var by in new[] { -130, -20, 20, 100 })
            {
                double[] changed = [.. heights];
                changed[i] += by;
                Assert.Same(columns, CardColumns.Balance(changed, 3, columns));
            }
        }

        heights[4] = 1500;
        Assert.NotSame(columns, CardColumns.Balance(heights, 3, columns));
        Assert.Equal(2, CardColumns.Balance(heights, 2, columns).Count);
    }

    [Fact]
    public void Balanced_IsNeverLongerThanTheFlow_AndQuick()
    {
        var random = new Random(7);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var n = 0; n < 60; n++)
        {
            var heights = Enumerable.Range(0, random.Next(0, 21)).Select(_ => (double)random.Next(150, 1200)).ToList();
            var count = random.Next(1, 7);
            var columns = CardColumns.Balance(heights, count);
            Assert.Equal(count, columns.Count);
            Assert.Equal(Enumerable.Range(0, heights.Count), columns.SelectMany(c => c).Order());
            Assert.True(Longest(heights, columns) <= Longest(heights, CardColumns.Flow(heights, count)));
        }

        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms"); // a slow machine still needs a few ms each
    }
}
