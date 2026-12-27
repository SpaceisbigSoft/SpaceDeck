using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class CardColumnsTests
{
    [Theory]
    [InlineData(1072, 3)]
    [InlineData(924, 3)]
    [InlineData(923, 2)]
    [InlineData(850, 2)]
    [InlineData(612, 2)]
    [InlineData(611, 1)]
    [InlineData(200, 1)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(double.NaN, 1)]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(1e30, 100)]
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
}
