using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Draws a cooler display with WPF. Paths and fonts are kept between frames, brushes and pens are frozen: a frame is drawn every
/// second or two for as long as the PC runs.
/// </summary>
internal sealed class WpfArtCanvas(DrawingContext dc, double pixelsPerDip) : ArtCanvas
{
    private static readonly ConditionalWeakTable<ArtPath, Shape> Shapes = [];
    private static readonly ConcurrentDictionary<ArtFont, GlyphTypeface> Faces = [];

    /// <summary>The last text outlined: a glow strokes the same one up to 14 times.</summary>
    private (ArtFont Font, double Size, double Y, IReadOnlyList<ArtGlyph> Glyphs, Geometry Outline)? _outline;

    /// <summary>The font's file in the program; Windows' own font if it can't be read, so the display never stays empty.</summary>
    internal static GlyphTypeface FaceOf(ArtFont font) => Faces.GetOrAdd(font, static f =>
    {
        try
        {
            return new GlyphTypeface(new Uri("pack://application:,,,/SpaceDeck;component/Assets/Fonts/" + ArtFonts.FileOf(f)));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or FormatException or UnauthorizedAccessException
            or System.Runtime.InteropServices.COMException)
        {
            var weight = f.ToString().Contains("Bold", StringComparison.Ordinal) ? FontWeights.Bold : FontWeights.Normal;
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal).TryGetGlyphTypeface(out var usual);
            return usual;
        }
    });

    internal static Brush BrushOf(ArtPaint paint)
    {
        Brush brush;
        if (paint is ArtSolid solid)
        {
            brush = new SolidColorBrush(ColourOf(solid.Colour));
        }
        else
        {
            var gradient = (ArtGradient)paint;
            var stops = new GradientStopCollection(gradient.Stops.Select(s => new GradientStop(ColourOf(s.Colour), s.Offset)));
            GradientBrush made = gradient switch
            {
                ArtLinear l => new LinearGradientBrush(stops, new Point(l.X1, l.Y1), new Point(l.X2, l.Y2)),
                ArtRadial r => new RadialGradientBrush(stops)
                {
                    Center = new Point(r.X, r.Y),
                    GradientOrigin = r.Focus is { } f ? new Point(f.X, f.Y) : new Point(r.X, r.Y),
                    RadiusX = r.Radius,
                    RadiusY = r.Radius,
                },
                _ => throw new NotSupportedException(),
            };
            made.MappingMode = BrushMappingMode.Absolute;
            if (gradient.Transform is { } t)
            {
                made.Transform = new MatrixTransform(MatrixOf(t));
            }

            brush = made;
        }

        brush.Freeze();
        return brush;
    }

    protected override void FillPath(ArtPath path, ArtPaint paint, bool evenOdd) => dc.DrawGeometry(BrushOf(paint), null, GeometryOf(path, evenOdd));

    protected override void StrokePath(ArtPath path, ArtPaint paint, ArtStroke stroke) =>
        dc.DrawGeometry(null, PenOf(paint, stroke), GeometryOf(path, evenOdd: false));

    protected override void Glyphs(ArtFont font, double size, IReadOnlyList<ArtGlyph> glyphs, double y, ArtPaint fill, ArtPaint? stroke, double strokeWidth)
    {
        var face = FaceOf(font);
        var indices = new ushort[glyphs.Count];
        var offsets = new Point[glyphs.Count];
        for (var i = 0; i < glyphs.Count; i++)
        {
            indices[i] = IndexOf(face, glyphs[i].Sign);
            offsets[i] = new Point(glyphs[i].X - glyphs[0].X, 0);
        }

        // Every sign has its place from Core, so nothing is left for Windows to lay out.
        var run = new GlyphRun(face, 0, false, size, (float)pixelsPerDip, indices, new Point(glyphs[0].X, y), new double[glyphs.Count], offsets, null, null, null, null, null);
        if (stroke is not null)
        {
            if (_outline is not { } last || last.Font != font || last.Size != size || last.Y != y || !last.Glyphs.SequenceEqual(glyphs))
            {
                var outline = run.BuildGeometry();
                outline.Freeze();
                _outline = last = (font, size, y, glyphs, outline);
            }

            dc.DrawGeometry(null, PenOf(stroke, ArtStroke.Round(strokeWidth)), last.Outline);
        }

        if (fill is not ArtSolid { Colour.A: 0 })
        {
            dc.DrawGlyphRun(BrushOf(fill), run);
        }
    }

    protected override void PushOpacity(double opacity) => dc.PushOpacity(opacity);

    protected override void PushClip(ArtPath path, bool evenOdd) => dc.PushClip(GeometryOf(path, evenOdd));

    protected override void PushFade(ArtPaint mask) => dc.PushOpacityMask(BrushOf(mask));

    protected override void PushTransform(ArtMatrix matrix)
    {
        var transform = new MatrixTransform(MatrixOf(matrix));
        transform.Freeze();
        dc.PushTransform(transform);
    }

    protected override void Pop() => dc.Pop();

    private static Color ColourOf(Rgba c) => Color.FromArgb(Byte(c.A), Byte(c.R), Byte(c.G), Byte(c.B));

    private static byte Byte(double part) => (byte)Math.Round(Math.Clamp(part, 0, 1) * 255);

    private static Matrix MatrixOf(ArtMatrix m) => new(m.A, m.B, m.C, m.D, m.E, m.F);

    private static Point PointOf(ArtPoint p) => new(p.X, p.Y);

    private static ushort IndexOf(GlyphTypeface face, char sign) =>
        face.CharacterToGlyphMap.TryGetValue(sign, out var index)
            || (sign is >= '\uE000' and <= '\uE009' && face.CharacterToGlyphMap.TryGetValue('0' + (sign - '\uE000'), out index)) ? index : (ushort)0;

    private static Pen PenOf(ArtPaint paint, ArtStroke stroke)
    {
        var cap = stroke.Cap switch { ArtCap.Round => PenLineCap.Round, ArtCap.Square => PenLineCap.Square, _ => PenLineCap.Flat };
        var pen = new Pen(BrushOf(paint), stroke.Width)
        {
            StartLineCap = cap,
            EndLineCap = cap,
            DashCap = cap,
            LineJoin = stroke.Join switch { ArtJoin.Round => PenLineJoin.Round, ArtJoin.Bevel => PenLineJoin.Bevel, _ => PenLineJoin.Miter },
            MiterLimit = 4, // SVG's
        };
        if (stroke.Dashes is { Count: > 0 } dashes)
        {
            // WPF counts dashes in widths of the line. An odd list repeats itself in both.
            pen.DashStyle = new DashStyle(dashes.Select(d => d / stroke.Width), stroke.DashOffset / stroke.Width);
        }

        pen.Freeze();
        return pen;
    }

    private static Geometry GeometryOf(ArtPath path, bool evenOdd)
    {
        var shape = Shapes.GetOrCreateValue(path);
        if (shape.Segments != path.Segments.Count)
        {
            (shape.Segments, shape.NonZero, shape.EvenOdd) = (path.Segments.Count, null, null);
        }

        return evenOdd ? shape.EvenOdd ??= Make(path, FillRule.EvenOdd) : shape.NonZero ??= Make(path, FillRule.Nonzero);
    }

    private static StreamGeometry Make(ArtPath path, FillRule rule)
    {
        var geometry = new StreamGeometry { FillRule = rule };
        using (var context = geometry.Open())
        {
            var segments = path.Segments;
            var start = default(ArtPoint);
            var isOpen = false;
            for (var i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                if (s.Verb == ArtVerb.Move)
                {
                    (start, isOpen) = (s.P3, false);
                    continue;
                }

                if (s.Verb == ArtVerb.Close)
                {
                    isOpen = false; // said when the figure began
                    continue;
                }

                if (!isOpen)
                {
                    context.BeginFigure(PointOf(start), isFilled: true, isClosed: ClosesAfter(segments, i));
                    isOpen = true;
                }

                if (s.Verb == ArtVerb.Line)
                {
                    context.LineTo(PointOf(s.P3), isStroked: true, isSmoothJoin: false);
                }
                else
                {
                    context.BezierTo(PointOf(s.P1), PointOf(s.P2), PointOf(s.P3), isStroked: true, isSmoothJoin: false);
                }
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static bool ClosesAfter(IReadOnlyList<ArtSegment> segments, int from)
    {
        for (var i = from; i < segments.Count && segments[i].Verb != ArtVerb.Move; i++)
        {
            if (segments[i].Verb == ArtVerb.Close)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class Shape
    {
        public int Segments { get; set; } = -1;

        public Geometry? NonZero { get; set; }

        public Geometry? EvenOdd { get; set; }
    }
}
