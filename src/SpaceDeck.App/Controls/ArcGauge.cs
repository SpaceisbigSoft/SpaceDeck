using System.Windows;
using System.Windows.Media;

namespace SpaceDeck.App.Controls;

/// <summary>A 270° ring gauge (open at the bottom). Content such as the number is overlaid by the template that hosts it.</summary>
public sealed class ArcGauge : AnimatedValueElement
{
    private const double StartAngle = 135;
    private const double Sweep = 270;

    /// <summary>The track's own thickness, with the ring's size kept for the thickest fill (the new look); NaN = as thick as the fill.</summary>
    public static readonly DependencyProperty TrackThicknessProperty = DependencyProperty.Register(
        nameof(TrackThickness), typeof(double), typeof(ArcGauge),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The limit's share of the scale, drawn as a short line across the ring; NaN = none.</summary>
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(double), typeof(ArcGauge),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkBrushProperty = DependencyProperty.Register(
        nameof(MarkBrush), typeof(Brush), typeof(ArcGauge),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>With <see cref="TrackThickness"/>: room for a critical fill and for the mark, so the ring keeps its size.</summary>
    private const double RingRoom = 14;

    public double TrackThickness
    {
        get => (double)GetValue(TrackThicknessProperty);
        set => SetValue(TrackThicknessProperty, value);
    }

    public double Mark
    {
        get => (double)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    public Brush MarkBrush
    {
        get => (Brush)GetValue(MarkBrushProperty);
        set => SetValue(MarkBrushProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Math.Min(
            double.IsInfinity(availableSize.Width) ? 120 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 120 : availableSize.Height);
        return new Size(size, size);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        var ownTrack = double.IsFinite(TrackThickness);
        var room = ownTrack ? Math.Max(Thickness, RingRoom) : Thickness;
        if (size <= room * 2)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = (size - room) / 2;

        var trackPen = new Pen(Track, ownTrack ? TrackThickness : Thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        dc.DrawGeometry(null, trackPen, Arc(center, radius, StartAngle, Sweep));

        var fraction = Fraction;
        if (!double.IsNaN(fraction) && fraction > 0.001)
        {
            var valuePen = new Pen(Fill, Thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
            dc.DrawGeometry(null, valuePen, Arc(center, radius, StartAngle, Sweep * fraction));
        }

        if (double.IsFinite(Mark))
        {
            var angle = StartAngle + (Sweep * Math.Clamp(Mark, 0, 1));
            dc.DrawLine(new Pen(MarkBrush, 2), PointOn(center, radius - (room / 2), angle), PointOn(center, radius + (room / 2), angle));
        }
    }

    private static Geometry Arc(Point center, double radius, double startDegrees, double sweepDegrees)
    {
        var start = PointOn(center, radius, startDegrees);
        var end = PointOn(center, radius, startDegrees + sweepDegrees);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false, isClosed: false);
            ctx.ArcTo(end, new Size(radius, radius), 0, sweepDegrees > 180, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Point PointOn(Point center, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return new Point(center.X + (radius * Math.Cos(radians)), center.Y + (radius * Math.Sin(radians)));
    }
}
