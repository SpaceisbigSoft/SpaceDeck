using System.Windows;
using System.Windows.Controls;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A thin lane above charts: puts each child where its time is, from <see cref="StartProperty"/> to <see cref="EndProperty"/>,
/// cut off at the ends of the shown range. A very short one keeps a width that can be clicked. Its ends stand where the plot
/// of a <see cref="RangeChart"/> below it has them.
/// </summary>
public sealed class TimeLane : Panel
{
    private const double Narrowest = 10;

    // As RangeChart: room for the numbers of the scale, by the size of their text.
    private const double AxisInTextSizes = 5.6;
    private const double RightEdge = 10;

    public static readonly DependencyProperty LabelSizeProperty = DependencyProperty.Register(
        nameof(LabelSize), typeof(double), typeof(TimeLane), new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FromUnixMsProperty = Register(nameof(FromUnixMs));
    public static readonly DependencyProperty ToUnixMsProperty = Register(nameof(ToUnixMs));

    public static readonly DependencyProperty StartProperty = DependencyProperty.RegisterAttached(
        "Start", typeof(long), typeof(TimeLane), new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty EndProperty = DependencyProperty.RegisterAttached(
        "End", typeof(long), typeof(TimeLane), new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public long FromUnixMs
    {
        get => (long)GetValue(FromUnixMsProperty);
        set => SetValue(FromUnixMsProperty, value);
    }

    public long ToUnixMs
    {
        get => (long)GetValue(ToUnixMsProperty);
        set => SetValue(ToUnixMsProperty, value);
    }

    /// <summary>The size of the charts' numbers; the skin's unless set.</summary>
    public double LabelSize
    {
        get => (double)GetValue(LabelSizeProperty);
        set => SetValue(LabelSizeProperty, value);
    }

    public static long GetStart(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (long)element.GetValue(StartProperty);
    }

    public static void SetStart(DependencyObject element, long value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(StartProperty, value);
    }

    public static long GetEnd(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (long)element.GetValue(EndProperty);
    }

    public static void SetEnd(DependencyObject element, long value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(EndProperty, value);
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        SkinDefault.Follow(this, LabelSizeProperty, "Skin.Size.Small");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(PlaceOf(child, width).Width, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            var (left, width) = PlaceOf(child, finalSize.Width);
            child.Arrange(new Rect(left, 0, width, finalSize.Height));
        }

        return finalSize;
    }

    private (double Left, double Width) PlaceOf(UIElement child, double width)
    {
        var axis = Math.Round(LabelSize * AxisInTextSizes);
        var room = width - axis - RightEdge;
        var length = ToUnixMs - FromUnixMs;
        var (start, end) = (Math.Max(GetStart(child), FromUnixMs), Math.Min(GetEnd(child), ToUnixMs));
        if (room <= 0 || length <= 0 || end < start)
        {
            return (0, 0);
        }

        var wide = Math.Min(room, Math.Max(Narrowest, (end - start) * room / length));
        return (axis + Math.Min((start - FromUnixMs) * room / length, room - wide), wide);
    }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(
        name, typeof(long), typeof(TimeLane), new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsMeasure));
}
