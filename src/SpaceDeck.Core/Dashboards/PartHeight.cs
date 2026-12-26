using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>A row of a part group, as far as its height depends on it.</summary>
/// <param name="Key">The row's automatic name.</param>
/// <param name="Nominal">A voltage rail's nominal value.</param>
/// <param name="HasTotal">Memory whose total is known.</param>
public readonly record struct PartReading(string Key, SensorKind Kind, double? Nominal = null, bool HasTotal = false);

/// <summary>The cores a part group shows.</summary>
/// <param name="Counts">How many there are of each kind; empty = none.</param>
public sealed record PartCoreCounts(IReadOnlyList<int> Counts)
{
    public static PartCoreCounts None { get; } = new([]);
}

/// <summary>
/// How high a part group (<see cref="SectionLayouts.Part"/>) is with all its rows: what the ready-made dashboards and a
/// tile whose rows changed are sized by, so that nothing scrolls. The numbers are the fixed heights and margins in
/// Views/PartView.xaml, whose sizes are <see cref="PartFit"/>'s, at the usual text size: change them together.
/// </summary>
public static class PartHeight
{
    /// <summary>The frame of the skins with cards, above and below; Monochrome's is smaller. Beside the content it takes 34 px.</summary>
    private const int CardFrame = 30;

    private const int CardSides = 34;

    /// <summary>Grid rows for this many pixels.</summary>
    public static int RowsFor(int pixels) => Math.Min(40, (pixels + GridLayout.GapPx + GridLayout.RowPitchPx - 1) / GridLayout.RowPitchPx);

    /// <summary>The pixels a tile of this many grid rows has.</summary>
    public static int PixelsOf(int rows) => (rows * GridLayout.RowPitchPx) - GridLayout.GapPx;

    /// <summary>The height in pixels at the tile's width (<see cref="TileSpec.ColSpan"/>).</summary>
    /// <param name="rows">Everything it shows but the cores, in its order; big numbers too.</param>
    public static int Of(TileSpec spec, IReadOnlyList<PartReading> rows, PartCoreCounts cores)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(cores);
        var width = (spec.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx - CardSides;
        var big = PartRules.Big([.. rows.Select(r => r.Key)], spec).Count;
        var sharesScale = spec.Section is "cooling" or "memory" or "voltages";
        var fit = PartFit.For(width, new PartContent(big, cores.Counts.Count > 0, rows.Any(r => PartRules.ShowsBar(spec, r.Key, r.Kind, r.Nominal, r.HasTotal)), sharesScale));
        double height = CardFrame + 22; // the heading
        if (big > 0)
        {
            // Name, number, ruler, its texts, low and peak.
            height += fit.BigTop + (Lines(big, fit.BigColumns) * (20 + fit.NumberHeight + 14 + 16 + (fit.HasPeaks ? 18 : 0) + fit.BigBottom));
        }

        height += cores.Counts.Sum(n => fit.RowHeight + (Lines(n, fit.CoresPerLine) * fit.CoreHeight));
        return (int)Math.Ceiling(height + ((rows.Count - big) * fit.RowHeight));
    }

    /// <summary>Lines of up to <paramref name="perLine"/>.</summary>
    private static int Lines(int count, int perLine) => (count + perLine - 1) / Math.Max(1, perLine);
}
