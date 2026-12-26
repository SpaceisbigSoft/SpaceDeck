using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A <see cref="Ruler"/> with the highest reading since the last reset: a small hollow diamond on the line. The limit is a
/// tall solid line, so the two differ in shape and not by a shade of grey. The diamond goes while the bar reaches it.
/// </summary>
public sealed class PeakRuler : Ruler
{
    /// <summary>From the diamond's middle to a corner.</summary>
    private const double Reach = 5;

    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(
        nameof(Peak), typeof(double), typeof(PeakRuler),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty PeakBrushProperty = DependencyProperty.Register(
        "PeakBrush", typeof(Brush), typeof(PeakRuler),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public PeakRuler() => SetResourceReference(PeakBrushProperty, "Skin.TextMuted");

    /// <summary>The peak's share of the scale; NaN = no diamond.</summary>
    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    protected override string Words => RulerWords.Of(Value, Mark, Peak, CriticalMark);

    protected override RulerPiece MarkerAt(int width, RulerGeometry geometry, double unit)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        return DiamondAt(width, geometry.Bar, Peak, unit);
    }

    /// <summary>The room the diamond takes on a line; empty without one (<see cref="RulerPeak.MiddleOf"/>).</summary>
    internal static RulerPiece DiamondAt(int width, IReadOnlyList<RulerPiece> bar, double peak, double unit)
    {
        var reach = Math.Max(4, (int)Math.Round(Reach * unit));
        return RulerPeak.MiddleOf(width, reach, bar, peak) is { } middle ? new(middle - reach, middle + reach) : default;
    }

    protected override void DrawMarker(DrawingContext dc, RulerPiece at, int middle, double unit)
    {
        ArgumentNullException.ThrowIfNull(dc);
        DrawDiamond(dc, (Brush)GetValue(PeakBrushProperty), at, middle, unit);
    }

    internal static void DrawDiamond(DrawingContext dc, Brush brush, RulerPiece at, int middle, double unit)
    {
        var line = 1.5 * unit;
        var centre = (at.From + at.To) / 2.0;
        var reach = ((at.To - at.From) / 2.0) - (line * Math.Sqrt(2) / 2); // the line's outer edge ends at the corners
        var diamond = new StreamGeometry();
        using (var draw = diamond.Open())
        {
            draw.BeginFigure(new Point(centre, middle - reach), isFilled: false, isClosed: true);
            draw.PolyLineTo([new Point(centre + reach, middle), new Point(centre, middle + reach), new Point(centre - reach, middle)], isStroked: true, isSmoothJoin: false);
        }

        diamond.Freeze();
        dc.DrawGeometry(null, new Pen(brush, line), diamond);
    }
}
