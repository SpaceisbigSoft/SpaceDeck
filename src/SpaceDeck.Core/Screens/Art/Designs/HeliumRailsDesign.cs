namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Two rails of light across the display, processor above and graphics card below, each with its temperature in its corner.</summary>
internal sealed class HeliumRailsDesign : IArtDesign
{
    /// <summary>Half a rail's length and its thickness, along and across the diagonal.</summary>
    private const double Half = 192, Thick = 18;

    private static readonly ArtPath Hatching = ArtPath.Hatch(new(-Half - 22, -36, (2 * Half) + 44, 72), 8, 45);
    private static readonly ArtPath Corridor = ArtPath.RoundRect(-Half - 22, -36, (2 * Half) + 44, 72, 18);

    public string Id => "helium-rails";

    public string Name => "Helium Rails";

    public string Group => "Helium";

    public int Order => 25;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Background", "#06070A"),
        new("cpu", "CPU", "#22D3EE"),
        new("gpu", "GPU", "#F97316"),
        new("numbers", "Numbers", "#F8FAFC"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var muted = p.Readable(p.Follow("#9FB0C4", "numbers"), ground, 4.5);
        var readings = HeliumReading.Of(m);
        var (first, second) = (readings[0], readings.Count > 1 ? readings[1] : null);

        Haze(c, m, p, first, 96, 105.6, 240);
        if (second is not null)
        {
            Haze(c, m, p, second, 384, 374.4, 249.6);
        }

        DrawRails(c, m, p, [.. readings.Where(r => r.HasGauge)]);
        DrawHero(c, p, first, isRight: false, muted);
        if (second is not null)
        {
            DrawHero(c, p, second, isRight: true, muted);
        }

        // The clock has its corner, or the place of the graphics card where there is none.
        var isTrouble = HeliumReading.DrawTrouble(c, m, p["numbers"], ground, 452, 72, ArtAnchor.End, 212);
        var date = new ArtText(ArtFont.InterMedium, 18, muted) { Anchor = ArtAnchor.End, Spacing = 0.4, MaxWidth = 150 };
        if (second is null)
        {
            c.Runs(452, 420, ArtAnchor.End, 200,
                new(m.Time, new(ArtFont.InterBold, 72, p["numbers"]) { Spacing = -2, EqualDigits = true }),
                new(m.AmPm, new(ArtFont.InterSemiBold, 26, muted), Dx: m.AmPm.Length > 0 ? 8 : 0));
            c.Text(m.Date.ToUpperInvariant(), 452, 452, date);
        }
        else
        {
            c.Text(m.FullTime, 452, 48, new(ArtFont.InterSemiBold, 28, p["numbers"]) { Anchor = ArtAnchor.End, Spacing = -0.4, EqualDigits = true, MaxWidth = 150 });
            if (!isTrouble)
            {
                c.Text(m.Date.ToUpperInvariant(), 452, 72, date);
            }
        }

        DrawLoop(c, m, p, muted);
    }

    /// <summary>The light in a reading's corner; in amber or red, and brighter, past a limit.</summary>
    private static void Haze(IArtCanvas c, ArtModel m, ArtPalette p, HeliumReading r, double x, double y, double radius)
    {
        var isCpu = r.Slot == "cpu";
        var strength = r.State switch
        {
            PumpDisplayState.Critical => 0.34,
            PumpDisplayState.Warning => 0.24,
            PumpDisplayState.NoReading => 0.06,
            _ => isCpu ? 0.16 : 0.18,
        };
        strength += r.IsTrouble
            ? (r.State == PumpDisplayState.Critical ? 0.16 : 0.14) * m.Motion.Pulse(r.State)
            : 0.05 * r.Share * m.Motion.Wave(isCpu ? 6.5 : 7.5);
        var near = ArtPalette.ForState(r.State, p[r.Slot], p["background"]);
        var far = r.IsTrouble ? near : p.Follow(isCpu ? "#0284C7" : "#EA580C", r.Slot);
        c.Rect(0, 0, 480, 480, ArtPaint.Radial(x, y, radius, new(0, near.Alpha(strength)), new(0.55, far.Alpha(strength * 0.3)), new(1, far.Alpha(0))));
    }

    private static void DrawRails(IArtCanvas c, ArtModel m, ArtPalette p, IReadOnlyList<HeliumReading> rails)
    {
        if (rails.Count == 0)
        {
            return;
        }

        var isPair = rails.Count > 1;
        var ground = p["background"];
        var outer = isPair ? 22 : Thick / 2;
        using (c.Transform(ArtMatrix.Translate(240, 240).Around(ArtMatrix.Rotate(-45))))
        {
            using (c.Clip(Corridor))
            {
                c.Stroke(Hatching, p.Follow("#F8FAFC", "numbers").Alpha(0.035), 1);
            }

            if (isPair)
            {
                c.Line(-Half - 14, 0, Half + 14, 0, p.Follow("#222C38", "background"), 1);
            }

            var tick = p.Follow("#4B5D70", "background");
            for (var i = 0; i <= 10; i++)
            {
                var at = -Half + (i * Half / 5);
                var end = outer + (i % 5 == 0 ? 7 : 5);
                c.Line(at, -end, at, -outer - 2, tick, 1.2);
                c.Line(at, outer + 2, at, end, tick, 1.2);
            }

            for (var i = 0; i < rails.Count; i++)
            {
                DrawRail(c, p, rails[i], isPair ? i == 0 ? -22 : 4 : -Thick / 2, isPair ? i == 0 ? -1 : 1 : 0);
            }

            for (var i = 1; i < 10; i++)
            {
                var at = -Half + (i * Half / 5);
                foreach (var top in isPair ? new[] { -22d, 4 } : [-Thick / 2])
                {
                    c.Line(at, top - 1, at, top + Thick + 1, ground, 2.6);
                }
            }

            for (var i = 0; i < rails.Count; i++)
            {
                if (rails[i].HasValue)
                {
                    var (tip, beside, bright) = (Tip(rails[i]), (i == 0 ? -1 : 1) * (outer + 5), Bright(p, rails[i]));
                    var light = m.Motion.Wave(i == 0 ? 2.6 : 2.2);
                    c.Circle(tip, beside, 9, ArtPaint.Radial(tip, beside, 9, new(0, bright.Alpha(0.6 * light)), new(1, bright.Alpha(0))));
                    c.Circle(tip, beside, 3, bright);
                }
            }
        }

        // The loads, upright beside the end of the light; they stop before the clock and the bottom row.
        for (var i = 0; i < rails.Count; i++)
        {
            if (rails[i].Percent.Length == 0)
            {
                continue;
            }

            var style = new ArtText(ArtFont.InterBold, 24, p.Readable(Bright(p, rails[i]), ground)) { EqualDigits = true };
            const double turn = 0.70710678;
            if (i == 0)
            {
                var (u, v) = (Math.Clamp(Tip(rails[i]), -Half, 146), -outer - 5);
                var y = 240 + ((v - u) * turn) - 12.4;
                var aside = 12 * Math.Clamp(1.6 - (Math.Abs(y - 186) / 18), 0, 1); // past the clock speed and the watts
                c.Text(rails[i].Percent, 240 + ((u + v) * turn) - 11.4 + aside, y, style.End);
            }
            else
            {
                var (u, v) = (Math.Clamp(Tip(rails[i]), -162, Half), outer + 5);
                var half = ArtFonts.Measure(rails[i].Percent, style) / 2;
                var x = 240 + ((u + v) * turn) + 28;
                var over = Math.Max(0, x + half - 453); // moves down the rail instead of over the edge
                c.Text(rails[i].Percent, x - over, 240 + ((v - u) * turn) + 21 + (0.8 * over), style.Middle);
            }
        }
    }

    /// <summary>Where the light ends, along the rail.</summary>
    private static double Tip(HeliumReading r) => -Half + (2 * Half * r.Share);

    private static Rgba Bright(ArtPalette p, HeliumReading r) => r.GaugeState == PumpDisplayState.Normal
        ? p.Follow(r.Slot == "cpu" ? "#67E8F9" : "#FDBA74", r.Slot)
        : ArtPalette.ForState(r.GaugeState, p[r.Slot], p["background"]);

    /// <param name="side">On which side of the rail its light may spill: -1 above, 1 below, 0 both.</param>
    private static void DrawRail(IArtCanvas c, ArtPalette p, HeliumReading r, double top, int side)
    {
        var isCpu = r.Slot == "cpu";
        var slot = r.Slot;
        var track = ArtPath.RoundRect(-Half, top, 2 * Half, Thick, Thick / 2);
        c.Fill(track, ArtPaint.LinearInBox(0, 0, 1, 0, new(0, p.Follow(isCpu ? "#0D1924" : "#1E140E", slot)), new(1, p.Follow(isCpu ? "#132634" : "#281A12", slot))));
        c.Stroke(track, p.Follow(isCpu ? "#1E3648" : "#402618", slot), 1);
        var length = 2 * Half * r.Share;
        if (length < 0.5)
        {
            return;
        }

        var state = ArtPalette.ForState(r.GaugeState, p[slot], p["background"]);
        var isNormal = r.GaugeState == PumpDisplayState.Normal;
        Rgba Own(string cpu, string gpu, double lighter) => isNormal ? p.Follow(isCpu ? cpu : gpu, slot) : state.Lighter(lighter);
        var (dark, middle, bright) = (Own("#0284C7", "#EA580C", -0.12), Own("#06B6D4", "#F97316", 0), Own("#67E8F9", "#FDBA74", 0.1));

        // A light shorter than the rail is thick slides in from the end, round as ever.
        var width = Math.Max(length, Thick);
        var left = -Half + length - width;
        using (c.Clip(ArtPath.Rect(-Half - 22, side > 0 ? 2 : -42, (2 * Half) + 44, side == 0 ? 84 : 40)))
        {
            c.Rect(left - 9, top - 9, width + 18, Thick + 18, dark.Alpha(0.10), 18);
            c.Rect(left - 5, top - 5, width + 10, Thick + 10, middle.Alpha(0.18), 14);
            c.Rect(left - 2, top - 2, width + 4, Thick + 4, bright.Alpha(0.26), 11);
        }

        using (c.Clip(track))
        {
            c.Rect(left, top, width, Thick, ArtPaint.LinearInBox(0, 0, 1, 0, new(0, dark), new(isCpu ? 0.55 : 0.52, middle), new(1, bright)), Thick / 2);
            using (c.Clip(ArtPath.RoundRect(left, top, width, Thick, Thick / 2)))
            {
                // Light runs through the rail to its end, faster with the load; what is lit still ends at the reading.
                foreach (var (at, strength) in HeliumReading.Lights(r.Flow, 2))
                {
                    var x = -Half + (length * at);
                    var shine = p.Follow("#F8FAFC", "numbers");
                    c.Rect(x - 46, top, 92, Thick, ArtPaint.Linear(x - 46, 0, x + 46, 0,
                        new(0, shine.Alpha(0)), new(0.7, shine.Alpha(0.55 * strength)), new(1, shine.Alpha(0))));
                }

                c.Rect(left, top + 2.5, width - 4.5, 3.5, p.Follow("#F8FAFC", "numbers").Alpha(isCpu ? 0.28 : 0.24), 1.75);
            }
        }
    }

    private static void DrawHero(IArtCanvas c, ArtPalette p, HeliumReading r, bool isRight, Rgba muted)
    {
        var ground = p["background"];
        var isCpu = r.Slot == "cpu";
        var down = isRight ? 226 : 0;
        var own = ArtPalette.ForState(r.State, p[r.Slot], ground);
        var bright = p.Readable(p.Follow(isCpu ? "#67E8F9" : "#FDBA74", r.Slot), ground);
        var label = new ArtText(ArtFont.InterBold, 24, bright) { Spacing = 1.2, Anchor = isRight ? ArtAnchor.End : ArtAnchor.Start };
        var gap = r.IsTrouble ? 32 : 18; // between the edge and the label
        if (r.IsTrouble)
        {
            c.Mark(r.State, isRight ? 430 : 26, down + 28.5, 23, own);
        }
        else
        {
            c.Circle(isRight ? 446 : 34, down + 40, 5, own.Alpha(r.HasValue ? 1 : 0.4));
        }

        HeliumReading.DrawLabel(c, r.Label, isRight ? 452 - gap : 28 + gap, down + 48, label, r.State, ground);

        var number = new ArtText(ArtFont.InterBold, 104, r.IsTrouble ? own : r.HasValue ? p["numbers"] : muted.Alpha(0.5)) { Spacing = -2, EqualDigits = true };
        var isDegree = r.ShortUnit == "°";
        var unit = new ArtText(ArtFont.InterMedium, isDegree ? 40 : 30, own);
        ArtRun[] runs = r.HasValue ? [new(r.Number, number), new(r.ShortUnit, unit, isDegree ? 4 : 9, isDegree ? -46 : 0)] : [new(r.Number, number)];
        c.Runs(isRight ? 452 : 26, down + (isRight ? 150 : 148), isRight ? ArtAnchor.End : ArtAnchor.Start, 200, runs);
        HeliumReading.DrawFacts(c, isRight ? 452 : 28, down + (isRight ? 180 : 178), isRight ? ArtAnchor.End : ArtAnchor.Start, isRight ? 176 : 150,
            new(ArtFont.InterMedium, 18, muted) { EqualDigits = true }, p.Follow("#4B5D70", "numbers"), r.Clock, r.Power);
    }

    /// <summary>Coolant, pump and fans in the lower left corner, as far as there are any.</summary>
    private static void DrawLoop(IArtCanvas c, ArtModel m, ArtPalette p, Rgba muted)
    {
        var ground = p["background"];
        var at = 28d;
        void Column(string name, string number, PumpDisplayState state, Rgba colour, double width)
        {
            if (at > 28)
            {
                c.Line(at - 12, 410, at - 12, 454, p.Follow("#2B3847", "background"), 1.2);
            }

            var label = new ArtText(ArtFont.InterSemiBold, 18, muted);
            var value = new ArtText(ArtFont.InterSemiBold, 24, ArtPalette.ForState(state, colour, ground)) { EqualDigits = true, MaxWidth = width - 14 };
            var (labelWidth, valueWidth) = (c.Text(name, at, 424, label), c.Text(number, at, 452, value));
            var isAbove = labelWidth < valueWidth;
            c.Mark(state, at + (isAbove ? labelWidth : valueWidth) + 4, isAbove ? 409 : 434, isAbove ? 17 : 19, ArtPalette.ForState(state, colour, ground));
            at += width;
        }

        if (m.Coolant is { } coolant && m.Main != coolant)
        {
            Column("COOLANT", coolant.Number + (coolant.HasValue ? "°" : ""), coolant.State, coolant.HasValue ? p.Readable(p.Follow("#67E8F9", "cpu"), ground) : muted, 110);
        }

        if (m.Pump is { } pump && m.Main != pump)
        {
            Column("PUMP", pump.Number, pump.State, pump.HasValue ? p["numbers"] : muted, 86);
        }

        if (m.Fans is { } fans)
        {
            Column("FANS", fans.Number, PumpDisplayState.Normal, fans.HasValue ? p["numbers"] : muted, 90);
        }
    }
}
