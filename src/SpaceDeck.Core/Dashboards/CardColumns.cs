namespace SpaceDeck.Core.Dashboards;

/// <summary>Lays cards of different heights out in columns. Pure.</summary>
public static class CardColumns
{
    /// <summary>Between two cards below each other.</summary>
    public const double Gap = 24;

    /// <summary>The search stops here with the best so far; far more than 20 cards of a PC need.</summary>
    private const int MostSteps = 50_000;

    /// <summary>The cards (by index) of each column: in order, each goes to the shortest column, the left one when equal.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> Flow(IReadOnlyList<double> heights, int columns)
    {
        ArgumentNullException.ThrowIfNull(heights);
        var result = Enumerable.Range(0, Math.Max(1, columns)).Select(_ => new List<int>()).ToList();
        var filled = new double[result.Count];
        for (var i = 0; i < heights.Count; i++)
        {
            var shortest = 0;
            for (var c = 1; c < filled.Length; c++)
            {
                if (filled[c] < filled[shortest] - 0.5) // rounding never decides
                {
                    shortest = c;
                }
            }

            result[shortest].Add(i);
            filled[shortest] += Math.Max(0, heights[i]) + Gap;
        }

        return result;
    }

    /// <summary>
    /// The cards (by index) of each column so that the longest column is as short as can be. Cards keep their order within a
    /// column, and the columns go by their first card, so the first card is the first of all.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> Balance(IReadOnlyList<double> heights, int columns)
    {
        ArgumentNullException.ThrowIfNull(heights);
        columns = Math.Max(1, columns);
        double[] sizes = [.. heights.Select(h => Math.Max(0, h) + Gap)];
        var flow = Flow(heights, columns);
        var best = LongestOf(flow);
        int[]? found = null;

        // No assignment can be shorter; close to it is good enough.
        var enough = Math.Max(sizes.Sum() / columns, sizes.DefaultIfEmpty().Max()) + 8;
        var filled = new double[columns];
        var place = new int[sizes.Length];
        var steps = 0;
        Try(0, 0);

        return found is null ? flow
            : [.. Enumerable.Range(0, columns).Select(c => (IReadOnlyList<int>)[.. Enumerable.Range(0, sizes.Length).Where(i => found[i] == c)])];

        double LongestOf(IReadOnlyList<IReadOnlyList<int>> all) => all.Max(c => c.Sum(i => sizes[i]));

        void Try(int card, int used)
        {
            if (best <= enough || steps++ > MostSteps)
            {
                return;
            }

            if (card == sizes.Length)
            {
                best = filled.Max();
                found = [.. place];
                return;
            }

            // The shortest column first, as cards flow; of the empty ones only the next.
            foreach (var c in Enumerable.Range(0, Math.Min(used + 1, columns)).OrderBy(c => filled[c]).ToList())
            {
                if (filled[c] + sizes[card] < best - 1)
                {
                    filled[c] += sizes[card];
                    place[card] = c;
                    Try(card + 1, Math.Max(used, c + 1));
                    filled[c] -= sizes[card];
                }
            }
        }
    }
}
