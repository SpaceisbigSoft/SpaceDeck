namespace SpaceDeck.Core.Dashboards;

/// <summary>Lays cards of different heights out in columns. Pure.</summary>
public static class CardColumns
{
    /// <summary>The space between two columns, and between two cards below each other.</summary>
    public const double Gap = 12;

    /// <summary>The narrowest a card is.</summary>
    public const double MinCardWidth = 300;

    /// <summary>How many columns fit in a width; at least one.</summary>
    public static int CountFor(double width) =>
        double.IsFinite(width) ? Math.Max(1, (int)Math.Min(100, Math.Floor((width + Gap) / (MinCardWidth + Gap)))) : 1;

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
}
