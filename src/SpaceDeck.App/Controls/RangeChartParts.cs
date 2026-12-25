using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.History;

namespace SpaceDeck.App.Controls;

/// <summary>One line on a <see cref="RangeChart"/>.</summary>
/// <param name="ColourIndex">The sensor's place in the page's own list: its colour and dashes, the same in every chart.</param>
/// <param name="IsOfAverages">Its lowest and highest are of averages (a calculated sensor over a longer range): the words say so.</param>
public sealed record RangeChartLine(HistoryLine Line, string Name, int ColourIndex, bool IsOfAverages = false, bool IsStopped = false);

/// <summary>A dashed line at an alert limit.</summary>
/// <param name="Value">In the sensor's base unit (°C).</param>
/// <param name="Text">Null = "Warns at 85 °C", "Critical from 95 °C".</param>
/// <param name="SensorId">Set = shown only while this sensor's line is the active one.</param>
/// <param name="Names">Whose limit it is, said after the text; null where nobody has to ask.</param>
public sealed record RangeChartLimit(double Value, bool IsCritical = false, string? Text = null, string? SensorId = null, string? Names = null);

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
