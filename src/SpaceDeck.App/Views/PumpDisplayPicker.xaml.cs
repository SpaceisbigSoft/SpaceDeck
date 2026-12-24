using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SpaceDeck.App.Views;

/// <summary>Chooses a cooler screen's ready-made display.</summary>
public partial class PumpDisplayPicker : UserControl
{
    public PumpDisplayPicker()
    {
        InitializeComponent();
    }

    /// <summary>Also when it only appears later, with "A ready-made display" chosen: its items are there after the next layout.</summary>
    private void OnVisible(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ShowChosen);
        }
    }

    private void ShowChosen()
    {
        if (List.SelectedItem is { } chosen && List.Template.FindName("Scroll", List) is ScrollViewer scroll
            && List.ItemContainerGenerator.ContainerFromItem(chosen) is ListBoxItem item && item.IsDescendantOf(scroll))
        {
            // Not ScrollIntoView: that scrolls the page as well. 72: room for a group's heading and note above its first row.
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + item.TranslatePoint(default, scroll).Y - 72);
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
