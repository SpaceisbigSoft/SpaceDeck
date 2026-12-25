namespace SpaceDeck.Core.History;

/// <summary>Something in a lane: where it stands and how wide it is.</summary>
/// <param name="CanMove">A symbol, which may stand a little beside its time; false = words over the whole time.</param>
public readonly record struct LanePlace(double Left, double Width, bool CanMove);

public static class LanePlaces
{
    /// <summary>
    /// Moves symbols that would cover each other or the words beside them apart, by as little as that takes and never off
    /// the lane's ends. With more than fit, the last ones lie on each other.
    /// </summary>
    /// <returns>The left edges, in the order given.</returns>
    public static double[] Apart(IReadOnlyList<LanePlace> places, double room)
    {
        ArgumentNullException.ThrowIfNull(places);
        double[] lefts = [.. places.Select(p => p.Left)];
        int[] order = [.. Enumerable.Range(0, places.Count).OrderBy(i => places[i].Left + (places[i].Width / 2))];
        var free = 0.0;
        foreach (var i in order)
        {
            lefts[i] = places[i].CanMove ? Math.Max(lefts[i], free) : lefts[i];
            free = lefts[i] + places[i].Width;
        }

        // Back from the right end, or from words that start before the symbol ends.
        var end = room;
        foreach (var i in order.Reverse())
        {
            lefts[i] = places[i].CanMove ? Math.Max(0, Math.Min(lefts[i], end - places[i].Width)) : lefts[i];
            end = lefts[i];
        }

        return lefts;
    }
}
