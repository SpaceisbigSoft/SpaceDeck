using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A <see cref="Ruler"/> whose end is the warning limit: the reading as a bar towards it, and the peak as the same
/// hollow diamond as on a <see cref="PeakRuler"/> (an upright tick is a limit everywhere). A bar that fills it is past the
/// limit; it then has the state's colour, and is 10 px high when critical.
/// </summary>
public sealed class ShareBar : RulerBase
{
    private const double CriticalThickness = 10;

    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(
        nameof(Peak), typeof(double), typeof(ShareBar), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty PeakBrushProperty = RegisterBrush("PeakBrush", Brushes.Gray);

    static ShareBar() => ThicknessProperty.OverrideMetadata(typeof(ShareBar), new FrameworkPropertyMetadata(
        6d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public ShareBar() => SetResourceReference(PeakBrushProperty, "Skin.TextMuted");

    /// <summary>The peak's share, 0 to 1; NaN = none.</summary>
    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    protected override string Words => RulerWords.OfShare(Value);

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 100 : 0, CriticalThickness);

    protected override void Draw(DrawingContext dc, int width, int middle, double unit)
    {
        var line = PixelGrid.Even(2, unit);

        // At least a pixel; and a gap at the end while the limit isn't reached, however near it is.
        var end = 0;
        if (Fraction is var share && share > 0)
        {
            end = Math.Clamp((int)Math.Round(share * width), 1, width);
            end = State < BarState.Warning ? Math.Min(end, Math.Max(1, width - (2 * line))) : end;
        }

        // Left out while the bar reaches it: there it would look like a part of the bar.
        var peak = PeakRuler.DiamondAt(width, end > 0 ? [new RulerPiece(0, end)] : [], Peak, unit);
        Box(dc, Track, 0, peak.To > peak.From ? peak.From : width, middle, line);
        Box(dc, Track, peak.To, width, middle, line);
        Box(dc, Track, Math.Max(0, width - line), width, middle, PixelGrid.Even(8, unit));
        if (end > 0)
        {
            Box(dc, BrushOf(State), 0, end, middle, PixelGrid.Even(State == BarState.Critical ? CriticalThickness : Thickness, unit));
        }

        if (peak.To > peak.From)
        {
            PeakRuler.DrawDiamond(dc, (Brush)GetValue(PeakBrushProperty), peak, middle, unit);
        }
    }
}
