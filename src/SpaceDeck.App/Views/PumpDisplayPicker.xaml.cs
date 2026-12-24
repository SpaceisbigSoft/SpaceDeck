using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SpaceDeck.App.Views;

/// <summary>Chooses a cooler screen's ready-made display.</summary>
public partial class PumpDisplayPicker : UserControl
{
    public PumpDisplayPicker()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is { } chosen && List.Template.FindName("Scroll", List) is ScrollViewer scroll
            && List.ItemContainerGenerator.ContainerFromItem(chosen) is ListBoxItem item && item.IsDescendantOf(scroll))
        {
            // Not ScrollIntoView: that scrolls the page as well.
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + item.TranslatePoint(default, scroll).Y - 40);
        }
    }

    /// <summary>At its top or bottom the wheel goes on with the page.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (List.Template.FindName("Scroll", List) is not ScrollViewer scroll
            || (e.Delta > 0 ? scroll.VerticalOffset > 0 : scroll.VerticalOffset < scroll.ScrollableHeight))
        {
            return;
        }

        e.Handled = true;
        (VisualTreeHelper.GetParent(this) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }
}
