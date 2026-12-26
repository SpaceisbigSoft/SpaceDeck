using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SpaceDeck.Core.History;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A thin lane above charts: puts each child where its time is, from <see cref="StartProperty"/> to <see cref="EndProperty"/>,
/// cut off at the ends of the shown range. A short one has no room for words: it gets <see cref="IsShortProperty"/>
/// and the width of a symbol that can be clicked. Its ends stand where the plot
/// of a <see cref="RangeChart"/> below it has them.
/// </summary>
public sealed class TimeLane : Panel
{
    /// <summary>Below this a name would only be its first letters.</summary>
    private const double RoomForWords = 40;

    /// <summary>A symbol's place, its middle in the middle of the time.</summary>
    private const double SymbolWidth = 22;

    // As RangeChart: room for the numbers of the scale, by the size of their text.
    private const double AxisInTextSizes = 5.6;

    public static readonly DependencyProperty LabelSizeProperty = DependencyProperty.Register(
        nameof(LabelSize), typeof(double), typeof(TimeLane), new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty LabelFontProperty = DependencyProperty.Register(
        nameof(LabelFont), typeof(FontFamily), typeof(TimeLane), new FrameworkPropertyMetadata(new FontFamily("Segoe UI"), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty PageLimitsProperty = DependencyProperty.Register(
        nameof(PageLimits), typeof(IReadOnlyList<RangeLimitText>), typeof(TimeLane), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FromUnixMsProperty = Register(nameof(FromUnixMs));
    public static readonly DependencyProperty ToUnixMsProperty = Register(nameof(ToUnixMs));

    public static readonly DependencyProperty StartProperty = DependencyProperty.RegisterAttached(
        "Start", typeof(long), typeof(TimeLane), new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty EndProperty = DependencyProperty.RegisterAttached(
        "End", typeof(long), typeof(TimeLane), new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>Set by the lane: the child is a symbol's width and shows no words.</summary>
    public static readonly DependencyProperty IsShortProperty = DependencyProperty.RegisterAttached("IsShort", typeof(bool), typeof(TimeLane));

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

    /// <summary>The font of the charts' numbers; the skin's unless set.</summary>
    public FontFamily LabelFont
    {
        get => (FontFamily)GetValue(LabelFontProperty);
        set => SetValue(LabelFontProperty, value);
    }

    /// <summary>As the charts' (<see cref="RangeChart.PageLimits"/>): the lane ends where their plots do.</summary>
    public IReadOnlyList<RangeLimitText>? PageLimits
    {
        get => (IReadOnlyList<RangeLimitText>?)GetValue(PageLimitsProperty);
        set => SetValue(PageLimitsProperty, value);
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

    public static bool GetIsShort(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IsShortProperty);
    }

    public static void SetIsShort(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsShortProperty, value);
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        SkinDefault.Follow(this, LabelSizeProperty, "Skin.Size.Small");
        SkinDefault.Follow(this, LabelFontProperty, "Skin.Font.Body");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        var height = 0.0;
        var margin = MarginFor(width);
        foreach (UIElement child in InternalChildren)
        {
            var (_, wide, isShort) = PlaceOf(child, width, margin);
            SetIsShort(child, isShort);
            child.Measure(new Size(wide, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Short ones close together would cover each other, and only the last could be clicked.
        var axis = Math.Round(LabelSize * AxisInTextSizes);
        var margin = MarginFor(finalSize.Width);
        var children = InternalChildren.Cast<UIElement>().Select(c => (Child: c, Place: PlaceOf(c, finalSize.Width, margin))).ToList();
        var shown = children.Where(c => c.Place.Width > 0).ToList();
        var lefts = LanePlaces.Apart([.. shown.Select(c => new LanePlace(c.Place.Left - axis, c.Place.Width, c.Place.IsShort))], finalSize.Width - axis - margin);
        for (var i = 0; i < shown.Count; i++)
        {
            shown[i].Child.Arrange(new Rect(axis + lefts[i], 0, shown[i].Place.Width, finalSize.Height));
        }

        foreach (var (child, _) in children.Where(c => c.Place.Width <= 0))
        {
            child.Arrange(default);
        }

        return finalSize;
    }

    private double MarginFor(double width) =>
        RangeMargin.WidthFor(PageLimits ?? [], width, LabelFont, LabelSize, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private (double Left, double Width, bool IsShort) PlaceOf(UIElement child, double width, double margin)
    {
        var axis = Math.Round(LabelSize * AxisInTextSizes);
        var room = width - axis - margin;
        var length = ToUnixMs - FromUnixMs;
        var (start, end) = (Math.Max(GetStart(child), FromUnixMs), Math.Min(GetEnd(child), ToUnixMs));
        if (room <= 0 || length <= 0 || end < start)
        {
            return (0, 0, false);
        }

        var (from, to) = ((start - FromUnixMs) * room / length, (end - FromUnixMs) * room / length);
        if (to - from >= RoomForWords)
        {
            return (axis + from, to - from, false);
        }

        // Never off the end of the lane.
        var wide = Math.Min(room, SymbolWidth);
        return (axis + Math.Clamp(((from + to) / 2) - (wide / 2), 0, room - wide), wide, true);
    }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(
        name, typeof(long), typeof(TimeLane), new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsMeasure));
}
