using System.Collections.Concurrent;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>The main temperature as a sports poster of the seventies: every digit is one band of four ribbons on cream. A soft shine runs along them, more often with more load.</summary>
internal sealed class OpusSeventiesDesign : IArtDesign
{
    // The middles of the top and the bottom band; what stands on them is the same height for every digit.
    private const double Top = 66;
    private const double Bottom = 304;

    /// <summary>How much of a ribbon's place it fills.</summary>
    private const double Ribbon = 0.78;

    public string Id => "opus-seventies";

    public string Name => "Opus Seventies";

    public string Group => "Opus";

    public int Order => 11;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("ink", "Dark ribbon and text", "#7A1230"),
        new("red", "Red ribbon", "#E03A26"),
        new("amber", "Amber ribbon", "#F79A1C"),
        new("pink", "Pink ribbon", "#F58EA6"),
        new("background", "Background", "#F7EAD3"),
    ];

    public ArtPaint Background(ArtPalette palette) => palette["background"];

    public void Draw(IArtCanvas canvas, ArtModel model, ArtPalette palette)
    {
        var (c, m, p) = (canvas, model, palette);
        var paper = p["background"];
        var ink = p.Readable(p["ink"], paper, 4.5);
        var main = m.Main;

        Rgba[] ribbons = [p["ink"], p["red"], p["amber"], p["pink"]];
        if (main.IsTrouble)
        {
            var state = ArtPalette.ForState(main.State, ink, Rgba.Black);
            ribbons = main.State == PumpDisplayState.Critical
                ? [state.Darker(0.28), state.Darker(0.14), state, state.Lighter(0.1)]
                : [state.Darker(0.34), state.Darker(0.17), state, state.Lighter(0.07)];
        }

        if (!main.HasValue)
        {
            ribbons = [.. ribbons.Select(r => r.Mix(paper, 0.55))];
            Ribbons(c, Dashes, 20, ribbons, paper, 0);
        }
        else if (main.Number.Length <= 3 && main.Number.All(char.IsAsciiDigit))
        {
            if (main.IsTrouble)
            {
                var pulse = m.Motion.Pulse(main.State) * (main.State == PumpDisplayState.Critical ? 0.12 : 0.06);
                ribbons = [.. ribbons.Select(r => pulse > 0 ? r.Darker(pulse) : r)];
            }

            var shine = (0.05 * m.Motion.Seconds) + (0.5 * (main.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow));
            Ribbons(c, ShapesOf(main.Number), PitchOf(main.Number), ribbons, paper, shine - Math.Floor(shine));
        }
        else
        {
            // A pump's "2,910" or a frosty "-4".
            c.Text(main.Number, 240, 250, new ArtText(ArtFont.InterBlack, 190, ribbons[0]) { Spacing = -8, MaxWidth = 424 }.Middle);
        }

        var bold = new ArtText(ArtFont.InterBold, 32, ink);
        var label = main.Unit == "RPM" ? "Pump RPM" : main.Name;
        var labelEnd = 28 + c.Text(label, 28, 388, bold);
        if (m.Notice.Length > 0)
        {
            c.Text(m.Notice, 452, 388, (bold with { Size = 24, MaxWidth = 452 - labelEnd - 16 }).End);
        }
        else if (m.Alert is { } alert)
        {
            var colour = ArtPalette.ForState(alert.State, ink, paper).Darker(alert.State == PumpDisplayState.Warning ? 0.14 : 0.06);
            var width = c.Text(alert.Text, 452, 388, (bold with { Size = 24, Fill = colour, MaxWidth = 452 - labelEnd - 56 }).End);
            c.Mark(alert.State, 452 - width - 37, 363, 29, colour);
        }
        else if ((main.Part == PumpDisplayPart.Gpu ? m.GpuLoad : main.Part == PumpDisplayPart.Cpu ? m.CpuLoad : null) is { } load)
        {
            c.Text(load.Text, labelEnd + 16, 388, bold with { MaxWidth = 100 });
        }

        // The time beside what stands left of it; "PM" only where there is room.
        void Clock(double end)
        {
            var isFull = m.AmPm.Length > 0 && ArtFonts.Measure(m.FullTime, bold) <= 452 - end - 14;
            c.Text(isFull ? m.FullTime : m.Time, 452, 452, (isFull ? bold : bold with { MaxWidth = 100 }).End);
        }

        var second = m.Readings.Others.FirstOrDefault(o => o.Part == PumpDisplayPart.Gpu) ?? m.Readings.Others.FirstOrDefault(o => o.Part == PumpDisplayPart.Coolant);
        if (second is null)
        {
            Clock(28 + c.Text(m.Date, 28, 452, bold with { MaxWidth = 300 }));
            return;
        }

        var at = 28 + c.Text(second.Name, 28, 452, bold) + 16;
        var number = second.Number + (second.HasValue ? "°" : "");
        var style = new ArtText(ArtFont.InterExtraBold, 64, second.HasValue ? p.Readable(p["red"], paper) : ink.Mix(paper, 0.4)) { Spacing = -2, MaxWidth = 336 - at };
        if (second.IsTrouble)
        {
            // Past a limit it stands on a patch of its own, as red is this poster's everyday colour.
            var pulse = m.Motion.Pulse(second.State) * (second.State == PumpDisplayState.Critical ? 1 : 0.5);
            var patch = ArtPalette.ForState(second.State, ink, Rgba.Black);
            patch = pulse > 0 ? patch.Darker(0.1 * pulse) : patch;
            var sign = second.State == PumpDisplayState.Critical ? Rgba.White : ArtPalette.InkOn(patch);
            style = style with { Fill = sign, Size = 56, MaxWidth = 126 };
            var width = ArtFonts.Measure(number, style) + 58;
            Clock(at - 1 + width);
            c.Rect(at - 4 - (3 * pulse), 400 - (2 * pulse), width + (6 * pulse), 61 + (4 * pulse), patch, 12);
            at += 7 + c.Text(number, at + 7, 451, style);
            c.Mark(second.State, at + 5, 415, 32, sign);
            return;
        }

        Clock(at + c.Text(number, at, 452, style));
    }

    /// <summary>One band: its middle line. Closed = it has no ends; clipped = its slanted ends are cut level.</summary>
    private sealed record Band(IReadOnlyList<ArtPoint> Middle, bool IsClosed = false, bool IsClipped = false);

    /// <summary>A line to stroke: a ribbon (0 is the outer one), or, with none, the paper around a band that lies over another.</summary>
    private sealed record Shape(ArtPath Path, int? Colour, bool IsClipped);

    /// <summary>The numbers drawn so far; there are about 200 temperatures at most.</summary>
    private static readonly ConcurrentDictionary<string, IReadOnlyList<Shape>> Numbers = new();

    private static readonly IReadOnlyList<Shape> Dashes = Shapes([new([new(-20, 185), new(222, 185)]), new([new(258, 185), new(500, 185)])], 20);

    private static double PitchOf(string number) => number.Length > 2 ? 14 : 20;

    private static IReadOnlyList<Shape> ShapesOf(string number) => Numbers.GetOrAdd(number, Lay);

    private static List<Shape> Lay(string number)
    {
        var shapes = new List<Shape>();
        double pitch = PitchOf(number), gap = number.Length > 2 ? 11 : 24;
        var widths = number.Select(d => (number.Length switch { 3 => 134, _ => 200 }) * d switch { '1' => 0.62, '7' => 0.97, '2' => 1.04, '4' => 1.08, _ => 1 }).ToArray();
        var total = widths.Sum() + (gap * (number.Length - 1));
        var x = (480 - total) / 2;
        if (number.Length == 2 && number[0] == '7')
        {
            // The 7 comes in from the left edge, and a 2 or 4 after it runs out at the right one.
            x = number[1] is '2' or '4' ? 456 - total : 22;
        }

        for (var i = 0; i < number.Length; i++)
        {
            shapes.AddRange(Shapes(Digit(number[i], x, widths[i], pitch, i == 0, i == number.Length - 1), pitch));
            x += widths[i] + gap;
        }

        return shapes;
    }

    private static List<Shape> Shapes(IReadOnlyList<Band> bands, double pitch)
    {
        var shapes = new List<Shape>();
        for (var i = 0; i < bands.Count; i++)
        {
            var band = bands[i];
            if (i > 0)
            {
                shapes.Add(new(ArtPath.Polyline(band.Middle, band.IsClosed), null, band.IsClipped));
            }

            for (var k = 0; k < 4; k++)
            {
                shapes.Add(new(ArtPath.Polyline(Beside(band, (k - 1.5) * pitch), band.IsClosed), k, band.IsClipped));
            }
        }

        return shapes;
    }

    private static readonly ArtPath LevelEnds = ArtPath.Rect(-1, Top - (1.89 * 20), 482, Bottom - Top + (2 * 1.89 * 20));
    private static readonly ArtPath SmallLevelEnds = ArtPath.Rect(-1, Top - (1.89 * 14), 482, Bottom - Top + (2 * 1.89 * 14));

    /// <param name="shine">Where the light is on its way over the number, 0-1; at both ends it is outside the picture.</param>
    private static void Ribbons(IArtCanvas c, IReadOnlyList<Shape> shapes, double pitch, Rgba[] colours, Rgba paper, double shine)
    {
        const double half = 105; // of the light's width
        var paints = colours.Select((colour, k) =>
        {
            var x = -160 + (shine * 870) - (k * 24); // each ribbon catches it a little later
            return x < -159 ? (ArtPaint)colour : ArtPaint.Linear(x - half, 130, x + half, 200, new(0, colour), new(0.5, colour.Lighter(0.13)), new(1, colour));
        }).ToArray();
        foreach (var shape in shapes)
        {
            using (shape.IsClipped ? c.Clip(pitch > 14 ? LevelEnds : SmallLevelEnds) : null)
            {
                c.Stroke(shape.Path, shape.Colour is { } k ? paints[k] : paper, new ArtStroke(shape.Colour is null ? (4 * pitch) + 1 : pitch * Ribbon));
            }
        }
    }

    /// <summary>A digit in a place of this width; the first one of a number may start at the screen's left edge, the last one end at the right one.</summary>
    private static List<Band> Digit(char digit, double x, double width, double pitch, bool isFirst, bool isLast)
    {
        var h = (1.5 + (Ribbon / 2)) * pitch; // half a band
        var (l, r) = (x + h, x + width - h);
        const double middle = (Top + Bottom) / 2;
        var round = Math.Min((r - l) / 2, (middle - Top) / 2) - 0.01;
        var wide = ((r - l) / 2) - 0.01;
        var tight = h + 3; // the tightest turn of a band
        var end = isLast ? 540 : x + width;
        Band Loop(double top, double bottom)
        {
            var turn = Math.Min((r - l) / 2, (bottom - top) / 2) - 0.01;
            var start = (l + r) / 2;
            var line = Rounded([new(start, top), new(r, top), new(r, bottom), new(l, bottom), new(l, top), new(start, top)], turn, turn, turn, turn);
            return new([.. line.SkipLast(1)], IsClosed: true);
        }

        List<ArtPoint> Six() => Rounded(
            [new(x + width - 2, Top), new(l, Top), new(l, Bottom), new(r, Bottom), new(r, middle), new(l + h + (pitch * 0.22), middle)],
            Math.Min(r - l, Bottom - Top) * 0.62, round, round, round);

        return digit switch
        {
            '0' => [Loop(Top, Bottom)],
            '1' => [new(Rounded([new(x, Top), new(r, Top), new(r, Bottom + h)], tight))],
            '2' => [new(Rounded([new(l, Top + 102), new(l, Top), new(r, Top), new(r, Top + 104), new(l - (14 * pitch / 20), Bottom), new(end, Bottom)], wide, wide, round * 0.82, tight))],
            '3' =>
            [
                new(Rounded([new(x + 4, Top), new(r, Top), new(r, middle), new(x + (h * 1.1), middle)], round, round)),
                new(Rounded([new(x + (h * 1.1), middle), new(r, middle), new(r, Bottom), new(x, Bottom)], round, round)),
            ],
            '4' =>
            [
                new(Rounded([new(l + ((r - l) * 0.62) + (2.1 * pitch), Top - h - 60), new(x + (h * 1.72), Bottom - 62), new(end, Bottom - 62)], 0), IsClipped: true),
                new([new(r - (pitch * 1.5), middle - 6), new(r - (pitch * 1.5), Bottom + h)]),
            ],
            '5' => [new(Rounded([new(isLast ? 540 : x + width - 4, Top), new(l, Top), new(l, middle), new(r, middle), new(r, Bottom), new(x, Bottom)], 0, 0, round, round))],
            '6' => [new(Six())],
            '7' => [new(Rounded([new(isFirst ? -60 : x, Top), new(r + 6, Top), new(l + ((r - l) * 0.18), Bottom + h + 20)], tight + 1), IsClipped: true)],
            '8' => [Loop(Top, middle), Loop(middle, Bottom)],
            _ => [new([.. Six().Select(q => new ArtPoint((2 * x) + width - q.X, Top + Bottom - q.Y))])],
        };
    }

    /// <summary>A line with its corners rounded by these radii, as points close together; 0 leaves a corner sharp.</summary>
    private static List<ArtPoint> Rounded(ArtPoint[] corners, params double[] radii)
    {
        List<ArtPoint> line = [corners[0]];
        for (var i = 1; i < corners.Length - 1; i++)
        {
            var (before, corner, after, radius) = (corners[i - 1], corners[i], corners[i + 1], radii[i - 1]);
            if (radius <= 0)
            {
                Add(corner);
                continue;
            }

            var into = Math.Atan2(corner.Y - before.Y, corner.X - before.X);
            var turn = Math.IEEERemainder(Math.Atan2(after.Y - corner.Y, after.X - corner.X) - into, 2 * Math.PI);
            var side = Math.Sign(turn);
            var back = radius * Math.Tan(Math.Abs(turn) / 2);
            var (cx, cy) = (corner.X - (back * Math.Cos(into)) - (side * radius * Math.Sin(into)), corner.Y - (back * Math.Sin(into)) + (side * radius * Math.Cos(into)));
            for (var k = 0; k <= 40; k++)
            {
                var (sin, cos) = Math.SinCos(into + (turn * k / 40));
                Add(new(cx + (side * radius * sin), cy - (side * radius * cos)));
            }
        }

        Add(corners[^1]);
        return line;

        void Add(ArtPoint p)
        {
            // Points almost on one another would give the ribbons beside them a tooth.
            if (Math.Abs(p.X - line[^1].X) + Math.Abs(p.Y - line[^1].Y) > 0.5)
            {
                line.Add(p);
            }
        }
    }

    /// <summary>The line at a distance beside a band's middle.</summary>
    private static ArtPoint[] Beside(Band band, double distance)
    {
        var line = band.Middle;
        var result = new ArtPoint[line.Count];
        for (var i = 0; i < line.Count; i++)
        {
            var before = i > 0 ? line[i - 1] : band.IsClosed ? line[^1] : (ArtPoint?)null;
            var after = i < line.Count - 1 ? line[i + 1] : band.IsClosed ? line[0] : (ArtPoint?)null;
            var a = Normal(before ?? line[i], before is null ? after!.Value : line[i]);
            var b = after is null ? a : Normal(line[i], after.Value);
            var stretch = distance / (1 + (a.X * b.X) + (a.Y * b.Y));
            result[i] = new(line[i].X + (stretch * (a.X + b.X)), line[i].Y + (stretch * (a.Y + b.Y)));
        }

        return result;

        static ArtPoint Normal(ArtPoint from, ArtPoint to)
        {
            var length = Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
            return new(-(to.Y - from.Y) / length, (to.X - from.X) / length);
        }
    }
}
