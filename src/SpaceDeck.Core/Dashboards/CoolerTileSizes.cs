namespace SpaceDeck.Core.Dashboards;

/// <summary>How a number tile is laid out on a cooler screen in the new look.</summary>
public enum CoolerTileLayout
{
    /// <summary>The main reading: name, large number, bar with the limit's mark.</summary>
    Main,

    /// <summary>The same, smaller and without the mark.</summary>
    Small,

    /// <summary>One line at the bottom of a low, wide tile: name left, value right.</summary>
    Line,
}

/// <summary>
/// Sizes of a number tile on a cooler screen in the new look, in grid pixels. The approved picture is in screen pixels of
/// the GA II LCD (480 × 480), which shows about 0.86 of a grid pixel: <see cref="PerScreenPixel"/>. The classic look keeps
/// <see cref="ScreenTileText"/>.
/// </summary>
/// <param name="Label">Name, unit, messages and the one-line value.</param>
/// <param name="Number">The large number's font size.</param>
/// <param name="NumberHeight">Kept for the number's line; a longer number is drawn smaller.</param>
/// <param name="MinMax">The min/max line's font size.</param>
/// <param name="Mark">Height of the limit's mark, and of the bar's place.</param>
/// <param name="Bar">Height of the lit part (<see cref="CriticalBar"/> when critical).</param>
public sealed record CoolerTileSizes(CoolerTileLayout Layout, double Width, double Label, double Number, double NumberHeight, double MinMax, double Mark, double Bar, double CriticalBar, double Line)
{
    public const double PerScreenPixel = 1.17;

    /// <summary>Space at both sides of a tile's content: with the screen's own margin 28 pixels at the edge.</summary>
    public const double SidePadding = 5;

    /// <summary>A text line's height as a share of its size (Segoe UI 1.33).</summary>
    public const double TextLine = 1.34;

    /// <summary>The empty share of a font's line above and below digits that is taken off the large number.</summary>
    public const double TrimTop = 0.27;
    public const double TrimBottom = 0.2;

    /// <summary>What is left of the line: also enough for fonts with less room above the digits.</summary>
    public const double NumberLine = TextLine - TrimTop - TrimBottom;

    /// <summary>Between the number and the bar, and the bar and the min/max line.</summary>
    public const double Gap = 6;

    /// <summary>The unit beside the large number.</summary>
    public double Unit => Math.Round(Label * (Layout == CoolerTileLayout.Main ? 1.35 : 1.1));

    /// <summary>Room for the name: the symbol's place after it is always kept.</summary>
    public double LabelRoom => Layout == CoolerTileLayout.Line ? Width / 2 : Width - Label - 12;

    /// <summary>A name is drawn at down to half its size to fit, then it ends in "…".</summary>
    public double LongestLabel => LabelRoom * 2;

    public double LabelHeight => Math.Ceiling(Label * TextLine);

    public static CoolerTileSizes For(int colSpan, int rowSpan, bool hasTitle, bool showMinMax)
    {
        colSpan = Math.Max(1, colSpan);
        rowSpan = Math.Max(1, rowSpan);
        var width = (colSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx - (2 * SidePadding);
        var height = (rowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx;
        static double Px(double screen) => Math.Round(screen * PerScreenPixel);

        // A narrow tile of the user's own needs smaller words; the built-in layout has 28 and 32 pixels.
        double Words(double screen) => Math.Min(Px(screen), Math.Floor(Math.Max(14, width / 6)));

        if (rowSpan <= 3 && colSpan >= 5)
        {
            // Only the label's size counts; the others are never drawn, but a font size can't be 0.
            return new(CoolerTileLayout.Line, width, Words(28), Words(28), 0, Words(28), 0, 0, 0, Px(2));
        }

        var isMain = rowSpan >= 5 && colSpan >= 4;
        var label = rowSpan >= 3 ? Words(isMain ? 32 : 28) : 16;
        var minMax = Math.Min(Px(20), Math.Floor(width / 14)); // "min 1,791 RPM · max 3,582 RPM"
        var bar = Px(isMain ? 12 : 8);
        var critical = Px(isMain ? 20 : 12);
        var mark = isMain ? Px(28) : critical;
        var left = height - mark - Gap - (hasTitle ? Math.Ceiling(label * TextLine) : 0) - (showMinMax ? Math.Ceiling(minMax * TextLine) + Gap : 0);

        // Three digits with their unit across.
        var number = Math.Clamp(Math.Floor(Math.Min(left / NumberLine, (width - (label * 1.6)) / 1.7)), 24, 250);
        return new(isMain ? CoolerTileLayout.Main : CoolerTileLayout.Small, width, label, number, Math.Ceiling(number * NumberLine), minMax, mark, bar, critical, Px(4));
    }
}
