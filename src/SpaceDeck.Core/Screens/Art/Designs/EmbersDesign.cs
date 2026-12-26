namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A ring of fire: the last minutes of two temperatures as rays, one half each, the oldest at the bottom and now at the top
/// (35 to 85 °C). The arc inside each half is the load;
/// with it the flames flicker and glow upwards faster.
/// </summary>
internal sealed class EmbersDesign : IArtDesign
{
    private const double Cx = 240;
    private const double Cy = 250;
    private const int Rays = 62;

    public string Id => "opus-embers";

    public string Name => "Opus Embers";

    public string Group => "Opus";

    public int Order => 2;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("flame", "Flames", "#FF9628"),
        new("ember", "Embers", "#D63E12"),
        new("tip", "Sparks", "#FFECBE"),
        new("numbers", "Numbers", "#FFF3DC"),
        new("background", "Background", "#120604"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(240, 250, 346,
        new(0.3, p.Follow("#2A0D06", "background")), new(0.7, p["background"]), new(1, p.Follow("#070303", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var first = DuoReadings.First(m);
        var second = DuoReadings.Second(m);

        // A half without a past of its own mirrors the other one, so the ring stays whole.
        Fire(c, m, first, first, -1, p);
        Fire(c, m, second ?? first, second is { History.Count: > 0 } ? second : first, 1, p);

        var disc = ArtPaint.Radial(Cx, Cy - 133, 266, new(0, p.Follow("#3A160A", "background")),
            new(0.55, p.Follow("#140705", "background")), new(1, p.Follow("#0B0403", "background")));
        c.Circle(Cx, Cy, 133, disc);
        Load(c, first.Load, -1, p);
        Load(c, second is null ? first.Load : second.Load, 1, p);

        var ground = p.Follow("#140705", "background");
        var labels = p.Readable(p.Follow("#FFCE8F", "flame"), ground, 4.5);
        var numbers = p.Readable(p["numbers"], ground, 4.5);
        if (second is null)
        {
            Side(c, m, first, 240, 0, numbers, labels, ground, size: 116, width: 200, down: 16);
        }
        else
        {
            Side(c, m, first, 181, 1, numbers, labels, ground);
            Side(c, m, second, 299, -1, numbers, labels, ground);
            c.Line(240, 208, 240, 256, p.Follow("#A4552C", "ember"), ArtStroke.Round(2));
        }

        if (m.Notice.Length > 0)
        {
            TwoLines(c, m.Notice, labels);
        }
        else if (m.Alert is { } alert)
        {
            var colour = ArtPalette.ForState(alert.State, labels, ground);
            TwoLines(c, alert.Text, colour);
            if (DuoReadings.IsAlertElsewhere(m))
            {
                c.Mark(alert.State, 228, 164, 24, colour);
            }
        }
        else
        {
            c.Text(m.FullTime, 240, 342, new(ArtFont.InterMedium, 26, labels) { Anchor = ArtAnchor.Middle, MaxWidth = 130 });
        }
    }

    /// <param name="inner">Where the screen's middle lies from here: 1 = to the right, -1 = to the left, 0 = the reading stands alone.</param>
    private static void Side(IArtCanvas c, ArtModel m, DuoSide side, double x, int inner, Rgba numbers, Rgba labels, Rgba ground, double size = 82, double width = 98, double down = 0)
    {
        var value = side.Value;
        var own = m.Motion.Beat(value.State, ArtPalette.ForState(value.State, numbers, ground), ground);

        // A little smaller, lower and further in than the load: up here the ring comes close.
        x += 3 * inner;
        var label = new ArtText(ArtFont.InterSemiBold, 24, value.IsTrouble ? own : labels) { Anchor = ArtAnchor.Middle, Spacing = 1, MaxWidth = value.IsTrouble ? 78 : width };
        var half = ArtFonts.Measure(value.Name, label) / 2;
        c.Text(value.Name, x, 186 - down, label);
        c.Mark(value.State, inner < 0 ? x - half - 29 : x + half + 5, 165 - down, 24, own);

        x -= 3 * inner;

        // Three digits are smaller, about the same middle.
        var number = new ArtText(ArtFont.InterMedium, size, own) { Anchor = ArtAnchor.Middle, Spacing = -size / 20, MaxWidth = width, EqualDigits = true };
        var less = ArtFonts.CapHeight(number.Font, size) - ArtFonts.CapHeight(number.Font, ArtFonts.SizeOf(value.Number, number));
        c.Text(value.Number, x + (number.Spacing / 2), 262 + down - (less / 2), number);
        if (side.Load is { HasValue: true } load)
        {
            c.Text(load.Text, x, 300 + down, new(ArtFont.InterMedium, 26, labels) { Anchor = ArtAnchor.Middle, EqualDigits = true });
        }
    }

    /// <summary>A sentence in the round of the disc: broken near its middle, rather after it, and never between a number and its unit.</summary>
    private static void TwoLines(IArtCanvas c, string text, Rgba colour)
    {
        var middle = text.Length / 2.0;
        var cut = Enumerable.Range(1, Math.Max(0, text.Length - 2))
            .Where(i => text[i] == ' ' && !char.IsDigit(text[i - 1]))
            .OrderBy(i => i < middle ? middle - i + 4 : i - middle)
            .DefaultIfEmpty(-1).First();
        var style = new ArtText(ArtFont.InterSemiBold, 20, colour) { Anchor = ArtAnchor.Middle, MaxWidth = 160 };
        if (cut < 0)
        {
            c.Text(text, 240, 340, style);
            return;
        }

        c.Text(text[..cut], 240, 329, style);
        c.Text(text[(cut + 1)..], 240, 352, style with { MaxWidth = 122 });
    }

    /// <summary>The share of one half's arc, from the bottom upwards.</summary>
    private static void Load(IArtCanvas c, ArtReading? load, int side, ArtPalette p)
    {
        if (load is null)
        {
            return;
        }

        var from = 90 - (side * 5);
        c.Arc(Cx, Cy, 126, from, from - (side * 170), p.Follow("#5A2412", "ember"), ArtStroke.Round(8));
        if (load.Share is > 0.004 and var share)
        {
            c.Arc(Cx, Cy, 126, from, from - (side * 170 * Math.Min(1, share)), p.Follow("#FFB04A", "flame"), ArtStroke.Round(8));
        }
    }

    private static void Fire(IArtCanvas c, ArtModel m, DuoSide own, DuoSide source, int side, ArtPalette p)
    {
        var state = own.Value.State;
        var isStill = m.Notice.Length > 0;
        var isHot = state == PumpDisplayState.Critical && !isStill;
        var red = ArtPalette.Critical(p["background"]);
        Rgba ash = p.Follow("#5C180E", "ember"), ember = p["ember"], flame = p["flame"], tip = p["tip"];
        if (isHot)
        {
            (ash, ember, flame, tip) = (red.Darker(0.32), red.Darker(0.12), red, red.Lighter(0.2));
        }

        Rgba Heat(double v) => v switch
        {
            <= 0.4 => ash.Mix(ember, v / 0.4),
            <= 0.75 => ember.Mix(flame, (v - 0.4) / 0.35),
            _ => flame.Mix(tip, (v - 0.75) / 0.25),
        };

        var past = m.Trace(source.History, Rays);
        var rays = new (ArtPath Path, Rgba Colour)[Rays / 2];
        var all = new ArtPath();
        for (var k = 0; k < Rays; k++)
        {
            var t = k / (Rays - 1.0);
            var v = past.Count > 0 && !isStill ? DuoReadings.On(past[k].Share, 0.35, 0.85) : 0;

            // Uneven like flames, the same every time; even at both ends, where the halves meet.
            var flicker = k is 0 or Rays - 1 ? 0.92 : 0.8 + (0.13 * Math.Cos(k * 2.4)) + (0.12 * Math.Cos((k * 4.1) + 1));

            // Moving, each flame licks up and down in its own time, by a tenth of the ray.
            var beat = (source.Flow * 9) + (m.Motion.Seconds * 0.8);
            flicker += 0.1 * (Math.Sin((k * 1.9) + beat) - Math.Sin(k * 1.9));
            var length = 16 + (82 * Math.Pow(v, 1.2) * flicker);
            var degrees = 90 - (side * (5.5 + (169 * t)));
            var (a, b) = (ArtPath.On(Cx, Cy, 140, degrees), ArtPath.On(Cx, Cy, 140 + length, degrees));
            var path = ArtPath.Line(a.X, a.Y, b.X, b.Y);
            all.Append(path);


            // Neighbours are nearly the same colour: two rays make one path.
            if (k % 2 == 0)
            {
                var glow = isStill ? 0 : 0.2 * DuoReadings.Passing(source.Flow, t, 0.35);
                rays[k / 2] = (path, isStill ? ash : Heat(Math.Clamp(0.3 + (0.34 * t) + (0.5 * v * t * t) + glow, 0, 1)));
            }
            else
            {
                rays[k / 2].Path.Append(path);
            }
        }

        if (!isStill)
        {
            c.Glow(all, ArtPaint.Linear(0, Cy + 200, 0, Cy - 200, new(0, Heat(0.3)), new(0.5, Heat(0.5)), new(1, Heat(0.85))), 4.4, 13, isHot ? 0.6 - (0.4 * m.Motion.Pulse(state)) : 0.42);
        }

        foreach (var (path, colour) in rays)
        {
            c.Stroke(path, colour, ArtStroke.Round(4.4));
        }
    }
}
