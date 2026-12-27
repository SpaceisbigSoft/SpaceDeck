using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Equal columns of equally high items, only as many as fit whole; the rest isn't drawn. It says how many that are
/// (<see cref="Room"/>), so the view model can leave out the others and count them.
/// </summary>
public sealed class FitPanel : Panel
{
    public static readonly DependencyProperty FitsProperty = DependencyProperty.Register(
        nameof(Fits), typeof(int), typeof(FitPanel), new FrameworkPropertyMetadata(0));

    /// <summary>The tile's, which hears from each of its views how many fit there.</summary>
    public static readonly DependencyProperty RoomProperty = DependencyProperty.Register(
        nameof(Room), typeof(FitRoom), typeof(FitPanel), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure,
            (d, e) => (e.OldValue as FitRoom)?.Forget(d))); // measured again, it tells the new one

    /// <summary>An item has less room than <see cref="RoomyWidth"/> by <see cref="RoomyHeight"/>: it can leave something out. Inherited by the items.</summary>
    public static readonly DependencyProperty IsTightProperty = DependencyProperty.RegisterAttached(
        "IsTight", typeof(bool), typeof(FitPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>
    /// Which items there are and how long their texts are, also those left out; null where all are equally high. The panel only sees the shown ones, so for items of different heights this
    /// tells it when more may fit again (<see cref="SteadyCount"/>).
    /// </summary>
    public static readonly DependencyProperty ItemsKeyProperty = DependencyProperty.Register(
        nameof(ItemsKey), typeof(string), typeof(FitPanel), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));

    // The items' font: with a smaller one more may fit again.
    private static readonly DependencyProperty FontProperty = DependencyProperty.Register(
        "Font", typeof(FontFamily), typeof(FitPanel), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, OnFontChanged));

    private static readonly DependencyProperty TextSizeProperty = DependencyProperty.Register(
        "TextSize", typeof(double), typeof(FitPanel), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure, OnFontChanged));

    private readonly SteadyCount _steady = new();
    private Size _room;
    private int _columns = 1;
    private double _itemHeight;
    private int _fits;
    private bool _isReporting;
    private bool _isGone;

    public FitPanel()
    {
        ClipToBounds = true;
        SetResourceReference(FontProperty, "Skin.Font.Body");
        SetResourceReference(TextSizeProperty, "Skin.Size.Body");
        Loaded += (_, _) =>
        {
            _isGone = false;
            InvalidateMeasure(); // its room was forgotten when it went out of sight
        };
        Unloaded += (_, _) =>
        {
            _isGone = true;
            Room?.Forget(this);
        };
    }

    public double MinItemWidth { get; set; } = 120;

    public double Gap { get; set; } = 12;

    public double RowGap { get; set; } = 8;

    /// <summary>0 = as many as fit.</summary>
    public int MaxColumns { get; set; }

    public double RoomyWidth { get; set; }

    public double RoomyHeight { get; set; }

    /// <summary>How many whole items there is room for, at least one; 0 until measured in a limited height.</summary>
    public int Fits
    {
        get => (int)GetValue(FitsProperty);
        set => SetValue(FitsProperty, value);
    }

    public FitRoom? Room
    {
        get => (FitRoom?)GetValue(RoomProperty);
        set => SetValue(RoomProperty, value);
    }

    public string? ItemsKey
    {
        get => (string?)GetValue(ItemsKeyProperty);
        set => SetValue(ItemsKeyProperty, value);
    }

    public static bool GetIsTight(DependencyObject element) => (bool)element.GetValue(IsTightProperty);

    public static void SetIsTight(DependencyObject element, bool value) => element.SetValue(IsTightProperty, value);

    private double ItemWidth(double width) => Math.Max(0, (width - ((_columns - 1) * Gap)) / _columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? MinItemWidth : availableSize.Width;
        var room = Math.Max(1, (int)Math.Floor((width + Gap + 0.01) / (MinItemWidth + Gap)));
        _columns = MaxColumns > 0 ? Math.Min(room, MaxColumns) : room;
        var itemWidth = ItemWidth(width);
        SetIsTight(this, availableSize.Height < RoomyHeight || itemWidth < RoomyWidth); // before the items measure themselves

        _itemHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(itemWidth, double.PositiveInfinity));
            _itemHeight = Math.Max(_itemHeight, child.DesiredSize.Height);
        }

        var count = InternalChildren.Count;
        if (count == 0 || _itemHeight <= 0)
        {
            return default;
        }

        var rows = (count + _columns - 1) / _columns;
        if (double.IsInfinity(availableSize.Height))
        {
            _fits = count;
        }
        else
        {
            var whole = SteadyCount.Whole(availableSize.Height, _itemHeight, RowGap);
            _fits = whole * _columns;
            rows = Math.Min(rows, whole);
            _room = availableSize;
            Report();
        }

        return new Size(double.IsInfinity(availableSize.Width) ? width : 0, Math.Min((rows * (_itemHeight + RowGap)) - RowGap, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = ItemWidth(finalSize.Width);
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            // What doesn't fit lies outside, where it is cut off, until the view model has left it out.
            var top = i < _fits ? i / _columns * (_itemHeight + RowGap) : finalSize.Height + 1;
            InternalChildren[i].Arrange(new Rect(i % _columns * (width + Gap), top, width, _itemHeight));
        }

        return finalSize;
    }

    /// <summary>
    /// After this layout: the answer changes the list that is being laid out. Only then is it kept as the lowest one, since
    /// the first layout may come before the items' bindings.
    /// </summary>
    private void Report()
    {
        if (_isReporting)
        {
            return;
        }

        _isReporting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _isReporting = false;
            // Without a key the items are equally high: what was measured holds, and keeping the lowest would only hide items.
            SetCurrentValue(FitsProperty, ItemsKey is { } key ? _steady.Next(_room.Width, _room.Height, key, _fits) : _fits);
            if (!_isGone)
            {
                Room?.Set(this, Fits);
            }
        });
    }

    private static void OnFontChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((FitPanel)d)._steady.Forget();
}
