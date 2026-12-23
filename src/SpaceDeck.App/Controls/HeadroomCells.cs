using System.Windows;
using System.Windows.Controls;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Cells of one size in as many equal columns as fit, all of them shown (<see cref="FitPanel"/> leaves out what has no room).
/// </summary>
public sealed class HeadroomCells : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = Register(nameof(MinItemWidth), 100d);

    public static readonly DependencyProperty GapProperty = Register(nameof(Gap), 6d);

    /// <summary>The most columns; 0 = any.</summary>
    public static readonly DependencyProperty MaxColumnsProperty = Register(nameof(MaxColumns), 0);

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

    internal static int ColumnsFor(double width, double least, double gap, int most)
    {
        var fitting = double.IsInfinity(width) ? 1 : Math.Max(1, (int)((width + gap) / (least + gap)));
        return most > 0 ? Math.Min(fitting, most) : fitting;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _columns = ColumnsFor(availableSize.Width, MinItemWidth, Gap, MaxColumns);
        var width = double.IsInfinity(availableSize.Width) ? MinItemWidth : Math.Max(0, (availableSize.Width - ((_columns - 1) * Gap)) / _columns);
        _rowHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            _rowHeight = Math.Max(_rowHeight, child.DesiredSize.Height);
        }

        var rows = (InternalChildren.Count + _columns - 1) / _columns;
        var height = Math.Max(0, (rows * (_rowHeight + Gap)) - Gap);
        return new Size(double.IsInfinity(availableSize.Width) ? MinItemWidth : 0, Math.Min(height, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Max(0, (finalSize.Width - ((_columns - 1) * Gap)) / _columns);
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(new Rect(i % _columns * (width + Gap), i / _columns * (_rowHeight + Gap), width, _rowHeight));
        }

        return finalSize;
    }

    private static DependencyProperty Register<T>(string name, T fallback) => DependencyProperty.Register(
        name, typeof(T), typeof(HeadroomCells), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsMeasure));
}
