namespace SpaceDeck.Core.Screens.Art;

/// <summary>A text as drawn: the box from the top of its capitals to its baseline, on the drawing.</summary>
public readonly record struct ArtDrawnText(string Text, ArtBox Box, double Size);

/// <summary>
/// Everything about a canvas that isn't its backend: laying out texts, glows, gradients in a box. A backend draws only paths and
/// signs with paints in user space, so all backends agree.
/// </summary>
public abstract class ArtCanvas : IArtCanvas
{
    private readonly Stack<ArtMatrix> _matrices = new([ArtMatrix.Identity]);

    /// <summary>Every text drawn so far, for the tests of the layouts.</summary>
    public IReadOnlyList<ArtDrawnText> Texts => _texts;

    private readonly List<ArtDrawnText> _texts = [];

    public void Fill(ArtPath path, ArtPaint paint, bool evenOdd = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(paint);
        if (path.Segments.Count > 0)
        {
            FillPath(path, paint.For(path.Bounds), evenOdd);
        }
    }

    public void Stroke(ArtPath path, ArtPaint paint, ArtStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(paint);
        ArgumentNullException.ThrowIfNull(stroke);
        if (path.Segments.Count > 0 && stroke.Width > 0)
        {
            StrokePath(path, paint.For(path.Bounds), stroke);
        }
    }

    public double Text(string text, double x, double y, ArtText style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return DrawText(text, x, y, style, isNoted: true);
    }

    public double Runs(double x, double y, ArtAnchor anchor, double? maxWidth, params ArtRun[] runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var width = runs.Sum(r => r.Dx + ArtFonts.Measure(r.Text, r.Style));
        var shrink = maxWidth is { } room && width > room && width > 0 ? room / width : 1;
        width *= shrink;
        var at = Start(x, width, anchor);
        foreach (var run in runs)
        {
            at += run.Dx * shrink;
            y += run.Dy * shrink;
            var style = run.Style with { Anchor = ArtAnchor.Start, Size = run.Style.Size * shrink, Spacing = run.Style.Spacing * shrink, MaxWidth = run.Style.MaxWidth * shrink };
            at += Text(run.Text, at, y, style);
        }

        return width;
    }

    public double TextOnPath(string text, ArtPath path, ArtText style, double at = 0.5)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(style);
        var (glyphs, width, size) = ArtFonts.Lay(text, style);
        var start = Start(path.Length * at, width, style.Anchor);
        for (var i = 0; i < glyphs.Count; i++)
        {
            var advance = (i + 1 < glyphs.Count ? glyphs[i + 1].X : width) - glyphs[i].X;
            var (point, angle) = path.At(start + glyphs[i].X + (advance / 2));
            using (Transform(ArtMatrix.Translate(point.X, point.Y).Around(ArtMatrix.Rotate(angle))))
            {
                Note(text, new(-advance / 2, -ArtFonts.CapHeight(style.Font, size), advance, ArtFonts.CapHeight(style.Font, size)), size);
                Glyphs(style.Font, size, [new(glyphs[i].Sign, -advance / 2)], 0, style.Fill.For(new(-advance / 2, -size, advance, size)), null, 0);
            }
        }

        return width;
    }

    public void Glow(ArtPath path, ArtPaint paint, double width, double reach, double strength = 0.5)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(paint);
        if (path.Segments.Count == 0 || reach <= 0 || strength <= 0)
        {
            return;
        }

        var placed = paint.For(path.Bounds);
        foreach (var (far, opacity) in Layers(reach, strength))
        {
            StrokePath(path, placed.Fainter(opacity), ArtStroke.Round(width + (2 * far)));
        }

        if (width <= 0)
        {
            FillPath(path, placed.Fainter(strength), evenOdd: false);
        }
    }

    public void GlowText(string text, double x, double y, ArtText style, ArtPaint paint, double reach, double strength = 0.4)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(paint);
        foreach (var (far, opacity) in Layers(reach, strength))
        {
            DrawText(text, x, y, style with { Fill = default(Rgba) with { A = 0 }, Stroke = paint.Fainter(opacity), StrokeWidth = 2 * far }, isNoted: false);
        }
    }

    public IDisposable Opacity(double opacity)
    {
        PushOpacity(Math.Clamp(opacity, 0, 1));
        return new Scope(this, _matrices.Peek());
    }

    public IDisposable Clip(ArtPath path, bool evenOdd = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        PushClip(path, evenOdd);
        return new Scope(this, _matrices.Peek());
    }

    public IDisposable Fade(ArtPaint mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        PushFade(mask.For(new(0, 0, PumpDisplayModel.Units, PumpDisplayModel.Units)));
        return new Scope(this, _matrices.Peek());
    }

    public IDisposable Transform(ArtMatrix matrix)
    {
        PushTransform(matrix);
        return new Scope(this, _matrices.Peek().Around(matrix));
    }

    /// <summary>No paint here is relative to a box any more.</summary>
    protected abstract void FillPath(ArtPath path, ArtPaint paint, bool evenOdd);

    protected abstract void StrokePath(ArtPath path, ArtPaint paint, ArtStroke stroke);

    /// <summary>Signs on one baseline; first the stroke (with round joins), then the fill.</summary>
    protected abstract void Glyphs(ArtFont font, double size, IReadOnlyList<ArtGlyph> glyphs, double y, ArtPaint fill, ArtPaint? stroke, double strokeWidth);

    protected abstract void PushOpacity(double opacity);

    protected abstract void PushClip(ArtPath path, bool evenOdd);

    protected abstract void PushFade(ArtPaint mask);

    protected abstract void PushTransform(ArtMatrix matrix);

    /// <summary>Ends the last thing pushed.</summary>
    protected abstract void Pop();

    private double DrawText(string text, double x, double y, ArtText style, bool isNoted)
    {
        var (glyphs, width, size) = ArtFonts.Lay(text, style);
        var left = Start(x, width, style.Anchor);
        if (isNoted && text.AsSpan().Trim().Length > 0)
        {
            var cap = ArtFonts.CapHeight(style.Font, size);
            Note(text, new(left, y - cap, width - (style.Spacing * size / style.Size), cap), size);
        }

        for (var i = 0; i < glyphs.Count; i++)
        {
            glyphs[i] = glyphs[i] with { X = glyphs[i].X + left };
        }

        glyphs.RemoveAll(g => g.Sign == ' ');
        if (glyphs.Count > 0)
        {
            var box = new ArtBox(left, y - ArtFonts.Ascent(style.Font, size), width, ArtFonts.Ascent(style.Font, size) + ArtFonts.Descent(style.Font, size));
            Glyphs(style.Font, size, glyphs, y, style.Fill.For(box), style.Stroke?.For(box), style.StrokeWidth);
        }

        return width;
    }

    private static double Start(double x, double width, ArtAnchor anchor) =>
        anchor switch { ArtAnchor.Middle => x - (width / 2), ArtAnchor.End => x - width, _ => x };

    /// <summary>From the outermost layer inwards: together they fall off like a blurred line.</summary>
    private static IEnumerable<(double Far, double Opacity)> Layers(double reach, double strength)
    {
        var layers = (int)Math.Clamp(Math.Ceiling(reach / 2.4), 4, 14); // no rings to be seen, and no more than that
        var sum = 0d;
        for (var i = 0; i < layers; i++)
        {
            var share = (layers - i) / (double)layers; // of the reach
            var middle = share - (0.5 / layers);
            var wanted = Math.Clamp(strength, 0, 0.98) * (1 - middle) * (1 - middle);
            yield return (reach * share, 1 - ((1 - wanted) / (1 - sum)));
            sum = wanted;
        }
    }

    private void Note(string text, ArtBox box, double size)
    {
        var m = _matrices.Peek();
        ArtPoint[] corners = [m.At(box.X, box.Y), m.At(box.Right, box.Y), m.At(box.X, box.Bottom), m.At(box.Right, box.Bottom)];
        var (left, top) = (corners.Min(c => c.X), corners.Min(c => c.Y));
        _texts.Add(new(text, new(left, top, corners.Max(c => c.X) - left, corners.Max(c => c.Y) - top), size));
    }

    private sealed class Scope : IDisposable
    {
        private ArtCanvas? _canvas;

        public Scope(ArtCanvas canvas, ArtMatrix matrix)
        {
            _canvas = canvas;
            canvas._matrices.Push(matrix);
        }

        public void Dispose()
        {
            if (_canvas is { } canvas)
            {
                _canvas = null;
                canvas._matrices.Pop();
                canvas.Pop();
            }
        }
    }
}
