using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The texts under a <see cref="QuietBar"/>, each limit's under its own mark (<see cref="QuietRuler.Texts"/>). Children in this
/// order: the scale's start, its end, the warning in words, the same shorter, the critical limit, a text for the middle, the
/// same shorter. What has no room is left out; the tooltip has it.
/// </summary>
public sealed class QuietScale : Panel
{
    public static readonly DependencyProperty WarningMarkProperty = Share(nameof(WarningMark));

    public static readonly DependencyProperty CriticalMarkProperty = Share(nameof(CriticalMark));

    public double WarningMark
    {
        get => (double)GetValue(WarningMarkProperty);
        set => SetValue(WarningMarkProperty, value);
    }

    public double CriticalMark
    {
        get => (double)GetValue(CriticalMarkProperty);
        set => SetValue(CriticalMarkProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? 100 : 0, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double WidthOf(int index) => index < InternalChildren.Count ? InternalChildren[index].DesiredSize.Width : 0;
        var texts = QuietRuler.Texts(finalSize.Width, new QuietTextWidths(WidthOf(0), WidthOf(1), WidthOf(2), WidthOf(3), WidthOf(4), WidthOf(5), WidthOf(6)), WarningMark, CriticalMark);
        double?[] places = [0, Math.Max(0, finalSize.Width - WidthOf(1)), texts.Warning, texts.ShortWarning, texts.Critical, texts.Middle, texts.ShortMiddle];
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Arrange(new Rect(new Point(i < places.Length && places[i] is { } left ? left : QuietHead.Aside, 0), child.DesiredSize));
        }

        return finalSize;
    }

    private static DependencyProperty Share(string name) => DependencyProperty.Register(
        name, typeof(double), typeof(QuietScale), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsArrange));
}

/// <summary>
/// A box's first line: the name at the left, the number at the right end, and between them the first of the other children
/// that has room (longest first). A <see cref="StateMark"/> as the last of those always gets its room: the name gives way.
/// All stand on one baseline.
/// </summary>
public sealed class QuietHead : Panel
{
    /// <summary>Where a child goes that has no room: out of the tile, which clips it.</summary>
    internal const double Aside = -10_000;

    private const double Gap = 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren;
        var width = 0.0;
        var height = 0.0;
        for (var i = children.Count - 1; i >= 0; i--)
        {
            // The name last, in what the others leave it.
            var room = i > 0 || double.IsInfinity(availableSize.Width) ? double.PositiveInfinity
                : Math.Max(0, availableSize.Width - After(children[^1]) - After(Kept()));
            children[i].Measure(new Size(room, double.PositiveInfinity));
            height = Math.Max(height, children[i].DesiredSize.Height);
            width += i == 0 || i == children.Count - 1 || i == children.Count - 2 ? After(children[i]) : 0;
        }

        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        if (children.Count < 2)
        {
            return finalSize;
        }

        var (name, number) = (children[0], children[^1]);
        var baseline = Math.Max(BaselineOf(name), BaselineOf(number));
        var nameWidth = Math.Min(name.DesiredSize.Width, finalSize.Width);
        var nameTop = baseline - BaselineOf(name);
        name.Arrange(new Rect(0, nameTop, nameWidth, name.DesiredSize.Height));
        number.Arrange(new Rect(Math.Max(0, finalSize.Width - number.DesiredSize.Width), baseline - BaselineOf(number), number.DesiredSize.Width, number.DesiredSize.Height));

        var left = nameWidth > 0 ? nameWidth + Gap : 0;
        var room = finalSize.Width - left - After(number);
        for (var i = 1; i < children.Count - 1; i++)
        {
            var child = children[i];
            var size = child.DesiredSize;
            var fits = size.Width > 0 && size.Width <= room + 0.01;
            var top = child is TextBlock ? baseline - BaselineOf(child) : nameTop + ((name.DesiredSize.Height - size.Height) / 2);
            child.Arrange(new Rect(new Point(fits ? left : Aside, top), size));
            room = fits ? -1 : room;
        }

        return finalSize;
    }

    private StateMark? Kept() => InternalChildren.Count > 2 ? InternalChildren[^2] as StateMark : null;

    private static double After(UIElement? child) => child is { DesiredSize.Width: > 0 } ? child.DesiredSize.Width + Gap : 0;

    private static double BaselineOf(UIElement child) =>
        child is TextBlock { DesiredSize.Height: > 0 } text ? text.BaselineOffset + text.Margin.Top : child.DesiredSize.Height;
}

/// <summary>
/// Equal columns with whole-pixel edges, as many as have room (at most <see cref="MaxColumns"/>); a row is as high as its
/// highest item. With <see cref="OnlyWhole"/> (items of one height) what doesn't fit the height isn't drawn, and <see cref="Fits"/> says how many do.
/// </summary>
public sealed class QuietGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = Register(nameof(MinItemWidth), 120d);

    public static readonly DependencyProperty MaxColumnsProperty = Register(nameof(MaxColumns), 2);

    public static readonly DependencyProperty GapProperty = Register(nameof(Gap), 8d);

    public static readonly DependencyProperty RowGapProperty = Register(nameof(RowGap), 8d);

    public static readonly DependencyProperty OnlyWholeProperty = Register(nameof(OnlyWhole), false);

    /// <summary>How many items there is room for; bind it OneWayToSource, which hands on the first guess at once: never 0.</summary>
    public static readonly DependencyProperty FitsProperty = DependencyProperty.Register(
        nameof(Fits), typeof(int), typeof(QuietGrid), new FrameworkPropertyMetadata(3));

    private int _columns = 1;
    private double[] _rows = [];

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public double RowGap
    {
        get => (double)GetValue(RowGapProperty);
        set => SetValue(RowGapProperty, value);
    }

    public bool OnlyWhole
    {
        get => (bool)GetValue(OnlyWholeProperty);
        set => SetValue(OnlyWholeProperty, value);
    }

    public int Fits
    {
        get => (int)GetValue(FitsProperty);
        set => SetValue(FitsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        var width = double.IsInfinity(availableSize.Width) ? (MinItemWidth * MaxColumns) + (Gap * (MaxColumns - 1)) : availableSize.Width;
        _columns = Math.Clamp((int)((width + Gap) / (MinItemWidth + Gap)), 1, Math.Max(1, MaxColumns));
        var item = new Size(Math.Max(0, (width - (Gap * (_columns - 1))) / _columns), double.PositiveInfinity);
        _rows = new double[(count + _columns - 1) / _columns];
        for (var i = 0; i < count; i++)
        {
            InternalChildren[i].Measure(item);
            _rows[i / _columns] = Math.Max(_rows[i / _columns], InternalChildren[i].DesiredSize.Height);
        }

        if (OnlyWhole && _rows.Length > 0 && double.IsFinite(availableSize.Height))
        {
            // After this pass: the items may change with it. They are of one height, or this would go back and forth.
            var fits = Math.Max(1, (int)((availableSize.Height + RowGap) / Math.Max(1, _rows.Max() + RowGap))) * _columns;
            if (fits != Fits)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SetCurrentValue(FitsProperty, fits));
            }
        }

        var height = _rows.Sum() + (RowGap * Math.Max(0, _rows.Length - 1));
        return new Size(double.IsInfinity(availableSize.Width) ? width : 0, OnlyWhole ? Math.Min(height, availableSize.Height) : height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double Edge(int column) => Math.Round(column * (finalSize.Width + Gap) / _columns);
        var top = 0.0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var (row, column) = (i / _columns, i % _columns);
            if (column == 0 && row > 0)
            {
                top += _rows[row - 1] + RowGap;
            }

            var isShown = !OnlyWhole || row == 0 || top + _rows[row] <= finalSize.Height + 0.5;
            InternalChildren[i].Arrange(new Rect(isShown ? Edge(column) : QuietHead.Aside, top, Math.Max(0, Edge(column + 1) - Gap - Edge(column)), _rows[row]));
        }

        return finalSize;
    }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(QuietGrid), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsMeasure));
}
