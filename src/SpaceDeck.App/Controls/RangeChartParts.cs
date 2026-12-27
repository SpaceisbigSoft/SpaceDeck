using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Controls;

/// <summary>One line on a <see cref="RangeChart"/>.</summary>
/// <param name="ColourIndex">The sensor's place in the page's own list: its colour and dashes, the same in every chart.</param>
/// <param name="IsOfAverages">Its lowest and highest are of averages (a calculated sensor over a longer range): the words say so.</param>
public sealed record RangeChartLine(HistoryLine Line, string Name, int ColourIndex, bool IsOfAverages = false, bool IsStopped = false);

/// <summary>A dashed line at an alert limit.</summary>
/// <param name="Value">In the sensor's base unit (°C).</param>
/// <param name="IsBelow">It counts at or below the value, a fan's that may stop.</param>
/// <param name="SensorId">Set = shown only while this sensor's line is the active one.</param>
/// <param name="Names">Whose limit it is, said in the tooltip; null where nobody has to ask.</param>
public sealed record RangeChartLimit(double Value, bool IsCritical = false, bool IsBelow = false, string? SensorId = null, string? Names = null);

/// <summary>What a limit is called in the margin beside the plot.</summary>
/// <param name="Short">Where the page is too narrow for <paramref name="Full"/>.</param>
public sealed record RangeLimitText(string Full, string Short)
{
    public static RangeLimitText Of(RangeChartLimit limit, SensorKind kind, TemperatureUnit unit)
    {
        ArgumentNullException.ThrowIfNull(limit);
        return new(
            RangeChartGeometry.LimitText(kind, limit.Value, limit.IsCritical, unit, isBelow: limit.IsBelow),
            RangeChartGeometry.ShortLimitText(kind, limit.Value, unit, isBelow: limit.IsBelow));
    }
}

/// <summary>The room right of the plot, worked out the same way by every chart and lane of a page, so that their times stay in line.</summary>
internal static class RangeMargin
{
    /// <summary>Without limits: half a time's words may stand out there.</summary>
    public const double Least = 10;

    /// <summary>A narrower plot shows nothing: the margin gives way before.</summary>
    public const double LeastPlot = 40;

    /// <summary>The scale's column in text sizes: the same in every chart, so that times line up from chart to chart.</summary>
    private const double AxisInTextSizes = 5.6;

    /// <summary>Between the plot and a limit's sign.</summary>
    public const double Gap = 8;

    /// <summary>A limit's sign.</summary>
    public const double Mark = 10;

    /// <summary>What stands before the words.</summary>
    public const double BeforeWords = Mark + 5;

    /// <summary>The widths of words measured before: the same few again with every reading, in every chart. Only the window's thread asks.</summary>
    private static readonly Dictionary<(string Words, FontFamily Font, double Size, double PixelsPerDip), double> Widths = [];

    /// <summary>For tests: how many words were measured so far.</summary>
    internal static int Measured { get; private set; }

    /// <summary>The room left of the plot, for the numbers of the scale.</summary>
    public static double AxisFor(double size) => Math.Round(Math.Max(1, size) * AxisInTextSizes);

    /// <param name="limits">All limits of the page, also those that show only while their line is the active one: nothing moves under the pointer.</param>
    /// <param name="width">Of the whole chart. Words that would take more than a quarter of it are shortened, and left out where the plot would get too narrow.</param>
    public static double WidthFor(IEnumerable<RangeLimitText> limits, double width, FontFamily font, double size, double pixelsPerDip)
    {
        double Of(string words) => Gap + BeforeWords + WidthOf(words, font, size, pixelsPerDip) + 2;
        var room = width - AxisFor(size) - LeastPlot;
        var widest = limits.Select(l => Of(l.Full) is var full && full <= width / 4 ? full : Of(l.Short)).Where(w => w <= room).DefaultIfEmpty(0).Max();
        var step = Math.Max(1, size);
        return widest == 0 ? Least : Math.Min(room, Math.Ceiling(Math.Ceiling(widest / step) * step)); // in steps: another digit moves nothing
    }

    private static double WidthOf(string words, FontFamily font, double size, double pixelsPerDip)
    {
        var key = (words, font, size, pixelsPerDip);
        if (!Widths.TryGetValue(key, out var width))
        {
            if (Widths.Count >= 500)
            {
                Widths.Clear(); // many limits and skins later
            }

            Measured++;
            Widths[key] = width = Text(words, font, size, Brushes.Black, pixelsPerDip).Width;
        }

        return width;
    }

    public static FormattedText Text(string text, FontFamily font, double size, Brush brush, double pixelsPerDip) => new(
        text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Max(1, size), brush, pixelsPerDip);
}

/// <summary>A piece of time picked on a chart, from before to.</summary>
public sealed record RangeSelection(long FromUnixMs, long ToUnixMs);

public sealed class RangeSelectedEventArgs(RangeSelection selection) : EventArgs
{
    public RangeSelection Selection { get; } = selection;
}

public sealed class RangeMarkEventArgs(IReadOnlyList<HistoryMark> marks) : EventArgs
{
    /// <summary>Several when they stand too close together for a symbol each.</summary>
    public IReadOnlyList<HistoryMark> Marks { get; } = marks;
}

/// <summary>What moves with the pointer, above the chart: drawing it again leaves the lines alone.</summary>
internal sealed class RangeChartOverlay : FrameworkElement
{
    private readonly Action<DrawingContext> _draw;

    public RangeChartOverlay(Action<DrawingContext> draw)
    {
        _draw = draw;
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext drawingContext) => _draw(drawingContext);
}

/// <summary>The symbol of a crash, an alert, a recording or a switch of the fan profile: the same on a chart, in the lane of recordings and in the list below.</summary>
public sealed class HistoryMarkSign : FrameworkElement
{
    /// <summary>The symbols are drawn for this size.</summary>
    private const double Grid = 12;

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(HistoryMarkKind), typeof(HistoryMarkSign),
        new FrameworkPropertyMetadata(HistoryMarkKind.Recording, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((HistoryMarkSign)d).TakeBrush()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(HistoryMarkSign),
        new FrameworkPropertyMetadata(14d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty BrushProperty = DependencyProperty.Register("Brush", typeof(Brush), typeof(HistoryMarkSign),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public HistoryMarkSign() => TakeBrush();

    public HistoryMarkKind Kind
    {
        get => (HistoryMarkKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>Width and height.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>Draws the symbol into a square. The shapes differ, not only the colors.</summary>
    internal static void Draw(DrawingContext dc, HistoryMarkKind kind, Brush? brush, Point topLeft, double size)
    {
        if (kind is HistoryMarkKind.Critical or HistoryMarkKind.Warning)
        {
            StateMark.Draw(dc, kind == HistoryMarkKind.Critical ? AlertLevel.Critical : AlertLevel.Warning, brush, topLeft, size);
            return;
        }

        dc.PushTransform(new MatrixTransform(size / Grid, 0, 0, size / Grid, topLeft.X, topLeft.Y));
        var pen = new Pen(brush, kind == HistoryMarkKind.Crash ? 2.5 : kind == HistoryMarkKind.FanProfile ? 2 : 1.5);
        pen.Freeze();
        if (kind == HistoryMarkKind.Crash)
        {
            // A cross.
            dc.DrawLine(pen, new Point(1.5, 1.5), new Point(10.5, 10.5));
            dc.DrawLine(pen, new Point(10.5, 1.5), new Point(1.5, 10.5));
        }
        else if (kind == HistoryMarkKind.FanProfile)
        {
            // The three blades of a fan.
            dc.DrawLine(pen, new Point(6, 6), new Point(6, 1));
            dc.DrawLine(pen, new Point(6, 6), new Point(10.5, 9));
            dc.DrawLine(pen, new Point(6, 6), new Point(1.5, 9));
        }
        else
        {
            // The dot of a record button.
            dc.DrawEllipse(null, pen, new Point(6, 6), 5, 5);
            dc.DrawEllipse(brush, null, new Point(6, 6), 2.5, 2.5);
        }

        dc.Pop();
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override Size ArrangeOverride(Size finalSize) => new(Size, Size);

    protected override void OnRender(DrawingContext drawingContext)
    {
        PixelGrid.PushCorner(drawingContext);
        Draw(drawingContext, Kind, (Brush?)GetValue(BrushProperty), default, Size);
        drawingContext.Pop();
    }

    private void TakeBrush() => SetResourceReference(BrushProperty, Kind switch
    {
        HistoryMarkKind.Critical => "Skin.Critical",
        HistoryMarkKind.Warning => "Skin.Warning",
        _ => "Skin.Text",
    });
}

/// <summary>
/// The symbol of one or more marks above the plot: a button without a template, so that keyboard, tooltip and screen
/// readers work as everywhere. The shapes differ, not only the colours.
/// </summary>
internal sealed class RangeMarkButton : Button
{
    /// <summary>Easier to hit than the symbol is large.</summary>
    public const double HitSize = 20;

    private const double SymbolSize = 12;

    private static readonly DependencyProperty WarningProperty = Brush("Warning");
    private static readonly DependencyProperty CriticalProperty = Brush("Critical");
    private static readonly DependencyProperty InkProperty = Brush("Ink");
    private static readonly DependencyProperty HoverProperty = Brush("Hover");

    public RangeMarkButton(RangeMarkGroup group)
    {
        Group = group;
        Template = null;
        Width = HitSize;
        Height = HitSize;
        Padding = default;
        SetResourceReference(WarningProperty, "Skin.Warning");
        SetResourceReference(CriticalProperty, "Skin.Critical");
        SetResourceReference(InkProperty, "Skin.Text");
        SetResourceReference(HoverProperty, "Skin.Hover");
        SetResourceReference(FocusVisualStyleProperty, "Ui.FocusRing.Inside");
    }

    public RangeMarkGroup Group { get; }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var unit = PixelGrid.UnitOf(this);
        var edge = Math.Round((HitSize - SymbolSize) / 2 * unit) / unit;
        drawingContext.DrawRectangle(IsMouseOver ? (Brush?)GetValue(HoverProperty) : Brushes.Transparent, null, new Rect(RenderSize));
        PixelGrid.PushCorner(drawingContext);
        var brush = (Brush?)GetValue(Group.Kind switch
        {
            HistoryMarkKind.Critical => CriticalProperty,
            HistoryMarkKind.Warning => WarningProperty,
            _ => InkProperty,
        });
        HistoryMarkSign.Draw(drawingContext, Group.Kind, brush, new Point(edge, edge), SymbolSize);
        drawingContext.Pop();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsMouseOverProperty)
        {
            InvalidateVisual();
        }
    }

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(RangeMarkButton),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
