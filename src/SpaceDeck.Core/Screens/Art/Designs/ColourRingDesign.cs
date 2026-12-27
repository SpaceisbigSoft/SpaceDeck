using System.Globalization;
using static SpaceDeck.Core.Screens.Art.Designs.OwnRings;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// An open ring with its warning and critical zones, a strip for trouble whose place stays empty otherwise, and a bar for each
/// other reading. A light runs along the ring and the bars, faster with the load; the ring's tip breathes; stripes stream
/// through the pump's bar as fast as it turns.
/// </summary>
internal sealed class ColourRingDesign : IArtDesign
{
    private const double Left = 16;
    private const double Right = 464;
    private const double Width = Right - Left;

    /// <summary>Between two texts on one line.</summary>
    private const double Gap = 12;

    private const double CentreX = 240;
    private const double CentreY = 177;
    private const double Radius = 147;
    private const double Thickness = 26;

    private const double BarHeight = 14;
    private const double StripeStep = 28;

    /// <summary>In °C. Coolant is seldom above 45: on a bar up to 100, half would be red on a good day.</summary>
    private const double CoolantEnd = 60;

    /// <summary>In °C, from the highest limit to the end of the coolant's bar: less red would hardly be seen.</summary>
    private const double LeastRed = 5;

    private static readonly ArtPath Track = Arc(0, 1);
    private static readonly ArtPath Stripes = MakeStripes();

    public string Id => "colour-ring";

    public string Name => "Color ring";

    public string Group => "SpaceDeck";

    public int Order => 1;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "Ring", "#3B9EFF"),
        new("bars", "Bars", "#1DC7C0"),
        new("numbers", "Numbers", "#FFFFFF"),
        new("track", "Empty bars", "#1E2E47"),
        new("background", "Background", "#0B1220"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var label = p.Readable(p.Follow("#C8D6E8", "numbers"), ground, 4.5);
        var others = m.Readings.Others;
        var isAlone = others.Count == 0;
        if (isAlone)
        {
            // Nothing else to show: a larger ring in the middle, the ends of its scale under it.
            using (c.Transform(new(1.35, 0, 0, 1.35, CentreX * (1 - 1.35), 275 - (CentreY * 1.35))))
            {
                DrawRing(c, m, p, isAlone);
            }
        }
        else
        {
            DrawRing(c, m, p, isAlone);
        }

        Write(c, m.Main.Name, Left, 46, 30, ArtFont.InterSemiBold, label);
        var strip = isAlone ? 400 : 230;
        if (m.Alert is { } alert)
        {
            var colour = ArtPalette.ForState(alert.State, label, ground);
            c.Mark(alert.State, 416, 16, 48, colour);
            DrawStrip(c, p, strip, alert.Text, ground.Mix(colour, 0.16 + (0.14 * m.Motion.Pulse(alert.State))), colour);
        }
        else if (m.Notice.Length > 0)
        {
            DrawStrip(c, p, strip, m.Notice, p.Follow("#182336", "background"), p.Follow("#9BB0CA", "numbers"));
        }

        if (isAlone)
        {
            return;
        }

        c.Rect(Left, 274, Width, 3, p.Follow("#283954", "track"));
        for (var i = 0; i < others.Count; i++)
        {
            DrawRow(c, m, p, WithCoolantEnd(others[i]), 309 + (65 * i) + (32.5 * (3 - others.Count))); // fewer rows stand in the middle
        }
    }

    private static double Angle(double share) => 165 + (210 * share);

    private static ArtPath Arc(double from, double to, double radius = Radius) => ArtPath.Arc(CentreX, CentreY, radius, Angle(from), Angle(to));

    private static void DrawRing(IArtCanvas c, ArtModel m, ArtPalette p, bool isAlone)
    {
        var (main, ground) = (WithCoolantEnd(m.Main), p["background"]);
        var muted = p.Readable(p.Follow("#9BB0CA", "numbers"), ground, 4.5);
        var isFilled = main.HasValue && main.Fraction > 0.001;
        var fill = FillOf(main, p["cpu"], ground, m.Motion);
        var filled = Arc(0, main.Fraction);
        var (breath, pulse) = (m.Motion.Wave(5), m.Motion.Pulse(main.State));
        if (isFilled && main.Fraction > 0.06)
        {
            // Under the track and a little shorter, as its ends are round: it never looks like more than the reading.
            c.Glow(Arc(0.025, main.Fraction - 0.025), fill, Thickness, 20, Math.Min(0.8, (0.3 * breath) + (0.4 * pulse)));
        }

        c.Stroke(Track, p["track"], Thickness);
        foreach (var (from, to, colour) in Zones(main, ground))
        {
            if (to > from)
            {
                c.Stroke(Arc(from, to), ground.Mix(colour, 0.4), Thickness);
                c.Stroke(Arc(from, to, 157), colour, 6);
            }

            DrawTick(c, from, 134, 160.5, ground);
        }

        if (isFilled)
        {
            c.Stroke(filled, fill, Thickness);

            var run = FlowOf(m.Motion, main) % 1;
            c.Stroke(filled, Light(On(main.Fraction * run), 74, 0.6 * Math.Sin(Math.PI * run)), Thickness);
            c.Stroke(filled, Light(On(main.Fraction), 44, 0.5 * breath), Thickness);
        }

        foreach (var (from, _, _) in Zones(main, ground))
        {
            DrawTick(c, from, 153, 161, ground); // a passed limit stays readable
        }

        Write(c, main.Number, CentreX, 184, 122, ArtFont.InterBold, p["numbers"], ArtAnchor.Middle, 206);
        Write(c, main.Unit, CentreX, 218, 28, ArtFont.InterSemiBold, muted, ArtAnchor.Middle);
        if (isAlone)
        {
            Write(c, main.MinimumText, 98, 248, 20, ArtFont.InterSemiBold, muted, ArtAnchor.Middle);
            Write(c, main.MaximumText, 382, 248, 20, ArtFont.InterSemiBold, muted, ArtAnchor.Middle);
        }
        else
        {
            Write(c, main.MinimumText, 74, 217, 26, ArtFont.InterSemiBold, muted, ArtAnchor.End, 58);
            Write(c, main.MaximumText, 406, 217, 26, ArtFont.InterSemiBold, muted, room: 58);
        }
    }

    private static ArtPoint On(double share) => ArtPath.On(CentreX, CentreY, Radius, Angle(share));

    private static void DrawTick(IArtCanvas c, double share, double inner, double outer, Rgba colour)
    {
        var (a, b) = (ArtPath.On(CentreX, CentreY, inner, Angle(share)), ArtPath.On(CentreX, CentreY, outer, Angle(share)));
        c.Line(a.X, a.Y, b.X, b.Y, colour, 3);
    }

    private static void DrawStrip(IArtCanvas c, ArtPalette p, double top, string text, Rgba fill, Rgba edge)
    {
        c.Rect(Left, top, Width, 38, fill);
        c.Rect(Left, top, 6, 38, edge);
        Write(c, text, CentreX, top + 28, 26, ArtFont.InterSemiBold, p.Readable(p["numbers"], fill, 4.5), ArtAnchor.Middle, 424);
    }

    /// <summary>
    /// The coolant on a bar, or as the ring, up to 60 °C, or to the next ten that leaves room above a higher limit. Any other reading, and a
    /// scale that doesn't go from 0 to 100 °C, stays as it is.
    /// </summary>
    private static PumpDisplayValue WithCoolantEnd(PumpDisplayValue row)
    {
        var scale = new TemperatureScale(row);
        if (row.Part != PumpDisplayPart.Coolant || !row.HasScale || Math.Abs(scale.Celsius(0)) > 0.01 || Math.Abs(scale.Celsius(1) - 100) > 0.01)
        {
            return row;
        }

        var highest = Math.Round(100 * Math.Max(row.Warning ?? 0, row.Critical ?? 0), 3); // rounded, or 55 + 5 may be a hair above 60
        var end = Math.Clamp(Math.Ceiling((highest + LeastRed) / 10) * 10, CoolantEnd, 100);
        double? Moved(double? share) => share * 100 / end;
        return row with
        {
            Fraction = Math.Min(1, row.Fraction * 100 / end),
            Peak = row.Peak is { } peak ? Math.Min(1, peak * 100 / end) : null,
            Warning = Moved(row.Warning),
            Critical = Moved(row.Critical),
            MaximumText = (scale.IsFahrenheit ? (end * 9 / 5) + 32 : end).ToString("0", CultureInfo.CurrentCulture),
        };
    }

    /// <param name="baseline">Of its texts; the bar is 11 below.</param>
    private static void DrawRow(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue row, double baseline)
    {
        var ground = p["background"];
        var name = Write(c, row.Name.ToUpperInvariant(), Left, baseline, 28, ArtFont.InterSemiBold, p.Readable(p.Follow("#C8D6E8", "numbers"), ground, 4.5));
        c.Mark(row.State, Left + name + 8, baseline - 22, 24, ArtPalette.ForState(row.State, p["bars"], ground));

        // The value stands left of its "/ 3,620 RPM", however wide that is.
        var unit = row.HasScale ? $"/ {row.MaximumText} {row.Unit}" : row.Unit;
        var valueRight = Right - Gap - Write(c, unit, Right, baseline, 26, ArtFont.InterSemiBold, p.Readable(p.Follow("#9BB0CA", "numbers"), ground, 4.5), ArtAnchor.End);
        Write(c, row.Number, valueRight, baseline, 40, ArtFont.InterBold, p["numbers"], ArtAnchor.End, valueRight - (Left + name + 32 + Gap));
        if (!row.HasScale)
        {
            return;
        }

        var top = baseline + 11;
        c.Rect(Left, top, Width, BarHeight, p["track"]);
        foreach (var (from, to, colour) in Zones(row, ground))
        {
            c.Rect(Left + (Width * from), top, Width * (to - from), BarHeight, ground.Mix(colour, 0.4));
            c.Rect(Left + (Width * from), top, Width * (to - from), 5, colour);
            c.Rect(Left + (Width * from) - 1.5, top, 3, BarHeight, ground);
        }

        DrawFill(c, m.Motion, row, FillOf(row, p["bars"], ground, m.Motion), top);
        foreach (var (from, _, _) in Zones(row, ground))
        {
            c.Rect(Left + (Width * from) - 1.5, top, 3, 5, ground);
        }
    }

    private static void DrawFill(IArtCanvas c, ArtMotion motion, PumpDisplayValue row, Rgba fill, double top)
    {
        var length = Width * row.Fraction;
        if (!row.HasValue || length < 0.5)
        {
            return;
        }

        var bar = ArtPath.Rect(Left, top, length, BarHeight);
        c.Glow(bar, fill, 0, 12, 0.45 * motion.Pulse(row.State));
        c.Fill(bar, fill);
        var flow = FlowOf(motion, row);
        if (row.Part == PumpDisplayPart.Pump)
        {
            using (c.Clip(bar))
            using (c.Translate(Left + (flow * 7 % 1 * StripeStep), top))
            {
                c.Fill(Stripes, Rgba.White.Alpha(0.24 * Arrived(motion)));
            }

            return;
        }

        var run = flow % 1;
        c.Fill(bar, Light(new(Left + (length * run), top + (BarHeight / 2)), 64, 0.6 * Math.Sin(Math.PI * run)));
    }

    /// <summary>From the warning limit to the critical one, and from there to the end; either may be missing.</summary>
    private static IEnumerable<(double From, double To, Rgba Colour)> Zones(PumpDisplayValue value, Rgba ground)
    {
        if (value.Warning is { } warning)
        {
            yield return (warning, value.Critical ?? 1, ArtPalette.Warning(ground));
        }

        if (value.Critical is { } critical)
        {
            yield return (critical, 1, ArtPalette.Critical(ground));
        }
    }

    /// <summary>Leaning stripes over a whole bar and one step to its left.</summary>
    private static ArtPath MakeStripes()
    {
        var path = new ArtPath();
        for (var x = -2 * StripeStep; x < Width; x += StripeStep)
        {
            path.Append(ArtPath.Polygon(new(x, BarHeight), new(x + 8, 0), new(x + 18, 0), new(x + 10, BarHeight)));
        }

        return path;
    }
}
