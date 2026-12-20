namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// Text sizes of a big-number tile on a cooler screen layout, in grid pixels (the GA II LCD shows about 0.86 of them). A
/// cooler is read from an arm's length or more, so the title, unit and warning sign are about 24–31 screen pixels where
/// the tile has room, and the number takes what is left under them.
/// </summary>
/// <param name="Label">The title, the unit and the warning sign.</param>
/// <param name="Number">The main number.</param>
/// <param name="MinMax">The min/max line.</param>
/// <param name="NumberHeight">Height kept for the number's line; a line that comes out larger is drawn smaller to fit.</param>
/// <param name="TitleMaxWidth">A title is drawn at up to half its size to fit, then cut with "…" at this width.</param>
public sealed record ScreenTileText(double Label, double Number, double MinMax, double NumberHeight, double TitleMaxWidth)
{
    /// <summary>The number's line height as a share of its size, with the empty space above and below digits taken off.</summary>
    public const double NumberLine = 1.05;

    /// <summary>The share of the number's size taken off above its line (fonts keep about 0.23–0.38 empty above digits).</summary>
    public const double TrimTop = 0.16;

    /// <summary>The same below the line (about 0.23 is kept for letters like "g", which a number doesn't have).</summary>
    public const double TrimBottom = 0.12;

    /// <summary>A text line's height as a share of its size (Segoe UI 1.33, the other skins' fonts less).</summary>
    public const double TextLine = 1.36;

    /// <summary>Space under the title.</summary>
    public const double TitleGap = 2;

    /// <summary>Space between the number and the bar.</summary>
    public const double BarGap = 6;

    /// <summary>Space between the bar and the min/max line.</summary>
    public const double MinMaxGap = 6;

    /// <summary>Room kept for the widest card padding (left and right together) of the skins.</summary>
    private const double PaddingWidth = 32;

    /// <summary>The tallest card padding (top and bottom together) and value bar of the skins.</summary>
    private const double PaddingHeight = 28;
    private const double BarHeight = 8;

    public static ScreenTileText For(int colSpan, int rowSpan, bool hasTitle, bool showMinMax)
    {
        colSpan = Math.Max(1, colSpan);
        rowSpan = Math.Max(1, rowSpan);
        var width = (colSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx - PaddingWidth;
        var height = (rowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx - PaddingHeight;

        // 29 is 24–25 pixels on the GA II LCD. Two-row and two-column tiles have no room for that beside their number.
        double byHeight = rowSpan switch
        {
            >= 5 => 36,
            4 => 32,
            3 => 29,
            _ => 16,
        };
        var label = Math.Floor(Math.Clamp(width / 5.5, 12, byHeight));

        // "min 1,791 RPM · max 3,582 RPM" in the skins' monospace font is about 17.5 times its size wide; it is cut with "…".
        var minMax = rowSpan >= 5 ? Math.Floor(Math.Clamp(width / 17.5, 12, 24)) : 12;

        var left = height - BarGap - BarHeight
            - (hasTitle ? (label * TextLine) + TitleGap : 0)
            - (showMinMax ? (minMax * TextLine) + MinMaxGap : 0);

        // Three digits and a point with their unit across ("45.0 °C").
        var number = Math.Min((width - (label * 1.6)) / 2.1, left / NumberLine);
        number = Math.Clamp(Math.Floor(number), 24, 200);
        return new ScreenTileText(label, number, minMax, Math.Ceiling(number * NumberLine) + 1, width * 2);
    }
}
