using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Beside something long on a page that scrolls: its content moves along, so that it stays in view as long as this element's own area
/// (as high as what stands beside it) does.
/// </summary>
public sealed class StaysInView : Decorator
{
    private readonly TranslateTransform _move = new();
    private ScrollViewer? _page;

    public StaysInView()
    {
        Loaded += (_, _) =>
        {
            Leave();
            DependencyObject? at = this;
            while (at is not null and not ScrollViewer)
            {
                at = VisualTreeHelper.GetParent(at);
            }

            _page = at as ScrollViewer;
            if (_page is not null)
            {
                _page.ScrollChanged += OnScrolled;
                Place();
            }
        };
        Unloaded += (_, _) => Leave();
        SizeChanged += (_, _) => Place();
    }

    /// <summary>Between the top of the page's visible part and the content.</summary>
    public double Gap { get; set; } = 8;

    public override UIElement? Child
    {
        get => base.Child;
        set
        {
            base.Child = value;
            if (value is not null)
            {
                value.RenderTransform = _move;
            }
        }
    }

    /// <summary>At the top, not in the middle of the area.</summary>
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(0, 0, arrangeSize.Width, Child.DesiredSize.Height));
        return arrangeSize;
    }

    private void OnScrolled(object sender, ScrollChangedEventArgs e) => Place();

    /// <summary>Only moves what is drawn: no new layout while the page scrolls.</summary>
    private void Place()
    {
        if (_page is not null && Child is { } child && IsDescendantOf(_page))
        {
            _move.Y = Math.Round(Math.Clamp(Gap - TranslatePoint(default, _page).Y, 0, Math.Max(0, ActualHeight - child.DesiredSize.Height)));
        }
    }

    private void Leave()
    {
        if (_page is not null)
        {
            _page.ScrollChanged -= OnScrolled;
            _page = null;
        }
    }
}
