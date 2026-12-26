namespace SpaceDeck.Core.Layout;

/// <summary>
/// Keeps what stands below a part of a page in place while that part grows or shrinks by itself. The page is scrolled by as
/// much; where it can't scroll up any further, the part keeps the rest of its room for now.
/// </summary>
/// <param name="Offset">Where the page is scrolled to then.</param>
/// <param name="Room">The least height of the part; 0 = only what it needs.</param>
public readonly record struct SteadyScroll(double Offset, double Room)
{
    /// <param name="offset">How far the page is scrolled now.</param>
    /// <param name="taken">The height the part took up to now, with room it kept.</param>
    /// <param name="needed">The height it needs now.</param>
    public static SteadyScroll After(double offset, double taken, double needed)
    {
        var target = offset + needed - taken;
        return target >= 0 ? new(target, 0) : new(0, needed - target);
    }
}
