namespace SpaceDeck.Core.Dashboards;

/// <summary>The size a dashboard's own window opens at the first time, so that every tile is in view.</summary>
/// <param name="Width">In the window's units, at the app's text size.</param>
/// <param name="ContentScale">1, or smaller where the monitor is too small.</param>
public readonly record struct DashboardWindowFit(double Width, double Height, double ContentScale)
{
    /// <param name="edge">Free space on every side of the tiles.</param>
    /// <param name="bar">The height of the bar above them.</param>
    /// <param name="textScale">The app's text size (1 = 100 %), which scales everything in the window.</param>
    /// <param name="areaWidth">The monitor's room, in the window's units.</param>
    /// <param name="areaHeight">See <paramref name="areaWidth"/>.</param>
    /// <param name="smallest">The smallest content size; what still doesn't fit then scrolls.</param>
    /// <param name="step">Content sizes are multiples of this.</param>
    public static DashboardWindowFit For(IEnumerable<TileSpec> tiles, double edge, double bar, double textScale, double areaWidth, double areaHeight, double smallest, double step)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var rows = tiles.Select(t => Math.Min(t.Row, GridLayout.MaxRow) + t.RowSpan).DefaultIfEmpty(10).Max();
        double width = GridLayout.FullWidthPx; // all columns: with fewer, the grid would place the tiles anew
        double height = (rows * GridLayout.RowPitchPx) - GridLayout.GapPx;

        // A pixel spare on each side for rounding, or a scroll bar shows.
        var (besideWidth, besideHeight) = ((2 * edge) + 2, (2 * edge) + bar + 2);
        var room = Math.Min(((areaWidth / textScale) - besideWidth) / width, ((areaHeight / textScale) - besideHeight) / height);
        var scale = room >= 1 ? 1 : Math.Max(smallest, Math.Floor((room / step) + 1e-6) * step);
        return new(
            Math.Min(areaWidth, Math.Ceiling(((width * scale) + besideWidth) * textScale)),
            Math.Min(areaHeight, Math.Ceiling(((height * scale) + besideHeight) * textScale)),
            scale);
    }
}
