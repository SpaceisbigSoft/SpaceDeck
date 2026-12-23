using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Controls;

/// <summary>
/// The Headroom style's bar: filled from zero to the reading, a dark slit at the lowest and a white line at the highest value,
/// hatched past the warning and cross-hatched past the critical limit, with the scale's texts below. A rail's bar starts in the
/// middle, at its nominal value. Drawn in whole device pixels; the texts and patterns are kept between drawings.
/// </summary>
public sealed class EnvelopeTrack : EnvelopeElement
{
    public static readonly DependencyProperty BarHeightProperty = DependencyProperty.Register(
        nameof(BarHeight), typeof(double), typeof(EnvelopeTrack),
        new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowsTextsProperty = DependencyProperty.Register(
        nameof(ShowsTexts), typeof(bool), typeof(EnvelopeTrack),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Patterns by their two colours, size and kind: a handful for the whole app.</summary>
    private static readonly ConcurrentDictionary<(Color Line, Color Ground, int Size, bool IsCrossed), Brush> Patterns = new();

    private FormattedText? _start;
    private FormattedText? _middle;
    private FormattedText? _end;
    private FormattedText? _longEnd;
    private FormattedText? _warning;
    private FormattedText? _critical;

    public double BarHeight
    {
        get => (double)GetValue(BarHeightProperty);
        set => SetValue(BarHeightProperty, value);
    }

    /// <summary>The scale's ends and the limits in a line below (needs <see cref="EnvelopeElement.Reading"/>).</summary>
    public bool ShowsTexts
    {
        get => (bool)GetValue(ShowsTextsProperty);
        set => SetValue(ShowsTextsProperty, value);
    }

    /// <summary>The line of texts, less the empty space above the digits.</summary>
    private double TextHeight => ShowsTexts ? Math.Ceiling(LabelSize * 1.2) : 0;

    /// <summary>A straight bar, as <see cref="RulerBase"/>.</summary>
    protected override double TravelLength => ActualWidth;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 100 : 0, BarHeight + TextHeight);

    protected override void OnRender(DrawingContext drawingContext)
    {
        DrawnUnit = PixelGrid.UnitOf(this);
        var unit = DrawnUnit;
        var width = (int)Math.Floor((ActualWidth * unit) + 0.01);
        var height = PixelGrid.Whole(BarHeight, unit);
        var edge = PixelGrid.Whole(1, unit);
        if (width <= 4 * edge || height <= 2 * edge)
        {
            return;
        }

        PixelGrid.Begin(drawingContext, unit);
        void Box(Brush brush, int from, int to, int inset = 0)
        {
            var tall = height - (2 * edge) - (2 * inset); // nothing is left of a bar that a small window scales down to 3 px
            if (to > from && tall > 0)
            {
                drawingContext.DrawRectangle(brush, null, new Rect(edge + from, edge + inset, to - from, tall));
            }
        }

        drawingContext.DrawRectangle(State is BarState.Warning or BarState.Critical ? StateBrush : EdgeBrush, null, new Rect(0, 0, width, height));
        var inner = width - (2 * edge);
        Box(GroundBrush, 0, inner);
        var mark = Math.Min(PixelGrid.Whole(2, unit), Math.Max(1, inner / 20));
        if (Reading is { IsDeviation: true })
        {
            DrawDeviation(Box, inner, mark, edge, StateBrush);
        }
        else
        {
            var at = EnvelopeGeometry.Of(inner, mark, PixelGrid.Whole(4, unit), Fraction, LowPosition, PeakPosition, Mark, CriticalMark);
            var tile = Math.Max(4, PixelGrid.Whole(10, unit));
            var first = Words.IsCriticalOnly;
            if (at.Warning is { } warning)
            {
                Box(first ? Pattern(CriticalBrush, CriticalZone, tile, true) : Pattern(WarningBrush, WarningZone, tile, false), warning, at.Critical ?? inner);
            }

            if (at.Critical is { } critical)
            {
                Box(Pattern(CriticalBrush, CriticalZone, tile, true), critical, inner);
            }

            Box(StateBrush, 0, at.Fill);
            Line(at.Low, SlitBrush);
            Line(at.Warning, first ? CriticalBrush : WarningBrush);
            Line(at.Critical, CriticalBrush);
            Line(at.Peak, PeakBrush);

            void Line(int? from, Brush brush)
            {
                if (from is { } left)
                {
                    // Inside the bar a line of the bar's own colour would not show.
                    Box(left + mark <= at.Fill && ReferenceEquals(brush, StateBrush) ? SlitBrush : brush, left, left + mark);
                }
            }
        }

        PixelGrid.End(drawingContext);
        if (ShowsTexts && Reading is not null)
        {
            DrawTexts(drawingContext);
        }
    }

    private void DrawDeviation(Action<Brush, int, int, int> box, int inner, int mark, int edge, Brush fill)
    {
        var centre = (inner - edge) / 2;
        if (double.IsFinite(Fraction))
        {
            var at = (int)Math.Clamp(Math.Round(Fraction * inner), 0, inner);
            box(fill, Math.Min(at, centre), Math.Max(at, centre), edge);
            box(EdgeBrush, centre, centre + edge, 0);
            var from = Math.Clamp(at - mark, 0, inner - (2 * mark));
            box(PeakBrush, from, from + (2 * mark), 0);
            return;
        }

        box(EdgeBrush, centre, centre + edge, 0);
    }

    private void DrawTexts(DrawingContext dc)
    {
        var (words, isMarked) = (Words, State is BarState.Warning or BarState.Critical);
        var label = isMarked ? WarningTextBrush : LabelBrush; // the row's ground is amber or red then
        var start = TextOf(ref _start, words.Start, label, LabelSize);
        var middle = TextOf(ref _middle, words.Middle, label, LabelSize);
        var end = TextOf(ref _end, words.End, label, LabelSize);
        var warning = TextOf(ref _warning, words.Warning, words.IsCriticalOnly ? CriticalBrush : WarningTextBrush, LabelSize);
        var critical = TextOf(ref _critical, words.Critical, CriticalBrush, LabelSize);
        if (words.LongEnd != words.End && warning.Width <= 0)
        {
            var full = TextOf(ref _longEnd, words.LongEnd, label, LabelSize);
            if (full.Width + 12 < (ActualWidth - middle.Width) / 2)
            {
                end = full;
            }
        }

        var places = EnvelopeTexts.Place(ActualWidth, start.Width, middle.Width, end.Width, warning.Width, critical.Width, Mark, CriticalMark);
        var top = BarHeight - Math.Round(LabelSize * 0.05);
        void Put(FormattedText text, double? left)
        {
            if (left is { } x)
            {
                dc.DrawText(text, new Point(x, top));
            }
        }

        Put(start, places.Start);
        Put(middle, places.Middle);
        Put(end, places.End);
        Put(warning, places.Warning);
        Put(critical, places.Critical);
    }

    /// <summary>Stripes from bottom left to top right, crossed for critical, that join from tile to tile.</summary>
    private static Brush Pattern(Brush line, Brush ground, int size, bool isCrossed)
    {
        if (line is not SolidColorBrush { Color: var over } || ground is not SolidColorBrush { Color: var under })
        {
            return ground;
        }

        return Patterns.GetOrAdd((over, under, size, isCrossed), key =>
        {
            var stripe = Math.Max(1, key.Size * 0.3);
            var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var context = geometry.Open())
            {
                void Shape(bool isMirrored, params Point[] points)
                {
                    var placed = points.Select(p => isMirrored ? new Point(key.Size - p.X, p.Y) : p).ToList();
                    context.BeginFigure(placed[0], isFilled: true, isClosed: true);
                    context.PolyLineTo(placed.Skip(1).ToList(), isStroked: false, isSmoothJoin: false);
                }

                foreach (var isMirrored in key.IsCrossed ? new[] { false, true } : [false])
                {
                    Shape(isMirrored, new(0, 0), new(stripe, 0), new(0, stripe));
                    Shape(isMirrored, new(key.Size, 0), new(key.Size, stripe), new(stripe, key.Size), new(0, key.Size));
                }
            }

            var tile = new Rect(0, 0, key.Size, key.Size);
            var lines = new SolidColorBrush(Color.FromArgb(0x70, key.Line.R, key.Line.G, key.Line.B)); // quieter than the reading
            var drawing = new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing(new SolidColorBrush(key.Ground), null, new RectangleGeometry(tile)),
                    new GeometryDrawing(lines, null, geometry),
                },
            };
            var brush = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = tile, ViewportUnits = BrushMappingMode.Absolute, Viewbox = tile, ViewboxUnits = BrushMappingMode.Absolute };
            RenderOptions.SetCachingHint(brush, CachingHint.Cache);
            brush.Freeze();
            return brush;
        });
    }
}
