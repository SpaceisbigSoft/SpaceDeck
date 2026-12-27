using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The readings and headings of a device's card, placed by <see cref="CardFlow"/>. Makes its <see cref="ReadingBox"/>es and
/// <see cref="CardHeading"/>s itself, without a container around each, and keeps those that stay. It also says where each one is.
/// </summary>
public sealed class CardItemsPanel : Panel
{
    public static readonly DependencyProperty EntriesProperty = DependencyProperty.Register(
        nameof(Entries), typeof(IReadOnlyList<DeviceCardEntry>), typeof(CardItemsPanel), new FrameworkPropertyMetadata(null, (d, _) => ((CardItemsPanel)d).Fill()));

    public static readonly DependencyProperty InksProperty = DependencyProperty.Register(
        nameof(Inks), typeof(ReadingInks), typeof(CardItemsPanel), new FrameworkPropertyMetadata(null, (d, _) => ((CardItemsPanel)d).Paint()));

    /// <summary>The card's heading, which a screen reader says before each name.</summary>
    public static readonly DependencyProperty DeviceNameProperty = DependencyProperty.Register(
        nameof(DeviceName), typeof(string), typeof(CardItemsPanel), new FrameworkPropertyMetadata(null, (d, _) => ((CardItemsPanel)d).Paint()));

    private readonly Dictionary<string, FrameworkElement> _elements = new(StringComparer.Ordinal);
    private CardPlan _plan = new([], CardFlow.Units, 0);
    private double _width;
    private ReadingBox? _tabStop;

    public CardItemsPanel()
    {
        // One Tab stop for the readings, which the arrows move among, and one for the button that opens the cores.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (e.NewFocus is ReadingBox box)
            {
                SetTabStop(box);
            }
        }));
        PreviewKeyDown += (_, e) => SetTabStop(_tabStop, isForArrows: e.Key is Key.Left or Key.Right or Key.Up or Key.Down);
    }

    public IReadOnlyList<DeviceCardEntry>? Entries
    {
        get => (IReadOnlyList<DeviceCardEntry>?)GetValue(EntriesProperty);
        set => SetValue(EntriesProperty, value);
    }

    public ReadingInks? Inks
    {
        get => (ReadingInks?)GetValue(InksProperty);
        set => SetValue(InksProperty, value);
    }

    public string? DeviceName
    {
        get => (string?)GetValue(DeviceNameProperty);
        set => SetValue(DeviceNameProperty, value);
    }

    // ── Where things are, in this panel's coordinates. ──

    /// <summary>The places of the last layout.</summary>
    internal CardPlan Plan => _plan;

    /// <summary>The item at a point; the space between two belongs to the nearer one. Null = the free room of the card, or outside.</summary>
    internal CardCell? CellAt(Point point) => point.X < 0 || point.Y < 0 || point.X > _width ? null
        : _plan.Cells.FirstOrDefault(c => BoundsOf(c) is var b && point.X >= b.Left - (CardFlow.Gap / 2) && point.X < b.Right + (CardFlow.Gap / 2) && point.Y >= b.Top && point.Y < b.Bottom);

    internal Rect? BoundsOf(string id) => _plan.Cells.FirstOrDefault(c => c.Item.Id == id) is { } cell ? BoundsOf(cell) : null;

    internal Rect BoundsOf(CardCell cell)
    {
        var (left, right) = (Math.Round(cell.Col * (_width + CardFlow.Gap) / _plan.Units), Math.Round((cell.Col + cell.Units) * (_width + CardFlow.Gap) / _plan.Units));
        return new Rect(left, cell.Top, Math.Max(0, right - left - CardFlow.Gap), cell.Height);
    }

    /// <summary>What draws an item.</summary>
    internal FrameworkElement? ElementOf(string id) => _elements.GetValueOrDefault(id);

    /// <summary>The reading or heading an element inside this panel belongs to.</summary>
    internal DeviceCardEntry? EntryOf(FrameworkElement element) => Entries?.FirstOrDefault(e => ReferenceEquals(ElementOf(e.Id), element));

    // ── What it shows. ──

    private void Fill()
    {
        var entries = Entries ?? [];
        var ids = entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _elements.Where(e => !ids.Contains(e.Key)).ToList())
        {
            Children.Remove(gone.Value);
            _elements.Remove(gone.Key);
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (!_elements.TryGetValue(entry.Id, out var element))
            {
                _elements[entry.Id] = element = entry.Sensor is null ? new CardHeading() : new ReadingBox { Focusable = true };
            }

            if (element is ReadingBox box)
            {
                box.Sensor = entry.Sensor;
                box.Label = entry.Label;
            }
            else if (element is CardHeading heading)
            {
                heading.Show(entry, DataContext is TileViewModel { Devices: { } devices } ? devices : null);
            }

            // In the order of the card, which Tab, arrows and a screen reader follow. One that stays in its place keeps the focus.
            if (i >= Children.Count || !ReferenceEquals(Children[i], element))
            {
                Children.Remove(element);
                Children.Insert(i, element);
            }
        }

        SetTabStop(_tabStop is not null && Children.Contains(_tabStop) ? _tabStop : Children.OfType<ReadingBox>().FirstOrDefault());
        Paint();
        InvalidateMeasure(); // another size alone changes none of the children
    }

    /// <summary>Tab comes back to the reading that had the focus last, first to the first one.</summary>
    /// <param name="isForArrows">WPF's arrows only go to Tab stops too: all are some for that key.</param>
    private void SetTabStop(ReadingBox? stop, bool isForArrows = false)
    {
        _tabStop = stop;
        foreach (var box in Children.OfType<ReadingBox>())
        {
            KeyboardNavigation.SetIsTabStop(box, isForArrows || ReferenceEquals(box, stop));
        }
    }

    private void Paint()
    {
        // A tile with one reading is headed by its name.
        var isHeading = Entries is [{ Sensor: not null } only] && only.Label == DeviceName;
        foreach (var box in Children.OfType<ReadingBox>())
        {
            box.HidesName = isHeading;
            box.DeviceName = isHeading ? null : DeviceName;
            box.Ink = box.Sensor is { } sensor ? Inks?.Of(sensor.Kind) : null;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _width = double.IsInfinity(availableSize.Width) ? 330 : availableSize.Width;
        _plan = CardFlow.Place([.. (Entries ?? []).Select(e => e.Item)], CardFlow.UnitsFor(_width), ReadingBox.SkinScale);
        foreach (var cell in _plan.Cells)
        {
            var element = _elements[cell.Item.Id];
            if (element is ReadingBox box)
            {
                box.Look = cell.Look switch
                {
                    CardItemLook.Small => ReadingBoxLook.Core,
                    CardItemLook.Beside => ReadingBoxLook.Wide,
                    CardItemLook.Large => ReadingBoxLook.Large,
                    _ => ReadingBoxLook.Normal,
                };
            }

            element.Measure(BoundsOf(cell).Size);
        }

        return new Size(_width, _plan.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var cell in _plan.Cells)
        {
            _elements[cell.Item.Id].Arrange(BoundsOf(cell));
        }

        return finalSize;
    }
}

/// <summary>A small heading on a device's card, "Voltages"; with very many cores a button that opens them.</summary>
public sealed class CardHeading : Decorator
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private Button? _button;

    public CardHeading()
    {
        _text.SetResourceReference(TextBlock.FontFamilyProperty, "Skin.Font.Body");
        _text.SetResourceReference(TextBlock.FontSizeProperty, "Skin.Size.Body");
        _text.SetResourceReference(TextBlock.FontWeightProperty, "Skin.Weight.Strong");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Skin.Text");
        AutomationProperties.SetHeadingLevel(_text, AutomationHeadingLevel.Level3);
        Child = _text;
    }

    internal Button? Button => _button;

    internal void Show(DeviceCardEntry entry, DevicesTile? tile)
    {
        _text.Text = entry.Label;
        if (entry.Item.FoldedCount == 0 || tile is null)
        {
            if (_button is not null)
            {
                ((Panel)Child).Children.Clear(); // too few cores for it now
                (_button, Child) = (null, _text);
            }

            return;
        }

        if (_button is null)
        {
            _button = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            _button.SetResourceReference(StyleProperty, "Ui.Button.Small");
            Child = null;
            Child = new StackPanel { Children = { _text, _button } };
        }

        (_button.Command, _button.CommandParameter, _button.Content) = (tile.FoldCommand, entry.Id, tile.FoldTextOf(entry.Item));
    }
}

/// <summary>Around a device's card: for a screen reader a group with the device's name.</summary>
public sealed class DeviceCardFrame : ContentControl
{
    public DeviceCardFrame()
    {
        Focusable = false;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(DeviceCardFrame owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(DeviceCardFrame);
    }
}
