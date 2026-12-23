using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Dashboards;

/// <summary>A row of a part group, as far as its height depends on it.</summary>
/// <param name="Key">The row's automatic name.</param>
/// <param name="Nominal">A voltage rail's nominal value.</param>
/// <param name="HasTotal">Memory whose total is known.</param>
public readonly record struct PartReading(string Key, SensorKind Kind, HardwareKind Hardware = HardwareKind.Other, double? Nominal = null, bool HasTotal = false);

/// <summary>The cores a part group shows.</summary>
/// <param name="Counts">How many there are of each kind; empty = none.</param>
/// <param name="HaveTemperatures">At least one has a temperature of its own.</param>
public sealed record PartCoreCounts(IReadOnlyList<int> Counts, bool HaveTemperatures)
{
    public static PartCoreCounts None { get; } = new([], false);
}

/// <summary>
/// How high a part group (<see cref="SectionLayouts.Part"/>) is with all its rows, in each style: what the ready-made
/// dashboards and a tile whose rows changed are sized by, so that nothing scrolls. The numbers are the fixed heights and
/// margins in Views/PartView.xaml, Styles/Headroom.xaml and Styles/Quiet.xaml, at the usual text size: change them together.
/// </summary>
public static class PartHeight
{
    /// <summary>The frame of the skins with cards, above and below; Monochrome's is smaller. Beside the content it takes 34 px.</summary>
    private const int CardFrame = 30;

    private const int CardSides = 34;

    /// <summary>Headroom and Quiet Ruler: the frame's line and 12 px on either side.</summary>
    private const int StyleSides = 26;

    /// <summary>Spare in the two styles, for lines of text that come out a little higher than their font says.</summary>
    private const int Spare = 6;

    /// <summary>Grid rows for this many pixels.</summary>
    public static int RowsFor(int pixels) => Math.Min(40, (pixels + GridLayout.GapPx + GridLayout.RowPitchPx - 1) / GridLayout.RowPitchPx);

    /// <summary>The pixels a tile of this many grid rows has.</summary>
    public static int PixelsOf(int rows) => (rows * GridLayout.RowPitchPx) - GridLayout.GapPx;

    /// <summary>The height in pixels at the tile's width (<see cref="TileSpec.ColSpan"/>).</summary>
    /// <param name="style">One of <see cref="DashboardStyles"/>, or null.</param>
    /// <param name="rows">Everything it shows but the cores, in its order; big numbers too.</param>
    public static int Of(string? style, TileSpec spec, IReadOnlyList<PartReading> rows, PartCoreCounts cores)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(cores);
        var width = (spec.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx;
        return DashboardStyles.Normalize(style) switch
        {
            DashboardStyles.Headroom => Headroom(spec, rows, cores, width - StyleSides) + Spare,
            DashboardStyles.QuietRuler => Quiet(spec, rows, cores, width - StyleSides) + Spare,
            _ => Plain(spec, rows, cores, width - CardSides),
        };
    }

    private static bool ShowsBar(TileSpec spec, PartReading row) => PartRules.ShowsBar(spec, row.Key, row.Kind, row.Nominal, row.HasTotal);

    /// <summary>PartView.xaml, whose sizes are <see cref="PartFit"/>'s.</summary>
    private static int Plain(TileSpec spec, IReadOnlyList<PartReading> rows, PartCoreCounts cores, int width)
    {
        var big = PartRules.Big([.. rows.Select(r => r.Key)], spec).Count;
        var sharesScale = spec.Section is "cooling" or "memory" or "voltages";
        var fit = PartFit.For(width, new PartContent(big, cores.Counts.Count > 0, rows.Any(r => ShowsBar(spec, r)), sharesScale));
        double height = CardFrame + 22; // the heading
        if (big > 0)
        {
            // Name, number, ruler, its texts, low and peak.
            height += fit.BigTop + (Lines(big, fit.BigColumns) * (20 + fit.NumberHeight + 14 + 16 + (fit.HasPeaks ? 18 : 0) + fit.BigBottom));
        }

        height += cores.Counts.Sum(n => fit.RowHeight + (Lines(n, fit.CoresPerLine) * fit.CoreHeight));
        return (int)Math.Ceiling(height + ((rows.Count - big) * fit.RowHeight));
    }

    /// <summary>"Headroom.Section.Part", sorted as HeadroomSection does.</summary>
    private static int Headroom(TileSpec spec, IReadOnlyList<PartReading> rows, PartCoreCounts cores, int width)
    {
        const int Row = 49;
        var hasCard = rows.Any(r => r.Key == "VRAM used" && ShowsBar(spec, r));
        var rest = rows.Where(r => !hasCard || r.Key != "VRAM used").ToList();
        var rails = rest.RemoveAll(IsRail);
        var chosen = PartRules.Big([.. rows.Select(r => r.Key)], spec).Select(i => rows[i]).Where(rest.Contains).ToList();
        var height = 2 + 36 + 15; // frame, heading, margins
        if (chosen.Count == 1)
        {
            height += 60; // its bar stays with the others
            rest.RemoveAll(r => r == chosen[0] && !ShowsBar(spec, r));
        }
        else if (chosen.Count > 1)
        {
            height += (Lines(chosen.Count, Columns(width, 110, 6)) * (103 + 6));
            rest.RemoveAll(chosen.Contains);
        }

        var numbers = rest.Where(r => !ShowsBar(spec, r)).ToList();
        var bars = rest.Count - numbers.Count;
        var fans = rest.Count(r => r is { Kind: SensorKind.Fan, Hardware: HardwareKind.SuperIo } && ShowsBar(spec, r));
        height += (hasCard ? 86 : 0) + (bars * Row) + (fans > 1 && fans < bars ? 33 : 0) + (rails * 26) + (rails > 0 ? 24 : 0);
        if (numbers.Count > 0)
        {
            var cell = numbers.Any(r => PartRules.ShowsPeak(spec, r.Key, r.Nominal)) ? 42 : 26;
            height += 6 + (Lines(numbers.Count, Columns(width, 170, 8)) * (cell + 8)) - 8;
        }

        if (cores.Counts.Count == 0)
        {
            return height;
        }

        // A chart below other readings, else a cell for each core.
        return cores.HaveTemperatures && rows.Count > 0 ? height + 130
            : height + cores.Counts.Sum(n => 18 + (Lines(n, Math.Min(cores.Counts.Max(), Columns(width, 54, 6))) * 66));

        static bool IsRail(PartReading row) => row.Nominal is { } nominal && PartRules.CanHaveBar(row.Kind, nominal);
    }

    /// <summary>"Quiet.Part.Group", or "Quiet.Part.Column" up to four columns, sorted as QuietPart does.</summary>
    private static int Quiet(TileSpec spec, IReadOnlyList<PartReading> rows, PartCoreCounts cores, int width)
    {
        var big = PartRules.Big([.. rows.Select(r => r.Key)], spec).Select(i => rows[i]).ToList();
        var rest = rows.ToList();
        var wide = rest.RemoveAll(r => r.Key is "VRAM used" or "Used" && r.Kind is SensorKind.Data or SensorKind.SmallData);
        var rails = rest.RemoveAll(r => r is { Kind: SensorKind.Voltage, Nominal: not null });
        var foot = rest.RemoveAll(r => r.Kind is SensorKind.Data or SensorKind.SmallData or SensorKind.TimeSpan or SensorKind.Energy);
        var fans = rest.Count(r => r.Kind == SensorKind.Fan && !r.Key.Contains("pump", StringComparison.OrdinalIgnoreCase) && !big.Contains(r));
        fans = fans > 1 ? fans : 0;
        var boxes = rest.Count - fans;
        if (boxes > 1 && boxes % 2 == 1 && rest.Any(r => r.Kind is not (SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level
            or SensorKind.Humidity or SensorKind.Fan or SensorKind.Power)))
        {
            (boxes, foot) = (boxes - 1, foot + 1);
        }

        var height = 2 + 34 + 10; // frame, heading, margin
        var footLines = foot == 0 ? 0 : Lines(foot * 170, Math.Max(170, width)); // they stand beside each other
        var railLines = rails == 0 ? 0 : Lines(rails, Math.Min(6, Columns(width, 150, 8)));
        if (spec.ColSpan > 4)
        {
            height += (wide * 98) + (Lines(boxes, Math.Min(2, Columns(width, 190, 8))) * ((boxes > 4 ? 74 : 78) + 8))
                + (fans > 0 ? 28 + (fans * 30) : 0) + (railLines * 56) + (footLines > 0 ? 10 + (footLines * 26) : 0);
        }
        else
        {
            // One large number, the others with a bar each.
            var others = wide + boxes + fans - 1;
            height += (others >= 0 ? 86 + (others * 41) : 0) + 6 + (railLines * 56) + (footLines > 0 ? 1 + (footLines * 26) : 0);
        }

        return height + QuietCores(cores.Counts, spec.ColSpan, width);
    }

    private static int QuietCores(IReadOnlyList<int> counts, int colSpan, int width)
    {
        var lines = QuietRuler.CoreRows(counts, QuietRuler.CoreColumns(colSpan));
        if (lines == 0)
        {
            return 0;
        }

        // Each kind starts a column of its own; columns without room stand below the others.
        var columns = counts.SelectMany(n => Enumerable.Range(0, Lines(n, lines)).Select(i => Math.Min(lines, n - (i * lines)))).ToList();
        return 23 + 8 - 6 + columns.Chunk(Columns(width, 140, 10)).Sum(row => 19 + (row.Max() * 21) + 6);
    }

    /// <summary>Lines of up to <paramref name="perLine"/>.</summary>
    private static int Lines(int count, int perLine) => (count + perLine - 1) / Math.Max(1, perLine);

    private static int Columns(int width, int least, int gap) => Math.Max(1, (width + gap) / (least + gap));
}
