namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>One figure of a number: where its cell starts and how wide it is.</summary>
/// <param name="IsNarrow">Drawn with the narrow shape: a 1 among three figures, a comma or a minus.</param>
internal readonly record struct AstraCell(char Sign, double X, double Width, bool IsNarrow);

/// <summary>What the three Astra displays with figures drawn as shapes have in common.</summary>
internal static class AstraFigures
{
    private static readonly ArtPath Ring = ArtPath.Circle(9, 9, 6.35);
    private static readonly ArtPath Celsius = ArtPath.Parse("M48 10C45.7 5.6 42.6 3.5 38 3.5C29.7 3.5 26.5 9.7 26.5 18C26.5 26.3 29.7 32.5 38 32.5C42.6 32.5 45.7 30.4 48 26");
    private static readonly ArtPath Fahrenheit = ArtPath.Parse("M48 3.5H31.5V32.5M31.5 18.5H45");

    /// <summary>
    /// The cells of a number in a fixed room. One or two figures keep their full width, three share the room, and anything
    /// longer gets smaller as a whole (<paramref name="scale"/>).
    /// </summary>
    /// <param name="cell">A figure's full width.</param>
    /// <param name="gap">Between two full figures.</param>
    /// <param name="closeGap">Between three or more.</param>
    /// <param name="one">The width of the narrow 1.</param>
    public static IReadOnlyList<AstraCell> Lay(string number, double room, double cell, double gap, double closeGap, double one, out double scale)
    {
        scale = 1;
        var cells = new List<AstraCell>(number.Length);
        var x = 0d;
        if (number.Length <= 2 && number.All(char.IsAsciiDigit))
        {
            foreach (var sign in number)
            {
                cells.Add(new(sign, x, cell, IsNarrow: false));
                x += cell + gap;
            }

            return cells;
        }

        bool IsNarrow(char sign) => sign == '1' || !char.IsAsciiDigit(sign);
        double Narrow(char sign) => sign is '.' or ',' or '\'' or ' ' or '\u00A0' or '\u202F' or '\u2019' ? one * 0.62 : one;
        var full = number.Count(c => !IsNarrow(c));
        var rest = room - (closeGap * (number.Length - 1)) - number.Where(IsNarrow).Sum(Narrow);
        var width = full == 0 ? cell : Math.Min(cell, rest / full);
        if (width < cell * 0.6)
        {
            width = cell * 0.7;
        }

        foreach (var sign in number)
        {
            var own = IsNarrow(sign) ? Narrow(sign) : width;
            cells.Add(new(sign, x, own, IsNarrow(sign)));
            x += own + closeGap;
        }

        scale = Math.Min(1, room / (x - closeGap));
        return cells;
    }

    /// <summary>The right end of the last cell.</summary>
    public static double End(IReadOnlyList<AstraCell> cells, double scale) => cells.Count == 0 ? 0 : (cells[^1].X + cells[^1].Width) * scale;

    /// <summary>Figures drawn as filled shapes, from the top left corner on; the narrow 1 is a shape of its own.</summary>
    public static void Fill(IArtCanvas c, IReadOnlyList<AstraCell> cells, double scale, ArtPath[] digits, ArtPath narrowOne, double cell, double height, ArtPaint paint)
    {
        using (c.Transform(new(scale, 0, 0, scale, 0, height * (1 - scale))))
        {
            foreach (var place in cells)
            {
                if (!char.IsAsciiDigit(place.Sign))
                {
                    if (place.Sign is '-' or '\u2212')
                    {
                        c.Rect(place.X, height * 0.42, place.Width, height * 0.17, paint);
                    }
                    else if (place.Width > 0 && place.Sign is ',' or '.')
                    {
                        c.Rect(place.X, height * 0.8, place.Width, height * (place.Sign == ',' ? 0.33 : 0.2), paint);
                    }

                    continue;
                }

                using (c.Transform(new(place.IsNarrow ? 1 : place.Width / cell, 0, 0, 1, place.X, 0)))
                {
                    c.Fill(place.IsNarrow ? narrowOne : digits[place.Sign - '0'], paint, evenOdd: true);
                }
            }
        }
    }

    /// <summary>"°C" or "°F" drawn as in all three displays, 48 × 36 before scaling; any other unit as text.</summary>
    public static void Unit(IArtCanvas c, string unit, double x, double y, double scale, Rgba colour)
    {
        using (c.Transform(new(scale, 0, 0, scale, x, y)))
        {
            if (unit is not ("°C" or "°F"))
            {
                c.Text(unit, 0, 26, new(ArtFont.InterBold, 27, colour) { MaxWidth = 54 });
                return;
            }

            c.Stroke(Ring, colour, 5.3);
            if (unit == "°C")
            {
                c.Stroke(Celsius, colour, new ArtStroke(7, ArtCap.Round));
            }
            else
            {
                c.Stroke(Fahrenheit, colour, ArtStroke.Round(7));
            }
        }
    }

    /// <summary>A message on two lines of about the same length; a number keeps its unit, and no line is left with "limit" alone.</summary>
    public static (string First, string Second) InTwo(string text)
    {
        var best = -1;
        for (var i = 1; i < text.Length - 1; i++)
        {
            if (text[i] is ' ' or '\u00A0' && text[i + 1] != '°' && !text.AsSpan(i + 1).SequenceEqual("limit") && Math.Abs(i - (text.Length / 2d)) < Math.Abs(best - (text.Length / 2d)))
            {
                best = i;
            }
        }

        return best < 0 ? (text, "") : (text[..best], text[(best + 1)..]);
    }

    /// <summary>The colour of a reading past a limit, which slowly gets lighter and darker again; stronger when it is critical.</summary>
    public static Rgba Pulsing(Rgba colour, PumpDisplayState state, ArtMotion motion) => motion.Pulse(state) is > 0 and var pulse
        ? colour.Mix(Rgba.White, pulse * (state == PumpDisplayState.Critical ? 0.38 : 0.24)) : colour;

    /// <summary>0 in a still picture, and 1 after a moment: brings a movement in softly.</summary>
    public static double Presence(ArtMotion motion) => 1 - Math.Exp(-motion.Seconds);

    /// <summary>A value on a line through the given points, level beyond its ends.</summary>
    public static double Along(double x, params (double X, double Y)[] line)
    {
        for (var i = 1; i < line.Length; i++)
        {
            if (x <= line[i].X)
            {
                var (a, b) = (line[i - 1], line[i]);
                return a.Y + ((b.Y - a.Y) * Math.Clamp((x - a.X) / (b.X - a.X), 0, 1));
            }
        }

        return line[^1].Y;
    }
}
