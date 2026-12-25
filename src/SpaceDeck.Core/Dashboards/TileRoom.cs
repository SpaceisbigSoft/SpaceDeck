namespace SpaceDeck.Core.Dashboards;

/// <summary>Where a tile may go while it is dragged or moved with the arrow keys.</summary>
/// <param name="Columns">Its right edge stays within these.</param>
/// <param name="Rows">Its lower edge stays within these; <see cref="int.MaxValue"/> = as far down as wanted.</param>
public readonly record struct TileRoom(int Columns, int Rows)
{
    private const int MaxRowSpan = 40;

    /// <summary>
    /// On a screen layout a tile that starts inside the frame stays inside it: below it the screen would no longer show it.
    /// One already outside moves on the whole grid.
    /// </summary>
    public static TileRoom For(CellRect tile, ScreenLayoutGrid? frame) =>
        frame is not { } screen || tile.Right > screen.Columns ? new(GridLayout.Columns, int.MaxValue)
        : new(screen.Columns, tile.Bottom <= screen.Rows ? screen.Rows : int.MaxValue);

    public CellRect Moved(CellRect tile, int columns, int rows) => tile with
    {
        Col = Math.Clamp(tile.Col + columns, 0, Math.Max(0, Columns - tile.ColSpan)),
        Row = Math.Clamp(tile.Row + rows, 0, Math.Max(0, Rows - tile.RowSpan)),
    };

    public CellRect Resized(WidgetType type, CellRect tile, int colSpan, int rowSpan)
    {
        var (minColumns, minRows) = TileSpec.MinimumSize(type);
        var (maxColumns, maxRows) = (Columns - tile.Col, Math.Min(MaxRowSpan, Rows - tile.Row));
        return tile with
        {
            ColSpan = Math.Clamp(colSpan, Math.Min(minColumns, maxColumns), maxColumns),
            RowSpan = Math.Clamp(rowSpan, Math.Min(minRows, maxRows), maxRows),
        };
    }
}
