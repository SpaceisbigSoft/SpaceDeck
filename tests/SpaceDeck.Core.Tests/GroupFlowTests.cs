using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public class GroupFlowTests
{
    /// <summary>Two numbers across the whole width, then three narrower groups of 6, 6 and 4 columns.</summary>
    private static readonly CellRect[] Layout =
    [
        new(0, 0, 6, 4), new(6, 0, 6, 4),
        new(0, 4, 3, 4), new(3, 4, 3, 6), // side by side: one group
        new(2, 10, 6, 4),
        new(0, 15, 4, 5), // an empty row above it
    ];

    [Fact]
    public void AWindowWithoutRoomForMore_LeavesTheLayoutAsSaved()
    {
        Assert.Same(Layout, Arrange(Layout, 12));
        Assert.Equal(Layout, Arrange(Layout, 15)); // three free columns: no group fits
        Assert.Equal(12, GroupFlow.ColumnsFor(GridLayout.FullWidthPx));
        Assert.Equal(12, GroupFlow.ColumnsFor(GridLayout.FullWidthPx + GridLayout.ColumnPitchPx - 1));
        Assert.Equal(13, GroupFlow.ColumnsFor(GridLayout.FullWidthPx + GridLayout.ColumnPitchPx));
        Assert.Equal(12, GroupFlow.ColumnsFor(double.PositiveInfinity));
    }

    [Fact]
    public void LastGroupsMoveRight_WholeAndInOrder()
    {
        // Six free columns: only the last group fits there.
        Assert.Equal([.. Layout[..5], new CellRect(12, 0, 4, 5)], Arrange(Layout, 18));

        // Eight: the last two go together, with their places in the group and the empty row between them.
        Assert.Equal([.. Layout[..4], new CellRect(14, 0, 6, 4), new CellRect(12, 5, 4, 5)], Arrange(Layout, 20));
    }

    [Fact]
    public void AHeading_GoesWithTheGroupBelowIt()
    {
        CellRect[] layout = [new(0, 0, 12, 6), new(0, 6, 6, 1), new(0, 7, 6, 5)];
        var moved = GroupFlow.Arrange(layout, [false, true, false], 18);
        Assert.Equal([layout[0], new CellRect(12, 0, 6, 1), new CellRect(12, 1, 6, 5)], moved);
    }

    [Fact]
    public void AnyWidth_KeepsSizesOrderAndGaps_AndGivesTheSameResultEachTime()
    {
        var random = new Random(7);
        for (var run = 0; run < 200; run++)
        {
            var tiles = new List<TileSpec>();
            for (var i = 0; i < 12; i++)
            {
                var tile = new TileSpec { Type = WidgetType.Label, ColSpan = random.Next(1, 9), RowSpan = random.Next(1, 7) };
                (tile.Col, tile.Row) = GridLayout.FindFreeSpot(tiles, tile.ColSpan, tile.RowSpan);
                tiles.Add(tile);
            }

            var layout = tiles.Select(CellRect.Of).ToArray();
            for (var columns = 8; columns <= 48; columns += 5)
            {
                var result = Arrange(layout, columns);
                Assert.Equal(result, Arrange(layout, columns));
                Assert.Equal(layout.Select(t => (t.ColSpan, t.RowSpan)), result.Select(t => (t.ColSpan, t.RowSpan)));
                Assert.True(result.Max(t => t.Right) <= Math.Max(columns, GridLayout.Columns));
                Assert.True(result.Max(t => t.Bottom) <= layout.Max(t => t.Bottom));
                for (var a = 0; a < result.Count; a++)
                {
                    for (var b = a + 1; b < result.Count; b++)
                    {
                        Assert.False(result[a].Overlaps(result[b]));
                    }
                }
            }
        }
    }

    [Fact]
    public void ADashboardFromBefore_IsLocked_AndItsFileIsNotChanged()
    {
        const string old = """{ "id": "a", "name": "Main", "tiles": [] }""";
        var doc = DashboardRepository.Deserialize(old)!;
        Assert.Null(doc.MoveGroups);
        Assert.DoesNotContain("moveGroups", DashboardRepository.Serialize(doc), StringComparison.Ordinal);

        doc.MoveGroups = true;
        Assert.True(DashboardRepository.Deserialize(DashboardRepository.Serialize(doc))!.MoveGroups);
        Assert.True(doc.Clone("Copy").MoveGroups);
    }

    private static IReadOnlyList<CellRect> Arrange(CellRect[] layout, int columns) =>
        GroupFlow.Arrange(layout, new bool[layout.Length], columns);
}
