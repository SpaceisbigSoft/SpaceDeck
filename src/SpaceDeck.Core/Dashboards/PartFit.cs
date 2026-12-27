namespace SpaceDeck.Core.Dashboards;

/// <summary>What of a part group decides its layout; none of it changes with a reading.</summary>
/// <param name="BigCount">How many big numbers.</param>
/// <param name="HasCores">It lists cores: more and closer rows.</param>
/// <param name="HasBars">One of its rows has a bar.</param>
/// <param name="SharesScale">Its heading says what the bars have in common, so the rows leave out their limits.</param>
public readonly record struct PartContent(int BigCount, bool HasCores, bool HasBars, bool SharesScale);

/// <summary>
/// The sizes of a part group (<see cref="SectionLayouts.Part"/>) at the width it gets, never from what it shows at the
/// moment: nothing moves when a number grows or a state changes. Made for 504 px (6 columns) and 332 px (4).
/// </summary>
public sealed record PartFit
{
    /// <summary>The symbol of a row with the space after it.</summary>
    private const double Symbol = 20;

    /// <summary>The space before each column of numbers, and after the label.</summary>
    public const double ColumnGap = 6;

    /// <summary>What "limits 80 and 90 %" takes in the column of limits; it is narrower while no row has two of them.</summary>
    private const double BothLimits = 110;

    private const double LeastBar = 40;

    /// <summary>The same without a column of peaks: "System Fan #3" tells the fans apart only when it is whole.</summary>
    private const double LeastNarrowBar = 32;

    /// <summary>A bar this long is worth more than the long form of a name.</summary>
    private const double GoodBar = 64;

    /// <summary>"100 °C" with its smaller unit, in widths of the digits' size; also in a fixed-width font.</summary>
    private const double NumberEms = 2.3;

    public int BigColumns { get; private init; } = 3;

    /// <summary>Between two big numbers.</summary>
    public double BigGap { get; private init; }

    /// <summary>Above the big numbers, and below each line of them.</summary>
    public double BigTop { get; private init; }

    public double BigBottom { get; private init; }

    public double NumberSize { get; private init; }

    public double NumberHeight { get; private init; }

    public double UnitSize { get; private init; }

    public int CoresPerLine { get; private init; }

    public double RowHeight { get; private init; }

    public double CoreHeight { get; private init; }

    public double LabelMin { get; private init; }

    /// <summary>The most a row's name may take; a longer one ends in "…" and is in the tooltip.</summary>
    public double LabelMax { get; private init; }

    /// <summary>What a name that also has a short form may take: it makes the names' column no wider, unless the bars stay good.</summary>
    public double LabelRoom { get; private init; }

    public double ValueMin { get; private init; }

    public double PeakMin { get; private init; }

    public double LimitMin { get; private init; }

    /// <summary>The most the column of limits may take; words that need more have a shorter form.</summary>
    public double LimitMax { get; private init; }

    /// <summary>Rows say "peak 182" and "of 287"; else the peak stands alone under a heading.</summary>
    public bool IsWide { get; private init; }

    /// <summary>There is room for a column of peaks, and for a line of low and peak below a big number (else its peak stands beside the name).</summary>
    public bool HasPeaks { get; private init; }

    /// <summary>There is room for bars in the rows.</summary>
    public bool HasBars { get; private init; }

    /// <summary>There is a column for limits and scale ends.</summary>
    public bool HasLimits { get; private init; }

    /// <param name="width">The width inside the tile's frame.</param>
    /// <param name="heroSize">The size of the big numbers where there is room.</param>
    /// <param name="coreWidth">What one core needs: its number, three digits and the symbol.</param>
    /// <param name="text">The skin's text size, 1 = the usual one.</param>
    public static PartFit For(double width, PartContent content, double heroSize = 44, double coreWidth = 58, double text = 1)
    {
        var peaks = width >= 290 * text;
        var wide = !content.SharesScale && width >= 440 * text;
        var bars = width >= 230 * text;
        var limits = wide && content.HasBars;
        var value = (wide ? 88 : 78) * text;
        var peak = !peaks ? 0 : (!wide ? 40 : limits ? 72 : 86) * text;
        var limit = limits ? 72 * text : 0;
        var limitMax = limits ? BothLimits * text : 0;
        var bar = !bars ? 0 : peaks ? LeastBar : LeastNarrowBar;
        var taken = (Symbol * text) + value + peak + limitMax + bar
            + (ColumnGap * (2 + (peaks ? 1 : 0) + (limits ? 1 : 0)));
        var labelMax = Math.Max(48, width - taken);
        var labelMin = Math.Min(labelMax, (wide ? 88 : 98) * text);

        var columns = Math.Clamp(content.BigCount, 2, peaks ? 3 : 2);
        var gap = width >= 440 * text ? 24 : 12;
        var column = ((width + gap) / columns) - gap;
        var number = Math.Max(20, Math.Floor(Math.Min(heroSize, (column - 22) / NumberEms))); // 22: the symbol beside it
        return new PartFit
        {
            BigColumns = peaks ? columns : Math.Clamp(content.BigCount, 1, 2), // a single one's ruler takes a narrow group's whole width
            BigGap = gap,
            BigTop = peaks ? 6 : 0,
            BigBottom = peaks ? 12 : 6,
            NumberSize = number,
            NumberHeight = Math.Round(number * 54 / 44),
            UnitSize = Math.Max(12, Math.Round(number * 0.41)),
            CoresPerLine = width / 8 >= coreWidth ? 8 : width / 4 >= coreWidth ? 4 : 2,
            RowHeight = Math.Round((content.HasCores ? 22 : 26) * text),
            CoreHeight = Math.Round(20 * text),
            LabelMin = labelMin,
            LabelMax = labelMax,
            LabelRoom = bars ? Math.Max(labelMin, labelMax - (GoodBar - bar)) : labelMax,
            ValueMin = value,
            PeakMin = peak,
            LimitMin = limit,
            LimitMax = limitMax,
            IsWide = wide,
            HasPeaks = peaks,
            HasBars = bars,
            HasLimits = limits,
        };
    }
}
