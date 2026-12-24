using System.Globalization;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// Terraces cut into deep green, down to a floor of light with the main temperature. Each step is as wide as its reading is
/// high: the graphics card outside, the coolant, and the processor's load around the floor. Rings of light rise over the steps as the pump turns.
/// </summary>
internal sealed class OpusDeepPoolDesign : IArtDesign
{
    // The floor. The steps are widest towards the upper left, where their words are.
    private const double X = 306;
    private const double Y = 316;
    private const double Floor = 130;

    private static readonly Rgba Depths = "#0F6256";
    private static readonly Rgba Water = "#16937A";
    private static readonly Rgba Shallows = "#48CF97";
    private static readonly Rgba Light = "#D9FB9C";

    private static readonly ArtPath OuterLine = Curve(273, -38);
    private static readonly ArtPath InnerLine = Curve(204, -39);

    public string Id => "opus-deep-pool";

    public string Name => "Opus Deep Pool";

    public string Group => "Opus";

    public int Order => 12;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("light", "Light", Light),
        new("shallows", "Inner step", Shallows),
        new("water", "Middle step", Water),
        new("depths", "Outer step", Depths),
    ];

    public ArtPaint Background(ArtPalette palette) => ArtPaint.LinearInBox(0, 0, 1, 1,
        new(0, palette.Follow(Depths.Mix(Rgba.Black, 0.68), "depths")), new(1, palette.Follow(Depths.Mix(Rgba.Black, 0.85), "depths")));

    public void Draw(IArtCanvas canvas, ArtModel model, ArtPalette palette)
    {
        var (c, m, p) = (canvas, model, palette);
        var main = m.Main;
        var gpu = m.Readings.Others.FirstOrDefault(o => o.Part == PumpDisplayPart.Gpu);
        var coolant = m.Readings.Others.FirstOrDefault(o => o.Part == PumpDisplayPart.Coolant);
        var load = main.Part switch { PumpDisplayPart.Cpu => m.CpuLoad, PumpDisplayPart.Gpu => m.GpuLoad, _ => null };

        var outer = Sunk(gpu, p["depths"], m.Motion);
        var middle = Sunk(coolant, p["water"], m.Motion);
        var floor = ArtPalette.ForState(main.State, p["light"], Rgba.Black);
        var pulse = m.Motion.Pulse(main.State) * (main.State == PumpDisplayState.Critical ? 1 : 0.5);
        floor = pulse > 0 ? floor.Darker(0.12 * pulse) : floor;
        var inner = main.IsTrouble ? floor.Mix(Rgba.Black, 0.3) : p["shallows"];

        // Every step: how far it reaches towards the upper left, and towards the lower right.
        var ring = 1.2 * m.Motion.PumpTurns;
        ring = main.HasValue ? ring - Math.Floor(ring) : 0;
        Step(c, p, ring, Reach(322, 366, Celsius(gpu), 30, 90), 166, outer, 0.27);
        Step(c, p, ring, Reach(236, 264, Celsius(coolant), 20, 50), 150, middle, 0.27);
        Step(c, p, ring, Reach(143, 197, load?.Share, 0, 1), 136.5, inner, 0.2);
        Bottom(c, p, main, floor, m.Alert?.Text, main.HasValue ? m.Motion : default);

        // On the steps: the graphics card and the coolant; trouble, or the time and the date where there are none.
        var light = p.Readable(p["light"], outer, 3);
        var big = new ArtText(ArtFont.InterSemiBold, 46, gpu is { IsTrouble: true } ? light.Mix(Rgba.White, 0.6) : light) { Anchor = ArtAnchor.Middle, MaxWidth = 232 };
        c.TextOnPath(gpu is null ? m.FullTime : $"{gpu.Name} {WithDegree(gpu)}", OuterLine, big);
        if (gpu is { IsTrouble: true })
        {
            var turn = -128 - ((ArtFonts.Measure($"{gpu.Name} {WithDegree(gpu)}", big) / 2 + 30) / 273 * 180 / Math.PI);
            var at = ArtPath.On(X, Y, 290, turn);
            c.Mark(gpu.State, at.X - 18, at.Y - 18, 36, light.Mix(Rgba.White, 0.6));
        }

        var line = m.Notice.Length > 0 ? m.Notice
            : m.Alert is { } other && !main.IsTrouble ? other.Text
            : coolant is null ? m.Date : $"{coolant.Name} {WithDegree(coolant)}";
        c.TextOnPath(line, InnerLine, new(ArtFont.InterSemiBold, 30, p.Readable(p.Follow(Light.Mix(Rgba.White, 0.6), "light"), middle, 4.5)) { Anchor = ArtAnchor.Middle, MaxWidth = 296 });
    }

    private static void Bottom(IArtCanvas c, ArtPalette p, PumpDisplayValue main, Rgba floor, string? alert, ArtMotion motion)
    {
        var centre = p.Follow(Light.Mix(Rgba.White, 0.72), "light");
        var rim = p.Follow(Light.Mix(Shallows, 0.45), "light", "shallows", 0.45);
        if (main.IsTrouble)
        {
            (centre, rim) = main.State == PumpDisplayState.Critical ? (floor.Lighter(0.06), floor.Darker(0.1)) : (floor.Mix(Rgba.White, 0.55), floor.Darker(0.06));
        }

        var full = floor;
        if (!main.HasValue)
        {
            // Without a reading the light is off.
            full = floor.Mix(p["depths"], 0.55);
            (centre, rim) = (full.Lighter(0.04), full.Darker(0.04));
        }

        c.Fill(ArtPath.Circle(X, Y, Floor), ArtPaint.RadialInBox(0.62 - (0.22 * motion.Wave(11)), 0.7 + (0.06 * motion.Sway(7)), 0.75, new(0, centre), new(0.55, full), new(1, rim)));
        Shadow(c, p, X, Y, Floor, 0.72);

        var ink = main.State == PumpDisplayState.Critical ? Rgba.White : p.Readable(p.Follow(Depths.Mix(Rgba.Black, 0.55), "depths"), full, 4.5);
        var soft = main.IsTrouble ? ink : p.Readable(p.Follow(Depths.Mix(Rgba.Black, 0.2), "depths"), full, 4.5);
        var isWide = main.Number.Length > 2;
        c.Text(main.Number, X - (isWide ? 3 : 4), Y + (isWide ? 34 : main.IsTrouble ? 42 : 45), new ArtText(ArtFont.InterBold, isWide ? 116 : main.IsTrouble ? 138 : 156, ink) { Spacing = isWide ? -5.8 : -7.8, MaxWidth = 226 }.Middle);
        var caption = new ArtText(ArtFont.InterSemiBold, 27, soft);
        if (!main.IsTrouble || alert is null)
        {
            c.Text(main.HasValue ? $"{main.Name} {main.Unit}" : main.Name, X, Y + 84, caption.Middle);
            return;
        }

        // Past a limit the name moves up beside the sign, and the words take its place.
        var width = ArtFonts.Measure(main.Name, caption) + 38;
        c.Mark(main.State, X - (width / 2), Y - 104, 30, ink);
        c.Text(main.Name, X - (width / 2) + 38, Y - 80, caption);
        c.Text(alert, X, Y + 82, (caption with { Size = 24, MaxWidth = 190 }).Middle);
    }

    /// <summary>A step: a disc whose reach differs between the upper left and the lower right, lit from below, shaded by the edge above.</summary>
    private static void Step(IArtCanvas c, ArtPalette p, double ring, double reach, double back, Rgba colour, double shade)
    {
        var away = (reach - back) / 2 * Math.Sqrt(0.5);
        var (x, y, radius) = (X - away, Y - away, (reach + back) / 2);
        var disc = ArtPath.Circle(x, y, radius);
        c.Fill(disc, ArtPaint.RadialInBox(0.62, 0.7, 0.75, new(0, colour.Mix(Rgba.White, 0.04)), new(1, colour.Mix(Rgba.Black, shade))));
        if (ring > 0)
        {
            // A soft ring of light on its way from the floor to the edge; faint at both ends, so that none appears or goes suddenly.
            var at = Floor + 10 + (230 * ring);
            var light = p.Follow(Light.Mix(Shallows, 0.45), "light", "shallows", 0.45).Alpha(0.24 * Math.Sin(Math.PI * ring));
            const double soft = 44;
            var end = at + soft;
            c.Fill(disc, ArtPaint.Radial(X, Y, end, new((at - soft) / end, light.Alpha(0)), new((at - (soft / 2)) / end, light.Alpha(light.A / 2)), new(at / end, light), new((at + (soft / 2)) / end, light.Alpha(light.A / 2)), new(1, light.Alpha(0))));
        }

        Shadow(c, p, x, y, radius, 0.8);
        c.Stroke(disc, p.Follow(Shallows.Mix(Rgba.White, 0.7), "shallows").Alpha(0.24), 1.2);
    }

    /// <summary>The shadow the rim above throws into a disc, from the upper left.</summary>
    private static void Shadow(IArtCanvas c, ArtPalette p, double x, double y, double radius, double strength)
    {
        var dark = p.Follow(Depths.Mix(Rgba.Black, 0.86), "depths");
        var reach = radius + 34;
        var stops = Enumerable.Range(0, 9).Select(i =>
        {
            var t = i / 8d;
            return new ArtStop((radius - 26 + (52 * t)) / reach, dark.Alpha(t * t * (3 - (2 * t)) * strength));
        });
        c.Fill(ArtPath.Circle(x, y, radius), ArtPaint.Radial(x + 12, y + 15, reach, [.. stops]));
    }

    private static Rgba Sunk(PumpDisplayValue? value, Rgba normal, ArtMotion motion) => value?.State switch
    {
        PumpDisplayState.Warning => ArtPalette.Warning(Rgba.Black).Mix(Rgba.Black, 0.36 + (0.1 * motion.Pulse(value.State))),
        PumpDisplayState.Critical => ArtPalette.Critical(Rgba.Black).Mix(Rgba.Black, 0.24 + (0.26 * motion.Pulse(value.State))),
        _ => normal,
    };

    private static double Reach(double least, double most, double? value, double from, double to) =>
        least + ((most - least) * Math.Clamp(((value ?? from) - from) / (to - from), 0, 1));

    /// <summary>A temperature in °C, from its place on its own scale: that glides between two readings, the number doesn't.</summary>
    private static double? Celsius(PumpDisplayValue? value)
    {
        if (value is not { HasValue: true })
        {
            return null;
        }

        static double? End(string text) => double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var end) ? end : null;
        var isFahrenheit = value.Unit == "°F";
        var least = End(value.MinimumText) ?? (isFahrenheit ? 32 : 0);
        var most = End(value.MaximumText) ?? (isFahrenheit ? 212 : 100);
        var shown = least + ((most - least) * value.Fraction);
        return isFahrenheit ? (shown - 32) * 5 / 9 : shown;
    }

    private static string WithDegree(PumpDisplayValue value) => value.HasValue ? value.Number + "°" : value.Number;

    /// <summary>A line for words around the floor, its middle turned by so many degrees from the top.</summary>
    private static ArtPath Curve(double radius, double turn) => ArtPath.Arc(X, Y, radius, turn - 90 - 65, turn - 90 + 65);
}
