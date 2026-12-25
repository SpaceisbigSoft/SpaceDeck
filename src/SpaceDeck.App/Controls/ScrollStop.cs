using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Around a <see cref="ScrollViewer"/> of readings: while there is more than fits, Tab stops here and the arrow keys, Page
/// Up, Page Down, Home and End scroll. Not the ScrollViewer itself: one that can have the focus also takes every mouse click,
/// and a dashboard's own window is moved by dragging it.
/// </summary>
public sealed class ScrollStop : Decorator
{
    /// <summary>One press of an arrow key: a grid row.</summary>
    private const double Step = 48;

    public ScrollStop()
    {
        SetResourceReference(FocusVisualStyleProperty, "Ui.FocusRing.Inside");
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, Child)) // not one inside a tile
            {
                Focusable = Child is ScrollViewer { ScrollableHeight: > 0.5 };
            }
        }));
    }

    /// <summary>The list inside (an ItemsControl with equally high rows) ends with a whole row, not in the middle of one.</summary>
    public bool EndsWithWholeRow { get; set; }

    /// <summary>With <see cref="EndsWithWholeRow"/>: the space below each row.</summary>
    public double RowGap { get; set; }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (EndsWithWholeRow && Child is ScrollViewer { Content: ItemsControl list }
            && list.ItemContainerGenerator.ContainerFromIndex(0) is UIElement { DesiredSize.Height: > 0 } row)
        {
            Child.Arrange(new Rect(0, 0, arrangeSize.Width,
                WholeRows.HeightOf(arrangeSize.Height, row.DesiredSize.Height, RowGap, list.DesiredSize.Height)));
            return arrangeSize;
        }

        return base.ArrangeOverride(arrangeSize);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !ReferenceEquals(e.OriginalSource, this) || Keyboard.Modifiers != ModifierKeys.None || Child is not ScrollViewer scroller)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Up:
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset - Step);
                break;
            case Key.Down:
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset + Step);
                break;
            case Key.PageUp:
                scroller.PageUp();
                break;
            case Key.PageDown:
                scroller.PageDown();
                break;
            case Key.Home:
                scroller.ScrollToTop();
                break;
            case Key.End:
                scroller.ScrollToBottom();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(ScrollStop owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

        protected override string GetClassNameCore() => nameof(ScrollStop);

        /// <summary>Only a stop is worth a mention: around a list that fits it is nothing.</summary>
        protected override bool IsControlElementCore() => Owner.Focusable;
    }
}
