using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.History;

namespace SpaceDeck.App.Controls;

/// <summary>One line on a <see cref="RangeChart"/>.</summary>
/// <param name="ColourIndex">The sensor's place in the page's own list: its colour and dashes, the same in every chart.</param>
/// <param name="IsOfAverages">Its lowest and highest are of averages (a calculated sensor over a longer range): the words say so.</param>
public sealed record RangeChartLine(HistoryLine Line, string Name, int ColourIndex, bool IsOfAverages = false);

/// <summary>A dashed line at an alert limit.</summary>
/// <param name="Value">In the sensor's base unit (°C).</param>
/// <param name="Text">Null = "Warns at 85 °C", "Critical at 95 °C".</param>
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
        var ink = (Brush?)GetValue(InkProperty);
        switch (Group.Kind)
        {
            case HistoryMarkKind.Critical:
                StateMark.Draw(drawingContext, AlertLevel.Critical, (Brush?)GetValue(CriticalProperty), new Point(edge, edge), SymbolSize);
                break;
            case HistoryMarkKind.Warning:
                StateMark.Draw(drawingContext, AlertLevel.Warning, (Brush?)GetValue(WarningProperty), new Point(edge, edge), SymbolSize);
                break;
            case HistoryMarkKind.Crash:
                // A cross.
                var pen = new Pen(ink, 2.5);
                pen.Freeze();
                const double In = 1.5;
                drawingContext.DrawLine(pen, new Point(edge + In, edge + In), new Point(edge + SymbolSize - In, edge + SymbolSize - In));
                drawingContext.DrawLine(pen, new Point(edge + SymbolSize - In, edge + In), new Point(edge + In, edge + SymbolSize - In));
                break;
            default:
                // The dot of a record button.
                var ring = new Pen(ink, 1.5);
                ring.Freeze();
                var middle = new Point(edge + (SymbolSize / 2), edge + (SymbolSize / 2));
                drawingContext.DrawEllipse(null, ring, middle, 5, 5);
                drawingContext.DrawEllipse(ink, null, middle, 2.5, 2.5);
                break;
        }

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
