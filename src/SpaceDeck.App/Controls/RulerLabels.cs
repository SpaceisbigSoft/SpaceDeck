using System.Windows;
using System.Windows.Controls;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The texts under a <see cref="Ruler"/>. Children in this order: the scale's start (left), its end (right), its middle
/// (centred), the limit in words, and shorter words for the limit when the first don't fit.
/// </summary>
public sealed class RulerLabels : Panel
{
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(double), typeof(RulerLabels),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>The limit's share of the scale: its words end there. NaN = beside the end value.</summary>
    public double Mark
    {
        get => (double)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? 100 : 0, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double WidthOf(int index) => index < InternalChildren.Count ? InternalChildren[index].DesiredSize.Width : 0;
        void Put(int index, double? left)
        {
            if (index < InternalChildren.Count)
            {
                // What has no room is put aside, not cut off; the tile's tooltip has all the words.
                var child = InternalChildren[index];
                child.Arrange(left is { } x ? new Rect(new Point(x, 0), child.DesiredSize) : new Rect(-10_000, 0, child.DesiredSize.Width, child.DesiredSize.Height));
            }
        }

        double? LimitLeft(int index) => WidthOf(index) > 0 ? RulerGeometry.LimitTextLeft(finalSize.Width, Mark, WidthOf(index), WidthOf(0), WidthOf(1)) : null;
        Put(0, 0);
        Put(1, Math.Max(0, finalSize.Width - WidthOf(1)));
        Put(2, (finalSize.Width - WidthOf(2)) / 2);
        var full = LimitLeft(3);
        Put(3, full);
        Put(4, full is null ? LimitLeft(4) : null);
        return finalSize;
    }
}
