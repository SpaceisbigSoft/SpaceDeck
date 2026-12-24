using System.Globalization;
using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Controls;

/// <summary>A text as drawn: from the top of its capitals to its baseline. For the tests of the layouts.</summary>
internal readonly record struct PumpDisplayText(string Text, Rect Box, double Size);

/// <summary>The strokes and texts the ready-made cooler displays are made of. Angles in degrees, clockwise from three o'clock.</summary>
internal sealed class PumpDisplayPen(DrawingContext dc, double pixelsPerDip)
{
    /// <summary>The app's own font, not the skin's: some skins have a very wide one.</summary>
    private static readonly FontFamily Family = new("Segoe UI");

    /// <summary>Every text drawn so far.</summary>
    public List<PumpDisplayText> Texts { get; } = [];

    public static Brush Colour(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public void Box(Brush brush, double x, double y, double width, double height)
    {
        if (width > 0 && height > 0)
        {
            dc.DrawRectangle(brush, null, new Rect(x, y, width, height));
        }
    }

    public void Arc(Point centre, double radius, double from, double to, Brush brush, double thickness)
    {
        if (to - from < 0.05)
        {
            return;
        }

        var arc = new StreamGeometry();
        using (var path = arc.Open())
        {
            path.BeginFigure(At(centre, radius, from), isFilled: false, isClosed: false);
            path.ArcTo(At(centre, radius, to), new Size(radius, radius), 0, to - from > 180, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }

        arc.Freeze();
        dc.DrawGeometry(null, Stroke(brush, thickness), arc);
    }

    /// <summary>A short line across a ring.</summary>
    public void Tick(Point centre, double angle, double inner, double outer, Brush brush, double thickness) =>
        dc.DrawLine(Stroke(brush, thickness), At(centre, inner, angle), At(centre, outer, angle));

    /// <summary>The app's triangle (warning) or octagon (critical); nothing for any other state.</summary>
    public void Mark(PumpDisplayState state, Brush brush, double x, double y, double size)
    {
        var level = state switch { PumpDisplayState.Critical => AlertLevel.Critical, PumpDisplayState.Warning => AlertLevel.Warning, _ => AlertLevel.Normal };
        StateMark.Draw(dc, level, brush, new Point(x, y), size);
    }

    /// <summary>
    /// A line of text on its baseline, smaller when it is wider than <paramref name="room"/>. Digits all take the same width,
    /// so nothing moves when a number changes.
    /// </summary>
    /// <param name="align"><paramref name="x"/> is its left end, middle or right end.</param>
    /// <returns>The width it took.</returns>
    public double Text(string text, double x, double baseline, double size, FontWeight weight, Brush brush, TextAlignment align = TextAlignment.Left,
        double room = double.PositiveInfinity)
    {
        var (glyphs, width) = Glyphs(text, size, weight, brush);
        if (width > room)
        {
            size *= room / width;
            (glyphs, width) = Glyphs(text, size, weight, brush);
        }

        var left = align switch { TextAlignment.Center => x - (width / 2), TextAlignment.Right => x - width, _ => x };
        foreach (var (glyph, offset) in glyphs)
        {
            dc.DrawText(glyph, new Point(left + offset, baseline - glyph.Baseline));
        }

        if (text.Length > 0)
        {
            Texts.Add(new(text, new Rect(left, baseline - (size * 0.72), width, size * 0.72), size));
        }

        return width;
    }

    public double WidthOf(string text, double size, FontWeight weight) => Glyphs(text, size, weight, Brushes.Black).Width;

    /// <summary>A text without digits in one piece, one with digits sign by sign: FormattedText has no setting for equal digits.</summary>
    private (List<(FormattedText Glyph, double Offset)> Glyphs, double Width) Glyphs(string text, double size, FontWeight weight, Brush brush)
    {
        var typeface = new Typeface(Family, FontStyles.Normal, weight, FontStretches.Normal);
        FormattedText Make(string part) => new(part, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush, pixelsPerDip);
        if (!text.Any(char.IsAsciiDigit))
        {
            var whole = Make(text);
            return ([(whole, 0)], whole.WidthIncludingTrailingWhitespace);
        }

        var digit = Enumerable.Range(0, 10).Max(d => Make(d.ToString(CultureInfo.InvariantCulture)).WidthIncludingTrailingWhitespace);
        var glyphs = new List<(FormattedText, double)>();
        var width = 0d;
        foreach (var sign in text)
        {
            var glyph = Make(sign.ToString());
            var own = glyph.WidthIncludingTrailingWhitespace;
            var place = char.IsAsciiDigit(sign) ? digit : own;
            glyphs.Add((glyph, width + ((place - own) / 2)));
            width += place;
        }

        return (glyphs, width);
    }

    private static Point At(Point centre, double radius, double angle) =>
        new(centre.X + (radius * Math.Cos(angle * Math.PI / 180)), centre.Y + (radius * Math.Sin(angle * Math.PI / 180)));

    private static Pen Stroke(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}
