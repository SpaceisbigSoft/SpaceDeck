using System.Windows;
using System.Windows.Controls;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Two parts of a header: the first over the whole width with the second at its right end, or the second below when both
/// don't fit. A part that is only <see cref="Visibility.Hidden"/> keeps its room, so switching parts moves nothing.
/// </summary>
public sealed class SideBySidePanel : Panel
{
    public double Gap { get; set; } = 24;

    /// <summary>Between the two when they stand below each other.</summary>
    public double RowGap { get; set; } = 8;

    /// <summary>
    /// Once below each other, they stay so until this much more than their width is free: a number that gets a digit more or
    /// less must not move what is under it back and forth.
    /// </summary>
    public double Steady { get; set; }

    private bool _stacked;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2)
        {
            throw new InvalidOperationException("A SideBySidePanel has two children.");
        }

        var (first, second) = (InternalChildren[0], InternalChildren[1]);
        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        first.Measure(unlimited);
        second.Measure(unlimited);
        var beside = second.DesiredSize.Width > 0 ? second.DesiredSize.Width + Gap : 0;
        _stacked = beside > 0 && first.DesiredSize.Width + beside + (_stacked ? Steady : 0) > availableSize.Width;
        if (_stacked)
        {
            first.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            second.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            return new Size(
                Math.Max(first.DesiredSize.Width, second.DesiredSize.Width),
                first.DesiredSize.Height + RowGap + second.DesiredSize.Height);
        }

        first.Measure(new Size(Math.Max(0, availableSize.Width - beside), double.PositiveInfinity));
        return new Size(first.DesiredSize.Width + beside, Math.Max(first.DesiredSize.Height, second.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (first, second) = (InternalChildren[0], InternalChildren[1]);
        if (_stacked)
        {
            var top = first.DesiredSize.Height;
            first.Arrange(new Rect(0, 0, finalSize.Width, top));
            second.Arrange(new Rect(0, top + RowGap, finalSize.Width, second.DesiredSize.Height));
        }
        else
        {
            var width = Math.Min(second.DesiredSize.Width, finalSize.Width);
            first.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
            second.Arrange(new Rect(finalSize.Width - width, 0, width, finalSize.Height));
        }

        return finalSize;
    }
}
