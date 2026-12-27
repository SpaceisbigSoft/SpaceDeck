namespace SpaceDeck.Core.Dashboards;

/// <summary>A tile's place on the grid, in cells.</summary>
public readonly record struct CellRect(int Col, int Row, int ColSpan, int RowSpan)
{
    public int Right => Col + ColSpan;

    public int Bottom => Row + RowSpan;

    public bool Overlaps(CellRect other) =>
        Col < other.Right && other.Col < Right && Row < other.Bottom && other.Row < Bottom;

    public static CellRect Of(TileSpec tile) => new(tile.Col, tile.Row, tile.ColSpan, tile.RowSpan);
}

/// <summary>
/// Pure layout rules for the dashboard grid: 12 columns, fixed-height rows growing downward, no overlaps.
/// Kept free of WPF so it can be unit-tested.
/// </summary>
public static class GridLayout
{
    public const int Columns = 12;

    /// <summary>Row height in device-independent pixels (the panel uses the same numbers).</summary>
    public const int RowHeightPx = 36;

    public const int GapPx = 12;

    public const int RowPitchPx = RowHeightPx + GapPx;

    /// <summary>
    /// The usual column width in device-independent pixels: how many columns fit a window goes by it, and screen layouts have
    /// exactly it. In the new look the columns of any other dashboard then stretch to the width that is there.
    /// </summary>
    public const int ColumnWidthPx = 74;

    public const int ColumnPitchPx = ColumnWidthPx + GapPx;

    /// <summary>Width of the full 12-column grid.</summary>
    public const int FullWidthPx = (Columns * ColumnPitchPx) - GapPx;

    /// <summary>
    /// Lowest top row a tile may have. Far beyond any real dashboard; keeps <c>Row + RowSpan</c> from overflowing and the
    /// free-spot scans short when a file says <c>"row": 2147483647</c>.
    /// </summary>
    public const int MaxRow = 10_000;

    /// <summary>The most rows a tile has.</summary>
    public const int MaxRowSpan = 40;

    /// <summary>Keeps a tile inside the grid and at least its widget's minimum size.</summary>
    public static void Clamp(TileSpec tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var (minCols, minRows) = TileSpec.MinimumSize(tile.Type);
        tile.ColSpan = Math.Clamp(tile.ColSpan, Math.Min(minCols, Columns), Columns);
        tile.RowSpan = Math.Clamp(tile.RowSpan, minRows, MaxRowSpan);
        tile.Col = Math.Clamp(tile.Col, 0, Columns - tile.ColSpan);
        tile.Row = Math.Clamp(tile.Row, 0, MaxRow);
    }

    /// <summary>
    /// Makes room for <paramref name="anchor"/> (just moved or resized): every tile it now overlaps is pushed
    /// down, cascading to whatever those land on. The anchor itself never moves.
    /// </summary>
    public static void ResolveCollisions(IList<TileSpec> tiles, TileSpec anchor)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(anchor);
        Clamp(anchor);

        var placed = new List<TileSpec> { anchor };
        foreach (var tile in tiles.Where(t => !ReferenceEquals(t, anchor)).OrderBy(t => t.Row).ThenBy(t => t.Col).ToList())
        {
            while (placed.FirstOrDefault(p => CellRect.Of(p).Overlaps(CellRect.Of(tile))) is { } blocker)
            {
                tile.Row = blocker.Row + blocker.RowSpan;
            }

            placed.Add(tile);
        }
    }

    /// <summary>Every tile moves up as far as there is room, so no column has a hole: for a dashboard with a tile per device.</summary>
    public static void CloseUp(IEnumerable<TileSpec> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var placed = new List<TileSpec>();
        foreach (var tile in tiles.OrderBy(t => t.Row).ThenBy(t => t.Col).ToList())
        {
            tile.Row = placed.Where(p => p.Col < tile.Col + tile.ColSpan && tile.Col < p.Col + p.ColSpan).Select(p => p.Row + p.RowSpan).DefaultIfEmpty(0).Max();
            placed.Add(tile);
        }
    }

    /// <summary>The first free spot for a tile of this size, scanning rows top to bottom, columns left to right.</summary>
    public static (int Col, int Row) FindFreeSpot(IEnumerable<TileSpec> tiles, int colSpan, int rowSpan) =>
        FindFreeSpot(tiles, colSpan, rowSpan, Columns);

    /// <summary>
    /// The first free spot for a tile of this size within the left <paramref name="columns"/> columns (a screen
    /// layout's width), scanning rows top to bottom, columns left to right.
    /// </summary>
    public static (int Col, int Row) FindFreeSpot(IEnumerable<TileSpec> tiles, int colSpan, int rowSpan, int columns)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var rects = tiles.Select(CellRect.Of).ToList();
        columns = Math.Clamp(columns, 1, Columns);
        colSpan = Math.Clamp(colSpan, 1, columns);
        var lastRow = rects.Count == 0 ? 0 : rects.Max(r => r.Bottom);
        for (var row = 0; row <= lastRow; row++)
        {
            for (var col = 0; col + colSpan <= columns; col++)
            {
                var candidate = new CellRect(col, row, colSpan, rowSpan);
                if (!rects.Any(r => r.Overlaps(candidate)))
                {
                    return (col, row);
                }
            }
        }

        return (0, lastRow);
    }

    /// <summary>
    /// Re-packs tiles for a window too narrow for all 12 columns: tiles keep their size (only clipped to the
    /// available columns) and flow in reading order (top-to-bottom, left-to-right) into the first spot that fits.
    /// The saved 12-column layout is not changed.
    /// </summary>
    public static IReadOnlyList<CellRect> Reflow(IReadOnlyList<CellRect> layout, int columns)
    {
        ArgumentNullException.ThrowIfNull(layout);
        columns = Math.Max(1, columns);
        var result = new CellRect[layout.Count];
        var placed = new List<CellRect>();
        var order = Enumerable.Range(0, layout.Count).OrderBy(i => layout[i].Row).ThenBy(i => layout[i].Col);
        var cursorRow = 0;
        foreach (var i in order)
        {
            var source = layout[i];
            var colSpan = Math.Clamp(source.ColSpan, 1, columns);
            var rowSpan = Math.Max(1, source.RowSpan);

            // Never place a tile above one that came before it in reading order.
            var spot = new CellRect(0, cursorRow, colSpan, rowSpan);
            for (var row = cursorRow; ; row++)
            {
                var found = false;
                for (var col = 0; col + colSpan <= columns; col++)
                {
                    var candidate = new CellRect(col, row, colSpan, rowSpan);
                    if (!placed.Any(p => p.Overlaps(candidate)))
                    {
                        spot = candidate;
                        found = true;
                        break;
                    }
                }

                if (found)
                {
                    break;
                }
            }

            placed.Add(spot);
            result[i] = spot;
            cursorRow = spot.Row;
        }

        return result;
    }

    /// <summary>
    /// How many columns to <see cref="Reflow"/> into before they are stretched to the window's width: of the counts that fit,
    /// the one that leaves the least empty beside the tiles without making the page longer. Two tiles of three columns fill six
    /// of them; a seventh would stay an empty strip.
    /// </summary>
    /// <param name="fitting">How many columns of the usual width fit.</param>
    /// <param name="rowSpans">The rows some tiles are shown with (<see cref="Grow"/>): the page's length counts with them.</param>
    public static int ColumnsToFill(IReadOnlyList<CellRect> layout, int fitting, IReadOnlyList<int> rowSpans)
    {
        ArgumentNullException.ThrowIfNull(layout);
        fitting = Math.Max(1, fitting);
        var best = fitting;
        var longest = int.MaxValue;
        var leastEmpty = double.PositiveInfinity;
        for (var columns = fitting; columns > 0 && layout.Count > 0; columns--)
        {
            var cells = Grow(Reflow(layout, columns), rowSpans);
            var rows = cells.Max(c => c.Bottom);
            var empty = 1 - (cells.Sum(c => (double)c.ColSpan * c.RowSpan) / ((double)columns * rows));
            if (columns == fitting)
            {
                longest = rows;
            }

            if (rows <= longest && empty < leastEmpty - 1e-9)
            {
                (best, leastEmpty) = (columns, empty);
            }
        }

        return best;
    }

    /// <summary>
    /// Shows some tiles higher than they are saved: whatever starts below such a tile moves down by as much, all columns alike,
    /// so tiles side by side stay so and none overlaps another. Of tiles that grow side by side the one that grows most counts.
    /// The saved layout is not changed.
    /// </summary>
    /// <param name="rowSpans">Per tile the rows it needs; no more than it has = it stays as it is.</param>
    public static IReadOnlyList<CellRect> Grow(IReadOnlyList<CellRect> layout, IReadOnlyList<int> rowSpans)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(rowSpans);
        var result = layout.ToArray();
        var grown = new List<int>();
        foreach (var i in Enumerable.Range(0, layout.Count).OrderBy(i => layout[i].Row))
        {
            var down = grown.Where(g => layout[g].Bottom <= layout[i].Row).Select(g => result[g].Bottom - layout[g].Bottom).DefaultIfEmpty(0).Max();
            result[i] = layout[i] with { Row = layout[i].Row + down, RowSpan = Math.Max(layout[i].RowSpan, rowSpans[i]) };
            if (rowSpans[i] > layout[i].RowSpan)
            {
                grown.Add(i);
            }
        }

        return result;
    }
}
