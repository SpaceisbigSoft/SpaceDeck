namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A poster of two blocks of colour, each as high as its chip's load. Everything written on them changes colour where a block's
/// edge cuts through it. The edge sways like a liquid's, more lively with load, and a sheen passes now and then. The big numerals are drawn here, not set in a font.
/// </summary>
internal sealed class OpusTwoToneDesign : IArtDesign
{
    private const double DigitHeight = 212;

    private static readonly ArtPath Stripes = ArtPath.Hatch(new(-60, 0, 600, 480), 28, -45);

    public string Id => "opus-two-tone";

    public string Name => "Opus Two-Tone";

    public string Group => "Opus";

    public int Order => 5;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "CPU", "#F6E7CF"),
        new("gpu", "GPU", "#FF4A22"),
        new("background", "Background", "#17110F"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var owner = AlertWords.Owner(m);
        if (m.Cpu is { } cpu && m.Gpu is { } gpu)
        {
            Block(c, m, p, cpu, m.CpuLoad, p["cpu"], 0, 240, cpu == owner);
            Block(c, m, p, gpu, m.GpuLoad, p["gpu"], 240, 240, gpu == owner);
            if (cpu.IsTrouble && gpu.IsTrouble)
            {
                c.Rect(238, 0, 4, 480, p["background"]); // two alarm colours would run into one
            }
        }
        else
        {
            var only = m.Cpu ?? m.Gpu ?? m.Main;
            Block(c, m, p, only, only == m.Cpu ? m.CpuLoad : only == m.Gpu ? m.GpuLoad : null, only == m.Gpu ? p["gpu"] : p["cpu"], 0, 480, only == owner);
            owner = only == owner ? null : owner;
        }

        // What concerns neither block: a label between the names and the numbers.
        var ground = p["background"];
        if (m.Notice.Length > 0)
        {
            Label(c, 330, m.Notice, PumpDisplayState.NoReading, p["cpu"], ArtPalette.InkOn(p["cpu"]));
        }
        else if (m.Alert is { } alert && owner is not null && owner != m.Cpu && owner != m.Gpu)
        {
            var colour = ArtPalette.ForState(alert.State, p["cpu"], ground);
            Label(c, 89, alert.Text, alert.State, colour, ArtPalette.InkOn(colour));
        }
    }

    private static void Label(IArtCanvas c, double y, string text, PumpDisplayState state, Rgba colour, Rgba ink)
    {
        var style = new ArtText(ArtFont.InterSemiBold, 22, ink) { MaxWidth = 380 };
        var mark = state == PumpDisplayState.NoReading ? 0 : 32;
        var width = Math.Min(380, ArtFonts.Measure(text, style)) + mark;
        c.Rect(240 - (width / 2) - 16, y, width + 32, 38, colour);
        c.Mark(state, 240 - (width / 2), y + 7, 24, ink);
        c.Text(text, 240 - (width / 2) + mark, y + 27, style);
    }

    private static void Block(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue value, ArtReading? load, Rgba own, double x, double width, bool isOwner)
    {
        var ground = p["background"];
        var isCritical = value.State == PumpDisplayState.Critical;
        var pulse = m.Motion.Pulse(value.State);
        var colour = ArtPalette.ForState(value.State, own, ground);
        colour = isCritical ? colour.Darker(0.12 * pulse) : value.IsTrouble ? colour.Lighter(0.09 * pulse) : colour;

        // Without a load the block is as high as the temperature on it.
        var share = !value.HasValue ? 0 : Math.Clamp(load is null ? value.Fraction : load.Share ?? 0, 0, 1);
        var top = 480 * (1 - share);
        var flow = value.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow;
        var (above, below) = Parts(x, width, top, (0.6 * m.Motion.Seconds) + (Math.PI * flow));
        c.Fill(below, colour);
        if (share > 0)
        {
            var at = x - 160 + ((width + 440) * (((flow * 0.35) + (m.Motion.Seconds / 40)) % 1));
            var shine = Rgba.White;
            c.Fill(below, ArtPaint.Linear(at - 90, 0, at + 72, 60, new(0, shine.Alpha(0)), new(0.5, shine.Alpha(m.Motion.Seconds > 0 ? 0.2 : 0)), new(1, shine.Alpha(0))));
        }

        if (isCritical)
        {
            // Hazard stripes around what is too hot.
            var frame = ArtPath.Rect(x, 0, width, 14).Append(ArtPath.Rect(x, 466, width, 14));
            using (c.Clip(frame))
            {
                c.Fill(ArtPath.Rect(x, 0, width, 480), colour);
                using (c.Translate(x + (28 * Math.Sqrt(2) * (m.Motion.Seconds * 0.6 % 1)), 0))
                {
                    c.Stroke(Stripes, ground, 12);
                }
            }
        }

        // The ink on the block: the ground, white on the red of a critical limit.
        var ink = isCritical ? Rgba.White : colour.ContrastTo(ground) >= 2 ? ground : ArtPalette.InkOn(colour);
        if (top > 0)
        {
            using (c.Clip(above))
            {
                Write(c, m, value, load, colour.ContrastTo(ground) >= 2 ? colour : ArtPalette.InkOn(ground), x, width, isOwner);
            }
        }

        if (top < 480)
        {
            using (c.Clip(below))
            {
                Write(c, m, value, load, ink, x, width, isOwner);
            }
        }
    }

    /// <summary>What is above and below a block's edge: a level line at rest, a low wave while it moves, about where the reading is.</summary>
    private static (ArtPath Above, ArtPath Below) Parts(double x, double width, double top, double phase)
    {
        var height = Math.Min(6, 0.3 * Math.Min(top, 480 - top));
        if (height < 0.2 || phase == 0)
        {
            return (ArtPath.Rect(x, 0, width, top), ArtPath.Rect(x, top, width, 480 - top));
        }

        const int steps = 24;
        var edge = new ArtPoint[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var at = 2 * Math.PI * i / steps * (width / 240);
            edge[i] = new(x + (width * i / steps), top + (height * 0.5 * (Math.Sin(at + phase) - Math.Sin(at) + (0.5 * (Math.Sin((1.6 * at) - (0.7 * phase)) - Math.Sin(1.6 * at))))));
        }

        return (ArtPath.Polygon([new(x, 0), .. edge, new(x + width, 0)]), ArtPath.Polygon([new(x, 480), .. edge, new(x + width, 480)]));
    }

    /// <summary>Everything on a block in one colour.</summary>
    private static void Write(IArtCanvas c, ArtModel m, PumpDisplayValue value, ArtReading? load, Rgba ink, double x, double width, bool isOwner)
    {
        var middle = x + (width / 2);
        var isWide = width > 240;
        var bold = new ArtText(ArtFont.InterBold, 38, ink) { Spacing = -0.5 };
        var medium = bold with { Font = ArtFont.InterMedium };
        ArtRun[] title = [new(value.Name, bold), new(value.Unit, medium, Dx: 10)];
        var mark = value.IsTrouble ? 44 : 0;
        var taken = Math.Min(width - 48 - mark, ArtFonts.Measure(value.Name, bold) + 10 + ArtFonts.Measure(value.Unit, medium));
        c.Runs(middle - ((taken + mark) / 2) + mark, 76, ArtAnchor.Start, width - 48 - mark, title);
        c.Mark(value.State, middle - ((taken + mark) / 2) - 2, 44, 36, ink);

        if (isWide)
        {
            using (c.Transform(ArtMatrix.Translate(middle, 258).Around(ArtMatrix.Scale(1.36, 1.36))))
            {
                Numerals(c, value.Number, ink);
            }
        }
        else
        {
            using (c.Translate(middle, 244))
            {
                Numerals(c, value.Number, ink);
            }
        }

        if (isOwner && m.Alert is { } alert)
        {
            var (first, second) = AlertWords.TwoLines(alert.Text);
            var style = new ArtText(ArtFont.InterBold, 25, ink) { Anchor = ArtAnchor.Middle, MaxWidth = width - 40 };
            c.Text(first, middle, isWide ? 438 : 410, style);
            c.Text(second, middle, isWide ? 466 : 441, style);
        }
        else if (load is { HasValue: true })
        {
            c.Runs(middle, isWide ? 454 : 430, ArtAnchor.Middle, width - 32,
                new(load.Text, bold with { Size = 36 }), new("load", medium with { Size = 36 }, Dx: 9));
        }
    }

    /// <summary>A number about the point 0,0: two digits wide, narrower from three on.</summary>
    private static void Numerals(IArtCanvas c, string number, Rgba ink)
    {
        var signs = number.Where(s => char.IsAsciiDigit(s) || s is '—' or '-').ToArray();
        if (signs.Length == 0)
        {
            return;
        }

        var (width, gap, stem) = signs.Length switch
        {
            < 3 => (89d, 12d, 35d),
            3 => (58d, 8d, 23d),
            _ => ((190d - (6 * (signs.Length - 1))) / signs.Length, 6d, 15d),
        };
        var x = -((signs.Length * width) + ((signs.Length - 1) * gap)) / 2;
        foreach (var sign in signs)
        {
            var place = sign == '9'
                ? new ArtMatrix(-1, 0, 0, -1, x + width, DigitHeight / 2) // a 6 upside down
                : ArtMatrix.Translate(x, -DigitHeight / 2);
            using (c.Transform(place))
            {
                c.Fill(Digit(sign, width, stem), ink, evenOdd: true);
            }

            x += width + gap;
        }
    }

    /// <summary>A sign in a cell this wide and 212 high; its upright strokes are <paramref name="s"/> wide.</summary>
    private static ArtPath Digit(char sign, double w, double s)
    {
        const double h = DigitHeight, bar = 40;
        var f = w / 94;
        var r = w / 2; // outer corners
        var q = (w - (2 * s)) / 2; // inner corners
        var e = w - s; // the right stroke's inner edge
        var b = Math.Min(r, 30); // a bowl's corner
        var path = new ArtPath();
        ArtPath To(ArtPath at, double radius, bool clockwise, double x, double y) => at.ArcTo(radius, radius, 0, false, clockwise, x, y);
        void Hole(double top, double bottom)
        {
            To(path.MoveTo(s, top + q), q, true, w / 2, top);
            To(path, q, true, e, top + q).LineTo(e, bottom - q);
            To(path, q, true, w / 2, bottom);
            To(path, q, true, s, bottom - q).Close();
        }

        ArtPath Top()
        {
            To(path.MoveTo(0, r), r, true, w / 2, 0);
            return To(path, r, true, w, r);
        }

        ArtPath Bottom()
        {
            To(path.LineTo(w, h - r), r, true, w / 2, h);
            return To(path, r, true, 0, h - r);
        }

        // The open curve inside the foot of 3 and 5, then up to the bowl's inner corner.
        ArtPath Foot(double inner)
        {
            To(path.LineTo(0, 141).LineTo(s, 141).LineTo(s, h - bar - q), q, false, w / 2, h - bar);
            To(path, q, false, e, h - bar - q).LineTo(e, inner + q);
            return To(path, q, false, e - q, inner);
        }

        switch (sign)
        {
            case '0':
                Top();
                Bottom().Close();
                Hole(bar, h - bar);
                break;
            case '1':
                path.MoveTo(0, 38).LineTo((w / 2) - (s / 2) + 6, 0).LineTo((w / 2) + (s / 2) + 4, 0).LineTo((w / 2) + (s / 2) + 4, 170)
                    .LineTo(w, 170).LineTo(w, h).LineTo(0, h).LineTo(0, 170).LineTo((w / 2) - (s / 2) + 4, 170).LineTo((w / 2) - (s / 2) + 4, 52).LineTo(0, 76).Close();
                break;
            case '2':
                path.MoveTo(0, 72).LineTo(0, r);
                To(path, r, true, w / 2, 0);
                To(path, r, true, w, r).LineTo(w, 70).CubicTo(w, 92, 84 * f, 108, 70 * f, 126).LineTo(36 * f, 170).LineTo(w, 170).LineTo(w, h).LineTo(0, h)
                    .LineTo(0, 170).CubicTo(0, 158, 4 * f, 148, 12 * f, 138).LineTo(e - (12 * f), 94).CubicTo(e - (4 * f), 84, e, 76, e, 64).LineTo(e, bar + q);
                To(path, q, false, w / 2, bar);
                To(path, q, false, s, bar + q).LineTo(s, 72).Close();
                break;
            case '3':
                Top().LineTo(w, 88).LineTo(w - (9 * f), 103).LineTo(w, 118);
                Bottom();
                Foot(122).LineTo(s * 0.8, 122).LineTo(s * 0.8, 84).LineTo(e - q, 84);
                To(path, q, false, e, 84 - q).LineTo(e, bar + q);
                To(path, q, false, w / 2, bar);
                To(path, q, false, s, bar + q).LineTo(s, 72).LineTo(0, 72).Close();
                break;
            case '4':
                path.MoveTo(34 * f, 0).LineTo(78 * f, 0).LineTo(38 * f, 128).LineTo(e - (6 * f), 128).LineTo(e - (6 * f), 84).LineTo(w - (6 * f), 84)
                    .LineTo(w - (6 * f), 128).LineTo(w, 128).LineTo(w, 170).LineTo(w - (6 * f), 170).LineTo(w - (6 * f), h).LineTo(e - (6 * f), h)
                    .LineTo(e - (6 * f), 170).LineTo(0, 170).LineTo(0, 128).Close();
                break;
            case '5':
                path.MoveTo(0, 0).LineTo(w - (5 * f), 0).LineTo(w - (5 * f), 42).LineTo(s, 42).LineTo(s, 80).LineTo(w - b, 80);
                To(path, b, true, w, 80 + b);
                Bottom();
                Foot(120).LineTo(0, 120).Close();
                break;
            case '6' or '9':
                path.MoveTo(w, 70).LineTo(w, r);
                To(path, r, false, w / 2, 0);
                To(path, r, false, 0, r).LineTo(0, h - r);
                To(path, r, false, w / 2, h);
                To(path, r, false, w, h - r).LineTo(w, 86 + b);
                To(path, b, false, w - b, 86).LineTo(s, 86).LineTo(s, bar + q);
                To(path, q, true, w / 2, bar);
                To(path, q, true, e, bar + q).LineTo(e, 70).Close();
                Hole(122, h - bar);
                break;
            case '7':
                path.MoveTo(0, 0).LineTo(w, 0).LineTo(w, 44).LineTo(50 * f, h).LineTo(4 * f, h).LineTo(47 * f, 44).LineTo(0, 44).Close();
                break;
            case '8':
                Top().LineTo(w, 88).LineTo(w - (9 * f), 103).LineTo(w, 118);
                Bottom().LineTo(0, 118).LineTo(9 * f, 103).LineTo(0, 88).Close();
                Hole(bar, 86);
                Hole(120, h - bar);
                break;
            default:
                path.Append(ArtPath.Rect(4 * f, (h - bar) / 2, w - (8 * f), bar));
                break;
        }

        return path;
    }
}
