using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views.Pages;

public partial class HistoryPage : UserControl
{
    /// <summary>Below this the table says when the highest came under the name instead of in a column.</summary>
    private const double NarrowBelow = 800;

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(
        nameof(IsNarrow), typeof(bool), typeof(HistoryPage), new PropertyMetadata(false));

    private long _closedAt;
    private HistoryRangeViewModel? _shown;
    private Window? _window;

    public HistoryPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => TellShown();
        DataContextChanged += (_, _) => TellShown();
        Unloaded += (_, _) => FollowWindow(null);
        Loaded += (_, _) => FollowWindow(Window.GetWindow(this));
    }

    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }

    private HistoryRangeViewModel? Range => (DataContext as HistoryViewModel)?.Range;

    /// <summary>Zooms out, when neither a chart nor a window over it had a use for the key.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape && Range is { } range && range.BackCommand.CanExecute(null))
        {
            range.BackCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>A minimized window's page is still <see cref="UIElement.IsVisible"/>, so the window is asked too.</summary>
    private void FollowWindow(Window? window)
    {
        if (_window is not null)
        {
            _window.StateChanged -= OnWindowStateChanged;
        }

        _window = window;
        if (window is not null)
        {
            window.StateChanged += OnWindowStateChanged;
        }

        TellShown();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => TellShown();

    /// <summary>It loads and refreshes only while it can be seen: not in the tray, minimized or on another page.</summary>
    private void TellShown()
    {
        var now = IsVisible && IsLoaded && _window is not { WindowState: WindowState.Minimized } ? Range : null;
        if (now == _shown)
        {
            return;
        }

        if (_shown is not null)
        {
            _shown.IsShown = false;
        }

        _shown = now;
        if (now is not null)
        {
            now.IsShown = true;
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => IsNarrow = e.NewSize.Width < NarrowBelow;

    private void Add_Click(object sender, RoutedEventArgs e) => Open(AddPopup);

    private void Pick_Click(object sender, RoutedEventArgs e) => Open(PickPopup);

    /// <summary>A press of the button while its window is open closes it first, by itself: it must not open again.</summary>
    private void Open(Popup popup)
    {
        if (Environment.TickCount64 - _closedAt > 200)
        {
            popup.IsOpen = true;
        }
    }

    private void Popup_Opened(object? sender, EventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        var box = sender == AddPopup ? SearchBox : FromDateBox;
        box.Focus();
        box.SelectAll();
    });

    private void Popup_Closed(object? sender, EventArgs e)
    {
        _closedAt = Environment.TickCount64;

        // The focus went with the window: back to where it was opened from, unless the user clicked something else.
        if (Keyboard.FocusedElement is null or Window)
        {
            (sender == AddPopup ? AddButton : PickButton).Focus();
        }
    }

    private void Popup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            var popup = AddPopup.IsOpen ? AddPopup : PickPopup;
            popup.IsOpen = false;
            (popup == AddPopup ? AddButton : PickButton).Focus();
            e.Handled = true;
        }
    }

    /// <summary>Takes a sensor off; the keyboard goes on with the next row.</summary>
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: HistorySensorRow row } || Range is not { } range)
        {
            return;
        }

        var at = range.Rows.IndexOf(row);
        range.History.ToggleCommand.Execute(row.Sensor);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Table.ItemContainerGenerator.ContainerFromIndex(Math.Min(at, range.Rows.Count - 1)) is { } next && LastButton(next) is { } button)
            {
                button.Focus();
            }
            else
            {
                AddButton.Focus();
            }
        });
    }

    private static Button? LastButton(DependencyObject parent)
    {
        for (var i = VisualTreeHelper.GetChildrenCount(parent) - 1; i >= 0; i--)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as Button ?? LastButton(child)) is { } button)
            {
                return button;
            }
        }

        return null;
    }
}
