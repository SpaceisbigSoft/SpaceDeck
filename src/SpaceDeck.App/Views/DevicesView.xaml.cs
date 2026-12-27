using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>A device's tile: its card. DataContext: its <see cref="TileViewModel"/>.</summary>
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
            if (!wasDragged && Find<ReadingBox>(e.OriginalSource) is { } box && Items.EntryOf(box) is { } reading && Tile is { } tile)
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
            var element = Find<ReadingBox>(e.OriginalSource) ?? (FrameworkElement?)Find<CardHeading>(e.OriginalSource);
            e.Handled = Open(element ?? (FrameworkElement)sender, element is null ? null : Items.EntryOf(element), e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint);
        }
    }

    private bool Open(FrameworkElement? from, DeviceCardEntry? entry, PlacementMode placement)
    {
        if (Tile is not { } tile || Dashboard is not { } dashboard)
        {
            return false;
        }

        var menu = new ContextMenu { PlacementTarget = from, Placement = placement };
        foreach (var item in DeviceCardMenu.Items(dashboard, tile, entry, Canvas is { EditMode: true }))
        {
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
        return true;
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        if (Tile is { } tile)
        {
            Dashboard?.ChooseReadings(tile);
        }
    }
}

/// <summary>The menu of a device's card: its "…" button, and right-click on the card.</summary>
internal static class DeviceCardMenu
{
    /// <param name="entry">The reading or heading that was right-clicked, if any.</param>
    /// <param name="isEditing">"Edit layout" is on: only then the menu has what changes the layout.</param>
    public static IReadOnlyList<Control> Items(DashboardDocumentViewModel dashboard, TileViewModel tile, DeviceCardEntry? entry, bool isEditing = true)
    {
        var items = new List<Control>();
        void Add(string text, Action choose)
        {
            var item = new MenuItem { Header = SectionRowMenu.MenuText(text) };
            item.Click += (_, _) => choose();
            items.Add(item);
        }

        var devices = tile.Devices!;
        if (entry is { Sensor: not null })
        {
            Add("Open graph", () => dashboard.ShowReading(tile, entry));
            Add($"Hide “{entry.Label}”", () => dashboard.HideReading(tile, entry));
            if (isEditing && entry.Item.Size is not null)
            {
                Add("Automatic size", () => dashboard.SetReadingSize(tile, entry.Id, null));
            }

            if (isEditing && devices.Entries.Count > 1)
            {
                Add("Make a separate tile", () => dashboard.SeparateReading(tile, entry.Id));
            }

            items.Add(new Separator());
        }

        if (devices.HasDevice)
        {
            Add("Choose rows…", () => dashboard.ChooseReadings(tile));
            foreach (var cores in devices.Entries.Where(e => e.Item.FoldedCount > 0))
            {
                Add(devices.FoldTextOf(cores.Item), () => devices.Fold(cores.Id));
            }
        }

        Add("Rename heading…", () => dashboard.RenameCard(tile));
        if (tile.Spec.Labels is { Count: > 0 })
        {
            Add("Use the device’s own name", () => dashboard.ResetCardName(tile));
        }

        if (isEditing && tile.Spec.RowOrder is not null)
        {
            Add("Standard order", () => dashboard.ResetOrder(tile));
        }

        Add("Colors…", () => dashboard.ChooseReadingColoursCommand.Execute(null));
        if (isEditing)
        {
            items.Add(new Separator());
            Add("Remove tile", () => dashboard.RemoveDevice(tile));
        }

        return items;
    }
}
