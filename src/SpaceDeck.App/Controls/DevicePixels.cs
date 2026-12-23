using System.Windows;
using System.Windows.Media;

namespace SpaceDeck.App.Controls;

/// <summary>Helps controls that draw their parts on whole device pixels (<see cref="StepBar"/>).</summary>
internal static class DevicePixels
{
    /// <summary>
    /// Device pixels per unit of <paramref name="element"/>: the monitor's scaling times every size set above it (UI size,
    /// fit to height). Read from the layout transforms, because a parent's own is not in effect yet while its children draw.
    /// </summary>
    public static double ScaleOf(Visual element)
    {
        var scale = VisualTreeHelper.GetDpi(element).DpiScaleX;
        for (DependencyObject? parent = element; parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is FrameworkElement { LayoutTransform: { } transform } && transform.Value.M11 is > 0 and var m)
            {
                scale *= m;
            }
        }

        return double.IsFinite(scale) && scale > 0 ? scale : 1;
    }

    /// <summary>A length in whole device pixels, at least one.</summary>
    public static int Of(double length, double scale) => Math.Max(1, (int)Math.Round(length * scale, MidpointRounding.AwayFromZero));

    /// <summary>
    /// Puts the element's corner on a device pixel for what is drawn next: everything drawn in whole device pixels from there
    /// is then sharp, wherever the element stands. End with <see cref="DrawingContext.Pop"/>.
    /// </summary>
    public static void PushCorner(DrawingContext dc) => dc.PushGuidelineSet(Corner);

    private static readonly GuidelineSet Corner = MakeCorner();

    private static GuidelineSet MakeCorner()
    {
        var corner = new GuidelineSet([0], [0]);
        corner.Freeze();
        return corner;
    }
}
