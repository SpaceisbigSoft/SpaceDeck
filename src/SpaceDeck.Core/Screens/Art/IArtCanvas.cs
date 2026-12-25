namespace SpaceDeck.Core.Screens.Art;

/// <summary>
/// What a cooler display is drawn on: 480 × 480 units with SVG's meaning of everything. Whatever moves, clips or fades returns
/// something to dispose: <c>using (canvas.Rotate(45, 240, 240)) { … }</c>.
/// </summary>
public interface IArtCanvas
{
    void Fill(ArtPath path, ArtPaint paint, bool evenOdd = false);

    void Stroke(ArtPath path, ArtPaint paint, ArtStroke stroke);

    /// <summary>A line of text on its baseline.</summary>
    /// <returns>The width it took.</returns>
    double Text(string text, double x, double y, ArtText style);

    /// <summary>A line of pieces with a look each; they share one anchor, and shrink together to a maximum width.</summary>
    /// <returns>The width it took.</returns>
    double Runs(double x, double y, ArtAnchor anchor, double? maxWidth, params ArtRun[] runs);

    /// <summary>Text along a path, letters upright on its left side; <paramref name="at"/> is the anchor's share of the path's length.</summary>
    double TextOnPath(string text, ArtPath path, ArtText style, double at = 0.5);

    /// <summary>
    /// A soft light around a line, to draw under it: layers of falling opacity, no blur. For a filled shape
    /// <paramref name="width"/> is 0.
    /// </summary>
    /// <param name="width">The line's own.</param>
    /// <param name="reach">How far beyond the line it fades out: about 2.5 × the stdDeviation of an SVG blur.</param>
    /// <param name="strength">Its opacity at the line, 0–1.</param>
    void Glow(ArtPath path, ArtPaint paint, double width, double reach, double strength = 0.5);

    /// <summary>The same around a text; draw the text after it.</summary>
    void GlowText(string text, double x, double y, ArtText style, ArtPaint paint, double reach, double strength = 0.4);

    /// <summary>Everything inside is one picture with this opacity.</summary>
    IDisposable Opacity(double opacity);

    IDisposable Clip(ArtPath path, bool evenOdd = false);

    /// <summary>A mask: inside, everything is as opaque as this paint there (only its opacity counts, not its colour).</summary>
    IDisposable Fade(ArtPaint mask);

    IDisposable Transform(ArtMatrix matrix);
}

/// <summary>Short forms.</summary>
public static class ArtCanvasExtensions
{
    public static IDisposable Translate(this IArtCanvas canvas, double x, double y) => canvas.Transform(ArtMatrix.Translate(x, y));

    /// <summary>Clockwise, about a centre.</summary>
    public static IDisposable Rotate(this IArtCanvas canvas, double degrees, double cx = 0, double cy = 0) => canvas.Transform(ArtMatrix.Rotate(degrees, cx, cy));

    public static IDisposable Scale(this IArtCanvas canvas, double x, double? y = null) => canvas.Transform(ArtMatrix.Scale(x, y ?? x));

    public static IDisposable SkewX(this IArtCanvas canvas, double degrees) => canvas.Transform(ArtMatrix.SkewX(degrees));

    public static void Rect(this IArtCanvas canvas, double x, double y, double width, double height, ArtPaint fill, double radius = 0)
    {
        if (width > 0 && height > 0)
        {
            canvas.Fill(ArtPath.RoundRect(x, y, width, height, radius), fill);
        }
    }

    public static void Circle(this IArtCanvas canvas, double cx, double cy, double radius, ArtPaint fill) => canvas.Fill(ArtPath.Circle(cx, cy, radius), fill);

    public static void Line(this IArtCanvas canvas, double x1, double y1, double x2, double y2, ArtPaint paint, ArtStroke stroke) =>
        canvas.Stroke(ArtPath.Line(x1, y1, x2, y2), paint, stroke);

    /// <summary>Degrees clockwise from three o'clock; nothing when it has no length.</summary>
    public static void Arc(this IArtCanvas canvas, double cx, double cy, double radius, double from, double to, ArtPaint paint, ArtStroke stroke)
    {
        if (Math.Abs(to - from) > 0.01)
        {
            canvas.Stroke(ArtPath.Arc(cx, cy, radius, from, to), paint, stroke);
        }
    }

    /// <summary>The app's triangle with "!" (warning) or octagon with "!" (critical) in a square; nothing for any other state.</summary>
    public static void Mark(this IArtCanvas canvas, PumpDisplayState state, double x, double y, double size, Rgba colour)
    {
        if (state is not (PumpDisplayState.Warning or PumpDisplayState.Critical))
        {
            return;
        }

        var sign = colour.Luminance > 0.2 ? new Rgba(0.08, 0.06, 0.03) : Rgba.White;
        using (canvas.Transform(new(size / 24, 0, 0, size / 24, x, y)))
        {
            if (state == PumpDisplayState.Warning)
            {
                canvas.Fill(Triangle, colour);
                canvas.Stroke(Triangle, colour, ArtStroke.Round(2));
                canvas.Stroke(Exclamation, sign, ArtStroke.Round(2.4));
            }
            else
            {
                canvas.Fill(Octagon, colour);
                canvas.Stroke(CriticalExclamation, sign, ArtStroke.Round(2.4));
            }
        }
    }

    private static readonly ArtPath Triangle = ArtPath.Parse("M12 3 22 21H2Z");
    private static readonly ArtPath Exclamation = ArtPath.Parse("M12 9.5V14.2M12 17.9V18");
    private static readonly ArtPath Octagon = ArtPath.Parse("M7.5 1.5H16.5L22.5 7.5V16.5L16.5 22.5H7.5L1.5 16.5V7.5Z");
    private static readonly ArtPath CriticalExclamation = ArtPath.Parse("M12 6.5V13M12 17.2V17.3"); // in the octagon's middle
}
