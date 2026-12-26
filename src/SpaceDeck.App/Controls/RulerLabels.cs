using System.Windows;
using System.Windows.Controls;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The texts under a <see cref="Ruler"/>. Children in this order: the scale's start (left), its end (right), its middle
/// (centred), then the limit in words, the longest first: the first that fits is shown.
/// </summary>
public sealed class RulerLabels : Panel
{
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(double), typeof(RulerLabels),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>For words that end at a mark of their own; NaN = at <see cref="Mark"/>.</summary>
    public static readonly DependencyProperty EndsAtProperty = DependencyProperty.RegisterAttached(
        "EndsAt", typeof(double), typeof(RulerLabels),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static double GetEndsAt(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (double)element.GetValue(EndsAtProperty);
    }

    public static void SetEndsAt(DependencyObject element, double value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(EndsAtProperty, value);
    }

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

        double MarkOf(int index) => GetEndsAt(InternalChildren[index]) is var own && double.IsFinite(own) ? own : Mark;
        double? LimitLeft(int index) => WidthOf(index) > 0 ? RulerGeometry.LimitTextLeft(finalSize.Width, MarkOf(index), WidthOf(index), WidthOf(0), WidthOf(1)) : null;
        Put(0, 0);
        Put(1, Math.Max(0, finalSize.Width - WidthOf(1)));
        Put(2, (finalSize.Width - WidthOf(2)) / 2);
        double? shown = null;
        for (var i = 3; i < InternalChildren.Count; i++)
        {
            var left = shown is null ? LimitLeft(i) : null;
            Put(i, left);
            shown ??= left;
        }

        return finalSize;
    }
}
