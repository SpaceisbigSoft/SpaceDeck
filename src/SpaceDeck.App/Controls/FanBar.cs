using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Controls;

/// <summary>How a <see cref="FanBar"/> is drawn.</summary>
public enum FanBarStyle
{
    /// <summary>A meter of separate steps (<see cref="FanBar.Segments"/>); the unlit steps show the scale.</summary>
    Segments,

    /// <summary>One rounded bar over a rounded track.</summary>
    Solid,

    /// <summary>A rounded bar in the accent colour with a small mark at the end of the scale.</summary>
    Accent,
}

/// <summary>
/// A bar that fills the width it is given: a section row's fan speed, load or power as a share of its maximum. The
/// empty part (track, unlit steps) is drawn from the fill brush at low opacity, so it shows on every skin.
/// </summary>
public sealed class FanBar : AnimatedValueElement
{
    public static readonly DependencyProperty BarStyleProperty = DependencyProperty.Register(
        nameof(BarStyle), typeof(FanBarStyle), typeof(FanBar),
        new FrameworkPropertyMetadata(FanBarStyle.Segments, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(int), typeof(FanBar),
        new FrameworkPropertyMetadata(10, FrameworkPropertyMetadataOptions.AffectsRender), v => v is int n && n is >= 2 and <= MaxSegments);

    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(Brush), typeof(FanBar),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Colour the bar's top end (<see cref="SectionColours.Top"/>): what lies past <see cref="WarnPercent"/> of the
    /// scale in <see cref="WarningFill"/>, past <see cref="CriticalPercent"/> in <see cref="CriticalFill"/>, lit or as track.
    /// </summary>
    public static readonly DependencyProperty TopZonesProperty = DependencyProperty.Register(
        nameof(TopZones), typeof(bool), typeof(FanBar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WarnPercentProperty = DependencyProperty.Register(
        nameof(WarnPercent), typeof(int), typeof(FanBar),
        new FrameworkPropertyMetadata(SectionColours.DefaultWarnPercent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalPercentProperty = DependencyProperty.Register(
        nameof(CriticalPercent), typeof(int), typeof(FanBar),
        new FrameworkPropertyMetadata(SectionColours.DefaultCriticalPercent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WarningFillProperty = DependencyProperty.Register(
        nameof(WarningFill), typeof(Brush), typeof(FanBar),
        new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CriticalFillProperty = DependencyProperty.Register(
        nameof(CriticalFill), typeof(Brush), typeof(FanBar),
        new FrameworkPropertyMetadata(Brushes.Red, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Most steps a meter takes (a 2 % meter).</summary>
    public const int MaxSegments = 50;

    /// <summary>Opacity of the fill brush used for the empty part.</summary>
    private const double TrackOpacity = 0.25;

    /// <summary>Gap between steps, in device-independent pixels.</summary>
    private const double SegmentGap = 2;

    /// <summary>
    /// Above this many steps they are drawn closer (1 px gap) and square, so a 50-step meter in a narrow sidebar still
    /// shows its steps instead of rounded slivers.
    /// </summary>
    private const int FineSegments = 20;

    public FanBarStyle BarStyle
    {
        get => (FanBarStyle)GetValue(BarStyleProperty);
        set => SetValue(BarStyleProperty, value);
    }

    /// <summary>Steps in the meter (2–50, <see cref="FanBarStyle.Segments"/> only).</summary>
    public int Segments
    {
        get => (int)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>The end-of-scale mark (<see cref="FanBarStyle.Accent"/> only).</summary>
    public Brush Mark
    {
        get => (Brush)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    public bool TopZones
    {
        get => (bool)GetValue(TopZonesProperty);
        set => SetValue(TopZonesProperty, value);
    }

    /// <summary>With <see cref="TopZones"/>: percent of the scale from which the bar is <see cref="WarningFill"/>.</summary>
    public int WarnPercent
    {
        get => (int)GetValue(WarnPercentProperty);
        set => SetValue(WarnPercentProperty, value);
    }

    /// <summary>With <see cref="TopZones"/>: percent of the scale from which the bar is <see cref="CriticalFill"/>.</summary>
    public int CriticalPercent
    {
        get => (int)GetValue(CriticalPercentProperty);
        set => SetValue(CriticalPercentProperty, value);
    }

    public Brush WarningFill
    {
        get => (Brush)GetValue(WarningFillProperty);
        set => SetValue(WarningFillProperty, value);
    }

    public Brush CriticalFill
    {
        get => (Brush)GetValue(CriticalFillProperty);
        set => SetValue(CriticalFillProperty, value);
    }

    /// <summary>Steps lit for a 0–1 fraction: none when stopped, at least one for any speed above zero.</summary>
    internal static int LitSegments(double fraction, int segments)
    {
        if (double.IsNaN(fraction) || fraction <= 0 || segments <= 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Round(fraction * segments, MidpointRounding.AwayFromZero), 1, segments);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, BarHeight);

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = Math.Min(BarHeight, ActualHeight > 0 ? ActualHeight : BarHeight);
        var top = (ActualHeight - height) / 2;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (Fill is not { } fill)
        {
            return;
        }

        var track = TrackOf(fill);
        var zones = TopZones;
        var (warnPercent, criticalPercent) = SectionColours.NormalizeThresholds(WarnPercent, CriticalPercent);
        var warning = zones ? WarningFill : fill;
        var critical = zones ? CriticalFill : fill;
        var warningTrack = zones ? TrackOf(warning) : track;
        var criticalTrack = zones ? TrackOf(critical) : track;

        var fraction = Fraction;

        switch (BarStyle)
        {
            case FanBarStyle.Segments:
            {
                var count = Segments;
                var fine = count > FineSegments;
                var gap = fine ? 1 : SegmentGap;
                var corner = fine ? 0 : 1;
                var step = (width - (gap * (count - 1))) / count;
                if (step < 1)
                {
                    goto case FanBarStyle.Solid; // too narrow for steps: draw it solid
                }

                var lit = LitSegments(fraction, count);
                for (var i = 0; i < count; i++)
                {
                    var rect = new Rect(i * (step + gap), top, step, height);
                    var level = zones ? SectionColours.SegmentLevel(i, count, warnPercent, criticalPercent) : 0;
                    var brush = level switch
                    {
                        2 => i < lit ? critical : criticalTrack,
                        1 => i < lit ? warning : warningTrack,
                        _ => i < lit ? fill : track,
                    };
                    dc.DrawRoundedRectangle(brush, null, rect, corner, corner);
                }

                break;
            }

            case FanBarStyle.Solid:
            case FanBarStyle.Accent:
            {
                var radius = height / 2;
                var markWidth = BarStyle == FanBarStyle.Accent ? 1.0 : 0.0;
                var barWidth = Math.Max(0, width - (markWidth > 0 ? markWidth + SegmentGap : 0));
                var trackRect = new Rect(0, top, barWidth, height);
                var zoneEdges = (warnPercent / 100.0, criticalPercent / 100.0);
                DrawZoned(dc, trackRect, radius, barWidth, zones, zoneEdges, track, warningTrack, criticalTrack);
                if (!double.IsNaN(fraction) && fraction > 0)
                {
                    // At least as wide as it is tall, so a slow fan still shows a round dot.
                    var filled = Math.Max(height, barWidth * fraction);
                    DrawZoned(dc, new Rect(0, top, Math.Min(filled, barWidth), height), radius, barWidth, zones, zoneEdges, fill, warning, critical);
                }

                if (markWidth > 0)
                {
                    var markHeight = Math.Min(ActualHeight > 0 ? ActualHeight : height + 6, height + 6);
                    dc.DrawRectangle(Mark, null, new Rect(width - markWidth, (ActualHeight - markHeight) / 2, markWidth, markHeight));
                }

                break;
            }
        }
    }

    /// <summary>The unlit colour of a fill: the same brush, faded.</summary>
    private static Brush TrackOf(Brush fill)
    {
        var track = fill.CloneCurrentValue();
        track.Opacity = fill.Opacity * TrackOpacity;
        if (track.CanFreeze)
        {
            track.Freeze();
        }

        return track;
    }

    /// <summary>
    /// A rounded bar; with <paramref name="zones"/>, the parts past the <paramref name="edges"/> (shares of
    /// <paramref name="scaleWidth"/>, the whole bar's width) in the warning and critical brushes, cut to the rounded shape.
    /// </summary>
    private static void DrawZoned(DrawingContext dc, Rect rect, double radius, double scaleWidth, bool zones, (double Warning, double Critical) edges,
        Brush normal, Brush warning, Brush critical)
    {
        var warningX = rect.Left + (scaleWidth * edges.Warning);
        if (!zones || rect.Right <= warningX)
        {
            dc.DrawRoundedRectangle(normal, null, rect, radius, radius);
            return;
        }

        var criticalX = rect.Left + (scaleWidth * edges.Critical);
        dc.PushClip(new RectangleGeometry(rect, radius, radius));
        dc.DrawRectangle(normal, null, new Rect(rect.Left, rect.Top, warningX - rect.Left, rect.Height));
        dc.DrawRectangle(warning, null, new Rect(warningX, rect.Top, Math.Max(0, Math.Min(rect.Right, criticalX) - warningX), rect.Height));
        if (rect.Right > criticalX)
        {
            dc.DrawRectangle(critical, null, new Rect(criticalX, rect.Top, rect.Right - criticalX, rect.Height));
        }

        dc.Pop();
    }

    private double BarHeight => BarStyle switch
    {
        FanBarStyle.Segments => 7,
        FanBarStyle.Solid => 5,
        _ => 4,
    };
}
