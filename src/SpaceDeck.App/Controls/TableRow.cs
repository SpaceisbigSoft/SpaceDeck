using System.Windows;
using System.Windows.Controls;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A row (or the headings) of a sensor table: the first child takes the room that is left, the last one what it needs,
/// those between the widths set on the table. One place for the widths, so the headings always stand over their columns.
/// </summary>
public sealed class TableRow : Panel
{
    /// <summary>Set on the table, inherited by its rows. 0 = the column isn't shown.</summary>
    public static readonly DependencyProperty WidthsProperty = DependencyProperty.RegisterAttached(
        "Widths", typeof(IReadOnlyList<double>), typeof(TableRow),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static IReadOnlyList<double> GetWidths(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (IReadOnlyList<double>)element.GetValue(WidthsProperty);
    }

    public static void SetWidths(DependencyObject element, IReadOnlyList<double> value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(WidthsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren;
        if (children.Count < 2)
        {
            return default;
        }

        var last = children[^1];
        last.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        var taken = last.DesiredSize.Width + SensorColumns.Gap;
        var height = last.DesiredSize.Height;
        for (var i = 1; i < children.Count - 1; i++)
        {
            var width = WidthOf(i);
            children[i].Measure(new Size(width, availableSize.Height));
            taken += width > 0 ? width + SensorColumns.Gap : 0;
            height = Math.Max(height, children[i].DesiredSize.Height);
        }

        var name = double.IsInfinity(availableSize.Width) ? SensorColumns.LeastName : Math.Max(0, availableSize.Width - taken);
        children[0].Measure(new Size(name, availableSize.Height));
        return new Size(double.IsInfinity(availableSize.Width) ? name + taken : Math.Min(availableSize.Width, name + taken),
            Math.Max(height, children[0].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        if (children.Count < 2)
        {
            return finalSize;
        }

        var right = Math.Max(0, finalSize.Width - children[^1].DesiredSize.Width);
        children[^1].Arrange(new Rect(right, 0, children[^1].DesiredSize.Width, finalSize.Height));
        right -= SensorColumns.Gap;
        for (var i = children.Count - 2; i > 0; i--)
        {
            var width = WidthOf(i);
            children[i].Arrange(new Rect(Math.Max(0, right - width), 0, width, finalSize.Height));
            right -= width > 0 ? width + SensorColumns.Gap : 0;
        }

        children[0].Arrange(new Rect(0, 0, Math.Max(0, right), finalSize.Height));
        return finalSize;
    }

    private double WidthOf(int child) => GetWidths(this) is var widths && child - 1 < widths.Count ? widths[child - 1] : 0;
}
