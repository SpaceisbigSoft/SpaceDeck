using System.Windows;
using System.Windows.Controls;

namespace SpaceDeck.App.Controls;

/// <summary>Shows the first of its texts that fits whole in the width, else the last one: longest first.</summary>
public sealed class FirstThatFits : Panel
{
    private UIElement? _shown;

    /// <summary>The others get no room, and are cut off there.</summary>
    public FirstThatFits() => ClipToBounds = true;

    protected override Size MeasureOverride(Size availableSize)
    {
        _shown = null;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (child.DesiredSize.Width <= availableSize.Width + 0.01)
            {
                _shown = child;
                break;
            }
        }

        _shown ??= InternalChildren.Count > 0 ? InternalChildren[^1] : null;
        _shown?.Measure(availableSize);
        return _shown?.DesiredSize ?? default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            // Outside, where it is cut off: a text arranged in no room at all may still be drawn.
            child.Arrange(child == _shown ? new Rect(finalSize) : new Rect(0, finalSize.Height + 1, finalSize.Width, child.DesiredSize.Height));
        }

        return finalSize;
    }
}
