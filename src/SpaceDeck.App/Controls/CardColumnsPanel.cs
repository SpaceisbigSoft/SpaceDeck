using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Controls;

/// <summary>Cards of different heights in columns, a short one followed directly by the next (<see cref="CardColumns"/>). They stand where they fit best, until the user has an order of his own.</summary>
public sealed class CardColumnsPanel : Panel
{
    private const double ColumnGap = CardColumns.ColumnGap;
    private const double CardGap = CardColumns.Gap;

    public static readonly DependencyProperty IsOrderedProperty = DependencyProperty.Register(
        nameof(IsOrdered), typeof(bool), typeof(CardColumnsPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private Rect[] _places = [];

    /// <summary>The columns of the last layout and what they were made for: the same cards stay where they are.</summary>
    private (object?[] Cards, double[] Heights, IReadOnlyList<IReadOnlyList<int>> Columns)? _balanced;

    /// <summary>The user moved a card: each goes to the shortest column, in his order.</summary>
    public bool IsOrdered
    {
        get => (bool)GetValue(IsOrderedProperty);
        set => SetValue(IsOrderedProperty, value);
    }

    /// <summary>The columns in use now.</summary>
    public int Columns { get; private set; } = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 1000 : availableSize.Width;
        var count = InternalChildren.Count;
        var columns = Columns = Math.Clamp(CardColumns.CountFor(width), 1, Math.Max(1, count));
        double Left(int column) => Math.Round(column * (width + ColumnGap) / columns); // whole pixels, the last one ends at the edge
        var cardWidth = Enumerable.Range(0, columns).Min(c => Left(c + 1) - Left(c)) - ColumnGap;

        var heights = new double[count];
        for (var i = 0; i < count; i++)
        {
            InternalChildren[i].Measure(new Size(Math.Max(0, cardWidth), double.PositiveInfinity));
            heights[i] = Math.Ceiling(InternalChildren[i].DesiredSize.Height);
        }

        _places = new Rect[count];
        var bottom = 0.0;
        var flow = IsOrdered ? CardColumns.Flow(heights, columns) : Balance(heights, columns);
        for (var column = 0; column < flow.Count; column++)
        {
            var y = 0.0;
            foreach (var i in flow[column])
            {
                _places[i] = new Rect(Left(column), y, Math.Max(0, cardWidth), heights[i]);
                y += heights[i] + CardGap;
            }

            bottom = Math.Max(bottom, y - CardGap);
        }

        return new Size(width, Math.Max(0, bottom));
    }

    private IReadOnlyList<IReadOnlyList<int>> Balance(double[] heights, int columns)
    {
        object?[] cards = [.. InternalChildren.OfType<FrameworkElement>().Select(c => c.DataContext)];
        var current = _balanced is { } before && before.Columns.Count == columns && before.Cards.SequenceEqual(cards) ? _balanced : null;
        if (current is { } same && same.Heights.SequenceEqual(heights))
        {
            return same.Columns;
        }

        var found = CardColumns.Balance(heights, columns, current?.Columns);
        _balanced = (cards, heights, found);
        return found;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < InternalChildren.Count && i < _places.Length; i++)
        {
            InternalChildren[i].Arrange(_places[i]);
        }

        return finalSize;
    }
}

/// <summary>
/// The readings of one group of a card: as many beside each other as have room, a last row that isn't full as wide as the
/// others; the cores in an even grid. Makes its <see cref="ReadingBox"/>es itself, without a container around each.
/// </summary>
public sealed class ReadingRowsPanel : Panel
{
    public const double Gap = 12;

    /// <summary>The least a reading and a core need: "2,068 RPM", "E-core 16".</summary>
    private const double MinReading = 90;
    private const double MinCore = 66;

    public static readonly DependencyProperty GroupProperty = DependencyProperty.Register(
        nameof(Group), typeof(DeviceCardGroup), typeof(ReadingRowsPanel), new FrameworkPropertyMetadata(null, (d, _) => ((ReadingRowsPanel)d).Fill()));

    public static readonly DependencyProperty InksProperty = DependencyProperty.Register(
        nameof(Inks), typeof(ReadingInks), typeof(ReadingRowsPanel), new FrameworkPropertyMetadata(null, (d, _) => ((ReadingRowsPanel)d).Paint()));

    /// <summary>The card's heading, which a screen reader says before each name.</summary>
    public static readonly DependencyProperty DeviceNameProperty = DependencyProperty.Register(
        nameof(DeviceName), typeof(string), typeof(ReadingRowsPanel), new FrameworkPropertyMetadata(null, (d, _) => ((ReadingRowsPanel)d).Paint()));

    public string? DeviceName
    {
        get => (string?)GetValue(DeviceNameProperty);
        set => SetValue(DeviceNameProperty, value);
    }

    public DeviceCardGroup? Group
    {
        get => (DeviceCardGroup?)GetValue(GroupProperty);
        set => SetValue(GroupProperty, value);
    }

    public ReadingInks? Inks
    {
        get => (ReadingInks?)GetValue(InksProperty);
        set => SetValue(InksProperty, value);
    }

    /// <summary>What one of its boxes shows.</summary>
    internal DeviceCardReading? ReadingOf(ReadingBox box) => Children.IndexOf(box) is >= 0 and var at && at < Group?.Readings.Count ? Group.Readings[at] : null;

    private bool IsCores => Group?.IsCores == true;

    private void Fill()
    {
        Children.Clear();
        foreach (var reading in Group?.Readings ?? [])
        {
            Children.Add(new ReadingBox { Sensor = reading.Sensor, Label = reading.Label, Focusable = true, Look = IsCores ? ReadingBoxLook.Core : ReadingBoxLook.Normal });
        }

        Paint();
    }

    private void Paint()
    {
        foreach (var box in Children.OfType<ReadingBox>())
        {
            box.DeviceName = DeviceName;
            box.Ink = box.Sensor is { } sensor ? Inks?.Of(sensor.Kind) : null;
        }
    }

    private int PerRow(double width) => IsCores
        ? Math.Clamp((int)((width + Gap) / (MinCore + Gap)), 1, 4)
        : Math.Clamp((int)((width + Gap) / (MinReading + Gap)), 1, 3);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 330 : availableSize.Width;
        var perRow = PerRow(width);
        var height = 0.0;
        for (var i = 0; i < InternalChildren.Count; i += perRow)
        {
            var inRow = Math.Min(perRow, InternalChildren.Count - i);
            var tallest = 0.0;
            for (var j = i; j < i + inRow; j++)
            {
                if (!IsCores && InternalChildren[j] is ReadingBox box)
                {
                    box.Look = inRow == 1 && perRow > 1 ? ReadingBoxLook.Wide : ReadingBoxLook.Normal;
                }

                InternalChildren[j].Measure(new Size(Place(j - i, IsCores ? perRow : inRow, width).Width, double.PositiveInfinity));
                tallest = Math.Max(tallest, InternalChildren[j].DesiredSize.Height);
            }

            height += tallest;
        }

        return new Size(width, height);
    }

    private static (double Left, double Width) Place(int index, int count, double width)
    {
        var (left, right) = (Math.Round(index * (width + Gap) / count), Math.Round((index + 1) * (width + Gap) / count));
        return (left, Math.Max(0, right - left - Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var perRow = PerRow(finalSize.Width);
        var y = 0.0;
        for (var i = 0; i < InternalChildren.Count; i += perRow)
        {
            var inRow = Math.Min(perRow, InternalChildren.Count - i);
            var tallest = Enumerable.Range(i, inRow).Max(j => InternalChildren[j].DesiredSize.Height);
            for (var j = i; j < i + inRow; j++)
            {
                var (left, width) = Place(j - i, IsCores ? perRow : inRow, finalSize.Width);
                InternalChildren[j].Arrange(new Rect(left, y, width, tallest));
            }

            y += tallest;
        }

        return finalSize;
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
