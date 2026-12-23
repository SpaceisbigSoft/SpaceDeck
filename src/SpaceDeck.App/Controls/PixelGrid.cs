using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace SpaceDeck.App.Controls;

/// <summary>A self-drawn control whose lines are whole device pixels (<see cref="PixelGrid"/>).</summary>
internal interface IPixelGridElement
{
    /// <summary>Device pixels per layout unit in the last drawing; 0 before the first.</summary>
    double DrawnUnit { get; }
}

/// <summary>
/// Whole device pixels for rulers and graphs at every size: the monitor's scaling, the app's text size and a window's
/// content size all change how large a layout unit is. Sizes are rounded with <see cref="UnitOf"/>; the place is
/// snapped by a guideline at drawing time, so it also holds while scrolling.
/// </summary>
internal static class PixelGrid
{
    /// <summary>
    /// Set where a scale is applied to a whole window or page. Its value only says that something changed: a scale alone
    /// doesn't make WPF draw the controls inside again.
    /// </summary>
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.RegisterAttached(
        "Scale", typeof(double), typeof(PixelGrid),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.Inherits, (d, _) => RedrawLater(d)));

    public static double GetScale(DependencyObject element) => (double)element.GetValue(ScaleProperty);

    public static void SetScale(DependencyObject element, double value) => element.SetValue(ScaleProperty, value);

    /// <summary>Draws the element again when it turns out, once everything around it is laid out, that the scale differs.</summary>
    public static void Follow<T>(T element)
        where T : FrameworkElement, IPixelGridElement =>
        element.Loaded += (_, _) => RedrawIfScaled(element);

    /// <summary>After the layout pass: the scale above an element is applied only once its content is in place.</summary>
    public static void RedrawLater(DependencyObject element)
    {
        if (element is UIElement drawn and IPixelGridElement)
        {
            element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => RedrawIfScaled(drawn));
        }
    }

    /// <summary>Device pixels per layout unit where the element stands.</summary>
    public static double UnitOf(Visual visual)
    {
        var unit = VisualTreeHelper.GetDpi(visual).DpiScaleX;
        for (DependencyObject? at = visual; at is Visual v; at = VisualTreeHelper.GetParent(at))
        {
            if (VisualTreeHelper.GetTransform(v) is { } transform && !transform.Value.IsIdentity)
            {
                unit *= Math.Sqrt(Math.Abs(transform.Value.Determinant));
            }
        }

        return double.IsFinite(unit) && unit > 0.01 ? unit : 1;
    }

    /// <summary>An even number of device pixels near <paramref name="size"/>, at least 2: bars, line and marks share one middle.</summary>
    public static int Even(double size, double unit) => 2 * Math.Max(1, (int)Math.Floor((size * unit / 2) + 0.4));

    /// <summary>Starts drawing in device pixels, from the element's own corner. End with <see cref="End"/>.</summary>
    public static void Begin(DrawingContext dc, double unit)
    {
        var guidelines = new GuidelineSet([0], [0]);
        guidelines.Freeze();
        dc.PushGuidelineSet(guidelines);
        var scale = new ScaleTransform(1 / unit, 1 / unit);
        scale.Freeze();
        dc.PushTransform(scale);
    }

    public static void End(DrawingContext dc)
    {
        dc.Pop();
        dc.Pop();
    }

    private static void RedrawIfScaled(UIElement element)
    {
        if (element is IPixelGridElement { DrawnUnit: > 0 } drawn && Math.Abs(UnitOf(element) - drawn.DrawnUnit) > 0.001)
        {
            element.InvalidateVisual();
        }
    }
}
