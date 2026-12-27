using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

/// <summary>A dashboard fitted to its window: how many columns it stretches, and tiles that show more rows than they are saved with.</summary>
public class GridFitTests
{
    /// <summary>Four tiles of three columns, then one across.</summary>
    private static readonly CellRect[] Main = [new(0, 0, 3, 4), new(3, 0, 3, 4), new(6, 0, 3, 4), new(9, 0, 3, 4), new(0, 4, 12, 5)];

    /// <summary>Two groups, then three, then a chart: the "Parts" dashboard.</summary>
    private static readonly CellRect[] Parts =
        [new(0, 0, 6, 7), new(6, 0, 6, 7), new(0, 7, 4, 5), new(4, 7, 4, 5), new(8, 7, 4, 5), new(0, 12, 12, 4), new(0, 16, 5, 2), new(5, 16, 7, 2)];

    [Fact]
    public void ANarrowWindow_LeavesNoColumnEmpty()
    {
        Assert.Equal(6, GridLayout.ColumnsToFill(Main, 7, new int[Main.Length])); // two and two; a seventh column would stay empty
        Assert.Equal(6, GridLayout.ColumnsToFill(Main, 6, new int[Main.Length]));
        Assert.Equal(4, GridLayout.ColumnsToFill(Parts, 7, new int[Parts.Length])); // one group a line anyway
        Assert.Equal(7, GridLayout.ColumnsToFill([], 7, []));
        Assert.Equal(1, GridLayout.ColumnsToFill(Main, 0, new int[Main.Length]));
        foreach (var layout in new[] { Main, Parts })
        {
            for (var fitting = 1; fitting < 12; fitting++)
            {
                var columns = GridLayout.ColumnsToFill(layout, fitting, new int[layout.Length]);
                Assert.InRange(columns, 1, fitting);
                Assert.True(GridLayout.Reflow(layout, columns).Max(c => c.Bottom) <= GridLayout.Reflow(layout, fitting).Max(c => c.Bottom)); // never a longer page
            }
        }
    }

    /// <summary>Seven columns are as long as ten only while the second tile has its saved five rows.</summary>
    [Fact]
    public void ATileThatIsShownHigher_CountsForTheLengthOfThePage()
    {
        CellRect[] layout = [new(0, 0, 6, 4), new(6, 0, 4, 5), new(0, 4, 3, 6)];
        Assert.Equal((7, 10), (GridLayout.ColumnsToFill(layout, 10, [0, 0, 0]), GridLayout.ColumnsToFill(layout, 10, [0, 7, 0])));
    }

    [Fact]
    public void WhatLiesBelowAGrownTile_MovesDownByAsMuch()
    {
        var shown = GridLayout.Grow(Parts, [0, 0, 6, 0, 0, 0, 0, 0]);
        Assert.Equal([Parts[0], Parts[1], new(0, 7, 4, 6), Parts[3], Parts[4], new(0, 13, 12, 4), new(0, 17, 5, 2), new(5, 17, 7, 2)], shown);
        Assert.Equal(Parts, GridLayout.Grow(Parts, [1, 1, 1, 1, 1, 1, 1, 1])); // it only ever gets higher

        // Two side by side: the one that grows most counts, not both.
        Assert.Equal(12 + 3, GridLayout.Grow(Parts, [0, 0, 6, 8, 0, 0, 0, 0])[5].Row);

        // One below the other: both.
        CellRect[] column = [new(0, 0, 4, 2), new(0, 2, 4, 2), new(0, 4, 4, 2)];
        Assert.Equal([new(0, 0, 4, 3), new(0, 3, 4, 4), new(0, 7, 4, 2)], GridLayout.Grow(column, [3, 4, 0]));
    }

    [Fact]
    public void GrownTiles_NeverOverlapAnything()
    {
        var random = new Random(10);
        for (var run = 0; run < 500; run++)
        {
            var tiles = new List<TileSpec>();
            for (var i = 0; i < 12; i++)
            {
                var tile = new TileSpec { Type = WidgetType.Label, ColSpan = random.Next(1, 9), RowSpan = random.Next(1, 7) };
                (tile.Col, tile.Row) = GridLayout.FindFreeSpot(tiles, tile.ColSpan, tile.RowSpan);
                tiles.Add(tile);
            }

            var layout = tiles.Select(CellRect.Of).ToArray();
            var needed = layout.Select(_ => random.Next(3) == 0 ? random.Next(1, 40) : 0).ToArray();
            var shown = GridLayout.Grow(layout, needed);
            for (var a = 0; a < shown.Count; a++)
            {
                Assert.Equal((layout[a].Col, layout[a].ColSpan, Math.Max(layout[a].RowSpan, needed[a])), (shown[a].Col, shown[a].ColSpan, shown[a].RowSpan));
                Assert.True(shown[a].Row >= layout[a].Row);
                Assert.DoesNotContain(shown.Skip(a + 1), other => other.Overlaps(shown[a]));
            }
        }
    }

    [Fact]
    public void AFanThatDropsOut_TakesNoRoomAway_ForAWhile()
    {
        var held = new HeldRows();
        var start = new DateTime(2026, 1, 1);
        bool Update(int needed, double seconds, string setup = "a", bool isWaiting = false) => held.Update(needed, setup, isWaiting, start.AddSeconds(seconds));

        Assert.True(Update(7, 0));
        Assert.False(Update(6, 10));
        Assert.True(held.IsHolding);
        Assert.False(Update(7, 15)); // back again: the time starts over
        Assert.False(held.IsHolding);
        Assert.False(Update(6, 20));
        Assert.False(Update(6, 79));
        Assert.Equal(7, held.Rows);
        Assert.True(Update(6, 80));
        Assert.Equal((6, false), (held.Rows, held.IsHolding));

        // A new fan: at once.
        Assert.True(Update(8, 81));

        // No sensors at all says nothing about the rows, however long it takes.
        Assert.False(Update(1, 82, isWaiting: true));
        Assert.False(Update(1, 900, isWaiting: true));
        Assert.False(Update(1, 950));
        Assert.Equal(8, held.Rows);

        // The user's own change counts at once.
        Assert.True(Update(5, 951, setup: "b"));
        Assert.Equal(5, held.Rows);
    }

    /// <summary>Eight rows, then seven, then four: each step down waits its own minute, so the seventh row isn't gone after a second.</summary>
    [Fact]
    public void EveryFurtherDrop_WaitsAMinuteOfItsOwn()
    {
        var held = new HeldRows();
        var start = new DateTime(2026, 1, 1);
        int After(double seconds, int needed)
        {
            held.Update(needed, "a", isWaiting: false, start.AddSeconds(seconds));
            return held.Rows;
        }

        Assert.Equal([8, 8, 8, 7, 7, 4], [After(0, 8), After(0, 7), After(59, 4), After(60, 4), After(118, 4), After(119, 4)]);
        Assert.False(held.IsHolding);

        // Up again in between: only what is higher still counts on.
        Assert.Equal([9, 9, 9, 6, 6], [After(200, 9), After(210, 3), After(220, 6), After(270, 6), After(400, 6)]);
    }
}
