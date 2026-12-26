namespace SpaceDeck.Core.Layout;

/// <summary>
/// How many rows a list shows that leaves out what doesn't fit. Rows can differ in height, and only the shown ones are
/// measured: without the tall row that was just left out there seems to be room for it again, so the answer would go back
/// and forth without end. Here it never rises again for the same rows in the same room, so it always comes to rest.
/// </summary>
public sealed class SteadyCount
{
    /// <summary>
    /// Room this much higher or lower is still the same: the "more" button above the list, which comes and goes with the
    /// answer, may take a little of it. A row of a dashboard's grid is 48.
    /// </summary>
    private const double SameHeight = 24;

    private (double Width, double Height, int Lowest)? _last;

    private string? _rows;

    /// <summary>Equally high rows that fit whole, at least one.</summary>
    public static int Whole(double height, double rowHeight, double gap) => Math.Max(1, (int)Math.Floor((height + gap + 0.01) / (rowHeight + gap)));

    /// <param name="rows">Which rows there are, shown or not; other ones start afresh.</param>
    /// <param name="fits">What fits by the rows that are shown now.</param>
    /// <returns>How many to show.</returns>
    public int Next(double width, double height, string? rows, int fits)
    {
        if (rows == _rows && _last is { } last && Math.Abs(width - last.Width) <= 1 && Math.Abs(height - last.Height) <= SameHeight)
        {
            // Compared with the first size, not the one before: a tile that grows slowly gets there too.
            fits = Math.Min(fits, last.Lowest);
            _last = last with { Lowest = fits };
            return fits;
        }

        _rows = rows;
        _last = (width, height, fits);
        return fits;
    }

    /// <summary>The rows look different now (another font).</summary>
    public void Forget() => _last = null;
}
