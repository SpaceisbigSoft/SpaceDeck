namespace SpaceDeck.Core.Layout;

/// <summary>
/// The columns of a sensor table for the width there is. A column that doesn't fit isn't cut off: its information moves
/// into the small line under the sensor's name (a graph is left out; its numbers are in the other columns).
/// </summary>
/// <param name="Extra">Width of the graph, duty or deviation column; 0 = not shown.</param>
/// <param name="Extreme">Width of the lowest and of the highest reading; 0 = not shown.</param>
/// <param name="Limit">Width of the limit column; 0 = its words stand under the name.</param>
public sealed record SensorColumns(double Now, double Extra, double Extreme, double Limit)
{
    /// <summary>Between two columns.</summary>
    public const double Gap = 12;

    /// <summary>The name keeps at least this.</summary>
    public const double LeastName = 150;

    /// <summary>The graph, duty or deviation column gets narrower down to this before it is left out: its number and a short bar.</summary>
    public const double LeastExtra = 90;

    /// <summary>WPF insets the rows of a group by this, so their name has less room than the heading over it.</summary>
    public const double GroupInset = 5;

    /// <summary>Rename and Limit stand in the "…" menu of the row, with its rarer commands, instead of beside it.</summary>
    public bool ButtonsInMenu { get; private init; }

    /// <summary>The widths in the order they stand: now, extra, lowest, highest, limit.</summary>
    public IReadOnlyList<double> Widths => [Now, Extra, Extreme, Extreme, Limit];

    /// <param name="available">The table's width.</param>
    /// <param name="buttons">Width of the buttons at the end of a row.</param>
    /// <param name="menuButton">Width of the "…" button alone.</param>
    /// <param name="limitWords">What the line under the name needs to say the type and a usual limit.</param>
    public SensorColumns Fit(double available, double buttons, double menuButton, double limitWords)
    {
        // A bold skin lacks only a few pixels at the usual window width: the column gives them instead of going.
        var missing = Math.Max(0, LeastName - NameIn(available, buttons));
        var shrunk = missing == 0 ? Extra : Math.Clamp(Math.Floor(Extra - missing), Math.Min(Extra, LeastExtra), Extra);
        SensorColumns[] steps = [this with { Extra = shrunk }, this with { Extra = 0 }, this with { Extra = 0, Limit = 0 }];
        return steps.FirstOrDefault(s => s.NameIn(available, buttons) + 0.01 >= (s.Limit > 0 ? LeastName : Math.Max(LeastName, limitWords)))
            ?? (steps[^1] with { ButtonsInMenu = true } is var narrow && narrow.NameIn(available, menuButton) >= LeastName
                ? narrow : narrow with { Extreme = 0 });
    }

    /// <summary>What a row leaves for the name.</summary>
    /// <param name="buttons">Width of the buttons that are shown.</param>
    public double NameIn(double available, double buttons) =>
        available - GroupInset - buttons - Gap - Widths.Sum(w => w > 0 ? w + Gap : 0);
}
