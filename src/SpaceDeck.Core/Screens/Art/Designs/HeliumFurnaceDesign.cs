namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// The graphics card as the glowing mouth of a furnace: one huge temperature in an arc of white heat, processor and coolant
/// small below. Without a graphics card it is the processor's.
/// </summary>
internal sealed class HeliumFurnaceDesign : IArtDesign
{
    private const double X = 240;
    private const double Y = 200;
    private const double Radius = 160;
    private const int Embers = 12;

    private static readonly ArtPath Track = ArtPath.Arc(X, Y, Radius, 120, 420);
    private static readonly ArtPath Inner = ArtPath.Circle(X, Y, 140);
    private static readonly ArtPath Outer = ArtPath.Circle(X, Y, 176);

    public string Id => "helium-furnace";

    public string Name => "Helium Furnace";

    public string Group => "Helium";

    public int Order => 23;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("ember", "Ember", "#B5261A"),
        new("core", "Glow", "#FFAA52"),
        new("numbers", "Numbers", "#FFFBF5"),
        new("background", "Edge", "#200405"),
    ];

    /// <summary>The fire itself: white-orange in the middle, dark at the edges.</summary>
    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(X, 206, 340,
        new(0, p.Follow("#FA9F4D", "core")),
        new(0.12, p.Follow("#F28139", "core")),
        new(0.24, p.Follow("#E96126", "ember", "core", 0.5)),
        new(0.36, p.Follow("#CD4821", "ember")),
        new(0.48, p.Follow("#AE351D", "ember")),
        new(0.54, p.Follow("#9C2A19", "ember")),
        new(0.60, p.Follow("#7E1F14", "ember")),
        new(0.66, p.Follow("#5C150F", "ember", "background", 0.3)),
        new(0.72, p.Follow("#3C0C0A", "ember", "background", 0.6)),
        new(0.80, p["background"]),
        new(1, p.Follow("#180304", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var hero = m.Gpu ?? m.Main;
        var isCritical = hero.State == PumpDisplayState.Critical;

        // Light from the upper left, shade to the lower right.
        Blob(c, 130, 92, 190, p.Follow("#E85D04", "ember").Alpha(0.36));
        Blob(c, 144, 96, 200, p.Follow("#FFF3D6", "core").Alpha(0.17));
        Blob(c, 372, 330, 170, p.Follow("#3A0A0D", "background").Alpha(0.34));
        if (isCritical || !hero.HasValue)
        {
            // Past the last limit the fire turns to deep red; without a reading it has gone out.
            var shade = isCritical ? ArtPalette.Critical(Rgba.Black).Darker(0.38) : p["background"];
            c.Fill(ArtPath.Rect(0, 0, 480, 480), ArtPaint.Radial(X, 206, 330,
                new(0, shade.Alpha(isCritical ? 0.80 : 0.62)), new(0.5, shade.Alpha(isCritical ? 0.86 : 0.70)), new(0.72, shade.Alpha(0.35)), new(1, shade.Alpha(0))));
        }

        DrawFire(c, m, p, hero);
        var helpers = Helpers(m, hero);
        if (helpers.Count > 0)
        {
            DrawDial(c, m, p, hero);
            DrawHelpers(c, m.Motion, p, helpers);
        }
        else
        {
            using (c.Transform(new(1.14, 0, 0, 1.14, X - (X * 1.14), 251 - (Y * 1.14))))
            {
                DrawDial(c, m, p, hero);
            }
        }
    }

    private static void Blob(IArtCanvas c, double x, double y, double radius, Rgba colour) =>
        c.Fill(ArtPath.Circle(x, y, radius), ArtPaint.Radial(x, y, radius, new(0, colour), new(0.5, colour.Alpha(colour.A * 0.45)), new(1, colour.Alpha(0))));

    /// <summary>The fire breathes, and embers rise from it, faster with the load.</summary>
    private static void DrawFire(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue hero)
    {
        if (!hero.HasValue)
        {
            return;
        }

        var motion = m.Motion;
        var pulse = motion.Pulse(hero.State);
        var core = hero.State == PumpDisplayState.Critical ? ArtPalette.Critical(Rgba.Black) : p["core"];
        var breath = (0.6 * motion.Wave(5.3)) + (0.4 * motion.Wave(3.1));
        HeliumTrio.Patch(c, X, 212 - (10 * motion.Wave(7.1)), 215, 205, core.Alpha((0.20 * breath) + (0.42 * pulse)));

        var presence = HeliumTrio.Presence(motion);
        if (presence <= 0)
        {
            return;
        }

        var flow = hero.Part == PumpDisplayPart.Gpu ? motion.GpuFlow : motion.CpuFlow;
        var spark = p.Follow("#FFD6A5", "core");
        for (var i = 0; i < Embers; i++)
        {
            // Each with a place, pace and size of its own; whole laps, so that none jumps.
            var own = (i * 0.618) % 1;
            var rise = ((flow * (0.22 + (0.12 * own))) + own) % 1;
            var side = i % 2 == 0 ? -1 : 1;
            var x = X + (side * (140 + (84 * ((i * 0.37) % 1)))) + (9 * Math.Sin((rise * 7) + i));
            var y = 400 - (385 * rise);
            // Only around the dial: nothing flies through its numbers.
            var outside = Math.Clamp((Math.Sqrt(((x - X) * (x - X)) + ((y - Y) * (y - Y))) - 176) / 14, 0, 1);
            var size = 3.5 + (3.5 * ((i * 0.53) % 1));
            HeliumTrio.Patch(c, x, y, size, size, spark.Alpha(0.85 * presence * outside * Math.Pow(Math.Sin(Math.PI * rise), 1.3)));
        }
    }

    /// <summary>What the numbers stand on, for their contrast.</summary>
    private static Rgba Ground(ArtPalette p) => p.Follow("#C8401F", "ember");

    private static Rgba Soft(ArtPalette p) => p.Readable(p.Follow("#FFF7ED", "numbers"), Ground(p));

    private static void DrawDial(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue hero)
    {
        var soft = Soft(p);
        var dark = p["background"];
        var colour = ArtPalette.ForState(hero.State, soft, dark);
        c.Fill(Inner, ArtPaint.Radial(X, 172, 151,
            new(0, p.Follow("#FFBA6B", "core").Alpha(hero.HasValue ? 0.20 : 0.05)), new(0.68, p.Follow("#7C1D13", "ember").Alpha(0.18)), new(1, p.Follow("#2A0707", "background").Alpha(0.34))));
        c.Stroke(Inner, soft.Alpha(0.15), 1);
        c.Stroke(Outer, soft.Alpha(0.09), 1);

        // A tick every 5 °; those the arc has reached are brighter.
        var reach = hero.HasValue ? 300 * Math.Clamp(hero.Fraction, 0, 1) : 0;
        for (var i = 0; i <= 20; i++)
        {
            var isLong = i % 2 == 0;
            var isReached = hero.HasValue && i * 15 <= reach + 0.01;
            var angle = (120 + (i * 15)) * Math.PI / 180;
            var (dx, dy) = (Math.Cos(angle), Math.Sin(angle));
            var inner = isLong ? 140 : 143;
            c.Line(X + (dx * inner), Y + (dy * inner), X + (dx * 149), Y + (dy * 149),
                soft.Alpha((isReached, isLong) switch { (true, true) => 0.88, (true, false) => 0.50, (false, true) => 0.38, _ => 0.24 }), ArtStroke.Round(isLong ? 2.2 : 1.4));
        }

        c.Stroke(Track, soft.Alpha(0.22), ArtStroke.Round(15));
        c.Stroke(Track, dark.Alpha(hero.IsTrouble ? 0.82 : 0.58), ArtStroke.Round(12));
        if (hero.HasValue && reach > 0.01)
        {
            var arc = ArtPath.Arc(X, Y, Radius, 120, 120 + reach);
            var glow = hero.IsTrouble ? colour : p.Follow("#FFF3E0", "numbers");
            c.Stroke(arc, glow.Alpha(hero.IsTrouble ? 0.14 : 0.08), ArtStroke.Round(28));
            c.Stroke(arc, glow.Alpha(hero.IsTrouble ? 0.26 : 0.16), ArtStroke.Round(20));
            c.Stroke(arc, glow.Alpha(0.28), ArtStroke.Round(15));
            c.Stroke(arc, hero.IsTrouble
                ? (ArtPaint)colour
                : ArtPaint.Linear(80, 340, 400, 40, new(0, p.Follow("#FFD6A5", "core")), new(0.45, p.Follow("#FFF3E0", "numbers")), new(1, p.Follow("#FFFFFF", "numbers"))),
                ArtStroke.Round(12));
            HeliumTrio.RunAlong(c, X, Y, Radius, 120, 120 + reach, hero.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow,
                hero.IsTrouble ? p["numbers"] : p["core"], 12);
            var end = ArtPath.On(X, Y, Radius, 120 + reach);
            HeliumTrio.Patch(c, end.X, end.Y, 26, 26, glow.Alpha((0.42 * m.Motion.Wave(2.9)) + (0.4 * m.Motion.Pulse(hero.State))));
            c.Circle(end.X, end.Y, 4, p["numbers"]);
        }

        var isTemperature = hero.Unit.StartsWith('°');
        var degree = isTemperature ? "°" : "";
        if (hero.HasScale)
        {
            var scale = new ArtText(ArtFont.InterMedium, 18, soft.Alpha(0.86)) { Anchor = ArtAnchor.Middle, MaxWidth = 90 };
            c.Text(hero.MinimumText + degree, 160, 375, scale);
            c.Text(hero.MaximumText + degree, 320, 375, scale);
        }

        // Name, number, and what goes with it.
        var name = new ArtText(ArtFont.InterSemiBold, 18, soft.Alpha(0.90)) { Spacing = 3.2, MaxWidth = 200 };
        var title = hero.Name.ToUpperInvariant() + (isTemperature ? " TEMP" : " " + hero.Unit);
        var width = ArtFonts.Measure(title, name) - 3.2;
        var mark = hero.IsTrouble ? 24 : 0;
        var start = X - ((width + (mark > 0 ? mark + 8 : 0)) / 2);
        c.Mark(hero.State, start, 109, mark, colour);
        c.Text(title, start + (mark > 0 ? mark + 8 : 0), 128, name);

        var unit = isTemperature && hero.HasValue ? "°" : "";
        var back = p.Follow("#4A0E09", "ember").Alpha(0.22);
        ArtText Big(double size, ArtPaint fill) => new(ArtFont.InterRegular, size, fill) { EqualDigits = true, Stroke = back, StrokeWidth = 5 };
        var room = hero.Number.Length > 3 ? 244 : 262;
        c.Runs(X, 240, ArtAnchor.Middle, room,
            new(hero.Number, Big(126, hero.HasValue ? p["numbers"] : soft.Alpha(0.6))),
            new(unit, Big(44, soft.Alpha(0.95)), Dx: unit.Length > 0 ? 6 : 0, Dy: -57));

        DrawPill(c, m, p, hero);
    }

    /// <summary>Load and power; in their place what is wrong, or since when there is nothing.</summary>
    private static void DrawPill(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue hero)
    {
        var style = new ArtText(ArtFont.InterSemiBold, 18, p["numbers"]) { EqualDigits = true, MaxWidth = 202 };
        var dark = p["background"];
        if (m.Notice.Length > 0 || m.Alert is not null)
        {
            var state = m.Notice.Length > 0 ? PumpDisplayState.NoReading : m.Alert!.State;
            var text = m.Notice.Length > 0 ? m.Notice : HeliumTrio.AlertText(m, style);
            var fill = ArtPalette.ForState(state, dark.Alpha(0.72), Rgba.Black);
            var size = ArtFonts.Measure(text, style);
            var box = ArtPath.RoundRect(X - (size / 2) - 17, 262, size + 34, 38, 19);
            c.Fill(box, fill);
            c.Stroke(box, state == PumpDisplayState.Critical ? p["numbers"] : Soft(p).Alpha(0.28), state == PumpDisplayState.Critical ? 2 : 1);
            c.Text(text, X, 287.5, (style with { Fill = state == PumpDisplayState.NoReading ? p["numbers"] : state == PumpDisplayState.Critical ? Rgba.White : ArtPalette.InkOn(fill) }).Middle);
            return;
        }

        var (load, power) = hero.Part switch
        {
            PumpDisplayPart.Cpu => (m.CpuLoad, m.CpuPower),
            PumpDisplayPart.Gpu => (m.GpuLoad, m.GpuPower),
            _ => (null, null),
        };
        var words = (load is null ? "" : load.HasValue ? load.Text + " LOAD" : "", power is { HasValue: true } ? power.Text : "");
        if (words.Item1.Length + words.Item2.Length == 0)
        {
            return;
        }

        var hasBoth = words is { Item1.Length: > 0, Item2.Length: > 0 };
        var runs = hasBoth
            ? new ArtRun[] { new(words.Item1, style), new("·", style with { Fill = Soft(p).Alpha(0.55) }, Dx: 6), new(words.Item2, style, Dx: 6) }
            : [new(words.Item1 + words.Item2, style)];

        // As wide as "100% LOAD · 575 W" from the start, so that it doesn't breathe with the numbers.
        var half = hasBoth ? 99 : 66;
        var pill = ArtPath.RoundRect(X - half, 264, half * 2, 34, 17);
        c.Fill(pill, dark.Alpha(0.46));
        c.Stroke(pill, Soft(p).Alpha(0.28), 1);
        c.Runs(X, 287, ArtAnchor.Middle, (half * 2) - 24, runs);
    }

    private static List<(string Name, string Number, string Extra, PumpDisplayState State)> Helpers(ArtModel m, PumpDisplayValue hero)
    {
        var all = new List<(string, string, string, PumpDisplayState)>();
        if (m.Cpu is { } cpu && hero.Part != PumpDisplayPart.Cpu)
        {
            all.Add(("CPU", cpu.Number + (cpu.HasValue ? "°" : ""), m.CpuLoad is { HasValue: true } load ? load.Text : "", cpu.State));
        }

        var pump = m.Pump is { } own && hero.Part != PumpDisplayPart.Pump ? own : null;
        var pumpText = pump is { HasValue: true } ? $"{pump.Number} {pump.Unit}" : "";
        if (m.Coolant is { } coolant && hero.Part != PumpDisplayPart.Coolant)
        {
            // A pump in trouble takes the big place of the two.
            if (pump is { IsTrouble: true } && !coolant.IsTrouble)
            {
                all.Add(("PUMP", pump.Number, "RPM", pump.State));
            }
            else
            {
                all.Add(("COOLANT", coolant.Number + (coolant.HasValue ? "°" : ""), pumpText, coolant.State));
            }
        }
        else if (pump is not null)
        {
            all.Add(("PUMP", pump.Number, pump.HasValue ? "RPM" : "", pump.State));
        }

        return all;
    }

    private static void DrawHelpers(IArtCanvas c, ArtMotion motion, ArtPalette p, List<(string Name, string Number, string Extra, PumpDisplayState State)> helpers)
    {
        var ground = p["background"];
        var soft = p.Readable(p.Follow("#FFF7ED", "numbers"), ground);
        if (helpers.Count > 1)
        {
            c.Rect(239.5, 402, 1, 50, soft.Alpha(0.30));
        }

        for (var i = 0; i < helpers.Count; i++)
        {
            var (name, number, extra, state) = helpers[i];
            var x = helpers.Count == 1 ? X : i == 0 ? 130 : 350;
            var isTrouble = state is PumpDisplayState.Warning or PumpDisplayState.Critical;
            var colour = ArtPalette.ForState(state, soft.Alpha(0.88), ground);
            var label = new ArtText(ArtFont.InterSemiBold, 18, colour) { Spacing = 2.4 };
            var width = ArtFonts.Measure(name, label) - 2.4 + (isTrouble ? 28 : 0);
            HeliumTrio.Patch(c, x, 428, 105, 44, ArtPalette.ForState(state, ground, ground).Alpha((state == PumpDisplayState.Critical ? 0.5 : 0.34) * motion.Pulse(state)));
            c.Mark(state, x - (width / 2), 398, 21, colour);
            c.Text(name, x - (width / 2) + (isTrouble ? 28 : 0), 416, label);
            c.Runs(x, 452, ArtAnchor.Middle, 188,
                new(number, new(ArtFont.InterSemiBold, 32, ArtPalette.ForState(state, p["numbers"], ground)) { EqualDigits = true }),
                new(extra, new(ArtFont.InterMedium, 20, soft.Alpha(0.92)) { EqualDigits = true }, Dx: extra.Length > 0 ? 10 : 0));
        }
    }
}
