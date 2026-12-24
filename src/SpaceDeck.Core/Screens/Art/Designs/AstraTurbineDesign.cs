namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A ring of fifty blades that light up clockwise with the main temperature, from ember red to white heat. Two soft lights turn
/// over the blades with the pump.
/// </summary>
internal sealed class AstraTurbineDesign : IArtDesign
{
    private const int Vanes = 50;
    private const double Cell = 96;

    /// <summary>How hot each of 36 lit blades looks: 0 = ember, 1 = flame, 2 = gold, 3 = the numbers' white.</summary>
    private static readonly double[] Heat =
    [
        0.01, 0.11, 0.23, 0.36, 0.49, 0.61, 0.72, 0.82, 0.91, 1,
        1.055, 1.112, 1.169, 1.226, 1.283, 1.34, 1.397, 1.454, 1.511, 1.568, 1.625, 1.682, 1.739, 1.796, 1.853, 1.925, 2,
        2.055, 2.115, 2.18, 2.255, 2.34, 2.43, 2.54, 2.68, 2.91,
    ];

    /// <summary>Upright blades about 0, 0; the first and last five lean less, so that the ring ends in straight edges.</summary>
    private static readonly ArtPath Blade = ArtPath.Parse("M-20.33-158.70Q-11-188 9.71-213.78A214 214 0 0 1 27.56-212.22Q5.7-186-7.54-159.82A160 160 0 0 0-20.33-158.70Z");

    private static readonly ArtPath[] FirstBlades =
    [
        ArtPath.Parse("M-5.5-159.92Q-6.7-159.9-6.05-161.6Q-3.6-189.5 9.71-213.78A214 214 0 0 1 27.56-212.22Q11.3-186.5 3.63-159.96A160 160 0 0 0-5.5-159.92Z"),
        ArtPath.Parse("M-9.21-159.73Q-5.4-188.5 9.71-213.78A214 214 0 0 1 27.56-212.22Q9.9-186.4.84-160A160 160 0 0 0-9.21-159.73Z"),
        ArtPath.Parse("M-12-159.55Q-6.8-188.4 9.71-213.78A214 214 0 0 1 27.56-212.22Q8.5-186.3-1.95-159.99A160 160 0 0 0-12-159.55Z"),
        ArtPath.Parse("M-14.78-159.32Q-8.2-188.3 9.71-213.78A214 214 0 0 1 27.56-212.22Q7.1-186.2-4.75-159.93A160 160 0 0 0-14.78-159.32Z"),
        ArtPath.Parse("M-17.56-159.03Q-9.6-188.15 9.71-213.78A214 214 0 0 1 27.56-212.22Q5.7-186-7.54-159.82A160 160 0 0 0-17.56-159.03Z"),
    ];

    private static readonly ArtPath[] LastBlades =
    [
        ArtPath.Parse("M-20.33-158.70Q-11-188 9.71-213.78A214 214 0 0 1 23.85-212.67Q4.3-186.2-7.54-159.82A160 160 0 0 0-20.33-158.70Z"),
        ArtPath.Parse("M-20.33-158.70Q-12.4-188.15 5.98-213.92A214 214 0 0 1 20.14-213.05Q2.9-186.4-7.54-159.82A160 160 0 0 0-20.33-158.70Z"),
        ArtPath.Parse("M-20.33-158.70Q-13.8-188.3 2.24-213.99A214 214 0 0 1 16.42-213.37Q1.5-186.6-7.54-159.82A160 160 0 0 0-20.33-158.70Z"),
        ArtPath.Parse("M-20.33-158.70Q-15.2-188.45-1.49-213.99A214 214 0 0 1 12.69-213.62Q.1-186.8-7.54-159.82A160 160 0 0 0-20.33-158.70Z"),
        ArtPath.Parse("M-19.1-158.86Q-20.45-158.7-20.14-160.12Q-16.4-188.6-5.23-213.94A214 214 0 0 1 7.6-213.86Q9.13-213.8 8.54-212.3Q-1.8-186.1-7.28-161.12Q-7.58-159.78-8.9-159.75A160 160 0 0 0-19.1-158.86Z"),
    ];

    /// <summary>Every blade in its place about 0, 0.</summary>
    private static readonly ArtPath[] Placed = [.. Enumerable.Range(0, Vanes).Select(i => Shape(i).Moved(ArtMatrix.Rotate(Turn(i))))];

    /// <summary>The first so many blades as one shape, the others as one, and the bright edges of the first.</summary>
    private static readonly ArtPath[] Lit = [.. Enumerable.Range(0, Vanes + 1).Select(n => Joined(Placed.Take(n)))];
    private static readonly ArtPath[] Unlit = [.. Enumerable.Range(0, Vanes + 1).Select(n => Joined(Placed.Skip(n)))];
    private static readonly ArtPath[] LitEdges =
    [
        .. Enumerable.Range(0, Vanes + 1).Select(n => Joined(Enumerable.Range(5, Vanes - 10).Where(i => i < n)
            .Select(i => ArtPath.Parse("M-19.35-159.86Q-10.25-188 10.35-212.87").Moved(ArtMatrix.Rotate(Turn(i)))))),
    ];

    private static readonly ArtPath LeadingEdge = ArtPath.Parse("M-19.4-160Q-10.7-187.7 10.25-212.8");
    private static readonly ArtPath ChipBody = ArtPath.RoundRect(-10, -10, 20, 20, 3);
    private static readonly ArtPath ChipLegs = ArtPath.Parse("M-5-14V-10M5-14V-10M-5 10V14M5 10V14M-14-5H-10M-14 5H-10M10-5H14M10 5H14");
    private static readonly ArtPath ChipCore = ArtPath.RoundRect(-4.5, -4.5, 9, 9, 1.1);
    private static readonly ArtPath NarrowOne = ArtPath.Parse("M0 22L24 0H42V140H17V36L0 50Z");
    private static readonly ArtPath Dash = ArtPath.Parse("M12 58H188V82H12Z");
    private static readonly ArtPath WarmLight = ArtPath.Ellipse(317, 113, 231, 174);
    private static readonly ArtPath RedLight = ArtPath.Ellipse(73, 307, 133, 188);
    private static readonly ArtPath Core = ArtPath.Circle(240, 242, 162);

    private static readonly ArtPath[] Digits =
    [
        ArtPath.Parse("M48 0C82 0 96 23 96 70C96 117 82 140 48 140C14 140 0 117 0 70C0 23 14 0 48 0ZM48 28C34 28 31 41 31 70C31 99 34 112 48 112C62 112 65 99 65 70C65 41 62 28 48 28Z"),
        ArtPath.Parse("M8 25L45 0H76V140H42V36L8 57Z"),
        ArtPath.Parse("M0 48C1 18 19 0 49 0C77 0 95 16 95 42C95 62 85 74 68 88L40 111H96V140H0V114L49 72C59 63 65 56 65 46C65 35 59 29 48 29C37 29 32 36 31 48Z"),
        ArtPath.Parse("M1 42C3 15 20 0 49 0C76 0 94 14 94 37C94 52 87 62 74 68C89 73 96 84 96 100C96 125 77 140 48 140C19 140 1 125 0 97H31C32 107 38 113 49 113C59 113 65 107 65 98C65 87 58 82 45 82H34V57H45C57 57 63 52 63 42C63 33 58 27 48 27C38 27 33 32 32 42Z"),
        ArtPath.Parse("M48 0H83V83H96V110H83V140H52V110H0V84ZM52 44L28 83H52Z"),
        ArtPath.Parse("M6 0H91V28H33L31 52C37 48 44 45 53 45C80 45 96 63 96 91C96 121 77 140 47 140C20 140 2 125 0 99H31C33 108 38 113 48 113C59 113 65 105 65 92C65 79 59 72 48 72C40 72 35 75 31 81L1 76Z"),
        ArtPath.Parse("M95 39H64C62 31 57 27 49 27C36 27 30 38 30 60C36 53 44 49 55 49C80 49 96 66 96 93C96 121 77 140 49 140C16 140 0 117 0 73C0 25 17 0 50 0C76 0 92 14 95 39ZM48 75C37 75 31 82 31 94C31 106 37 113 48 113C59 113 65 106 65 94C65 82 59 75 48 75Z"),
        ArtPath.Parse("M0 0H96V27L45 140H9L59 30H0Z"),
        ArtPath.Parse("M48 0C76 0 94 15 94 38C94 51 87 62 76 68C89 74 96 85 96 100C96 125 77 140 48 140C19 140 0 125 0 100C0 85 7 74 20 68C9 62 2 51 2 38C2 15 20 0 48 0ZM48 26C38 26 32 32 32 42C32 52 38 58 48 58C58 58 64 52 64 42C64 32 58 26 48 26ZM48 81C37 81 31 87 31 98C31 109 37 115 48 115C59 115 65 109 65 98C65 87 59 81 48 81Z"),
        ArtPath.Parse("M95 39H64C62 31 57 27 49 27C36 27 30 38 30 60C36 53 44 49 55 49C80 49 96 66 96 93C96 121 77 140 49 140C16 140 0 117 0 73C0 25 17 0 50 0C76 0 92 14 95 39ZM48 75C37 75 31 82 31 94C31 106 37 113 48 113C59 113 65 106 65 94C65 82 59 75 48 75Z").Moved(new(-1, 0, 0, -1, 96, 140)),
    ];

    public string Id => "astra-turbine";

    public string Name => "Astra Turbine";

    public string Group => "Astra";

    public int Order => 13;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("flame", "Flame", "#FF5005"),
        new("gold", "Glow", "#FFBE24"),
        new("ember", "Ember", "#E81738"),
        new("numbers", "Numbers", "#FFFDF7"),
        new("background", "Background", "#050506"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var (ground, ivory) = (p["background"], p["numbers"]);
        var main = m.Main;
        var isCritical = main.State == PumpDisplayState.Critical;
        var alarm = AstraFigures.Pulsing(ArtPalette.ForState(main.State, ivory, ground), main.State, m.Motion);
        Rgba[] heat = isCritical
            ? [alarm.Darker(0.26), alarm.Darker(0.1), alarm, alarm.Lighter(0.24)]
            : [p["ember"], p["flame"], p["gold"], ivory];

        var share = main.HasValue ? main.Fraction : 0;
        var warmth = Math.Min(1, share / 0.72);
        c.Fill(WarmLight, ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, heat[1].Alpha(0.145 * warmth)), new(0.56, heat[1].Alpha(0.06 * warmth)), new(1, heat[1].Alpha(0))));
        c.Fill(RedLight, ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, heat[0].Alpha(0.16 * warmth)), new(1, heat[0].Alpha(0))));
        c.Fill(Core, ArtPaint.Radial(240, 242, 162, new(0, ground.Alpha(0.83)), new(0.67, ground.Alpha(0.64)), new(1, ground.Alpha(0))));

        using (c.Translate(240, 242))
        {
            Rotor(c, share, heat, ground, ivory, main.HasValue ? m.Motion : default);
        }

        Label(c, main, p, alarm);
        Number(c, main, alarm);
        Recess(c, m, p);
    }

    private static void Rotor(IArtCanvas c, double share, Rgba[] heat, Rgba ground, Rgba ivory, ArtMotion motion)
    {
        var lit = Math.Round(share * Vanes, 3);
        var full = (int)lit;
        var part = lit - full;
        Rgba HeatAt(double vane)
        {
            var at = lit <= 1 ? Heat.Length - 1 : Math.Clamp(vane / (lit - 1), 0, 1) * (Heat.Length - 1);
            var low = (int)at;
            var value = Heat[low] + ((Heat[Math.Min(low + 1, Heat.Length - 1)] - Heat[low]) * (at - low));
            var step = Math.Min((int)value, heat.Length - 2);
            return heat[step].Mix(heat[step + 1], value - step);
        }

        // The light around the lit blades: in pieces, so that its colour can follow the ring.
        const double start = 123;
        var sweep = Math.Max(0, lit - 1) * 6;
        var pieces = (int)Math.Ceiling(sweep / 70);
        for (var i = 0; i < pieces; i++)
        {
            var (from, to) = (sweep * i / pieces, sweep * (i + 1) / pieces);
            var (a, b) = (ArtPath.On(0, 0, 187, start + from), ArtPath.On(0, 0, 187, start + to));
            ArtPaint light = ArtPaint.Linear(a.X, a.Y, b.X, b.Y, new(0, HeatAt(from / 6)), new(0.5, HeatAt((from + to) / 12)), new(1, HeatAt(to / 6)));
            var arc = ArtPath.Arc(0, 0, 187, start + from, start + to);
            foreach (var (width, opacity) in new[] { (108d, 0.024), (90, 0.042), (76, 0.068), (64, 0.095), (52, 0.14) })
            {
                c.Stroke(arc, light.Fainter(opacity), width);
            }
        }

        ArtPaint carbon = ArtPaint.Radial(0, 0, 214, new(0.7383, ivory.Alpha(0.045)), new(0.7540, ivory.Alpha(0.079)), new(0.8561, ivory.Alpha(0.13)), new(0.9869, ivory.Alpha(0.17)), new(1.0000, ivory.Alpha(0.245)));

        // The rotor seems to turn: the light goes round, the lit part stays where the reading is.
        var presence = AstraFigures.Presence(motion);
        void Sheen(int vane, double strength)
        {
            var behind = ((((motion.PumpTurns * 360) - (6 * vane)) % 180) + 180) % 180; // two lights, half a turn apart
            var light = behind < 12 ? 1 - (behind / 12) is var rise ? 1 - (rise * rise) : 0
                : 1 - ((behind - 12) / 62) is > 0 and var fall ? fall * fall : 0;
            if (light * presence > 0.02)
            {
                c.Fill(Placed[vane], ivory.Alpha(strength * light * presence));
            }
        }

        c.Fill(Unlit[full], ground);
        c.Fill(Unlit[full], carbon);
        for (var i = full; i < Vanes; i++)
        {
            Sheen(i, 0.13);
        }

        // The white light about the foremost blade; between two blades it passes from one to the next.
        void Halo(int vane, double strength)
        {
            if (vane is < 0 or >= Vanes || strength < 0.02)
            {
                return;
            }

            strength *= 1 + (0.7 * motion.Wave(4));
            foreach (var (width, opacity) in new[] { (29d, 0.025), (18, 0.055), (10, 0.105), (5, 0.17) })
            {
                c.Stroke(Placed[vane], heat[3].Alpha(opacity * strength), ArtStroke.Round(width));
            }
        }

        Halo(full - 1, 1 - part);
        Halo(full, part);

        ArtPaint metal = ArtPaint.Radial(0, 0, 214, new(0.7383, ground.Alpha(0.28)), new(0.7619, ground.Alpha(0.105)), new(0.8325, ground.Alpha(0)), new(0.9267, ivory.Alpha(0)), new(0.9856, ivory.Alpha(0.15)), new(1.0000, ivory.Alpha(0.42)));
        for (var i = 0; i < full; i++)
        {
            c.Fill(Placed[i], HeatAt(i));
        }

        c.Fill(Lit[full], metal);
        for (var i = 0; i < full; i++)
        {
            Sheen(i, 0.4);
        }

        c.Stroke(LitEdges[full], ivory.Alpha(0.29), 1.05);
        if (full > 0)
        {
            using (c.Rotate(Turn(full - 1)))
            {
                c.Stroke(LeadingEdge, heat[3].Alpha(0.95 * (1 - part)), 2.2);
            }
        }

        // The blade that is on its way: half as bright halfway, so that it comes and goes softly.
        if (part > 0.02 && full < Vanes)
        {
            c.Fill(Placed[full], heat[3].Alpha(part * 0.97));
            c.Fill(Placed[full], metal.Fainter(part));
        }
    }

    private static double Turn(int vane) => -147 + (6 * vane);

    private static ArtPath Shape(int vane) => vane < 5 ? FirstBlades[vane] : vane >= Vanes - 5 ? LastBlades[vane - (Vanes - 5)] : Blade;

    private static ArtPath Joined(IEnumerable<ArtPath> paths) => paths.Aggregate(new ArtPath(), (all, path) => all.Append(path));

    private static void Label(IArtCanvas c, PumpDisplayValue main, ArtPalette p, Rgba alarm)
    {
        var style = new ArtText(ArtFont.InterBold, 32, main.IsTrouble ? alarm : p["numbers"]) { Spacing = 3.8, MaxWidth = 170 };
        var text = main.Name.ToUpperInvariant();
        var left = 238 - ((35 + ArtFonts.Measure(text, style)) / 2);
        if (main.IsTrouble)
        {
            c.Mark(main.State, left - 5, 115, 36, alarm);
        }
        else if (main.Part is PumpDisplayPart.Cpu or PumpDisplayPart.Gpu)
        {
            var gold = p["gold"];
            using (c.Translate(left + 14, 134))
            using (c.Opacity(main.HasValue ? 1 : 0.5))
            {
                c.Stroke(ChipBody, gold, ArtStroke.Round(2.9));
                c.Stroke(ChipLegs, gold, ArtStroke.Round(2.9));
                c.Fill(ChipCore, gold);
            }
        }

        else
        {
            left -= 19;
        }

        c.Text(text, left + 39, 146, style);
    }

    private static void Number(IArtCanvas c, PumpDisplayValue main, Rgba colour)
    {
        if (!main.HasValue)
        {
            using (c.Translate(112, 175))
            {
                c.Fill(Dash, colour.Alpha(0.75));
                AstraFigures.Unit(c, main.Unit, 212, 0, 1, colour.Alpha(0.5));
            }

            return;
        }

        var isWide = main.Number is { Length: 3 } number && number[0] != '1';
        var cells = AstraFigures.Lay(main.Number, isWide ? 214 : 200, Cell, 8, 8, 42, out var scale);
        var end = AstraFigures.End(cells, scale);
        using (c.Translate(242 - ((end + 60) / 2), 175))
        {
            AstraFigures.Fill(c, cells, scale, Digits, NarrowOne, Cell, 140, ArtPaint.Linear(0, 0, 0, 140, new(0, colour), new(0.66, colour), new(1, colour.Alpha(0.94))));
            AstraFigures.Unit(c, main.Unit, end + 12, 0, 1, colour);
        }
    }

    /// <summary>The opening at the bottom: words when there is trouble, otherwise the clock speed, or else the time.</summary>
    private static void Recess(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var (ground, ivory) = (p["background"], p["numbers"]);
        if (m.Notice.Length > 0 || m.Alert is not null)
        {
            var state = m.Alert?.State ?? PumpDisplayState.NoReading;
            var colour = ArtPalette.ForState(state, ivory, ground);
            var (first, second) = AstraFigures.InTwo(m.Notice.Length > 0 ? m.Notice : m.Alert!.Text);
            var style = new ArtText(ArtFont.InterSemiBold, 25, colour) { Anchor = ArtAnchor.Middle, MaxWidth = 166 };
            if (!m.Main.IsTrouble)
            {
                c.Mark(state, 224, 341, 34, AstraFigures.Pulsing(colour, state, m.Motion));
            }

            c.Text(first, 246, 408, style);
            c.Text(second, 246, 438, style);
            return;
        }

        var extra = m.Main.Part switch
        {
            PumpDisplayPart.Cpu => m.CpuClock ?? m.CpuPower ?? m.CpuLoad,
            PumpDisplayPart.Gpu => m.GpuClock ?? m.GpuPower ?? m.GpuLoad,
            _ => null,
        };
        var (number, unit) = extra is null ? (m.Time, m.AmPm) : (extra.Number, extra.Unit);
        c.Runs(240, 436, ArtAnchor.Middle, 160,
            new(number, new(ArtFont.InterSemiBold, 55, ivory) { Spacing = -1.8, EqualDigits = true }),
            new(unit, new(ArtFont.InterSemiBold, 31, ivory.Alpha(0.94)) { Spacing = -0.5 }, Dx: unit.Length > 0 ? 12 : 0, Dy: -1));
    }
}
