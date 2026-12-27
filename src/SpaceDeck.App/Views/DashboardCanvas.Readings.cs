using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Views;

/// <summary>
/// The readings of the devices' tiles while the layout is edited: each can be dragged to another place, onto another device's card
/// or out onto the dashboard, and resized. Where it would go is <see cref="ReadingDrag"/>'s and <see cref="ReadingResize"/>'s, what
/// is saved the dashboard's.
/// </summary>
public partial class DashboardCanvas
{
    private const double FaintOpacity = 0.3;

    /// <summary>How long the text stays that says what an arrow key did.</summary>
    private static readonly TimeSpan NoteTime = TimeSpan.FromSeconds(2);

    private ReadingAction? _reading;
    private DispatcherTimer? _noteTimer;

    /// <summary>What is going on with one reading, from the button going down until it is let go.</summary>
    /// <param name="Watched">The cards that are there: one of them can change by itself.</param>
    private sealed record ReadingAction(TileViewModel Tile, DeviceCardEntry Entry, IReadOnlyList<FrameworkElement> Drawn, DashboardDocumentViewModel Dashboard, IReadOnlyList<DevicesTile> Watched, ReadingDrag? Drag, ReadingResize? Resize)
    {
        public CardSize? Size { get; set; } = Entry.Item.Size;

        /// <summary>Where a tile of its own would end up when dropped as the drop says.</summary>
        public (ReadingDrop Drop, CellRect? Cells)? Landing { get; set; }

        /// <summary>What moves: the reading, or the heading with its section.</summary>
        public IReadOnlyList<string> Moving { get; init; } = [];

        /// <summary>It is all that its card shows.</summary>
        public bool IsAlone { get; init; }

        /// <summary>A preview of its own draws the card anew too.</summary>
        public bool IsPreviewing { get; set; }
    }

    /// <summary>For tests: a reading's button is down.</summary>
    internal bool IsReadingHeld => _reading is not null;

    internal Point PointOnGrid(MouseEventArgs e) => _panel is null ? default : e.GetPosition(_panel);

    /// <summary>The button went down on a reading or heading.</summary>
    /// <param name="at">In the grid's coordinates.</param>
    /// <returns>True = moves count from now on.</returns>
    internal bool PressReading(ReadingHandle handle, Point at, bool onGrip)
    {
        if (!EditMode || _panel is null || _drag != DragKind.None || _reading is not null || Document is not { } dashboard
            || handle.DataContext is not TileViewModel { Devices: { } devices } tile || HandlesOf(tile)?.Items is not { } items
            || items.Plan.Cells.FirstOrDefault(c => c.Item.Id == handle.Entry.Id) is not { } cell)
        {
            return false;
        }

        HideNote();
        dashboard.SaveNudges(); // what the arrow keys did is a step of its own
        var moving = SectionOf(items.Plan.Cells, handle.Entry.Id);
        var isAlone = moving.Count == items.Plan.Cells.Count;
        var (drag, resize) = onGrip
            ? ((ReadingDrag?)null, new ReadingResize(cell, items.Plan.Units, items.ActualWidth, ReadingBox.SkinScale, at, IsBeside(items.Plan, handle.Entry.Id)))
            : (new ReadingDrag(tile.Id, [.. moving.Select(c => c.Item.Id)], at, _scale, isAlone ? tile.Cells : null, RowsFor(moving)), null);
        _reading = new ReadingAction(tile, handle.Entry, [.. moving.Select(c => items.ElementOf(c.Item.Id)).OfType<FrameworkElement>()], dashboard,
            [.. dashboard.Tiles.Select(t => t.Devices).OfType<DevicesTile>()], drag, resize) { Moving = [.. moving.Select(c => c.Item.Id)], IsAlone = isAlone };
        foreach (var card in _reading.Watched)
        {
            card.Changed += OnCardChanged;
        }

        dashboard.Tiles.CollectionChanged += OnTilesChanged;
        return true;
    }

    /// <summary>A reading, or a heading with what stands below it up to the next heading.</summary>
    private static IReadOnlyList<CardCell> SectionOf(IReadOnlyList<CardCell> cells, string id)
    {
        var from = cells.TakeWhile(c => c.Item.Id != id).Count();
        return from == cells.Count ? [] : [cells[from], .. cells[from].Item.IsHeading ? cells.Skip(from + 1).TakeWhile(c => !c.Item.IsHeading) : []];
    }

    /// <summary>Whether a reading made normal at this width has its graph beside it: then it is lower.</summary>
    private static Func<int, bool> IsBeside(CardPlan plan, string id) => units =>
        CardFlow.Place([.. plan.Cells.Select(c => c.Item.Id == id ? c.Item with { Size = new CardSize(units, 1) } : c.Item)], plan.Units).Cells.First(c => c.Item.Id == id).Look == CardItemLook.Beside;

    /// <summary>How high a tile of their own is: its heading is the card's.</summary>
    private static int RowsFor(IReadOnlyList<CardCell> moving)
    {
        List<CardItem> items = [.. moving.Where(c => !c.Item.IsHeading).Select(c => moving.Count == 1 ? c.Item with { Size = null, IsCore = false } : c.Item)];
        var height = DeviceTiles.HeadHeight + CardFlow.Place(items).Height + DeviceTiles.FootHeight;
        return Math.Max(TileSpec.MinimumSize(WidgetType.Devices).RowSpan, (int)Math.Ceiling((height + GridLayout.GapPx) / GridLayout.RowPitchPx));
    }

    internal void DragReading(MouseEventArgs e)
    {
        if (_reading is { Drag.IsStarted: true } or { Resize: not null })
        {
            if (_reading.Drag is null || !ScrollCardAt(PointOnGrid(e)))
            {
                AutoScroll(e);
            }

            UpdateLayout(); // what is under the pointer now
        }

        DragReadingTo(PointOnGrid(e));
    }

    /// <summary>Near the upper or lower edge of a card that is higher than its tile the card scrolls, as far as it goes.</summary>
    /// <param name="at">In the grid's coordinates.</param>
    internal bool ScrollCardAt(Point at)
    {
        const double Margin = 24;
        if (Document?.Tiles.FirstOrDefault(t => t.Devices is not null && _panel!.CellBounds(t.Cells).Contains(at)) is not { } tile || HandlesOf(tile) is not { Scroller: not null } handles)
        {
            return false;
        }

        var bounds = handles.TransformToVisual(_panel).TransformBounds(handles.Viewport);
        return at.Y < bounds.Top + Margin ? handles.ScrollBy(-AutoScrollStep) : at.Y > bounds.Bottom - Margin && handles.ScrollBy(AutoScrollStep);
    }

    /// <summary>The pointer moved, with the button down.</summary>
    /// <param name="at">In the grid's coordinates.</param>
    internal void DragReadingTo(Point at)
    {
        if (_reading is not { } reading || _panel is null)
        {
            return;
        }

        if (reading.Resize is { } resize)
        {
            var size = resize.At(at);
            if (size != reading.Size)
            {
                reading.Size = size;
                reading.IsPreviewing = true;
                reading.Dashboard.PreviewReadingSize(reading.Tile, reading.Entry.Id, size);
                reading.IsPreviewing = false;
            }

            ShowNote(resize.Describe(reading.Entry.Label, size), at);
        }
        else if (reading.Drag!.Move(at, Scene))
        {
            foreach (var drawn in reading.Drawn)
            {
                drawn.SetCurrentValue(OpacityProperty, FaintOpacity);
            }

            ShowDrop(reading.Drag.Drop, reading);
            ShowNote(reading.Entry.Label, at);
        }
    }

    /// <summary>The button was let go: what was dragged is saved, as one step.</summary>
    internal void DropReading()
    {
        if (EndReading() is not { } reading)
        {
            return;
        }

        var (tile, id, dashboard) = (reading.Tile, reading.Entry.Id, reading.Dashboard);
        if (reading.Resize is not null)
        {
            if (reading.Size != reading.Entry.Item.Size)
            {
                dashboard.SetReadingSize(tile, id, reading.Size);
            }

            return;
        }

        var drop = reading.Drag!.Drop;
        if (drop.Cells is { } cells)
        {
            if (reading.IsAlone)
            {
                dashboard.CommitLayout(tile, cells);
            }
            else if (dashboard.SeparateReading(tile, id, drop.Pointer.Col, drop.Pointer.Row) is { } made)
            {
                FocusReading(made, id);
            }
        }
        else if (drop.TileId == tile.Id)
        {
            dashboard.MoveItem(tile, id, drop.BeforeId);
        }
        else if (dashboard.Tiles.FirstOrDefault(t => t.Id == drop.TileId) is { } target)
        {
            dashboard.MoveReadingTo(tile, id, target, drop.BeforeId);
            FocusReading(target, id);
        }
    }

    /// <summary>Escape, a lost mouse, or something changed by itself: everything stays as it was.</summary>
    internal void CancelReading() => EndReading();

    private ReadingAction? EndReading()
    {
        if (_reading is not { } reading)
        {
            return null;
        }

        _reading = null;
        foreach (var card in reading.Watched)
        {
            card.Changed -= OnCardChanged;
        }

        reading.Dashboard.Tiles.CollectionChanged -= OnTilesChanged;
        foreach (var drawn in reading.Drawn)
        {
            drawn.ClearValue(OpacityProperty);
        }

        ReadingMark.Visibility = Visibility.Collapsed;
        ReadingCard.Visibility = Visibility.Collapsed;
        DropPlace.Visibility = Visibility.Collapsed;
        HideNote();
        if (reading.Resize is not null && reading.Dashboard.Tiles.Contains(reading.Tile))
        {
            reading.Dashboard.EndPreview(reading.Tile);
        }

        // The handle that has it is told that it lost it, which does nothing any more.
        if (Mouse.Captured is ReadingHandle held && IsAncestorOf(held))
        {
            held.ReleaseMouseCapture();
        }

        return reading;
    }

    /// <summary>A card looks for its rows again now and then, mostly with nothing new: the drag goes on while exactly what is dragged is still there.</summary>
    private void OnCardChanged()
    {
        if (_reading is not { IsPreviewing: false } reading)
        {
            return;
        }

        reading.Landing = null;
        var entries = reading.Tile.Devices!.Entries;
        var moving = CardFlow.Section([.. entries.Select(e => e.Id)], reading.Entry.Id);
        if (!moving.SequenceEqual(reading.Moving) || (moving.Count == entries.Count) != reading.IsAlone)
        {
            CancelReading();
        }
    }

    private void OnTilesChanged(object? sender, NotifyCollectionChangedEventArgs e) => CancelReading();

    /// <summary>Everything a reading can be dropped on, as it lies now.</summary>
    private ReadingScene Scene()
    {
        var cards = new List<CardSpot>();
        var others = new List<CellRect>();
        foreach (var tile in Document?.Tiles ?? [])
        {
            // A card higher than its tile ends where it is cut off.
            if (HandlesOf(tile) is { Items: { } items } handles && tile.Devices?.HasDevice == true)
            {
                var places = handles.TransformToVisual(_panel);
                var bounds = places.TransformBounds(handles.Viewport);
                cards.Add(new CardSpot(tile.Id, Rect.Union(bounds, _panel!.CellBounds(tile.Cells)), [.. items.Plan.Cells.Select(c => new ReadingSpot(
                    c.Item.Id, items.TransformToVisual(_panel).TransformBounds(items.BoundsOf(c)), c.Item.IsHeading, c.Item.IsHeading || c.Units >= items.Plan.Units, tile.Devices.HiddenBelow(c.Item)))]) { View = bounds });
            }

            others.Add(tile.Cells);
        }

        return new ReadingScene(new Rect(0, 0, _panel!.ActualWidth, _panel.ActualHeight), cards, others, _panel.ColumnPitch, DashboardGridPanel.RowPitch, Document?.ScreenGrid?.Columns ?? GridLayout.Columns);
    }

    /// <summary>Marks where it goes: a line on the card, round another device's card a frame, or the place of a new tile.</summary>
    private void ShowDrop(ReadingDrop drop, ReadingAction reading)
    {
        var from = reading.Tile;
        if (drop.Cells is { } cells)
        {
            if (reading.Landing?.Drop != drop)
            {
                reading.Landing = (drop, reading.IsAlone ? reading.Dashboard.LandingOf(from, cells) : reading.Dashboard.LandingOf(from, reading.Entry.Id, drop.Pointer.Col, drop.Pointer.Row));
            }

            ShowGhost(InSight(reading.Landing?.Cells ?? cells, cells));
        }
        else
        {
            DropPlace.Visibility = Visibility.Collapsed;
        }

        var toCanvas = _panel!.TransformToVisual(DragLayer);
        ReadingMark.Visibility = drop.TileId is null ? Visibility.Collapsed : Visibility.Visible;
        if (drop.TileId is not null)
        {
            var mark = toCanvas.TransformBounds(drop.Mark);
            Place(ReadingMark, Math.Round(mark.Left), Math.Round(mark.Top), mark.Width, mark.Height);
        }

        var other = drop.TileId is { } id && id != from.Id ? Document?.Tiles.FirstOrDefault(t => t.Id == id) : null;
        ReadingCard.Visibility = other is null ? Visibility.Collapsed : Visibility.Visible;
        if (other is not null)
        {
            var bounds = toCanvas.TransformBounds(_panel.CellBounds(other.Cells));
            Place(ReadingCard, bounds.Left - OutlineMargin - 1, bounds.Top - OutlineMargin - 1, bounds.Width + (2 * OutlineMargin) + 2, bounds.Height + (2 * OutlineMargin) + 2);
        }
    }

    /// <summary>The small text beside the pointer: the reading's name, or its size.</summary>
    /// <param name="at">In the grid's coordinates.</param>
    private void ShowNote(string text, Point at)
    {
        _noteTimer?.Stop();
        ReadingNoteText.Text = text;
        ReadingNote.Visibility = Visibility.Visible;
        ReadingNote.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var place = _panel!.TranslatePoint(at, DragLayer);
        const double Aside = 14;
        var left = place.X + Aside + ReadingNote.DesiredSize.Width > Surface.ActualWidth ? place.X - Aside - ReadingNote.DesiredSize.Width : place.X + Aside;
        Canvas.SetLeft(ReadingNote, Math.Max(0, left));
        Canvas.SetTop(ReadingNote, place.Y + Aside);
    }

    private void HideNote()
    {
        _noteTimer?.Stop();
        ReadingNote.Visibility = Visibility.Collapsed;
    }

    // ── The keyboard. ──

    /// <summary>
    /// While something is dragged, whatever has the focus: Escape lets go of it, and no other key moves the focus or changes a tile.
    /// True = the key was for the drag.
    /// </summary>
    internal bool KeyWhileDragging(Key key)
    {
        if (_reading is null && _drag == DragKind.None)
        {
            return false;
        }

        if (key == Key.Escape)
        {
            CancelReading();
            EndDrag(commit: false);
        }

        return key is Key.Escape or Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter or Key.Space or Key.Delete;
    }

    /// <summary>A key on the chosen reading. True = it was for it.</summary>
    internal bool ReadingKey(ReadingHandle handle, Key key, ModifierKeys modifiers)
    {
        if (KeyWhileDragging(key))
        {
            return true;
        }

        var (dx, dy) = key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0),
        };
        if (!EditMode || (dx, dy) == (0, 0) || modifiers is not (ModifierKeys.None or ModifierKeys.Shift)
            || Document is not { } dashboard || handle.DataContext is not TileViewModel tile || HandlesOf(tile)?.Items is not { } items)
        {
            return false;
        }

        UpdateLayout(); // keys come faster than frames: count from where it is by now
        var cells = items.Plan.Cells;
        var entry = handle.Entry;
        var at = cells.TakeWhile(c => c.Item.Id != entry.Id).Count();
        if (at == cells.Count)
        {
            return true;
        }

        string text;
        if (modifiers == ModifierKeys.Shift)
        {
            if (handle.IsHeading)
            {
                return true; // always the whole line
            }

            var resize = new ReadingResize(cells[at], items.Plan.Units, items.ActualWidth);
            var size = resize.Step(dx, dy);
            dashboard.NudgeSize(tile, entry.Id, size);
            text = resize.Describe(entry.Label, size);
        }
        else
        {
            // A section goes past a whole other one.
            var rest = cells.Except(SectionOf(cells, entry.Id)).ToList();
            var to = at;
            do
            {
                to += dx + dy;
            }
            while (handle.IsHeading && to > 0 && to < rest.Count && !rest[to].Item.IsHeading);

            to = Math.Clamp(to, 0, rest.Count);
            if (to != at)
            {
                var hidden = to > 0 && !handle.IsHeading ? tile.Devices?.HiddenBelow(rest[to - 1].Item) : null;
                dashboard.NudgeItem(tile, entry.Id, hidden ?? (to < rest.Count ? rest[to].Item.Id : null));
            }

            text = $"{entry.Label}: {to + 1} of {cells.Count}";
        }

        UpdateLayout();
        ShowReading(handle);
        ShowNote(text, handle.TranslatePoint(new Point(0, handle.ActualHeight), _panel));
        if (_noteTimer is null)
        {
            _noteTimer = new DispatcherTimer { Interval = NoteTime };
            _noteTimer.Tick += (_, _) => HideNote();
        }

        _noteTimer.Start();
        return true;
    }

    /// <summary>Brings what the keyboard is on into view, also inside a tile that is lower than its card. After the tile itself, which scrolls to its top.</summary>
    internal void ShowReading(ReadingHandle handle) => Dispatcher.InvokeAsync(() =>
    {
        if (handle.DataContext is TileViewModel tile && handle.IsVisible)
        {
            HandlesOf(tile)?.Items?.ElementOf(handle.Entry.Id)?.BringIntoView();
            UpdateLayout();
            ScrollTo(handle);
        }
    }, DispatcherPriority.Loaded);

    /// <summary>A reading that went to another tile is still the chosen one, and is seen: its tile may have closed up far above.</summary>
    private void FocusReading(TileViewModel tile, string id) => Dispatcher.InvokeAsync(() =>
    {
        if (EditMode)
        {
            UpdateLayout();
            if (HandlesOf(tile) is { } handles && (handles.HandleOf(id) ?? handles.Children.OfType<ReadingHandle>().FirstOrDefault()) is { } handle)
            {
                handle.Focus();
                ShowReading(handle);
            }
        }
    }, DispatcherPriority.Loaded);

    /// <summary>Null while the tile isn't edited or made yet.</summary>
    internal ReadingHandles? HandlesOf(TileViewModel tile)
    {
        var open = new Stack<DependencyObject>();
        if (tile.Devices is not null && TilesHost.ItemContainerGenerator.ContainerFromItem(tile) is { } container)
        {
            open.Push(container);
        }

        while (open.TryPop(out var at))
        {
            if (at is ReadingHandles handles)
            {
                return handles;
            }

            if (at is DevicesView)
            {
                continue;
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                open.Push(VisualTreeHelper.GetChild(at, i));
            }
        }

        return null;
    }

    // ── The menu. ──

    /// <summary>Right-click on a device's tile while the layout is edited: its card's menu, on a reading with what goes for that. Its own buttons can't be clicked then.</summary>
    private bool OpenCardMenu(ContextMenuEventArgs e, DashboardDocumentViewModel dashboard)
    {
        if (!EditMode || !SkinManager.NewLook || e.OriginalSource is not FrameworkElement { DataContext: TileViewModel { Devices: not null } tile } element)
        {
            return false;
        }

        var menu = new ContextMenu { PlacementTarget = element, Placement = e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint };
        foreach (var item in DeviceCardMenu.Items(dashboard, tile, (element as ReadingHandle)?.Entry))
        {
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
        return true;
    }
}
