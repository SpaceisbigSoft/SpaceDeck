using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Cells of one size in as many equal columns as fit. With <see cref="ItemHeight"/> only whole rows are shown, and
/// <see cref="Fits"/> says how many cells that is.
/// </summary>
public sealed class HeadroomCells : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = Register(nameof(MinItemWidth), 100d);

    public static readonly DependencyProperty GapProperty = Register(nameof(Gap), 6d);

    /// <summary>The most columns; 0 = any.</summary>
    public static readonly DependencyProperty MaxColumnsProperty = Register(nameof(MaxColumns), 0);

    public static readonly DependencyProperty ItemHeightProperty = Register(nameof(ItemHeight), double.NaN);

    public static readonly DependencyProperty FitsProperty = DependencyProperty.Register(
        nameof(Fits), typeof(int), typeof(HeadroomCells), new FrameworkPropertyMetadata(0));

    private int _columns = 1;
    private double _rowHeight;

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    /// <summary>How many cells the room holds; set after the layout, for a binding with OneWayToSource.</summary>
    public int Fits
    {
        get => (int)GetValue(FitsProperty);
        set => SetValue(FitsProperty, value);
    }

    internal static int ColumnsFor(double width, double least, double gap, int most)
    {
        var fitting = double.IsInfinity(width) ? 1 : Math.Max(1, (int)((width + gap) / (least + gap)));
        return most > 0 ? Math.Min(fitting, most) : fitting;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _columns = ColumnsFor(availableSize.Width, MinItemWidth, Gap, MaxColumns);
        var width = double.IsInfinity(availableSize.Width) ? MinItemWidth : Math.Max(0, (availableSize.Width - ((_columns - 1) * Gap)) / _columns);
        _rowHeight = double.IsFinite(ItemHeight) ? ItemHeight : 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(width, double.IsFinite(ItemHeight) ? ItemHeight : double.PositiveInfinity));
            if (!double.IsFinite(ItemHeight))
            {
                _rowHeight = Math.Max(_rowHeight, child.DesiredSize.Height);
            }
        }

        var rows = (InternalChildren.Count + _columns - 1) / _columns;
        if (double.IsFinite(ItemHeight) && !double.IsInfinity(availableSize.Width))
        {
            var fits = double.IsInfinity(availableSize.Height) ? Math.Max(5, _columns) : _columns * Math.Max(1, (int)((availableSize.Height + Gap) / (ItemHeight + Gap)));
            if (fits != Fits)
            {
                // Not now: whoever listens may add or remove cells, which a panel must not see while it is measured.
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SetCurrentValue(FitsProperty, fits));
            }
        }

        var height = Math.Max(0, (rows * (_rowHeight + Gap)) - Gap);
        return new Size(double.IsInfinity(availableSize.Width) ? MinItemWidth : 0, Math.Min(height, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Max(0, (finalSize.Width - ((_columns - 1) * Gap)) / _columns);
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var top = i / _columns * (_rowHeight + Gap);
            var isWhole = !double.IsFinite(ItemHeight) || i < _columns || top + _rowHeight <= finalSize.Height + 0.5;
            InternalChildren[i].Arrange(isWhole
                ? new Rect(i % _columns * (width + Gap), top, width, _rowHeight)
                : new Rect(-10_000, 0, width, _rowHeight));
        }

        return finalSize;
    }

    private static DependencyProperty Register<T>(string name, T fallback) => DependencyProperty.Register(
        name, typeof(T), typeof(HeadroomCells), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsMeasure));
}
