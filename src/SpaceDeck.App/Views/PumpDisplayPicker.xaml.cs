using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>Chooses a cooler screen's ready-made display.</summary>
public partial class PumpDisplayPicker : UserControl
{
    public static readonly DependencyProperty RoomAboveProperty = DependencyProperty.Register(
        nameof(RoomAbove), typeof(double), typeof(PumpDisplayPicker), new PropertyMetadata(0d, (d, _) => ((PumpDisplayPicker)d).PlaceList()));

    public PumpDisplayPicker()
    {
        InitializeComponent();
        List.RequestBringIntoView += OnBringIntoView;
    }

    /// <summary>
    /// Shows only the displays of the group looked at (<see cref="CoolerScreenViewModel.ShownDisplays"/>), without a heading or a scroll
    /// bar of its own; else all of them, by group. Set once, in XAML.
    /// </summary>
    public bool IsOneGroup
    {
        get;
        set
        {
            field = value;
            if (value)
            {
                List.GroupStyle.Clear();
                List.MaxHeight = double.PositiveInfinity;
                PlaceList();
                List.Template = (ControlTemplate)FindResource("WithoutScrollBar");
                List.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(CoolerScreenViewModel.ShownDisplays)));
                List.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(CoolerScreenViewModel.ShownDisplay)));
            }
        }
    }

    /// <summary>For one group: as much above the displays is covered while the page scrolls. A display the keyboard goes to stays clear of it.</summary>
    public double RoomAbove
    {
        get => (double)GetValue(RoomAboveProperty);
        set => SetValue(RoomAboveProperty, value);
    }

    private void PlaceList() => List.Margin = new Thickness(-4, RoomAbove, -4, 0); // -4: the displays' own margin

    private void OnBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (RoomAbove > 0 && e is { TargetRect.IsEmpty: true, TargetObject: ListBoxItem item })
        {
            e.Handled = true;
            item.BringIntoView(new Rect(0, -RoomAbove, item.ActualWidth, item.ActualHeight + RoomAbove));
        }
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
