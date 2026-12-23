using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>What the Quiet Ruler style's own drawings share: its colours, whatever the skin is.</summary>
public abstract class QuietDrawing : RulerBase
{
    public static readonly DependencyProperty EdgeProperty = RegisterBrush(nameof(Edge), Brushes.Gray);

    public static readonly DependencyProperty LowBrushProperty = RegisterBrush(nameof(LowBrush), Brushes.Gray);

    public static readonly DependencyProperty PeakBrushProperty = RegisterBrush(nameof(PeakBrush), Brushes.White);

    public static readonly DependencyProperty LowProperty = Share(nameof(Low));

    public static readonly DependencyProperty PeakProperty = Share(nameof(Peak));

    /// <summary>The first limit's share of the scale; NaN = none.</summary>
    public static readonly DependencyProperty WarningMarkProperty = Share(nameof(WarningMark));

    public static readonly DependencyProperty CriticalMarkProperty = Share(nameof(CriticalMark));

    protected QuietDrawing()
    {
        SetResourceReference(TrackProperty, "Quiet.Track");
        SetResourceReference(EdgeProperty, "Quiet.Edge");
        SetResourceReference(LowBrushProperty, "Quiet.Low");
        SetResourceReference(PeakBrushProperty, "Quiet.Text");
        SetResourceReference(FullLoadFillProperty, "Quiet.FullLoad");
        SetResourceReference(WarningFillProperty, "Quiet.Warning");
        SetResourceReference(CriticalFillProperty, "Quiet.Critical");
    }

    public Brush Edge
    {
        get => (Brush)GetValue(EdgeProperty);
        set => SetValue(EdgeProperty, value);
    }

    public Brush LowBrush
    {
        get => (Brush)GetValue(LowBrushProperty);
        set => SetValue(LowBrushProperty, value);
    }

    public Brush PeakBrush
    {
        get => (Brush)GetValue(PeakBrushProperty);
        set => SetValue(PeakBrushProperty, value);
    }

    protected override string Words => RulerWords.Of(Value, WarningMark, Peak);

    public double Low
    {
        get => (double)GetValue(LowProperty);
        set => SetValue(LowProperty, value);
    }

    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    public double WarningMark
    {
        get => (double)GetValue(WarningMarkProperty);
        set => SetValue(WarningMarkProperty, value);
    }

    public double CriticalMark
    {
        get => (double)GetValue(CriticalMarkProperty);
        set => SetValue(CriticalMarkProperty, value);
    }

    protected override void OnInitialized(EventArgs e)
    {
        SkinDefault.Follow(this, FillProperty, "Quiet.Fill"); // before the base class takes the skin's
        base.OnInitialized(e);
    }

    protected static void Rectangle(DrawingContext dc, Brush brush, int left, int top, int width, int height)
    {
        if (width > 0 && height > 0)
        {
            dc.DrawRectangle(brush, null, new Rect(left, top, width, height));
        }
    }

    private static DependencyProperty Share(string name) => DependencyProperty.Register(
        name, typeof(double), typeof(QuietDrawing), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
}

/// <summary>
/// The Quiet Ruler style's bar: a framed track with the reading, a grey tick at the lowest and a white one at the highest
/// since the last reset, and one tick for each limit. <see cref="AnimatedValueElement.Value"/> is a share of the scale.
/// </summary>
public sealed class QuietBar : QuietDrawing
{
    /// <summary>How far a mark stands out above and below the frame.</summary>
    public static readonly DependencyProperty ReachProperty = DependencyProperty.Register(
        nameof(Reach), typeof(double), typeof(QuietBar),
        new FrameworkPropertyMetadata(3d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>A mark's width.</summary>
    public static readonly DependencyProperty TickProperty = DependencyProperty.Register(
        nameof(Tick), typeof(double), typeof(QuietBar), new FrameworkPropertyMetadata(2d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Off for the thin bars of the table of cores.</summary>
    public static readonly DependencyProperty IsFramedProperty = DependencyProperty.Register(
        nameof(IsFramed), typeof(bool), typeof(QuietBar), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    static QuietBar() => ThicknessProperty.OverrideMetadata(typeof(QuietBar), new FrameworkPropertyMetadata(
        8d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Reach
    {
        get => (double)GetValue(ReachProperty);
        set => SetValue(ReachProperty, value);
    }

    public double Tick
    {
        get => (double)GetValue(TickProperty);
        set => SetValue(TickProperty, value);
    }

    public bool IsFramed
    {
        get => (bool)GetValue(IsFramedProperty);
        set => SetValue(IsFramedProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, Thickness + (2 * Reach));

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        var height = PixelGrid.Whole(Thickness, unit);
        var top = middle - (height / 2);
        var line = IsFramed ? PixelGrid.Whole(1, unit) : 0;
        var tick = PixelGrid.Whole(Tick, unit);
        var reach = PixelGrid.Whole(Reach, unit);
        var marks = QuietRuler.Marks(width, tick, PixelGrid.Whole(4, unit), Fraction, Low, Peak, WarningMark, CriticalMark);

        if (line > 0)
        {
            Rectangle(dc, Edge, 0, top, width, height);
        }

        Rectangle(dc, Track, line, top + line, width - (2 * line), height - (2 * line));
        Rectangle(dc, BrushOf(State), line, top + line, Math.Min(marks.Fill, width - line) - line, height - (2 * line));
        if (marks.Low is { } low && marks.Fill > 0)
        {
            Rectangle(dc, LowBrush, Math.Clamp(low, line, Math.Max(line, width - line - tick)), top + line, tick, height - (2 * line));
        }

        void Mark(int? at, Brush brush)
        {
            if (at is { } left)
            {
                Rectangle(dc, brush, left, top - reach, tick, height + (2 * reach));
            }
        }

        // The highest last: it may stand on a limit, whose own mark is also named below the bar.
        Mark(marks.Warning, WarningFill);
        Mark(marks.Critical, CriticalFill);
        Mark(marks.Peak, PeakBrush);
    }
}

/// <summary>
/// For a reading without a limit or a real end of its scale: a line from the lowest to the highest seen, and a square at the
/// reading. It has no fill, so it isn't taken for a share of something.
/// </summary>
public sealed class QuietRange : QuietDrawing
{
    /// <summary>It has no limits, and its ends are the readings themselves.</summary>
    protected override string Words => double.IsFinite(Value) ? RulerWords.OfRange(Value) : "";

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 100 : 0, 14);

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        Box(dc, LowBrush, 0, width, middle, PixelGrid.Even(3, unit));
        var dot = PixelGrid.Even(6, unit);
        var gap = PixelGrid.Whole(1, unit);
        if (double.IsNaN(Fraction) || width < dot + (2 * gap))
        {
            return;
        }

        // Cut out of the line on both sides, so it shows on it.
        var from = Math.Clamp((int)Math.Round((Fraction * width) - (dot / 2.0)), 0, width - dot);
        Box(dc, Track, Math.Max(0, from - gap), Math.Min(width, from + dot + gap), middle, dot + (2 * gap));
        Box(dc, State >= BarState.Warning ? BrushOf(State) : PeakBrush, from, from + dot, middle, dot);
    }
}

/// <summary>
/// The square screen's dial: 240 degrees, open at the bottom, drawn for a room of 440 × 254 and to scale in any other. Its
/// texts are the template's.
/// </summary>
public sealed class QuietDial : QuietDrawing
{
    public const double DesignWidth = 440;
    public const double DesignHeight = 254;

    private const double Start = 150;
    private const double Sweep = 240;
    private const double Radius = 114;
    private const double Band = 18;

    /// <summary>Along the arc, not across the control.</summary>
    protected override double TravelLength => 3 * Math.Max(ActualWidth, ActualHeight);

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? DesignWidth : 0, double.IsInfinity(availableSize.Height) ? DesignHeight : 0);

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        var scale = Math.Min(ActualWidth / DesignWidth, ActualHeight / DesignHeight) * unit;
        if (scale <= 0)
        {
            return;
        }

        var centre = new Point(ActualWidth * unit / 2, 150 * scale);
        void Arc(Brush brush, double radius, double thickness, double from, double to)
        {
            if (to <= from)
            {
                return;
            }

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(On(radius, from), isFilled: false, isClosed: false);
                context.ArcTo(On(radius, to), new Size(radius * scale, radius * scale), 0, (to - from) * Sweep > 180, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
            }

            geometry.Freeze();
            dc.DrawGeometry(null, Line(brush, thickness), geometry);
        }

        void Across(Brush brush, double share, double from, double to, double thickness)
        {
            if (double.IsFinite(share))
            {
                share = Math.Clamp(share, 0, 1);
                dc.DrawLine(Line(brush, thickness), On(from, share), On(to, share));
            }
        }

        Point On(double radius, double share)
        {
            var angle = (Start + (Sweep * share)) * Math.PI / 180;
            return new Point(centre.X + (radius * scale * Math.Cos(angle)), centre.Y + (radius * scale * Math.Sin(angle)));
        }

        Pen Line(Brush brush, double thickness)
        {
            var pen = new Pen(brush, Math.Max(1, thickness * scale)) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
            if (pen.CanFreeze)
            {
                pen.Freeze();
            }

            return pen;
        }

        Arc(Track, Radius, Band, 0, 1);
        Arc(Edge, Radius + (Band / 2), 2, 0, 1);
        var fraction = Fraction;
        if (!double.IsNaN(fraction) && fraction > 0)
        {
            Arc(BrushOf(State), Radius, Band, 0, Math.Max(fraction, 0.005));
        }

        foreach (var quarter in (double[])[0.25, 0.5, 0.75])
        {
            Across(LowBrush, quarter, 102, 122, 2);
        }

        Across(LowBrush, Low, 106, 122, 3);
        Across(WarningFill, WarningMark, 102, 126, 4);
        Across(CriticalFill, CriticalMark, 102, 126, 4);
        Across(PeakBrush, Peak, 102, 126, 4);
    }
}
