using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>The "Devices" tile: a card for every device. DataContext: its <see cref="TileViewModel"/>.</summary>
public partial class DevicesView : UserControl
{
    /// <summary>Where the window was when the mouse button went down: a dashboard's own window can be dragged by a reading too.</summary>
    private Point? _pressedAt;

    public DevicesView()
    {
        InitializeComponent();
        PreviewMouseLeftButtonDown += (_, _) => _pressedAt = WindowPlace;
        PreviewKeyDown += (_, _) => _pressedAt = null;
        AddHandler(ReadingBox.OpenedEvent, new RoutedEventHandler((_, e) =>
        {
            var wasDragged = _pressedAt is { } place && place != WindowPlace;
            _pressedAt = null;
            if (!wasDragged && Find<ReadingBox>(e.OriginalSource) is { } box && ReadingOf(box) is { } reading && Tile is { } tile)
            {
                e.Handled = true;
                Dashboard?.ShowReading(tile, reading);
            }
        }));
    }

    private TileViewModel? Tile => DataContext as TileViewModel;

    private Point? WindowPlace => Window.GetWindow(this) is { } window ? new Point(window.Left, window.Top) : null;

    private DashboardCanvas? Canvas => Find<DashboardCanvas>(this);

    private DashboardDocumentViewModel? Dashboard => Canvas?.DataContext as DashboardDocumentViewModel;

    private static DeviceCardReading? ReadingOf(ReadingBox box) => (VisualTreeHelper.GetParent(box) as ReadingRowsPanel)?.ReadingOf(box);

    /// <summary>With nothing to scroll in the tile the wheel is the page's.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Scroller.ScrollableHeight <= 0.5 && VisualTreeHelper.GetParent(this) is UIElement parent)
        {
            e.Handled = true;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
        }
    }

    private static T? Find<T>(object? source) where T : DependencyObject
    {
        var element = source as DependencyObject;
        while (element is not null and not T)
        {
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return (T?)element;
    }

    private void Menu_Click(object sender, RoutedEventArgs e) => Open(sender as FrameworkElement, null, PlacementMode.Bottom);

    /// <summary>Right-click anywhere on a card, also on a reading. The sidebar has a menu of its own there.</summary>
    private void Card_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (Canvas is { RowMenus: true })
        {
            e.Handled = Open(sender as FrameworkElement, Find<ReadingBox>(e.OriginalSource), e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint);
        }
    }

    private bool Open(FrameworkElement? from, ReadingBox? box, PlacementMode placement)
    {
        if (from?.DataContext is not DeviceCardItem card || Tile is not { } tile || Dashboard is not { } dashboard)
        {
            return false;
        }

        var menu = new ContextMenu { PlacementTarget = box ?? from, Placement = placement };
        foreach (var item in DeviceCardMenu.Items(dashboard, tile, card, box is null ? null : ReadingOf(box), FocusCard))
        {
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
        return true;
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DeviceCardItem card } && Tile is { } tile)
        {
            Dashboard?.ChooseReadings(tile, card);
        }
    }

    private void ShowHidden_Click(object sender, RoutedEventArgs e)
    {
        if (Tile is not { } tile || Dashboard is not { } dashboard)
        {
            return;
        }

        var menu = new ContextMenu { PlacementTarget = ShowHidden, Placement = PlacementMode.Bottom };
        foreach (var item in DeviceCardMenu.HiddenDevices(dashboard, tile, FocusCard))
        {
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    /// <summary>After a move or a hide the card is drawn anew somewhere else, or gone: the keyboard goes on from there.</summary>
    private void FocusCard(int index) => Dispatcher.InvokeAsync(() =>
    {
        var card = CardList.ItemContainerGenerator.ContainerFromIndex(Math.Clamp(index, 0, Math.Max(0, CardList.Items.Count - 1))) as ContentPresenter;
        ((card?.ContentTemplate?.FindName("MenuButton", card) as UIElement) ?? ShowHidden).Focus();
    }, DispatcherPriority.Loaded);
}

/// <summary>The menu of a device's card: its "…" button, and right-click on the card.</summary>
internal static class DeviceCardMenu
{
    /// <param name="reading">The reading that was right-clicked, if any.</param>
    /// <param name="focusCard">Called with the place of the card that has the keyboard after the change.</param>
    public static IReadOnlyList<Control> Items(DashboardDocumentViewModel dashboard, TileViewModel tile, DeviceCardItem card, DeviceCardReading? reading, Action<int>? focusCard = null)
    {
        var items = new List<Control>();
        MenuItem Add(string text, Action choose, bool isEnabled = true)
        {
            var item = Item(text, choose);
            item.IsEnabled = isEnabled;
            items.Add(item);
            return item;
        }

        var devices = tile.Devices!;
        var at = devices.Cards.IndexOf(card);
        if (reading is not null)
        {
            Add("Open graph", () => dashboard.ShowReading(tile, reading));
            Add($"Hide “{reading.Label}”", () => dashboard.HideReading(tile, card, reading));
            items.Add(new Separator());
        }

        Add("Choose rows…", () => dashboard.ChooseReadings(tile, card));
        Add("Rename heading…", () => dashboard.RenameCard(tile, card));
        if (tile.Spec.Labels?.ContainsKey(card.Key) == true)
        {
            Add("Use the device’s own name", () => dashboard.ResetCardName(tile, card));
        }

        items.Add(new Separator());
        Add("Move up", () => Move(-1), at > 0);
        Add("Move down", () => Move(1), at >= 0 && at < devices.Cards.Count - 1);
        items.Add(new Separator());
        Add("Hide this device", () =>
        {
            dashboard.SetCardHidden(tile, card.Card, hidden: true);
            focusCard?.Invoke(at);
        });
        if (devices.HiddenCards.Count > 0)
        {
            var show = new MenuItem { Header = "Show hidden device" };
            foreach (var item in HiddenDevices(dashboard, tile, focusCard))
            {
                show.Items.Add(item);
            }

            items.Add(show);
        }

        items.Add(new Separator());
        Add("Colors…", () => dashboard.ChooseReadingColoursCommand.Execute(null));
        return items;

        void Move(int by)
        {
            dashboard.MoveCard(tile, card.Key, by);
            focusCard?.Invoke(at + by);
        }
    }

    /// <summary>One item per hidden device, and "Show all".</summary>
    public static IReadOnlyList<Control> HiddenDevices(DashboardDocumentViewModel dashboard, TileViewModel tile, Action<int>? focusCard = null)
    {
        var hidden = tile.Devices!.HiddenCards;
        var items = new List<Control>(hidden.Select(card => Item(card.Title, () =>
        {
            dashboard.SetCardHidden(tile, card, hidden: false);
            focusCard?.Invoke(tile.Devices!.Cards.Select(c => c.Key).ToList().IndexOf(card.Key));
        })));
        if (hidden.Count > 1)
        {
            items.Add(new Separator());
            items.Add(Item("Show all", () =>
            {
                dashboard.ShowAllCards(tile);
                focusCard?.Invoke(0);
            }));
        }

        return items;
    }

    private static MenuItem Item(string text, Action choose)
    {
        var item = new MenuItem { Header = SectionRowMenu.MenuText(text) };
        item.Click += (_, _) => choose();
        return item;
    }
}
