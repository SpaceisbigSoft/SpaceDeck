using System.Windows;
using System.Windows.Media;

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

        var track = fill.CloneCurrentValue();
        track.Opacity = fill.Opacity * TrackOpacity;
        if (track.CanFreeze)
        {
            track.Freeze();
        }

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
                    dc.DrawRoundedRectangle(i < lit ? fill : track, null, rect, corner, corner);
                }

                break;
            }

            case FanBarStyle.Solid:
            case FanBarStyle.Accent:
            {
                var radius = height / 2;
                var markWidth = BarStyle == FanBarStyle.Accent ? 1.0 : 0.0;
                var barWidth = Math.Max(0, width - (markWidth > 0 ? markWidth + SegmentGap : 0));
                dc.DrawRoundedRectangle(track, null, new Rect(0, top, barWidth, height), radius, radius);
                if (!double.IsNaN(fraction) && fraction > 0)
                {
                    // At least as wide as it is tall, so a slow fan still shows a round dot.
                    var filled = Math.Max(height, barWidth * fraction);
                    dc.DrawRoundedRectangle(fill, null, new Rect(0, top, Math.Min(filled, barWidth), height), radius, radius);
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

    private double BarHeight => BarStyle switch
    {
        FanBarStyle.Segments => 7,
        FanBarStyle.Solid => 5,
        _ => 4,
    };
}
