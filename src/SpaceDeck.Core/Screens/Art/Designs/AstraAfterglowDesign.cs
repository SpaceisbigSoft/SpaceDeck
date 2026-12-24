using System.Collections.Concurrent;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// An old amber glass display: seven-segment digits with their unlit segments, the last minutes in cells, and the load in slots.
/// Its light breathes a little, cells fade in and out as the history moves on, and a glint runs along the load.
/// </summary>
internal sealed class AstraAfterglowDesign : IArtDesign
{
    private const int Columns = 18;
    private const int Rows = 20;

    /// <summary>So many points of the history lie between two columns: 18 of them are its five minutes.</summary>
    private const int Step = 5;

    // The segments of a digit of 130 × 214.
    private static readonly ArtPath SegTop = ArtPath.Parse("M8 5L13 0H117L122 5L98 29H32Z");
    private static readonly ArtPath SegUpperLeft = ArtPath.Parse("M5 8L29 32V88L14 103L0 96V13Z");
    private static readonly ArtPath SegMiddle = ArtPath.Parse("M17 107L32 93H98L113 107L98 121H32Z");
    private static readonly ArtPath SegUpperRight = SegUpperLeft.Moved(new(-1, 0, 0, 1, 130, 0));
    private static readonly ArtPath SegLowerRight = SegUpperLeft.Moved(new(-1, 0, 0, -1, 130, 214));
    private static readonly ArtPath SegLowerLeft = SegUpperLeft.Moved(new(1, 0, 0, -1, 0, 214));
    private static readonly ArtPath SegBottom = SegTop.Moved(new(1, 0, 0, -1, 0, 214));

    private static readonly ArtPath Eight = Join(SegTop, SegUpperLeft, SegMiddle, SegUpperRight, SegLowerRight, SegLowerLeft, SegBottom);
    private static readonly ArtPath One = Join(SegUpperRight, SegLowerRight);

    private static readonly ArtPath[] Digits =
    [
        Join(SegTop, SegUpperLeft, SegUpperRight, SegLowerRight, SegLowerLeft, SegBottom),
        One,
        Join(SegTop, SegUpperRight, SegMiddle, SegLowerLeft, SegBottom),
        Join(SegTop, SegUpperRight, SegMiddle, SegLowerRight, SegBottom),
        Join(SegUpperLeft, SegMiddle, SegUpperRight, SegLowerRight),
        Join(SegTop, SegUpperLeft, SegMiddle, SegLowerRight, SegBottom),
        Join(SegTop, SegUpperLeft, SegMiddle, SegLowerRight, SegLowerLeft, SegBottom),
        Join(SegTop, SegUpperRight, SegLowerRight),
        Eight,
        Join(SegTop, SegUpperLeft, SegMiddle, SegUpperRight, SegLowerRight, SegBottom),
    ];

    private static readonly ArtPath DegreeSign = ArtPath.Parse("M299.267 0H334.767L343.767 9V44.5L334.767 53.5H299.267L290.267 44.5V9ZM302.267 12V41.5H331.767V12Z");
    private static readonly ArtPath Celsius = ArtPath.Parse("M354 4L359 0H400L405.5 5.5L391 20H370ZM352 8L368 24V95L352 111L349 106V13ZM354 115L370 99H391L405.5 113.5L400 119H359Z");
    private static readonly ArtPath Fahrenheit = ArtPath.Parse("M354 4L359 0H400L405.5 5.5L391 20H370ZM352 8L368 24V49L360 57L349 50V13ZM361 60L370 51H390L399 60L390 69H370ZM360 63L368 71V108L357 119L349 112V70Z");
    private static readonly ArtPath Badge = ArtPath.RoundRect(294, 149, 124.5, 65, 5);
    private static readonly ArtPath LetterC = ArtPath.Parse("M25 0H6L0 6V29L6 35H25V26.5H9.5V8.5H25Z");
    private static readonly ArtPath LetterG = ArtPath.Parse("M25 0H6L0 6V29L6 35H25V14.5H13V21H16.5V26.5H9.5V8.5H25Z");
    private static readonly ArtPath LettersPu = ArtPath.Parse("M31 0H51L57 6V18.5L51 24.5H40.5V35H31ZM40.5 8.5V16H47.5V8.5ZM63 0H72.5V26.5H80.5V0H90V29L84 35H69L63 29Z");
    private static readonly ArtPath Screen = ArtPath.Rect(0, 0, 480, 480);
    private static readonly ArtPath TipLine = ArtPath.Line(0, 2.1, 20, 2.1);
    private static readonly ArtPath WordsPanel = ArtPath.RoundRect(74, 415, 380, 43, 5);

    /// <summary>One column with its lowest 0 to 20 cells, and a single cell.</summary>
    private static readonly ArtPath[] Stacks = [.. Enumerable.Range(0, Rows + 1).Select(n => Cells(0, 1, Rows - n, Rows))];
    private static readonly ArtPath Cell = ArtPath.RoundRect(0, 0, 20, 4.2, 0.7);
    private static readonly ArtPath AllCells = Cells(0, Columns, 0, Rows);
    private static readonly ArtPath CellsAroundWords = Cells(0, Columns, 0, 6).Append(Cells(0, Columns, 14, Rows));
    private static readonly ArtPath AllSlots = ArtPath.Line(0, 13, 204, 13);
    private static readonly ArtStroke CellStroke = new(20) { Dashes = [4.2, 1.8] };
    private static readonly ArtStroke SlotStroke = new(26) { Dashes = [6, 3] };
    private static readonly ArtPath ScanLines = Scan();

    /// <summary>The numbers drawn so far, "—" too.</summary>
    private static readonly ConcurrentDictionary<string, (ArtPath Lit, ArtPath Digits, ArtPath Signs, ArtPath Unlit)> Numbers = new();

    public string Id => "astra-afterglow";

    public string Name => "Astra Afterglow";

    public string Group => "Astra";

    public int Order => 18;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("light", "Light", "#FFAB25"),
        new("shine", "Highlights", "#FFDB68"),
        new("glow", "Glow", "#ED4D0D"),
        new("unlit", "Unlit parts", "#392116"),
        new("background", "Background", "#090808"),
    ];

    public ArtPaint Background(ArtPalette p)
    {
        var (glass, shadow) = (p["background"], p["unlit"]);
        return ArtPaint.RadialInBox(0.48, 0.4, 0.76, new(0, shadow.Mix(glass, 0.38)), new(0.6, shadow.Mix(glass, 0.71)), new(1, glass));
    }

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var glass = p["background"];
        c.Fill(Screen, ArtPaint.LinearInBox(0, 0, 0.31, 1, new(0, p["shine"].Alpha(0.036)), new(0.43, p["shine"].Alpha(0)), new(1, glass.Alpha(0.2))));

        var main = m.Main;
        var usual = new Lamp(p["shine"], p["light"], p["glow"]);
        var lamp = main.IsTrouble ? Lamp.Of(ArtPalette.ForState(main.State, p["light"], glass)) : usual;
        DrawReading(c, p, main, lamp, m.Motion);
        DrawHistory(c, m, p, usual, lamp);
        DrawFoot(c, m, p, usual);
        c.Stroke(ScanLines, glass.Alpha(0.115), 0.8);

        // The slow bright band of a picture tube, wide and hardly there; it starts and ends outside the picture.
        var band = (m.Motion.Seconds / 9 % 1 * 720) - 120;
        c.Fill(Screen, ArtPaint.Linear(0, band - 110, 0, band + 110, new(0, p["shine"].Alpha(0)), new(0.5, p["shine"].Alpha(0.055 * Math.Min(1, m.Motion.Seconds))), new(1, p["shine"].Alpha(0))));
    }

    private static void DrawReading(IArtCanvas c, ArtPalette p, PumpDisplayValue main, Lamp lamp, ArtMotion motion)
    {
        var (glass, shadow) = (p["background"], p["unlit"]);
        using (c.Transform(ArtMatrix.Translate(47, 28).Around(ArtMatrix.SkewX(-5))))
        {
            var (lit, digits, signs, unlit) = Numbers.GetOrAdd(main.Number + main.Unit, _ => Lay(main));
            c.Fill(unlit, glass.Mix(shadow, 0.85));
            c.Stroke(unlit, shadow, 0.65);

            // Without a reading the glass is only faintly lit.
            var strength = main.HasValue ? 1 : 0.55;
            var halo = strength * (1 + (0.16 * motion.Wave(5.3)) + (0.05 * motion.Sway(1.7)) + ((main.State == PumpDisplayState.Critical ? 1.5 : 0.9) * motion.Pulse(main.State)));
            (Rgba Colour, double Width, double Opacity)[] glow =
            [
                (lamp.Glow, 42, 0.018), (lamp.Glow, 31, 0.027), (lamp.Burn, 22, 0.038), (lamp.Burn, 15, 0.055),
                (lamp.Burn, 10, 0.081), (lamp.Light, 6, 0.112), (lamp.Light, 3.2, 0.19), (lamp.Bright, 1.6, 0.29),
            ];
            foreach (var (colour, width, opacity) in glow)
            {
                c.Stroke(lit, colour.Alpha(opacity * halo), new(width, ArtCap.Butt, ArtJoin.Round));
            }

            // The lower half of a digit is the upper one upside down, with its light.
            var (high, upper, low) = (lamp.Shine.Mix(lamp.Light, 0.26), lamp.Shine.Mix(lamp.Light, 0.78), lamp.Light.Mix(lamp.Glow, 0.31));
            var middle = upper.Mix(lamp.Light, 0.54);
            c.Fill(digits, ArtPaint.Linear(0, 0, 0, 214, new(0, high), new(0.29, upper), new(0.5, middle), new(0.71, upper), new(1, high)).Fainter(strength), evenOdd: true);
            c.Fill(signs, ArtPaint.Linear(0, 0, 0, 214, new(0, high), new(0.29, upper), new(0.68, lamp.Light), new(1, low)).Fainter(strength), evenOdd: true);
            c.Stroke(lit, lamp.Bright.Alpha(0.65 * strength), new(0.8, ArtCap.Butt, ArtJoin.Round));

            if (main.Part == PumpDisplayPart.Pump)
            {
                c.Text(main.Unit, 356, 60, new(ArtFont.InterExtraBold, 46, lamp.Light) { Anchor = ArtAnchor.Middle, MaxWidth = 112 });
            }

            DrawBadge(c, main, glass.Mix(shadow, 0.63));
        }
    }

    /// <summary>The name in dark letters on the lit badge, after the mark past a limit.</summary>
    private static void DrawBadge(IArtCanvas c, PumpDisplayValue main, Rgba ink)
    {
        var (left, room) = main.IsTrouble ? (339, 72) : (304.95, 102.6);
        c.Mark(main.State, 299, 164.5, 34, ink);
        if (main.Part is PumpDisplayPart.Cpu or PumpDisplayPart.Gpu)
        {
            var wide = room / 90;
            var tall = Math.Min(1.11, wide * 1.2);
            using (c.Transform(new(wide, 0, 0, tall, left, 181.5 - (17.5 * tall))))
            {
                c.Fill(main.Part == PumpDisplayPart.Cpu ? LetterC : LetterG, ink);
                c.Fill(LettersPu, ink, evenOdd: true);
            }
        }
        else
        {
            var style = new ArtText(ArtFont.InterExtraBold, 34, ink) { MaxWidth = room, Anchor = ArtAnchor.Middle };
            var name = main.Name.ToUpperInvariant();
            c.Text(name, left + (room / 2), 181.5 + (ArtFonts.CapHeight(style.Font, ArtFonts.SizeOf(name, style)) / 2), style);
        }
    }

    /// <summary>What is lit, also apart: the digits in the room of two, and the unit with the badge; and the unlit segments.</summary>
    private static (ArtPath Lit, ArtPath Digits, ArtPath Signs, ArtPath Unlit) Lay(PumpDisplayValue main)
    {
        var (lit, unlit) = (new ArtPath(), new ArtPath());
        var digits = main.Number.Where(char.IsAsciiDigit).Select(d => d - '0').ToArray();
        void Put(ArtPath? on, ArtPath off, double x, double scale)
        {
            var place = new ArtMatrix(scale, 0, 0, 1, x, 0);
            unlit.Append(off.Moved(place));
            if (on is not null)
            {
                lit.Append(on.Moved(place));
            }
        }

        if (digits.Length <= 2)
        {
            for (var i = 0; i < 2; i++)
            {
                var at = i - 2 + digits.Length;
                Put(digits.Length == 0 ? SegMiddle : at >= 0 ? Digits[digits[at]] : null, Eight, i * 146, 1);
            }
        }
        else if (digits.Length == 3 && digits[0] == 1)
        {
            // A leading 1 takes only its own two segments, so that the others stay large.
            Put(One, One, -101, 1);
            Put(Digits[digits[1]], Eight, 41, 111.5 / 130);
            Put(Digits[digits[2]], Eight, 164.5, 111.5 / 130);
        }
        else
        {
            var wide = (276 - (11d * (digits.Length - 1))) / digits.Length;
            for (var i = 0; i < digits.Length; i++)
            {
                Put(Digits[digits[i]], Eight, i * (wide + 11), wide / 130);
            }
        }

        var signs = Join(Badge);
        if (main.Part != PumpDisplayPart.Pump)
        {
            signs.Append(DegreeSign).Append(main.Unit == "°F" ? Fahrenheit : Celsius);
        }

        return (Join(lit, signs), lit, signs, unlit);
    }

    private static IReadOnlyList<ArtPast> PastOf(ArtModel m) => m.Main.Part switch
    {
        PumpDisplayPart.Cpu => m.CpuHistory,
        PumpDisplayPart.Gpu => m.GpuHistory,
        _ => [],
    };

    /// <summary>
    /// The last minutes, the newest at the right, one row per degree: from 20 °C below the highest one up, or from further down
    /// when the lowest needs it. The cell above a column is lit as far as the next degree is reached. A faint cell keeps the highest.
    /// </summary>
    private static void DrawHistory(IArtCanvas c, ArtModel m, ArtPalette p, Lamp usual, Lamp now)
    {
        var main = m.Main;
        var shadow = p["unlit"];
        using (c.Transform(new(424 / 428d, 0, 0, 1, 28, 272)))
        {
            if (!main.HasValue)
            {
                c.Stroke(m.Notice.Length > 0 ? CellsAroundWords : AllCells, shadow, CellStroke);
                c.Text(m.Notice, 214, 70.5, new(ArtFont.InterSemiBold, 31, usual.Bright) { Anchor = ArtAnchor.Middle, MaxWidth = 424 });
                return;
            }

            c.Stroke(AllCells, shadow, CellStroke);
            var past = PastOf(m) is { Count: > 0 } known ? known : [new(main.Fraction, 0)];

            var last = past.Count - 1;
            var shown = new double[Columns]; // 0 where the history doesn't reach yet
            for (var i = 0; i < Columns; i++)
            {
                var at = Math.Min(last, last - ((Columns - 1 - i) * Step) + m.Motion.Slide);
                if (at >= 0)
                {
                    var (from, to) = (past[(int)at].Share, past[Math.Min((int)at + 1, last)].Share);
                    shown[i] = Math.Max(0.0001, from + ((to - from) * (at - (int)at))) * 100;
                }
            }

            shown[^1] = main.Fraction * 100;
            var highest = shown.Max();
            var top = Math.Max(Rows, highest);
            var bottom = Math.Max(0, Math.Min(top - Rows, shown.Where(v => v > 0).DefaultIfEmpty(0).Min() - 1));
            double RowsOf(double celsius) => celsius <= 0 ? 0 : Math.Clamp((celsius - bottom) / (top - bottom) * Rows, celsius < 1 ? 0 : 1, Rows);
            var heights = Array.ConvertAll(shown, RowsOf);

            var white = Rgba.White;
            using (c.Fade(ArtPaint.Linear(0, 0, 428, 0, new(0, white.Alpha(0.43)), new(0.34, white.Alpha(0.53)), new(0.68, white.Alpha(0.67)), new(0.9, white.Alpha(0.8)), new(1, white))))
            {
                var outline = Outline(heights);
                c.Fill(outline, usual.Glow.Alpha(0.029));
                c.Stroke(outline, usual.Glow.Alpha(0.029), new(9, ArtCap.Butt, ArtJoin.Round));
                c.Fill(outline, usual.Burn.Alpha(0.052));
                c.Stroke(outline, usual.Burn.Alpha(0.052), new(4, ArtCap.Butt, ArtJoin.Round));
                for (var i = 0; i < Columns; i++)
                {
                    var full = (int)(heights[i] + 0.02);
                    var part = Math.Max(0, heights[i] - full);

                    // The newest column shows the state of the reading.
                    var lamp = i == Columns - 1 ? now : usual;
                    var graph = ArtPaint.Linear(0, 0, 0, 120, new(0, lamp.Shine), new(0.22, lamp.Bright), new(0.62, lamp.Light.Mix(lamp.Glow, 0.45)), new(1, lamp.Glow));
                    using (c.Translate(i * 24, 0))
                    {
                        c.Stroke(Stacks[full], graph, CellStroke);
                    }

                    DrawTip(c, lamp, i, full, 1 - part);
                    DrawTip(c, lamp, i, full + 1, part);
                }
            }

            var peak = RowsOf(highest);
            if (peak >= heights[^1] + 1)
            {
                var y = (Rows - Math.Round(peak)) * 6;
                c.Line(409, y + 2.1, 427, y + 2.1, usual.Shine.Alpha(0.065), ArtStroke.Round(7));
                c.Rect(408, y, 20, 4.2, usual.Shine.Alpha(0.49), 0.7);
                c.Line(409, y + 1.3, 427, y + 1.3, usual.Shine.Alpha(0.56), 1.25);
            }
        }
    }

    /// <summary>The bright cell on top of a column, as far as it is lit.</summary>
    private static void DrawTip(IArtCanvas c, Lamp lamp, int column, int height, double share)
    {
        if (height is < 1 or > Rows || share < 0.02)
        {
            return;
        }

        using (c.Translate(column * 24, (Rows - height) * 6))
        {
            c.Stroke(TipLine, lamp.Light.Alpha(0.045 * share), 11);
            c.Stroke(TipLine, lamp.Shine.Alpha(0.087 * share), 6);
            c.Fill(Cell, lamp.Shine.Alpha(0.79 * share));
        }
    }

    /// <summary>The last line: a passed limit, the load, or what the cells above show on a PC that knows no load.</summary>
    private static void DrawFoot(IArtCanvas c, ArtModel m, ArtPalette p, Lamp usual)
    {
        var (glass, shadow) = (p["background"], p["unlit"]);
        if (m.Alert is { } alert)
        {
            var lamp = Lamp.Of(ArtPalette.ForState(alert.State, usual.Light, glass));
            var isCritical = alert.State == PumpDisplayState.Critical;
            c.Mark(alert.State, 27, 417.5, 38, lamp.Light);
            var pulse = m.Motion.Pulse(alert.State);
            c.Glow(WordsPanel, lamp.Light, 0, isCritical ? 20 : 11, isCritical ? 0.4 + (0.4 * pulse) : 0.24 + (0.3 * pulse));
            c.Fill(WordsPanel, ArtPaint.Linear(0, 415, 0, 458, new(0, lamp.Shine), new(0.4, lamp.Bright), new(1, lamp.Light)));
            c.Text(alert.Text, 264, 446.5, new(ArtFont.InterBold, 28, ArtPalette.InkOn(lamp.Light)) { Anchor = ArtAnchor.Middle, MaxWidth = 358 });
            return;
        }

        var words = new ArtText(ArtFont.InterSemiBold, 31, p.Readable(usual.Bright, glass)) { Spacing = 0.8 };
        var value = words with { Size = 37, Spacing = -0.7, Anchor = ArtAnchor.End, EqualDigits = true };
        var load = m.Main.Part switch { PumpDisplayPart.Cpu => m.CpuLoad, PumpDisplayPart.Gpu => m.GpuLoad, _ => null };
        if (load is null)
        {
            var past = PastOf(m);
            if (m.Main.HasValue && past.Count > 0)
            {
                c.Text(m.HistoryText.ToUpperInvariant(), 26, 447.5, words with { MaxWidth = 160 });
                var peak = $"{Math.Round(past.Max(v => v.Value)):0}°";
                c.Text(peak, 454, 449.5, value);
                c.Text("PEAK", 454 - ArtFonts.Measure(peak, value) - 12, 447.5, words with { Anchor = ArtAnchor.End });
            }
            else
            {
                c.Text(m.Date, 26, 447.5, words with { MaxWidth = 210 });
                c.Text(m.FullTime, 454, 449.5, value with { MaxWidth = 200 });
            }

            return;
        }

        c.Text("LOAD", 26, 447.5, words);
        c.Text(load.Text, 454, 449.5, value with { MaxWidth = 110 });
        using (c.Transform(ArtMatrix.Translate(132, 423).Around(ArtMatrix.SkewX(-9))))
        {
            c.Stroke(AllSlots, shadow.Mix(usual.Glow, 0.06), SlotStroke);
            var share = Math.Clamp(load.Share ?? 0, 0, 1);
            if (share > 0)
            {
                var filled = ArtPath.Rect(0, 0, 204 * share, 26);
                foreach (var (colour, width, opacity) in new[] { (usual.Glow, 15d, 0.036), (usual.Light, 9, 0.056), (usual.Light, 4, 0.09) })
                {
                    c.Fill(filled, colour.Alpha(opacity));
                    c.Stroke(filled, colour.Alpha(opacity), new(width, ArtCap.Butt, ArtJoin.Round));
                }

                var slots = ArtPath.Line(0, 13, 204 * share, 13);
                c.Stroke(slots, ArtPaint.Linear(0, 0, 0, 26, new(0, usual.Shine), new(0.4, usual.Bright), new(1, usual.Light)), SlotStroke);

                var run = (m.Main.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow) % 1;
                var glint = Rgba.White.Alpha(0.6 * Math.Sin(Math.PI * run));
                var at = 204 * share * run;
                c.Stroke(slots, ArtPaint.Linear(at - 26, 0, at + 26, 0, new(0, glint.Alpha(0)), new(0.5, glint), new(1, glint.Alpha(0))), SlotStroke);
            }
        }
    }

    private static ArtPath Join(params ArtPath[] parts) => parts.Aggregate(new ArtPath(), (all, part) => all.Append(part));

    /// <summary>Upright lines through some columns and rows (row 0 is the top one); drawn with <see cref="CellStroke"/> they are the cells.</summary>
    private static ArtPath Cells(int left, int right, int from, int to)
    {
        var path = new ArtPath();
        for (var x = left; x < right && from < to; x++)
        {
            path.MoveTo((x * 24) + 10, from * 6).LineTo((x * 24) + 10, to * 6);
        }

        return path;
    }

    /// <summary>The columns as one stepped shape, for the light around them.</summary>
    private static ArtPath Outline(double[] heights)
    {
        var path = new ArtPath().MoveTo(0, 120);
        for (var i = 0; i < Columns; i++)
        {
            var y = 120 - (6 * heights[i]);
            path.LineTo(i * 24, y).LineTo(i == Columns - 1 ? 428 : (i + 1) * 24, y);
        }

        return path.LineTo(428, 120).Close();
    }

    private static ArtPath Scan()
    {
        var path = new ArtPath();
        for (var y = 3.5; y < 480; y += 4)
        {
            path.MoveTo(0, y).LineTo(480, y);
        }

        return path;
    }

    /// <summary>The colours of what is lit, from its brightest part to its glow.</summary>
    private sealed record Lamp(Rgba Shine, Rgba Light, Rgba Glow)
    {
        public Rgba Burn => Glow.Mix(Light, 0.42);

        public Rgba Bright => Light.Mix(Shine, 0.35);

        /// <summary>The same from one colour, for amber and red.</summary>
        public static Lamp Of(Rgba colour) => new(colour.TurnHue(9).Lighter(0.07), colour, colour.TurnHue(Oklch.Of(colour).H > 50 ? -12 : 0).Darker(0.09)); // amber would turn green
    }
}
