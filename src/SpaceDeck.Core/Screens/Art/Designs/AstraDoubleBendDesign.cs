using System.Collections.Concurrent;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// Two broad tubes on paper that bend past each other, each with a temperature. A tube fills with its processor's load, or with
/// the temperature where there is no load; now and then a sheen passes through what is filled, faster with more load.
/// </summary>
internal sealed class AstraDoubleBendDesign : IArtDesign
{
    private const int SheenLayers = 12;

    private static readonly ArtPath TopTrack = ArtPath.Parse("M343 0V111A98 98 0 0 1 245 209H235A160 160 0 0 0 75 369V425");
    private static readonly ArtPath BottomTrack = ArtPath.Parse("M137 480V369A98 98 0 0 1 235 271H245A160 160 0 0 0 405 111V55");
    private static readonly ArtPath TopShape = ArtPath.Parse("M370 0V111A125 125 0 0 1 245 236H235A133 133 0 0 0 102 369V425A27 27 0 0 1 48 425V369A187 187 0 0 1 235 182H245A71 71 0 0 0 316 111V0Z");
    private static readonly ArtPath BottomShape = ArtPath.Parse("M110 480V369A125 125 0 0 1 235 244H245A133 133 0 0 0 378 111V55A27 27 0 0 1 432 55V111A187 187 0 0 1 245 298H235A71 71 0 0 0 164 369V480Z");
    private static readonly ArtPath Hatching = ArtPath.Hatch(new(40, 0, 400, 480), 7, 122);
    private static readonly ArtPath DarkFibres = Rows(1, 2.5).Append(Rows(8, 8.5));
    private static readonly ArtPath LightFibres = Rows(4, 14.5).Append(Rows(1, 10));
    private static readonly ArtStroke Specks = new(1) { Dashes = [1, 12] };

    /// <summary>The digits in a box of 88 × 102.</summary>
    private static readonly ArtPath[] Digits =
    [
        ArtPath.Parse("M44 0C73 0 88 18 88 51C88 84 73 102 44 102C15 102 0 84 0 51C0 18 15 0 44 0ZM44 22C34 22 30 30 30 51C30 72 34 80 44 80C54 80 58 72 58 51C58 30 54 22 44 22Z"),
        ArtPath.Parse("M9 21L40 0H69V79H87V102H9V79H38V32L9 48Z"),
        ArtPath.Parse("M1 37C1 13 18 0 45.5 0C72 0 87 12.5 87 32C87 50 76 59 58.5 68.5L41 79H88V102H0V85C0 69.5 10.8 59.8 28 48.3L45.5 37C52.5 32.6 56 29.6 56 26C56 21.8 52 19.5 45 19.5C36 19.5 31 24.5 31 37Z"),
        ArtPath.Parse("M2 32C3 11 19 0 45 0C71 0 86 10 86 28C86 40 79 47 68 50V51C81 54 88 62 88 74C88 92 71 102 44 102C18 102 1 91 0 69H30C31 77 36 81 45 81C53 81 58 77 58 71C58 65 53 61 43 61H32V41H43C52 41 56 37 56 31C56 25 52 21 44 21C36 21 32 25 31 32Z"),
        ArtPath.Parse("M41 0H76.5V60H88V82H76.5V102H48.5V82H0V60ZM48.5 25L25.5 60H48.5Z"),
        ArtPath.Parse("M7 0H83V23H31L29 40C35 35 42 33 51 33C73 33 88 46 88 66C88 89 71 102 44 102C18 102 2 91 0 71H30C32 78 37 81 44 81C53 81 58 76 58 67C58 58 53 53 44 53C38 53 33 55 30 60H2Z"),
        Six(),
        ArtPath.Parse("M0 0H84V22C64.2 45 53.5 71 52 102H19C20.8 73 33 46.5 54 25H0Z"),
        ArtPath.Parse("M44 0C70 0 85 10 85 27C85 38 79 46 68 50C81 54 88 62 88 74C88 92 71 102 44 102C17 102 0 92 0 74C0 62 7 54 20 50C9 46 3 38 3 27C3 10 18 0 44 0ZM44 19C36 19 31 23 31 30C31 37 36 41 44 41C52 41 57 37 57 30C57 23 52 19 44 19ZM44 59C35 59 29 63 29 71C29 79 35 83 44 83C53 83 59 79 59 71C59 63 53 59 44 59Z"),
        Six().Moved(new(-1, 0, 0, -1, 88, 102)),
    ];

    private static readonly ArtPath NarrowOne = ArtPath.Parse("M0 17L18 0H39V102H14V30L0 40Z");
    private static readonly ArtPath Comma = ArtPath.Parse("M0 80H22V101L12 118H2L8 102H0Z");
    private static readonly ArtPath Colon = ArtPath.Parse("M0 22H22V44H0ZM0 66H22V88H0Z");

    /// <summary>The numbers drawn so far with their widths.</summary>
    private static readonly ConcurrentDictionary<(string Text, double Room), (ArtPath Path, double Width)> Numbers = new();

    public string Id => "astra-double-bend";

    public string Name => "Astra Double Bend";

    public string Group => "Astra";

    public int Order => 17;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "CPU", "#F04422"),
        new("gpu", "GPU", "#214BC0"),
        new("numbers", "Numbers", "#17222D"),
        new("track", "Empty track", "#BFAD8B"),
        new("background", "Paper", "#FFF5DC"),
    ];

    public ArtPaint Background(ArtPalette p)
    {
        var (paper, sand) = (p["background"], p["track"]);
        return ArtPaint.LinearInBox(0, 0, 0.85, 1, new(0, paper), new(0.5, paper.Mix(sand, 0.09)), new(1, paper.Mix(sand, 0.16)));
    }

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var (paper, ink) = (p["background"], p["numbers"]);
        c.Stroke(DarkFibres, ink.Alpha(0.08), Specks);
        c.Stroke(LightFibres, paper.Alpha(0.75), Specks);

        var top = m.Main;
        var bottom = Second(m, top);
        var isGpuFirst = top.Part == PumpDisplayPart.Gpu;
        var (topColour, bottomColour) = (p[isGpuFirst ? "gpu" : "cpu"], p[isGpuFirst ? "cpu" : "gpu"]);
        DrawTrack(c, p, TopShape);
        if (bottom is not null)
        {
            DrawTrack(c, p, BottomShape);
        }

        DrawTube(c, TopTrack, ShareOf(m, top), topColour, paper, m.Motion, FlowOf(m, top));
        if (bottom is not null)
        {
            DrawTube(c, BottomTrack, ShareOf(m, bottom), bottomColour, paper, m.Motion, FlowOf(m, bottom));
        }

        // Upper left: the main reading.
        DrawCaption(c, m, p, top, topColour, 28, 41, isMain: true);
        DrawNumber(c, top, 28, 68, top.Part == PumpDisplayPart.Pump ? 262 : 181, InkOf(m, top, ink, paper));
        if (!top.HasValue && m.Notice.Length > 0)
        {
            var style = new ArtText(ArtFont.InterBold, 26, ink) { MaxWidth = 188 };
            var (first, second) = AstraWords.TwoLines(m.Notice, style);
            c.Text(first, 112, 113, style);
            c.Text(second, 112, 144, style);
        }

        // Lower right: the second one, or the clock on a PC without it.
        if (bottom is not null)
        {
            DrawNumber(c, bottom, 238.7, 310, 181, InkOf(m, bottom, ink, paper));
            DrawCaption(c, m, p, bottom, bottomColour, 238.7, 439, isMain: false);
        }
        else
        {
            var (time, width) = Numbers.GetOrAdd((m.Time, 264), Lay);
            using (c.Translate(452 - width, 310))
            {
                c.Fill(time, ink, evenOdd: true);
            }

            c.Text(m.AmPm.Length > 0 ? $"{m.AmPm} · {m.Date}" : m.Date, 452, 450.5, new(ArtFont.InterBold, 27, ink) { Anchor = ArtAnchor.End, MaxWidth = 300 });
        }
    }

    /// <summary>The graphics card, or the coolant; one of the others takes its place while only that one is past a limit.</summary>
    private static PumpDisplayValue? Second(ArtModel m, PumpDisplayValue top)
    {
        PumpDisplayValue?[] all = [m.Gpu, m.Coolant, m.Pump];
        var others = all.OfType<PumpDisplayValue>().Where(v => v.Part != top.Part).ToList();
        var usual = others.FirstOrDefault(v => v.Part != PumpDisplayPart.Pump);
        var alert = m.Alert?.State;
        return alert is null || top.State == alert || usual?.State == alert ? usual : others.FirstOrDefault(v => v.State == alert) ?? usual;
    }

    private static ArtReading? LoadOf(ArtModel m, PumpDisplayValue v) => v.Part switch
    {
        PumpDisplayPart.Cpu => m.CpuLoad,
        PumpDisplayPart.Gpu => m.GpuLoad,
        _ => null,
    };

    private static double ShareOf(ArtModel m, PumpDisplayValue v) => LoadOf(m, v) is { } load ? load.Share ?? 0 : v is { HasValue: true, HasScale: true } ? v.Fraction : 0;

    private static double FlowOf(ArtModel m, PumpDisplayValue v) => v.Part switch
    {
        PumpDisplayPart.Cpu => m.Motion.CpuFlow,
        PumpDisplayPart.Gpu => m.Motion.GpuFlow,
        PumpDisplayPart.Pump => m.Motion.PumpTurns,
        _ => m.Motion.Seconds / 8,
    };

    /// <summary>A number's colour; past a limit it slowly deepens and comes back.</summary>
    private static Rgba InkOf(ArtModel m, PumpDisplayValue v, Rgba ink, Rgba paper)
    {
        var colour = ArtPalette.ForState(v.State, ink, paper);
        return v.IsTrouble ? colour.Mix(ink, (v.State == PumpDisplayState.Critical ? 0.42 : 0.26) * m.Motion.Pulse(v.State)) : colour;
    }

    private static void DrawTrack(IArtCanvas c, ArtPalette p, ArtPath shape)
    {
        var (paper, sand) = (p["background"], p["track"]);
        c.Fill(shape, sand.Mix(paper, 0.14));
        using (c.Clip(shape))
        {
            c.Stroke(Hatching, sand.Mix(paper, 0.74).Alpha(0.85), 1.25);
        }
    }

    private static void DrawTube(IArtCanvas c, ArtPath track, double share, Rgba colour, Rgba paper, ArtMotion motion, double flow)
    {
        share = Math.Clamp(share, 0, 1);
        if (share < 0.002)
        {
            return;
        }

        c.Stroke(track.Part(0, share), colour, ArtStroke.Round(54));

        // The sheen: a few layers fade towards its ends, and all of it at both ends of the tube.
        var run = flow % 1;
        for (var i = 1; i <= SheenLayers; i++)
        {
            var half = 0.13 * i / SheenLayers;
            c.Stroke(track.Part((run - half) * share, (run + half) * share), paper.Alpha(0.024 * Math.Sin(Math.PI * run)), 54);
        }

        var tip = track.At(track.Length * share).Point;
        c.Circle(tip.X, tip.Y, 10.5 + (2 * motion.Wave(3.2)), paper);
    }

    /// <summary>"● CPU 46%"; past a limit the mark takes the dot's place and the words that of the load.</summary>
    private static void DrawCaption(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue v, Rgba colour, double x, double y, bool isMain)
    {
        var (paper, ink) = (p["background"], p["numbers"]);
        var name = new ArtText(ArtFont.InterBold, 31, ink) { Spacing = 0.35, MaxWidth = 150 };
        if (v.IsTrouble)
        {
            var isMeant = m.Main.State == m.Alert?.State ? isMain : v == new[] { m.Gpu, m.Coolant, m.Pump }.FirstOrDefault(o => o?.State == m.Alert?.State);
            var words = isMeant ? m.Alert?.Text ?? "" : "";
            var pulse = m.Motion.Pulse(v.State);
            var isCritical = v.State == PumpDisplayState.Critical;
            c.Circle(x + 12.5, y - 0.5, isCritical ? 20 : 19, ArtPalette.ForState(v.State, ink, paper).Alpha((isCritical ? 0.45 : 0.3) * pulse));
            c.Mark(v.State, x - 4, y - 17, 33, ArtPalette.ForState(v.State, ink, paper));
            var left = x + 36;
            if (isMain || words.Length == 0)
            {
                left += c.Text(v.Name, left, y + 11.5, name) + 12;
            }

            if (words.Length > 0)
            {
                var style = new ArtText(ArtFont.InterBold, 21, ink) { MaxWidth = (isMain ? 306 : 456) - left };
                var (first, second) = AstraWords.TwoLines(words, style);
                var up = isMain ? 3 : 0; // clear of the number below
                c.Text(first, left, y - 1.5 - up, style);
                c.Text(second, left, y + 22 - up, style);
                return;
            }

            DrawLoad(c, m, v, left, y, ink);
            return;
        }

        c.Circle(x + 11, y, 11, colour);
        if (!v.HasValue && !isMain && m.Alert is { State: PumpDisplayState.NoReading } lost)
        {
            var style = new ArtText(ArtFont.InterBold, 24, ink) { MaxWidth = 456 - x - 31 };
            var (first, second) = AstraWords.TwoLines(lost.Text, style);
            c.Text(first, x + 31, y + 1, style);
            c.Text(second, x + 31, y + 27, style);
            return;
        }

        var end = x + 31 + c.Text(v.Name, x + 31, y + 11.5, name);
        DrawLoad(c, m, v, Math.Max(x + 109, end + 11), y, ink);
    }

    private static void DrawLoad(IArtCanvas c, ArtModel m, PumpDisplayValue v, double x, double y, Rgba ink)
    {
        if (LoadOf(m, v) is { } load)
        {
            c.Text(load.Text, x, y + 12, new(ArtFont.InterBold, 34, ink) { Spacing = -0.65, EqualDigits = true, MaxWidth = 100 });
        }
        else if (v.Part == PumpDisplayPart.Pump)
        {
            c.Text(v.Unit, x, y + 11.5, new(ArtFont.InterBold, 27, ink) { MaxWidth = 90 });
        }
    }

    private static void DrawNumber(IArtCanvas c, PumpDisplayValue v, double x, double y, double room, Rgba ink)
    {
        if (!v.HasValue)
        {
            c.Rect(x, y + 41, 66, 23, ink);
            return;
        }

        var (number, width) = Numbers.GetOrAdd((v.Number, room), Lay);
        using (c.Translate(x, y))
        {
            c.Fill(number, ink, evenOdd: true);
            if (v.Part != PumpDisplayPart.Pump)
            {
                c.Stroke(ArtPath.Circle(width + 19.55, 12.75, 9.75), ink, 6);
            }
        }
    }

    /// <summary>Digits with their comma or colon. Two stand as designed; more are narrower, and narrower still to fit the room.</summary>
    private static (ArtPath Path, double Width) Lay((string Text, double Room) number)
    {
        var isShort = number.Text.Length <= 2;
        var glyphs = number.Text.Select((sign, i) => sign switch
        {
            '1' when !isShort => (Path: NarrowOne, Width: 39d, Scale: 1d),
            _ when char.IsAsciiDigit(sign) => (Digits[sign - '0'], isShort ? 88 : 65, isShort ? 1 : 65 / 88d),
            ':' => (Colon, 22, 1),
            _ => (Comma, 22, 1),
        }).ToList();
        var gap = isShort ? 5 : 6;
        var total = glyphs.Sum(g => g.Width) + (gap * (glyphs.Count - 1));
        var fit = Math.Min(1, number.Room / total);
        var path = new ArtPath();
        var x = 0d;
        foreach (var (glyph, width, scale) in glyphs)
        {
            path.Append(glyph.Moved(new(scale * fit, 0, 0, 1, x, 0)));
            x += (width + gap) * fit;
        }

        return (path, total * fit);
    }

    private static ArtPath Six() =>
        ArtPath.Parse("M85 29H57C55 23 51 20 44 20C34 20 29 28 29 43C35 37 42 34 53 34C74 34 88 47 88 67C88 89 71 102 45 102C15 102 0 84 0 52C0 18 17 0 45 0C68 0 82 11 85 29ZM44 53C35 53 30 59 30 67C30 76 35 81 44 81C53 81 58 76 58 67C58 59 53 53 44 53Z");

    /// <summary>The rows of the paper's specks, which are the dashes of these lines.</summary>
    private static ArtPath Rows(double x, double y)
    {
        var path = new ArtPath();
        for (; y < 480; y += 17)
        {
            path.MoveTo(x, y).LineTo(480, y);
        }

        return path;
    }
}
