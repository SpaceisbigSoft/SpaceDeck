namespace SpaceDeck.Core.Layout;

/// <summary>
/// The columns of a sensor table for the width there is. A column that doesn't fit isn't cut off: its information moves
/// into the small line under the sensor's name (a graph is left out; its numbers are in the other columns).
/// </summary>
/// <param name="Extra">Width of the graph, duty or deviation column; 0 = not shown.</param>
/// <param name="Limit">Width of the limit column; 0 = its words stand under the name.</param>
public sealed record SensorColumns(double Now, double Extra, double Extreme, double Limit)
{
    /// <summary>Between two columns.</summary>
    public const double Gap = 12;

    /// <summary>The name keeps at least this.</summary>
    public const double LeastName = 150;

    /// <summary>The widths in the order they stand: now, extra, lowest, highest, limit.</summary>
    public IReadOnlyList<double> Widths => [Now, Extra, Extreme, Extreme, Limit];

    /// <param name="available">The table's width.</param>
    /// <param name="buttons">Width of the buttons at the end of a row.</param>
    public SensorColumns Fit(double available, double buttons)
    {
        var name = available - buttons - Gap - Now - Gap - (2 * (Extreme + Gap));
        double Left(double extra, double limit) => name - Taken(extra) - Taken(limit);
        return Left(Extra, Limit) >= LeastName ? this
            : Left(0, Limit) >= LeastName ? this with { Extra = 0 }
            : this with { Extra = 0, Limit = 0 };
    }

    private static double Taken(double width) => width > 0 ? width + Gap : 0;
}
