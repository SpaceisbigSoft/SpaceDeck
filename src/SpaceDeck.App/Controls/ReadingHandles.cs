using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Over a device's card while the layout is edited: a handle on every reading and heading, for the mouse, the keyboard and a
/// screen reader. The card below gets no input then. Where it is empty, the tile's own surface is hit. Made only while editing.
/// </summary>
public sealed class ReadingHandles : Panel
{
    private CardItemsPanel? _items;
    private ScrollViewer? _scroller;

    /// <summary>What the handles were last put on: while it is the same, a layout somewhere else costs next to nothing.</summary>
    private (CardPlan Plan, IReadOnlyList<DeviceCardEntry> Entries, string Card, Rect Bounds, Rect View)? _followed;

    public ReadingHandles()
    {
        // The handles' own numbers count within their card only: Tab goes through one card after the other.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        Loaded += (_, _) =>
        {
            LayoutUpdated -= OnLayoutUpdated;
            LayoutUpdated += OnLayoutUpdated;
            Follow();
        };
        Unloaded += (_, _) => LayoutUpdated -= OnLayoutUpdated;
    }

    /// <summary>What the handles lie on.</summary>
    internal CardItemsPanel? Items => _items;

    /// <summary>The part of the card that is seen, in this panel's coordinates: a card higher than its tile scrolls.</summary>
    internal Rect Viewport => _scroller is { } scroller ? scroller.TransformToVisual(this).TransformBounds(new Rect(scroller.RenderSize)) : new Rect(RenderSize);

    /// <summary>What scrolls the card when it is higher than its tile; null while it isn't.</summary>
    internal ScrollViewer? Scroller => _scroller is { ScrollableHeight: > 0.5 } scroller ? scroller : null;

    internal ReadingHandle? HandleOf(string id) => Children.OfType<ReadingHandle>().FirstOrDefault(h => h.Entry.Id == id);

    private void OnLayoutUpdated(object? sender, EventArgs e) => Follow();

    /// <summary>Puts the handles where the readings are now.</summary>
    private void Follow()
    {
        if (DataContext is not TileViewModel { Devices: { } devices } || !FindItems())
        {
            if (Children.Count > 0)
            {
                Children.Clear();
            }

            _followed = null;
            return;
        }

        var places = _items!.TransformToVisual(this);
        var now = (_items.Plan, devices.Entries, devices.Title, places.TransformBounds(new Rect(_items.RenderSize)), Viewport);
        if (_followed is { } before && ReferenceEquals(before.Plan, now.Plan) && ReferenceEquals(before.Entries, now.Entries) && (before.Card, before.Bounds, before.View) == (now.Title, now.Item4, now.Viewport))
        {
            return;
        }

        _followed = now;
        var cells = _items.Plan.Cells;
        var entries = devices.Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var known = Children.OfType<ReadingHandle>().ToDictionary(h => h.Entry.Id, StringComparer.Ordinal);
        for (var i = 0; i < cells.Count; i++)
        {
            if (!entries.TryGetValue(cells[i].Item.Id, out var entry))
            {
                continue; // the card isn't laid out for its new content yet
            }

            if (!known.Remove(entry.Id, out var handle))
            {
                Children.Add(handle = new ReadingHandle(entry));
            }

            // Tab goes by the card's order. The handles themselves don't change places: one that did would lose the focus.
            handle.Show(entry, places.TransformBounds(_items.BoundsOf(cells[i])), i, cells.Count, devices.Title);
        }

        foreach (var gone in known.Values)
        {
            Children.Remove(gone);
        }

        var view = now.Viewport;
        view.Inflate(ReadingHandle.Around + 1, 2);
        if (Clip is not RectangleGeometry clip || clip.Rect != view)
        {
            Clip = new RectangleGeometry(view);
        }
    }

    private bool FindItems()
    {
        if (_items is { IsLoaded: true } && _items.DataContext == DataContext && _items.FindCommonVisualAncestor(this) is not null)
        {
            return true;
        }

        // The tile's content is the sibling of its edit chrome.
        var tile = (DependencyObject)this;
        while (VisualTreeHelper.GetParent(tile) is { } parent && (tile as FrameworkElement)?.DataContext == DataContext)
        {
            tile = parent;
            if (Find<CardItemsPanel>(tile) is { } items && items.DataContext == DataContext)
            {
                _items = items;
                _scroller = null;
                for (var at = VisualTreeHelper.GetParent(items); at is not null && _scroller is null; at = VisualTreeHelper.GetParent(at))
                {
                    _scroller = at as ScrollViewer;
                }

                return true;
            }
        }

        _items = null;
        return false;
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as T ?? Find<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The card below gets no wheel: it scrolls as far as it goes, then the page does.</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        e.Handled = e.Handled || ScrollBy(-e.Delta * 48.0 / Mouse.MouseWheelDeltaForOneLine);
    }

    /// <summary>False = the card can't scroll any further that way.</summary>
    internal bool ScrollBy(double by)
    {
        if (Scroller is not { } scroller || (by < 0 ? scroller.VerticalOffset < 0.5 : scroller.VerticalOffset > scroller.ScrollableHeight - 0.5))
        {
            return false;
        }

        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + by);
        return true;
    }

    /// <summary>Takes no room: the tile's size comes from its card.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var handle in InternalChildren.OfType<ReadingHandle>())
        {
            handle.Measure(handle.Place.Size);
        }

        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var handle in InternalChildren.OfType<ReadingHandle>())
        {
            handle.Arrange(handle.Place);
        }

        return finalSize;
    }
}

/// <summary>
/// Over one reading or heading while the layout is edited: drag it to move, its lower right corner to resize; the arrows move it,
/// Shift and the arrows resize it. What that does is the <see cref="DashboardCanvas"/>'s.
/// </summary>
public sealed class ReadingHandle : Control
{
    /// <summary>How far the outline lies outside the reading; between two there is <see cref="CardFlow.Gap"/>.</summary>
    internal const double Around = 5;

    private const double Grip = 20;

    private static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(
        "Edge", typeof(Brush), typeof(ReadingHandle), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty MutedProperty = DependencyProperty.Register(
        "Muted", typeof(Brush), typeof(ReadingHandle), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private DashboardCanvas? _canvas;
    private int _number;
    private int _count;
    private string _card = "";

    internal ReadingHandle(DeviceCardEntry entry)
    {
        Entry = entry;
        Focusable = true;
        FocusVisualStyle = null;
        SetResourceReference(EdgeProperty, "Skin.Text");
        SetResourceReference(MutedProperty, "Skin.TextMuted");
        Cursor = Cursors.SizeAll;
        ToolTip = IsHeading ? "Drag to move" : "Drag to move, the lower right corner to resize";
        IsKeyboardFocusedChanged += (_, e) =>
        {
            InvalidateVisual();
            if (e.NewValue is true && InputManager.Current.MostRecentInputDevice is KeyboardDevice)
            {
                Canvas?.ShowReading(this);
            }
        };
    }

    internal DeviceCardEntry Entry { get; private set; }

    internal bool IsHeading => Entry.Sensor is null;

    /// <summary>Of the reading, in the coordinates of <see cref="ReadingHandles"/>.</summary>
    internal Rect Place { get; private set; }

    private DashboardCanvas? Canvas
    {
        get
        {
            for (DependencyObject? at = this; at is not null && _canvas is null; at = VisualTreeHelper.GetParent(at))
            {
                _canvas = at as DashboardCanvas;
            }

            return _canvas;
        }
    }

    internal void Show(DeviceCardEntry entry, Rect place, int number, int count, string card)
    {
        (Entry, _number, _count, _card) = (entry, number, count, card);
        if (TabIndex != number)
        {
            TabIndex = number;
        }

        if (Place != place)
        {
            Place = place;
            InvalidateMeasure();
            (VisualTreeHelper.GetParent(this) as UIElement)?.InvalidateArrange();
        }
    }

    internal bool IsOnGrip(Point at) => !IsHeading && at.X >= ActualWidth - Grip && at.Y >= ActualHeight - Grip;

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (!IsMouseOver && !IsKeyboardFocused)
        {
            return;
        }

        var (edge, muted) = ((Brush)GetValue(EdgeProperty), (Brush)GetValue(MutedProperty));
        var pen = IsKeyboardFocused ? new Pen(edge, 2) : new Pen(edge, 1) { DashStyle = new DashStyle([4, 3], 0) };
        var outline = new Rect(RenderSize);
        outline.Inflate(Around - (pen.Thickness / 2), -pen.Thickness / 2);
        drawingContext.DrawRectangle(null, pen, outline);
        if (!IsHeading)
        {
            var (right, bottom) = (outline.Right - 3, outline.Bottom - 3);
            var line = new Pen(muted, 1.2);
            drawingContext.DrawLine(line, new Point(right, bottom - 10), new Point(right - 10, bottom));
            drawingContext.DrawLine(line, new Point(right, bottom - 5), new Point(right - 5, bottom));
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        if (Canvas is not { } canvas)
        {
            return;
        }

        e.Handled = true;
        Focus();
        if (canvas.PressReading(this, canvas.PointOnGrid(e), IsOnGrip(e.GetPosition(this))) && !CaptureMouse())
        {
            canvas.CancelReading();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (IsMouseCaptured)
        {
            Canvas?.DragReading(e);
        }
        else
        {
            var cursor = IsOnGrip(e.GetPosition(this)) ? Cursors.SizeNWSE : Cursors.SizeAll;
            if (Cursor != cursor)
            {
                Cursor = cursor;
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
        {
            e.Handled = true;
            if (Canvas is { } canvas)
            {
                canvas.DragReadingTo(canvas.PointOnGrid(e)); // the dashboard may have scrolled under the pointer
                canvas.DropReading();
            }

            ReleaseMouseCapture();
        }
    }

    /// <summary>Without a mouse-up (another window came up, the card is gone): everything stays as it was.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Canvas?.CancelReading();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        e.Handled |= Canvas?.ReadingKey(this, e.Key, Keyboard.Modifiers) == true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(ReadingHandle owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetLocalizedControlTypeCore() => owner.IsHeading ? "section to arrange" : "reading to arrange";

        protected override string GetClassNameCore() => nameof(ReadingHandle);

        protected override string GetNameCore() => $"{owner.Entry.Label}, {owner._card}, {owner._number + 1} of {owner._count}";

        protected override string GetHelpTextCore() => owner.IsHeading ? "Arrows to move" : "Arrows to move, Shift and arrows to resize";
    }
}
