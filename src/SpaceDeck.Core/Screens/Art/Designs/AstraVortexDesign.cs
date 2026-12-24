using System.Collections.Concurrent;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A turbine of eighteen blades around a dark well with the coolant's temperature. The blades are as bright as the pump is fast;
/// a pump that stands still leaves them dark, but whole. They turn with it, under a light that stands still.
/// </summary>
internal sealed class AstraVortexDesign : IArtDesign
{
    /// <summary>The share of the pump's top speed at which the blades have the design's own colours.</summary>
    private const double UsualSpeed = 0.804;

    private static readonly ArtPath Crest = ArtPath.Parse("M0-144 A360 360 0 0 1 216-72");
    private static readonly ArtPath Crest2 = Crest.Moved(ArtMatrix.Rotate(2.7));
    private static readonly ArtPath Crest3 = Crest.Moved(ArtMatrix.Rotate(15.8));
    private static readonly ArtPath Vane = ArtPath.Parse("M0-144 A360 360 0 0 1 216-72 A227.684 227.684 0 0 1 227.603 6.219 A360 360 0 0 0 49.251-135.316 A144 144 0 0 0 0-144Z");
    private static readonly ArtPath Rotor = RotorPath();
    private static readonly ArtPath WellShine = ArtPath.Parse("M-140 19A141.3 141.3 0 0 0-65 125.5M140-19A141.3 141.3 0 0 0 65-125.5");
    private static readonly ArtPath Dash = ArtPath.Line(80, 60, 140, 60);
    private static readonly ArtPath Disc = ArtPath.Circle(0, 0, 227.7);
    private static readonly ArtPath Shade = ArtPath.Circle(0, 0, 228);
    private static readonly ArtPath Collar = ArtPath.Circle(0, 0, 160);
    private static readonly ArtPath Ring = ArtPath.Circle(0, 0, 144);
    private static readonly ArtPath WellDisc = ArtPath.Circle(0, 0, 145.5);
    private static readonly ArtPath Core = ArtPath.Circle(0, 0, 142.5);
    private static readonly ArtPath InnerLine = ArtPath.Circle(0, 0, 137.5);
    private static readonly ArtPath BloomFar1 = ArtPath.Circle(124, -121, 155);
    private static readonly ArtPath BloomFar2 = ArtPath.Circle(-124, 121, 155);
    private static readonly ArtPath BloomNear1 = ArtPath.Circle(113, -131, 124);
    private static readonly ArtPath BloomNear2 = ArtPath.Circle(-113, 131, 124);

    /// <summary>The digits as lines in a box of 88 × 120, to be stroked.</summary>
    private static readonly ArtPath[] Digits =
    [
        ArtPath.Parse("M44 8 C20 8 8 27 8 60 C8 93 20 112 44 112 C68 112 80 93 80 60 C80 27 68 8 44 8Z"),
        ArtPath.Parse("M24 32L57 8H61V112M28 112H88"),
        ArtPath.Parse("M9 35C11 17 24 8 44 8C66 8 79 19 79 36C79 53 67 64 51 77L10 108V112H86"),
        ArtPath.Parse("M10 27C15 14 27 8 44 8C64 8 77 18 77 34C77 49 64 57 45 57H35M45 57C66 57 80 66 80 84C80 101 65 112 43 112C25 112 12 105 8 90"),
        ArtPath.Parse("M65 120V8H60L8 78V82H88"),
        ArtPath.Parse("M79 8H17L12 56C22 49 32 46 44 46C66 46 80 59 80 79C80 99 66 112 43 112C25 112 13 105 8 91"),
        ArtPath.Parse("M76 23C69 13 60 8 46 8C20 8 8 29 8 64C8 95 20 112 45 112C66 112 80 98 80 78C80 59 67 46 46 46C27 46 13 57 9 73"),
        ArtPath.Parse("M3 8H80V12C54 44 37 81 34 120"),
        ArtPath.Parse("M44 8C24 8 12 18 12 33C12 49 25 58 44 58C63 58 76 49 76 33C76 18 64 8 44 8ZM44 58C22 58 8 68 8 85C8 102 22 112 44 112C66 112 80 102 80 85C80 68 66 58 44 58Z"),
        ArtPath.Parse("M12 97C19 107 28 112 42 112C68 112 80 91 80 56C80 25 68 8 43 8C22 8 8 22 8 42C8 61 21 74 42 74C61 74 75 63 79 47"),
    ];

    private static readonly ArtPath NarrowOne = ArtPath.Parse("M4 29L24 8H28V120");

    /// <summary>The numbers drawn so far with their right edges; there are only some two hundred temperatures.</summary>
    private static readonly ConcurrentDictionary<string, (ArtPath Path, double Right)> Numbers = new();

    public string Id => "astra-vortex";

    public string Name => "Astra Vortex";

    public string Group => "Astra";

    public int Order => 16;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("blades", "Blades", "#00B9CE"),
        new("shine", "Highlights", "#36F5DB"),
        new("shade", "Blade shadows", "#06285A"),
        new("numbers", "Numbers", "#F6FDFF"),
        new("background", "Background", "#010409"),
    ];

    public ArtPaint Background(ArtPalette p)
    {
        var (depth, ocean) = (p["background"], p["shade"]);
        return ArtPaint.RadialInBox(0.5, 0.5, 0.5,
            new(0, depth.Mix(ocean, 0.35)), new(0.62, ocean.Mix(depth, 0.45)), new(0.82, ocean.Mix(depth, 0.67)), new(1, depth));
    }

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var (cyan, ice) = (p["blades"], p["numbers"]);
        var well = p["background"].Mix(p["shade"], 0.17);
        var hero = m.Coolant ?? m.Cpu ?? m.Gpu ?? m.Main;
        var isPumpHero = hero.Part == PumpDisplayPart.Pump;
        var pump = isPumpHero ? null : m.Pump;
        var state = m.Alert?.State ?? PumpDisplayState.Normal;

        using (c.Translate(240, 240))
        {
            DrawTurbine(c, p, m.Motion, Light(m.Pump, hero));
            DrawWell(c, p, state, m.Motion.Pulse(state));

            // What stands under the number: why it is missing, the passed limit, or the pump's speed.
            var words = !hero.HasValue && m.Notice.Length > 0 ? m.Notice : WordsOf(m, hero);
            var isPumpAlone = pump is { IsTrouble: true } && pump.State == state && hero.State != state && m.Cpu?.State != state && m.Gpu?.State != state;
            using (c.Translate(0, words.Length > 0 || pump is not null || isPumpHero ? 0 : 17))
            {
                DrawHero(c, p, hero, well);
            }

            if (words.Length > 0 && !isPumpAlone)
            {
                var colour = m.Alert is null ? p.Readable(ice.Mix(cyan, 0.14), well) : ArtPalette.ForState(state, ice, well);
                DrawWords(c, words, colour, hero.IsTrouble ? PumpDisplayState.Normal : state);
            }
            else if (pump is not null)
            {
                DrawPump(c, p, pump, m.Motion.PumpTurns, well);
            }
            else if (isPumpHero)
            {
                c.Text(hero.Unit, 0, 94, new(ArtFont.InterSemiBold, 27, p.Readable(ice.Mix(cyan, 0.38), well)) { Anchor = ArtAnchor.Middle, Spacing = 1 });
            }
        }
    }

    /// <summary>The alert; it leaves out the main reading's name, which is not the one shown here.</summary>
    private static string WordsOf(ArtModel m, PumpDisplayValue hero)
    {
        const string critical = "Critical: ";
        return m.Alert switch
        {
            null => "",
            { } a when hero.Part == m.Main.Part || m.Main.State != a.State => a.Text,
            { } a when a.Text.StartsWith(critical, StringComparison.Ordinal) => $"{critical}{m.Main.Name} {a.Text[critical.Length..]}",
            { } a => $"{m.Main.Name} {char.ToLowerInvariant(a.Text[0])}{a.Text[1..]}",
        };
    }

    /// <summary>How bright the blades are: 1 = as designed. Without a known speed they are just the frame.</summary>
    private static double Light(PumpDisplayValue? pump, PumpDisplayValue hero) => pump switch
    {
        null => hero.HasValue ? 1 : 0,
        { HasValue: false } => 0,
        { HasScale: false } => 1,
        _ => Math.Clamp(pump.Fraction, 0, 1) / UsualSpeed,
    };

    private static void DrawTurbine(IArtCanvas c, ArtPalette p, ArtMotion motion, double light)
    {
        var (depth, ocean, cyan, mint, ice) = (p["background"], p["shade"], p["blades"], p["shine"], p["numbers"]);
        var wellLight = depth.Mix(ocean, 0.35);
        var foam = mint.Mix(ice, 0.55);
        var sea = ocean.Mix(cyan, 0.5);
        var shadow = depth.Mix(ocean, 0.42);

        // Slower: towards the shadow. Faster than usual: a little lighter.
        Rgba Lit(Rgba colour) => light < 1 ? colour.Mix(shadow with { A = colour.A }, (1 - light) * 0.66) : light > 1 ? colour.Lighter((light - 1) * 0.16) : colour;
        double Edge(double opacity) => Math.Min(1, opacity * (0.42 + (0.58 * light)));

        var bloom = ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, mint.Alpha(0.24)), new(0.36, cyan.Alpha(0.14)), new(1, sea.Alpha(0)));
        var blade = ArtPaint.Radial(0, 216, 360,
            new(0, Lit(depth.Mix(ocean, 0.23))), new(0.835, Lit(depth.Mix(ocean, 0.31))), new(0.875, Lit(depth.Mix(ocean, 0.55))),
            new(0.905, Lit(depth.Mix(ocean, 0.82))), new(0.923, Lit(ocean.Mix(cyan, 0.07))), new(0.946, Lit(ocean.Mix(cyan, 0.3))),
            new(0.961, Lit(ocean.Mix(cyan, 0.6))), new(0.979, Lit(cyan)), new(0.991, Lit(cyan.Mix(mint, 0.68))), new(0.997, Lit(foam)), new(1, Lit(ice.Mix(mint, 0.13))));
        var edge = ArtPaint.Linear(0, -144, 216, -72,
            new(0, Lit(foam).Alpha(Edge(0.13))), new(0.12, Lit(foam).Alpha(Edge(0.63))), new(0.29, Lit(ice).Alpha(Edge(0.96))),
            new(0.67, Lit(foam).Alpha(Edge(0.84))), new(1, Lit(cyan).Alpha(0)));

        var breath = 1 + (0.3 * motion.Wave(7));
        c.Fill(BloomFar1, bloom.Fainter(0.44 * light * breath));
        c.Fill(BloomFar2, bloom.Fainter(0.36 * light * breath));
        var white = Rgba.White;
        using (c.Fade(ArtPaint.Radial(0, 0, 229, new(0, white), new(0.79, white), new(0.87, white.Alpha(0.93)), new(0.935, white.Alpha(0.63)), new(0.98, white.Alpha(0.21)), new(1, white.Alpha(0)))))
        {
            c.Fill(Disc, wellLight);
            // Three blades on with every turn of the pump: a whole turn would send almost five past each place a second, which flickers.
            var turned = motion.PumpTurns % 1 * 60;
            for (var i = 0; i < 18; i++)
            {
                using (c.Rotate((i * 20) - 7 + turned))
                {
                    c.Fill(Vane, blade);
                    c.Stroke(Crest, cyan.Alpha(Edge(0.035)), 13);
                    c.Stroke(Crest, mint.Alpha(Edge(0.055)), 6);
                    c.Stroke(Crest, edge, 1.5);
                    c.Stroke(Crest2, foam.Alpha(Edge(0.17)), 0.85);
                    c.Stroke(Crest3, cyan.Alpha(Edge(0.16)), 0.8);
                }
            }

            // The light and the shadow stand still over the blades.
            c.Fill(Shade, ArtPaint.Linear(-151, 160, 151, -160,
                new(0, ocean.Alpha(0.03)), new(0.16, ocean.Alpha(0.14)), new(0.32, ocean.Mix(depth, 0.3).Alpha(0.49)), new(0.49, ocean.Mix(depth, 0.64).Alpha(0.85)),
                new(0.56, ocean.Mix(depth, 0.5).Alpha(0.77)), new(0.73, ocean.Alpha(0.38)), new(0.9, ocean.Alpha(0.04)), new(1, wellLight.Alpha(0.13))));
            c.Fill(BloomNear1, bloom.Fainter(light * breath));
            c.Fill(BloomNear2, bloom.Fainter(0.78 * light * breath));
        }
    }

    /// <summary>The dark middle and its rim, which turns amber or red with any passed limit.</summary>
    private static void DrawWell(IArtCanvas c, ArtPalette p, PumpDisplayState state, double pulse)
    {
        var (depth, ocean, cyan, mint, ice) = (p["background"], p["shade"], p["blades"], p["shine"], p["numbers"]);
        var well = depth.Mix(ocean, 0.17);
        var foam = mint.Mix(ice, 0.55);
        var isTrouble = state is PumpDisplayState.Warning or PumpDisplayState.Critical;
        var isCritical = state == PumpDisplayState.Critical;
        var alarm = ArtPalette.ForState(state, cyan, well);
        var rim = isTrouble
            ? ArtPaint.LinearInBox(0, 1, 1, 0, new(0, alarm.Lighter(0.1)), new(0.5, alarm.Darker(isCritical ? 0 : 0.12)), new(1, alarm.Lighter(0.1)))
            : ArtPaint.LinearInBox(0, 1, 1, 0, new(0, mint.Mix(ice, 0.24)), new(0.21, cyan), new(0.42, ocean.Mix(cyan, 0.24)), new(0.56, ocean), new(0.78, cyan.Mix(ocean, 0.18)), new(1, foam));
        var strength = isCritical ? 3 + (3 * pulse) : isTrouble ? 2 + (1.6 * pulse) : 1;

        c.Fill(Collar, ArtPaint.Radial(0, 0, 160,
            new(0, well.Alpha(0.85)), new(0.895, well.Alpha(0.72)), new(0.92, well.Alpha(0.42)), new(0.955, well.Alpha(0.13)), new(1, well.Alpha(0))));
        c.Stroke(Ring, rim.Fainter(0.036 * strength), 23);
        c.Stroke(Ring, rim.Fainter(0.061 * strength), 13);
        c.Stroke(Ring, rim.Fainter(0.105 * strength), 7);
        c.Fill(WellDisc, well);
        c.Fill(Core, ArtPaint.RadialInBox(0.46, 0.42, 0.6, new(0, depth.Mix(ocean, 0.28)), new(0.62, well), new(0.87, depth.Mix(ocean, 0.12)), new(1, depth.Mix(ocean, 0.35))));
        if (isTrouble)
        {
            c.Fill(Core, ArtPaint.Radial(0, 0, 142.5, new(0, alarm.Alpha(0)), new(isCritical ? 0.7 : 0.82, alarm.Alpha(0)), new(1, alarm.Alpha(isCritical ? 0.42 + (0.33 * pulse) : 0.22 + (0.18 * pulse)))));
        }

        c.Stroke(Core, rim.Fainter(isTrouble ? 1 : 0.86), isCritical ? 5 + pulse : isTrouble ? 3.6 : 2.3);
        c.Stroke(InnerLine, (isTrouble ? alarm : ocean.Mix(cyan, 0.5)).Alpha(0.27), 1);
        c.Stroke(WellShine, foam.Alpha(0.075), 3.5);
    }

    private static void DrawHero(IArtCanvas c, ArtPalette p, PumpDisplayValue hero, Rgba well)
    {
        var ice = p["numbers"];
        var colour = ArtPalette.ForState(hero.State, ice, well);
        var label = new ArtText(ArtFont.InterSemiBold, 25, ArtPalette.ForState(hero.State, p.Readable(p["shine"].Mix(ice, 0.24), well), well)) { Spacing = 3.2, MaxWidth = 160 };
        var name = hero.Name.ToUpperInvariant();
        var left = 1.6 - ((ArtFonts.Measure(name, label) + (hero.IsTrouble ? 31 : 0)) / 2);
        if (hero.IsTrouble)
        {
            c.Mark(hero.State, left, -99, 25, colour);
            left += 31;
        }

        c.Text(name, left, -77, label);
        if (hero.Part == PumpDisplayPart.Pump)
        {
            c.Text(hero.Number, 0, 40, new(ArtFont.InterMedium, 92, colour) { Anchor = ArtAnchor.Middle, Spacing = -2, MaxWidth = 226, EqualDigits = true });
            return;
        }

        var fill = hero.IsTrouble ? (ArtPaint)colour : ArtPaint.Linear(0, 0, 0, 120, new(0, ice), new(0.65, ice), new(1, ice.Mix(p["blades"], 0.14)));
        using (c.Translate(-108, -62))
        {
            if (!hero.HasValue)
            {
                c.Stroke(Dash, fill.Fainter(0.6), 16);
                return;
            }

            var isWide = hero.Number.Count(char.IsAsciiDigit) > 2;
            var (number, right) = Numbers.GetOrAdd(hero.Number, NumberPath);
            c.Stroke(number, fill, new(isWide ? 13 : 16, ArtCap.Butt, ArtJoin.Round));
            c.Stroke(ArtPath.Circle(right + 23, 15, 11.75), colour, 6.5);
        }
    }

    /// <summary>Two digits stand in fixed places; three are narrower, and share the same room of 186.</summary>
    private static (ArtPath Path, double Right) NumberPath(string number)
    {
        var digits = number.Where(char.IsAsciiDigit).Select(d => d - '0').ToArray();
        var isWide = digits.Length > 2;
        var widths = Array.ConvertAll(digits, d => !isWide ? 88d : d == 1 ? 32 : 66);
        const double gap = 10;
        var total = widths.Sum() + (gap * (digits.Length - 1));
        var fit = Math.Min(1, 186 / total);
        var x = Math.Max(0, (186 - total) / 2);
        var path = new ArtPath();
        for (var i = 0; i < digits.Length; i++)
        {
            var isNarrowOne = isWide && digits[i] == 1;
            path.Append((isNarrowOne ? NarrowOne : Digits[digits[i]]).Moved(new(isNarrowOne ? fit : widths[i] / 88 * fit, 0, 0, 1, x, 0)));
            x += (widths[i] + gap) * fit;
        }

        return (path, x - (gap * fit));
    }

    /// <summary>The little rotor, the speed and its unit, centred as one line.</summary>
    private static void DrawPump(IArtCanvas c, ArtPalette p, PumpDisplayValue pump, double turns, Rgba well)
    {
        var (cyan, mint, ice) = (p["blades"], p["shine"], p["numbers"]);
        var colour = ArtPalette.ForState(pump.State, p.Readable(ice.Mix(cyan, 0.14), well), well);
        var number = new ArtText(ArtFont.InterMedium, 31, colour) { EqualDigits = true, MaxWidth = 100 };
        var unit = new ArtText(ArtFont.InterSemiBold, 24, pump.IsTrouble ? colour : p.Readable(ice.Mix(cyan, 0.38), well)) { Spacing = 0.25 };
        var (numberWidth, unitWidth) = (ArtFonts.Measure(pump.Number, number), ArtFonts.Measure(pump.Unit, unit));
        const double icon = 31;
        var left = -1 - ((icon + 8 + numberWidth + 6 + unitWidth) / 2);
        if (pump.IsTrouble)
        {
            c.Mark(pump.State, left + 1, 71, 28, colour);
        }
        else
        {
            var isTurning = pump.HasValue && (pump.Fraction > 0 || !pump.HasScale);
            using (c.Transform(new ArtMatrix(1.2, 0, 0, 1.2, left + (icon / 2), 85.5).Around(ArtMatrix.Rotate(turns * 2 % 1 * 360))))
            {
                c.Fill(Rotor, cyan.Mix(mint, 0.68).Alpha(isTurning ? 1 : 0.5));
            }
        }

        c.Text(pump.Number, left + icon + 8, 96, number);
        c.Text(pump.Unit, left + icon + 8 + numberWidth + 6, 96, unit);
    }

    private static void DrawWords(IArtCanvas c, string words, Rgba colour, PumpDisplayState mark)
    {
        var style = new ArtText(ArtFont.InterSemiBold, 21, colour);
        var (first, second) = AstraWords.TwoLines(words, style);
        var hasMark = mark is PumpDisplayState.Warning or PumpDisplayState.Critical;
        var room = hasMark ? 148d : 176;
        var left = -(Math.Min(room, ArtFonts.Measure(first, style)) + (hasMark ? 28 : 0)) / 2;
        c.Mark(mark, left, 68, 22, colour);
        c.Text(first, left + (hasMark ? 28 : 0), 86, style with { MaxWidth = room });
        c.Text(second, 0, 111, style with { MaxWidth = 150, Anchor = ArtAnchor.Middle });
    }

    private static ArtPath RotorPath()
    {
        var blade = ArtPath.Parse("M-1-3.5 C-6-6-5.2-11.6 .8-12.5 C4.8-13.2 8-10.5 7.5-8.7 C3.7-8.4 1.9-6.2 1.5-3.3Z");
        var rotor = ArtPath.Circle(0, 0, 2.5);
        for (var i = 0; i < 4; i++)
        {
            rotor.Append(blade.Moved(ArtMatrix.Rotate(90 * i)));
        }

        return rotor;
    }
}
