using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The Headroom track bent into a ring, open at the bottom, for a gauge and the cooler's square screen. The number stands over
/// its middle; the scale's ends are printed below the ring's ends.
/// </summary>
public sealed class EnvelopeRing : EnvelopeElement
{
    private const double StartAngle = 150;
    private const double Sweep = 240;

    private FormattedText? _start;
    private FormattedText? _end;

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Math.Min(double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 160 : availableSize.Height);
        return new Size(size, size);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        DrawnUnit = PixelGrid.UnitOf(this);
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size < 40)
        {
            return;
        }

        var band = Math.Max(6, Math.Round(size * 0.065));
        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = (size - band) / 2 - 2; // the marks stand out 2 px on both sides

        Point On(double share, double distance)
        {
            var angle = (StartAngle + (Sweep * share)) * Math.PI / 180;
            return new Point(centre.X + (distance * Math.Cos(angle)), centre.Y + (distance * Math.Sin(angle)));
        }

        void Arc(Brush brush, double from, double to)
        {
            if (to - from < 0.001)
            {
                return;
            }

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(On(from, radius), isFilled: false, isClosed: false);
                context.ArcTo(On(to, radius), new Size(radius, radius), 0, (to - from) * Sweep > 180, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }

            geometry.Freeze();
            drawingContext.DrawGeometry(null, Line(brush, band), geometry);
        }

        void Tick(Brush brush, double share, double thickness)
        {
            if (double.IsFinite(share))
            {
                drawingContext.DrawLine(Line(brush, thickness), On(share, radius - (band / 2) - 2), On(share, radius + (band / 2) + 2));
            }
        }

        var reading = Fraction;
        var mark = Math.Max(2, Math.Round(size * 0.011));
        Arc(EdgeBrush, 0, 1);
        if (double.IsFinite(Mark))
        {
            Arc(Words.IsCriticalOnly ? CriticalZone : WarningZone, Mark, double.IsFinite(CriticalMark) ? CriticalMark : 1);
        }

        if (double.IsFinite(CriticalMark))
        {
            Arc(CriticalZone, CriticalMark, 1);
        }

        if (reading > 0)
        {
            Arc(StateBrush, 0, Math.Max(reading, 0.004));
        }

        var isMarked = State is BarState.Warning or BarState.Critical;
        Tick(Words.IsCriticalOnly ? CriticalBrush : isMarked ? WarningTextBrush : WarningBrush, Mark, mark);
        Tick(isMarked && State == BarState.Critical ? PeakBrush : CriticalBrush, CriticalMark, mark);
        Tick(PeakBrush, PeakPosition, mark + 1);

        if (Reading is null)
        {
            return;
        }

        var label = Math.Max(LabelSize, Math.Round(size * 0.055));
        void End(FormattedText text, double share)
        {
            var at = On(share, radius);
            drawingContext.DrawText(text, new Point(Math.Clamp(at.X - (text.Width / 2), 0, Math.Max(0, ActualWidth - text.Width)), at.Y + (band / 2)));
        }

        End(TextOf(ref _start, Words.Start, LabelBrush, label), 0);
        End(TextOf(ref _end, Words.End, LabelBrush, label), 1);
    }

    private static Pen Line(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        return pen;
    }
}
