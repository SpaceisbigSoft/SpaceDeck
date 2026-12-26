namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// "Move groups to fill a wide window": in a window with room for more than the grid's 12 columns, the last groups of a
/// dashboard move into a free column on the right. A group is a set of tiles that sit side by side (no straight line
/// across the grid parts them), with the headings right above it. Pure: the same layout and width always give the same
/// result, and the saved layout is never changed.
/// </summary>
public static class GroupFlow
{
    /// <summary>Whole grid columns that fit a window this wide.</summary>
    public static int ColumnsFor(double widthPx) =>
        double.IsFinite(widthPx) ? (int)Math.Clamp((widthPx + GridLayout.GapPx) / GridLayout.ColumnPitchPx, 1, 1000) : GridLayout.Columns;

    /// <summary>
    /// Where each tile goes in <paramref name="columns"/> columns. Tiles keep their size and their place within the group;
    /// groups keep their order, down the first column and then down the next one. The first column stays as saved. The
    /// groups are split so that the page is as short as it can be; when that takes no moving, nothing moves.
    /// </summary>
    /// <param name="isHeading">Per tile: a text heading, which stays with the group below it.</param>
    public static IReadOnlyList<CellRect> Arrange(IReadOnlyList<CellRect> layout, IReadOnlyList<bool> isHeading, int columns)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(isHeading);
        if (columns <= GridLayout.Columns)
        {
            return layout;
        }

        var groups = Groups(layout, isHeading);
        if (groups.Count < 2)
        {
            return layout;
        }

        // The lowest page whose columns fit side by side. At the full height one column holds everything: as saved.
        var full = groups[^1].Bottom;
        for (var height = groups.Max(g => g.Bottom - g.Top); height < full; height++)
        {
            if (Split(groups, height, columns) is { } starts)
            {
                return Moved(layout, groups, starts);
            }
        }

        return layout;
    }

    private sealed record Group(int Top, int Bottom, int Left, int Right, List<int> Tiles);

    /// <summary>The groups, top to bottom.</summary>
    private static List<Group> Groups(IReadOnlyList<CellRect> layout, IReadOnlyList<bool> isHeading)
    {
        var groups = new List<Group>();
        List<int> tiles = [];
        var bottom = 0;
        foreach (var i in Enumerable.Range(0, layout.Count).OrderBy(i => layout[i].Row).ThenBy(i => layout[i].Col))
        {
            // A line above this tile parts it from the ones before, unless those are only its headings.
            if (tiles.Count > 0 && layout[i].Row >= bottom && !tiles.TrueForAll(t => isHeading[t]))
            {
                Close();
            }

            tiles.Add(i);
            bottom = Math.Max(bottom, layout[i].Bottom);
        }

        if (tiles.Count > 0)
        {
            Close();
        }

        return groups;

        void Close()
        {
            groups.Add(new Group(
                tiles.Min(t => layout[t].Row), tiles.Max(t => layout[t].Bottom), tiles.Min(t => layout[t].Col), tiles.Max(t => layout[t].Right), tiles));
            tiles = [];
        }
    }

    /// <summary>
    /// The first group of each column when every column is filled down to <paramref name="height"/> rows before the next
    /// begins; null when those columns are wider than the window or one is too tall.
    /// </summary>
    private static List<int>? Split(List<Group> groups, int height, int columns)
    {
        List<int> starts = [0];
        var top = 0; // the first column keeps the empty rows above its first group
        var left = 0;
        var right = 0;
        var used = 0;
        for (var g = 0; g < groups.Count; g++)
        {
            if (groups[g].Bottom - top > height)
            {
                if (g == starts[^1])
                {
                    return null;
                }

                starts.Add(g);
                used += right - left;
                top = groups[g].Top;
                left = groups[g].Left;
                right = groups[g].Right;
            }

            left = Math.Min(left, groups[g].Left);
            right = Math.Max(right, groups[g].Right);
            if (used + right - left > columns)
            {
                return null;
            }
        }

        return starts;
    }

    private static CellRect[] Moved(IReadOnlyList<CellRect> layout, List<Group> groups, List<int> starts)
    {
        var result = layout.ToArray();
        var free = groups.Take(starts.Count > 1 ? starts[1] : groups.Count).Max(g => g.Right);
        for (var c = 1; c < starts.Count; c++)
        {
            var column = groups[starts[c]..(c + 1 < starts.Count ? starts[c + 1] : groups.Count)];
            var left = column.Min(g => g.Left);
            var top = column[0].Top;
            foreach (var tile in column.SelectMany(g => g.Tiles))
            {
                result[tile] = layout[tile] with { Col = layout[tile].Col - left + free, Row = layout[tile].Row - top };
            }

            free += column.Max(g => g.Right) - left;
        }

        return result;
    }
}
