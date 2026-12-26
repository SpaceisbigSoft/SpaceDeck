using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A part of a scrolled page that grows and shrinks by itself, like the alerts above the boxes for their limits. While
/// someone types in a box on that page, or has scrolled past this part, what stands below it keeps its place: the page is
/// scrolled along (<see cref="SteadyScroll"/>). Its child must be aligned to the top.
/// </summary>
public sealed class SteadyArea : Decorator
{
    /// <summary>Gives back the room it kept, once nobody types and no click is under way: a click must end where it began.</summary>
    private readonly DispatcherTimer _release = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private ScrollViewer? _page;
    private FrameworkElement? _content;
    private double _taken;

    /// <summary>As it was before this pass of the layout, which moves a page that is at its end up on its own.</summary>
    private double _offset;

    public SteadyArea()
    {
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
        _release.Tick += (_, _) => Release();
    }

    /// <summary>In a box below this part. One above it doesn't move anyway.</summary>
    private bool IsTyping => Keyboard.FocusedElement is TextBoxBase box && _page?.IsAncestorOf(box) == true && TopOf(box) > TopOf(this);

    private bool IsAboveTheView => TopOf(this) + _taken <= 0;

    private double TopOf(Visual part) => part.TransformToAncestor(_page!).Transform(default).Y;

    private void Start()
    {
        Stop(); // Loaded can come twice in a row
        for (DependencyObject? above = this; above is not null && _page is null; above = VisualTreeHelper.GetParent(above))
        {
            _page = above as ScrollViewer;
        }

        if (_page is null || Child is not FrameworkElement content)
        {
            return;
        }

        _content = content;
        _taken = content.DesiredSize.Height;
        _offset = _page.VerticalOffset;
        content.SizeChanged += OnContentSized;
        _page.ScrollChanged += OnScrolled;
        _page.LostKeyboardFocus += OnFocusLeft;
    }

    private void Stop()
    {
        _release.Stop();
        MinHeight = 0;
        if (_content is not null)
        {
            _content.SizeChanged -= OnContentSized;
            _content = null;
        }

        if (_page is not null)
        {
            _page.ScrollChanged -= OnScrolled;
            _page.LostKeyboardFocus -= OnFocusLeft;
            _page = null;
        }
    }

    /// <summary>Comes before anything is drawn, so nothing is seen to move there and back.</summary>
    private void OnContentSized(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
        {
            Place(keepsPlace: IsTyping || IsAboveTheView, mayKeepRoom: true);
        }
    }

    private void Place(bool keepsPlace, bool mayKeepRoom)
    {
        var needed = _content!.DesiredSize.Height;
        var next = keepsPlace ? SteadyScroll.After(_offset, _taken, needed) : new(_offset, 0);
        MinHeight = mayKeepRoom ? next.Room : 0;
        _taken = Math.Max(MinHeight, needed);
        if (next.Offset != _offset)
        {
            _offset = next.Offset; // another change can come before the page has told of this one
            _page!.ScrollToVerticalOffset(next.Offset);
        }
    }

    private void OnScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource == _page) // the boxes scroll their text, and tell of it here too
        {
            _offset = e.VerticalOffset;
        }
    }

    private void OnFocusLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (MinHeight > 0)
        {
            _release.Start();
        }
    }

    private void Release()
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed)
        {
            return; // later
        }

        _release.Stop();
        if (!IsTyping)
        {
            Place(keepsPlace: true, mayKeepRoom: false);
        }
    }
}
