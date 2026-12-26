namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A superbike's rev counter: slats that sweep up and out to the right fill with the graphics card's load, a slim line inside them with
/// the processor's; one huge slanted temperature. A light runs along both, faster with more load.
/// </summary>
internal sealed class RedlineDesign : IArtDesign
{
    private const int Slats = 60;
    private const double RedFrom = 0.865;
    private const double LineGap = 15;

    private static readonly ArtPath Guide = ArtPath.Parse("M66 452C30 214 148 122 440 108");
    private static readonly (ArtPoint Point, double X, double Y)[] Way = Walk();
    private static readonly ArtPath[] SlatPaths = [.. Enumerable.Range(0, Slats).Select(Slat)];
    private static readonly ArtPath[] Outlines = [new(), .. Enumerable.Range(1, Slats).Select(Outline)];
    private static readonly ArtPath InnerLine = ArtPath.Polyline(Way.Select(w => new ArtPoint(w.Point.X - (w.Y * LineGap), w.Point.Y + (w.X * LineGap))));

    // The big numbers are a little wider than the typeface has them.
    private static readonly double BigStretch = 226 / ArtFonts.Measure("74", new(ArtFont.InterBoldItalic, 200, Rgba.White));
    private static readonly double SmallStretch = 91 / ArtFonts.Measure("72", new(ArtFont.InterBoldItalic, 82, Rgba.White));

    public string Id => "opus-redline";

    public string Name => "Opus Redline";

    public string Group => "Opus";

    public int Order => 7;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Background", "#04060C"),
        new("sweep", "Sweep", "#12A5FF"),
        new("redline", "Red zone", "#FF3347"),
        new("cpu", "Inner line", "#7FDCFF"),
        new("numbers", "Numbers", "#FFFFFF"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(374, 10, 480,
        new(0, p.Follow("#3A0713", "redline", "background", 0.15)), new(0.38, p.Follow("#0D0A18", "background")), new(1, p["background"]));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        // The graphics card is the hero in a game; without one, the main reading.
        var hero = m.Gpu ?? m.Main;
        var second = hero == m.Main ? null : m.Main;
        var ground = p["background"];
        var numbers = p["numbers"];
        var muted = p.Readable(p.Follow("#C3CDE2", "numbers"), ground, 4.5);

        // The sweep shows a load; where there is none, the temperature itself.
        var load = LoadOf(m, hero);
        var isTemperature = load is null;
        var flow = hero.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow;
        DrawSweep(c, m, p, load?.Share ?? (isTemperature ? hero.Fraction : 0), flow, isTemperature && hero.IsTrouble ? hero.State : PumpDisplayState.Normal);

        if (second is not null)
        {
            var secondLoad = LoadOf(m, second);
            var share = Math.Clamp(secondLoad?.Share ?? (secondLoad is null ? second.Fraction : 0), 0, 1);
            c.Stroke(InnerLine, p.Follow("#24324F", "cpu", "background", 0.5), 7);
            if (share > 0)
            {
                c.Stroke(InnerLine.Part(0, share), secondLoad is null ? ArtPalette.ForState(second.State, p["cpu"], ground) : p["cpu"], 7);

                // A short light runs up the line, faded in at its start and out at its end.
                var run = m.Motion.CpuFlow % 1;
                var strength = m.Notice.Length > 0 ? 0 : Math.Sin(Math.PI * run) * 0.8;
                if (strength > 0.01)
                {
                    var at = share * run;
                    c.Stroke(InnerLine.Part(Math.Max(0, at - 0.03), Math.Min(share, at + 0.03)), Rgba.White.Alpha(strength), ArtStroke.Round(4));
                }
            }
        }

        DrawHero(c, m, p, hero, load);
        c.Line(128, 360, 452, 360, p.Follow("#33415F", "background"), 2);
        if (second is not null)
        {
            DrawSecond(c, m, p, second, LoadOf(m, second));
        }
        else
        {
            c.Text(m.Time, 124, 444, new(ArtFont.InterBoldItalic, 64, numbers) { MaxWidth = m.AmPm.Length > 0 ? 160 : 190 });
        }

        DrawCorner(c, m, p, second is null, numbers, muted);
    }

    private static ArtReading? LoadOf(ArtModel m, PumpDisplayValue value) => value.Part switch
    {
        PumpDisplayPart.Gpu => m.GpuLoad,
        PumpDisplayPart.Cpu => m.CpuLoad,
        _ => null,
    };

    private static void DrawSweep(IArtCanvas c, ArtModel m, ArtPalette p, double share, double flow, PumpDisplayState state)
    {
        var ground = p["background"];
        var isTrouble = state is PumpDisplayState.Warning or PumpDisplayState.Critical;
        Rgba Own(double t) => isTrouble ? ArtPalette.ForState(state, ground, ground).Lighter(0.12 * (t - 0.5)) : SlatColour(p, t);
        var filled = Math.Clamp(share, 0, 1) * Slats;
        var lit = (int)Math.Ceiling(filled - 0.02);
        if (lit > 0)
        {
            c.Glow(Outlines[lit], GlowPaint(Own), 0, 38, 0.3 + (0.08 * m.Motion.Wave(4)) + (0.12 * m.Motion.Pulse(state)));
        }

        // The running light starts and ends beyond the lit slats, so it never pops; the last two slats glow softly.
        var light = (((flow % 1) * 1.36) - 0.18) * filled;
        var width = 0.055 * Math.Max(filled, 1);
        var shine = m.Notice.Length > 0 ? 0 : 0.55;

        for (var i = 0; i < Slats; i++)
        {
            var colour = Own((i + 0.5) / Slats);
            if (i >= lit)
            {
                c.Fill(SlatPaths[i], colour.Alpha(0.26));
                continue;
            }

            var away = (i + 0.5 - light) / width;
            var brighter = shine * Math.Exp(-away * away / 2);
            if (i >= lit - 2)
            {
                brighter = Math.Max(brighter, 0.4 * m.Motion.Wave(2.2));
            }

            // The last slat comes up as the load reaches it.
            c.Fill(SlatPaths[i], colour.Mix(Rgba.White, brighter).Alpha(0.26 + (0.74 * Math.Clamp(filled - i, 0, 1))));
        }
    }

    private static void DrawHero(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue hero, ArtReading? load)
    {
        var ground = p["background"];
        var numbers = p["numbers"];
        var isLong = hero.Number.Length > 2;
        var size = isLong ? 138 : 200;
        var top = 339 - ArtFonts.CapHeight(ArtFont.InterBoldItalic, size);
        var pulse = m.Motion.Pulse(hero.State);
        var colour = ArtPalette.ForState(hero.State, numbers, ground).Mix(Rgba.White, 0.3 * pulse);
        var paint = !hero.HasValue ? (ArtPaint)p.Follow("#6B7A96", "numbers")
            : ArtPaint.Linear(0, 339 - (size * 0.67), 0, 350, new(0, colour), new(1, hero.IsTrouble ? colour.Darker(0.1) : p.Follow("#B4C6DE", "numbers")));
        Wide(c, hero.Number, 160, 339, size, BigStretch, isLong ? 212 : 226, paint, hero.State == PumpDisplayState.Critical ? colour.Alpha(0.45 + (0.55 * pulse)) : (Rgba?)null);
        var isRound = hero.Unit is "°C" or "°F";
        if (isRound && hero.HasValue)
        {
            c.Stroke(ArtPath.Circle(414, top + 15.5, 12), hero.IsTrouble ? colour : p["redline"], 7);
        }

        // Load and name stand on one another at the right; a passed limit puts its sign above them.
        c.Mark(hero.State, 398, isLong ? 170 : 233, 44, colour);
        if (load is not null)
        {
            c.Text(load.Text, 454, 307, new ArtText(ArtFont.InterBoldItalic, 27, load.HasValue ? numbers : p.Follow("#C3CDE2", "numbers")) { MaxWidth = 62 }.End);
        }

        c.Text(hero.Name, 454, 339, new ArtText(ArtFont.InterBoldItalic, 27, hero.IsTrouble ? colour : p.Readable(p.Follow("#FF5A66", "redline"), ground, 4.5)) { MaxWidth = 78 }.End);
    }

    private static void DrawSecond(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue second, ArtReading? load)
    {
        var ground = p["background"];
        var numbers = p["numbers"];
        var isLong = second.Number.Length > 2;
        var size = isLong ? 58 : 82;
        var pulse = m.Motion.Pulse(second.State);
        var colour = ArtPalette.ForState(second.State, numbers, ground).Mix(Rgba.White, (second.State == PumpDisplayState.Critical ? 0.5 : 0.35) * pulse);
        var own = second.IsTrouble ? colour : p.Readable(p["cpu"], ground, 4.5);
        Wide(c, second.Number, 118, 444, size, SmallStretch, 91, second.HasValue ? colour : p.Follow("#6B7A96", "numbers"));
        if (second.IsTrouble)
        {
            c.Mark(second.State, 213, 379, 27, colour);
        }
        else if (second.HasValue && second.Unit is "°C" or "°F")
        {
            c.Stroke(ArtPath.Circle(225, 444 - ArtFonts.CapHeight(ArtFont.InterBoldItalic, size) + 7.3, 5.5), own, 3.6);
        }

        c.Text(second.Name, 243, 444, new(ArtFont.InterBoldItalic, 26, own) { MaxWidth = 70 });
        if (load is not null)
        {
            c.Text(load.Text, 249, 411, new(ArtFont.InterBoldItalic, 26, load.HasValue ? numbers : p.Follow("#C3CDE2", "numbers")));
        }
    }

    /// <summary>The lower right corner: what is wrong in two lines, or the pump, or the clock.</summary>
    private static void DrawCorner(IArtCanvas c, ArtModel m, ArtPalette p, bool hasTime, Rgba numbers, Rgba muted)
    {
        var words = m.Notice.Length > 0 ? m.Notice : m.Alert?.Text ?? "";
        if (m.Gpu is not null && m.Main.IsTrouble && words.StartsWith("Warns ", StringComparison.Ordinal))
        {
            words = $"{m.Main.Name} w{words[1..]}"; // the main reading isn't the big one here
        }

        if (words.Length > 0)
        {
            var colour = m.Notice.Length == 0 && m.Alert is { } alert ? ArtPalette.ForState(alert.State, numbers, p["background"]) : numbers;
            var style = new ArtText(ArtFont.InterBoldItalic, 24, colour) { MaxWidth = 132 }.End;
            var (first, rest) = InTwo(words);
            if (Smaller() < 17.95)
            {
                (first, rest) = InTwo(AlertWords.Fitting(words, style with { MaxWidth = 1 })); // the red says "critical" too
            }

            double Smaller() => Math.Min(ArtFonts.SizeOf(first, style), ArtFonts.SizeOf(rest, style));
            style = style with { Size = Smaller() };
            var width = c.Text(first, 452, 411, style);
            c.Text(rest, 452, 444, style);
            if (m.Alert is { } limit && width <= 95 && AlertWords.Owner(m) is { Part: PumpDisplayPart.Coolant or PumpDisplayPart.Pump })
            {
                c.Mark(limit.State, 452 - width - 33, 389, 26, colour); // it has no other place here
            }
        }
        else if (m.Pump is { } pump && pump != m.Main)
        {
            c.Text(pump.Number, 452, 411, new ArtText(ArtFont.InterBoldItalic, 34, numbers) { MaxWidth = 122 }.End);
            c.Text($"Pump {pump.Unit}", 450, 444, new ArtText(ArtFont.InterBoldItalic, 24, muted) { MaxWidth = 130 }.End);
        }
        else if (!hasTime)
        {
            c.Text(m.FullTime, 452, 444, new ArtText(ArtFont.InterBoldItalic, 30, numbers) { MaxWidth = 126 }.End);
        }
        else
        {
            var (day, date) = InTwo(m.Date);
            c.Text(day.TrimEnd(','), 452, 411, new ArtText(ArtFont.InterBoldItalic, 26, numbers) { MaxWidth = 130 }.End);
            c.Text(date, 452, 444, new ArtText(ArtFont.InterBoldItalic, 26, muted) { MaxWidth = 130 }.End);
        }
    }

    private static void Wide(IArtCanvas c, string text, double x, double y, double size, double stretch, double maxWidth, ArtPaint paint, Rgba? glow = null)
    {
        using (c.Transform(new(stretch, 0, 0, 1, x, 0)))
        {
            var style = new ArtText(ArtFont.InterBoldItalic, size, paint) { MaxWidth = (maxWidth + 2) / stretch };
            if (glow is { } light)
            {
                c.GlowText(text, 0, y, style, light, 26, 0.6 * light.A);
            }

            c.Text(text, 0, y, style);
        }
    }

    /// <summary>Two lines of about the same length.</summary>
    private static (string First, string Second) InTwo(string text)
    {
        var at = Enumerable.Range(0, text.Length).Where(i => text[i] == ' ' && !(i + 1 < text.Length && text[i + 1] == '°'))
            .OrderBy(i => Math.Abs(i - (text.Length / 2.0))).DefaultIfEmpty(-1).First();
        return at < 0 ? (text, "") : (text[..at], text[(at + 1)..]);
    }

    private static Rgba SlatColour(ArtPalette p, double t)
    {
        if (t > RedFrom)
        {
            return p.Follow("#FF3B30", "redline").Mix(p.Follow("#FF1230", "redline"), (t - RedFrom) / (1 - RedFrom));
        }

        var (low, middle, high, top) = (p.Follow("#0B3CFF", "sweep"), p["sweep"], p.Follow("#8FE6FF", "sweep"), p["numbers"]);
        return t < 0.45 ? low.Mix(middle, t / 0.45) : t < 0.75 ? middle.Mix(high, (t - 0.45) / 0.3) : high.Mix(top, (t - 0.75) / (RedFrom - 0.75));
    }

    /// <summary>The slats' colours along the straight line from the first to the last, for their common glow.</summary>
    private static ArtPaint GlowPaint(Func<double, Rgba> colour)
    {
        var (from, to) = (new ArtPoint(60, 450), new ArtPoint(440, 70));
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        return ArtPaint.Linear(from.X, from.Y, to.X, to.Y, [.. new[] { 0, 0.25, 0.45, 0.75, 0.84, 0.91, 1 }.Select(t =>
        {
            var at = Way[(int)Math.Round(t * (Way.Length - 1))].Point;
            return new ArtStop(Math.Clamp((((at.X - from.X) * dx) + ((at.Y - from.Y) * dy)) / ((dx * dx) + (dy * dy)), 0, 1), colour(t));
        })]);
    }

    private static double Height(int slat) => 16 + (66 * Math.Pow((slat + 0.5) / Slats, 1.25));

    /// <summary>Four steps for each slat, the last one's end too, with the direction there.</summary>
    private static (ArtPoint Point, double X, double Y)[] Walk() => [.. Enumerable.Range(0, (Slats * 4) + 1).Select(i =>
    {
        var (point, angle) = Guide.At(Guide.Length * i / (Slats * 4));
        var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
        return (point, cos, sin);
    })];

    private static ArtPoint Beside(double step, double height)
    {
        var i = (int)step;
        var (a, b) = (Way[i], Way[Math.Min(i + 1, Way.Length - 1)]);
        var x = a.Point.X + ((b.Point.X - a.Point.X) * (step - i));
        var y = a.Point.Y + ((b.Point.Y - a.Point.Y) * (step - i));
        return new(x + (a.Y * height) + (a.X * 0.32 * height), y - (a.X * height) + (a.Y * 0.32 * height));
    }

    private static ArtPath Slat(int i) =>
        ArtPath.Polygon(Beside(i * 4, 0), Beside(i * 4, Height(i)), Beside((i * 4) + 2.6, Height(i)), Beside((i * 4) + 2.6, 0));

    private static ArtPath Outline(int slats) => ArtPath.Polyline(
        Enumerable.Range(0, slats).Where(i => i % 4 == 0).Select(i => Beside(i * 4, 0)).Append(Beside(((slats - 1) * 4) + 2.6, 0))
            .Append(Beside(((slats - 1) * 4) + 2.6, Height(slats - 1)))
            .Concat(Enumerable.Range(0, slats).Where(i => i % 4 == 0).Reverse().Select(i => Beside(i * 4, Height(i)))), isClosed: true);
}
