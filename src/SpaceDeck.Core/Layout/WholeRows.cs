namespace SpaceDeck.Core.Layout;

/// <summary>The height a list gets, so that it never ends in the middle of a row.</summary>
public static class WholeRows
{
    /// <param name="room">The height there is.</param>
    /// <param name="row">One row with the gap after it; all rows are equally high.</param>
    /// <param name="gap">That gap: after the last row it needs no room.</param>
    /// <param name="content">The height of all rows, without the gap after the last one.</param>
    public static double HeightOf(double room, double row, double gap, double content)
    {
        if (!(row > 0) || !double.IsFinite(room) || content <= room)
        {
            return room; // everything fits, or nothing is known yet
        }

        var rows = Math.Floor((room + gap) / row);
        return rows < 1 ? room : Math.Min(room, rows * row);
    }
}
