namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>A smoked dial: two rings of thirty blocks for the loads, the temperatures inside, the coolant in the opening.</summary>
internal sealed class HeliumChronometerDesign : IArtDesign
{
    private const double From = 135, Sweep = 270;
    private const int Blocks = 30;

    /// <summary>The rings without the gaps between their blocks.</summary>
    private static readonly ArtPath BlockShapes = Wedges();
    private static readonly ArtPath SmallTicks = Ticks(isLarge: false);
    private static readonly ArtPath LargeTicks = Ticks(isLarge: true);

    public string Id => "helium-chronometer";

    public string Name => "Helium Chronometer";

    public string Group => "Helium";

    public int Order => 27;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Background", "#0E0B08"),
        new("cpu", "CPU", "#CBD5E1"),
        new("gpu", "GPU", "#F59E0B"),
        new("numbers", "Numbers", "#FFF8EB"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(240, 230.4, 297.6,
        new(0, p.Follow("#1E1811", "background")), new(0.56, p.Follow("#100D0A", "background")), new(1, p.Follow("#0A0806", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var label = p.Readable(p.Follow("#B8A282", "numbers"), ground, 4.5);
        c.Stroke(SmallTicks, p.Follow("#5C4D3B", "background"), 1.2);
        c.Stroke(LargeTicks, p.Follow("#A68B66", "background"), 1.8);

        var readings = HeliumReading.Of(m);
        var rings = readings.Where(r => r.HasGauge).ToList();
        if (rings.Count > 0)
        {
            DrawRing(c, p, rings[^1], 186, 20); // the graphics card outside
        }

        if (rings.Count > 1)
        {
            DrawRing(c, p, rings[0], 158, 18);
        }

        c.Arc(240, 240, rings.Count > 1 ? 140 : 166, From, From + Sweep, p.Follow("#3F3427", "background"), 1.2);

        if (readings.Count > 1)
        {
            DrawReading(c, m, p, readings[0], 171, label);
            DrawReading(c, m, p, readings[1], 309, label);
            c.Line(240, 168, 240, 296, p.Follow("#3E3428", "background"), 1.2);
        }
        else
        {
            DrawOnly(c, m, p, readings[0], label);
        }

        DrawOpening(c, m, p, readings[0], label);
        DrawCorners(c, m, p, label);
        HeliumReading.DrawTrouble(c, m, p["numbers"], ground, 240, 450, ArtAnchor.Middle, 262);
    }

    private static void DrawRing(IArtCanvas c, ArtPalette p, HeliumReading r, double radius, double width)
    {
        var isCpu = r.Slot == "cpu";
        var isNormal = r.GaugeState == PumpDisplayState.Normal;
        var own = ArtPalette.ForState(r.GaugeState, p[r.Slot], p["background"]);
        var whole = ArtPath.Arc(240, 240, radius, From, From + Sweep);
        var lit = r.Share > 0.001 ? ArtPath.Arc(240, 240, radius, From, From + (Sweep * r.Share)) : null;
        if (lit is not null)
        {
            c.Stroke(lit, own.Alpha(isCpu ? 0.08 : 0.09), width + (isCpu ? 8 : 10));
        }

        using (c.Clip(BlockShapes))
        {
            c.Stroke(whole, p.Follow(isCpu ? "#262E37" : "#2E251A", r.Slot), width);
            if (lit is null)
            {
                return;
            }

            c.Stroke(lit, own.Alpha(isCpu ? 0.18 : 0.20), width + (isCpu ? 6 : 8));

            // The colours span the whole ring, however much of it is lit.
            var box = whole.Bounds;
            ArtPaint paint = isCpu
                ? ArtPaint.LinearInBox(0.14, 0.86, 0.86, 0.14, new(0, Tone("#64748B", -0.2)), new(0.52, Tone("#CBD5E1", 0)), new(1, isNormal ? p.Follow("#FFF8EB", "numbers") : own.Lighter(0.1)))
                : ArtPaint.LinearInBox(0.14, 0.90, 0.88, 0.08, new(0, Tone("#B45309", -0.2)), new(0.44, Tone("#F59E0B", 0)), new(0.8, Tone("#FBBF24", 0.04)), new(1, Tone("#FFD166", 0.08)));
            c.Stroke(lit, paint.For(box), width);

            // A light goes round from block to block, faster with the load, as far as the ring is lit.
            var shine = p.Follow("#FFF8EB", "numbers");
            foreach (var (at, strength) in HeliumReading.Lights(r.Flow, 2))
            {
                var spot = ArtPath.On(240, 240, radius, From + (Sweep * r.Share * at));
                c.Stroke(lit, ArtPaint.Radial(spot.X, spot.Y, 54, new(0, shine.Alpha(0.75 * strength)), new(0.4, shine.Alpha(0.4 * strength)), new(1, shine.Alpha(0))), width);
            }
        }

        Rgba Tone(string original, double lighter) => isNormal ? p.Follow(original, r.Slot) : own.Lighter(lighter);
    }

    private static void DrawReading(IArtCanvas c, ArtModel m, ArtPalette p, HeliumReading r, double x, Rgba label)
    {
        var ground = p["background"];
        var own = ArtPalette.ForState(r.State, p[r.Slot], ground);
        var bright = p.Readable(p.Follow(r.Slot == "cpu" ? "#CBD5E1" : "#FBBF24", r.Slot), ground);
        Halo(c, m, own, r.State, x, 226, 84);
        DrawName(c, p, r, x, 186, 24);
        var number = Number(p, r, own, 58, label);
        ArtRun[] runs = r.HasValue ? [new(r.Number, number), new(r.ShortUnit, new(ArtFont.InterMedium, 22, own), 2, r.ShortUnit == "°" ? -26 : 0)] : [new(r.Number, number)];
        c.Runs(x, 246, ArtAnchor.Middle, 120, runs);

        // The load is the ring's, the watts stand under it: next to each other they would touch the ring.
        if (r.Load is { HasValue: true } load)
        {
            c.Text(load.Text, x, 274, new(ArtFont.InterBold, 21, bright) { Anchor = ArtAnchor.Middle, EqualDigits = true });
        }

        if (r.Power is { HasValue: true } power)
        {
            c.Text(power.Text, x, r.Load is { HasValue: true } ? 297 : 274, new(ArtFont.InterSemiBold, 18, label) { Anchor = ArtAnchor.Middle, EqualDigits = true, MaxWidth = 100 });
        }
    }

    /// <summary>One reading alone in the dial.</summary>
    private static void DrawOnly(IArtCanvas c, ArtModel m, ArtPalette p, HeliumReading r, Rgba label)
    {
        var own = ArtPalette.ForState(r.State, p[r.Slot], p["background"]);
        Halo(c, m, own, r.State, 240, 226, 150);
        DrawName(c, p, r, 240, 168, 28);
        var number = Number(p, r, own, 118, label) with { Spacing = -3 };
        ArtRun[] runs = r.HasValue ? [new(r.Number, number), new(r.ShortUnit, new(ArtFont.InterMedium, 44, own), r.ShortUnit == "°" ? 4 : 10, r.ShortUnit == "°" ? -52 : 0)] : [new(r.Number, number)];
        c.Runs(240, 268, ArtAnchor.Middle, 250, runs);
        HeliumReading.DrawFacts(c, 240, 300, ArtAnchor.Middle, 220, new(ArtFont.InterSemiBold, 20, label) { EqualDigits = true }, label.Alpha(0.6), r.Load, r.Power);
    }

    /// <summary>The pulsing light behind a reading past a limit.</summary>
    private static void Halo(IArtCanvas c, ArtModel m, Rgba colour, PumpDisplayState state, double x, double y, double radius)
    {
        if (m.Motion.Pulse(state) is > 0 and var pulse)
        {
            var strength = (state == PumpDisplayState.Critical ? 0.5 : 0.3) * pulse;
            c.Circle(x, y, radius, ArtPaint.Radial(x, y, radius, new(0, colour.Alpha(strength)), new(0.5, colour.Alpha(strength * 0.4)), new(1, colour.Alpha(0))));
        }
    }

    private static ArtText Number(ArtPalette p, HeliumReading r, Rgba own, double size, Rgba label) =>
        new(ArtFont.InterBold, size, r.IsTrouble ? own : r.HasValue ? p["numbers"] : label) { Spacing = -1.5, EqualDigits = true };

    /// <summary>The name with its dot in front, or the sign of a passed limit.</summary>
    private static void DrawName(IArtCanvas c, ArtPalette p, HeliumReading r, double x, double y, double size)
    {
        var ground = p["background"];
        var own = ArtPalette.ForState(r.State, p[r.Slot], ground);
        var style = new ArtText(ArtFont.InterBold, size, p.Readable(p.Follow(r.Slot == "cpu" ? "#CBD5E1" : "#FBBF24", r.Slot), ground)) { Spacing = 1 };
        var left = x - (ArtFonts.Measure(r.Label, style) / 2) + 8;
        if (r.IsTrouble)
        {
            c.Mark(r.State, left - (r.State == PumpDisplayState.Critical ? 31 : 26), y - (size * 0.81), size * 0.92, own);
        }
        else
        {
            c.Circle(left - 12, y - (size / 3), size * 0.1875, own.Alpha(r.HasValue ? 1 : 0.4));
        }

        HeliumReading.DrawLabel(c, r.Label, left, y, style, r.State, ground);
    }

    /// <summary>The coolant and its bar; without one, the course of the first temperature.</summary>
    private static void DrawOpening(IArtCanvas c, ArtModel m, ArtPalette p, HeliumReading first, Rgba label)
    {
        var ground = p["background"];
        if (m.Coolant is { } coolant && m.Main != coolant)
        {
            var warm = ArtPalette.ForState(coolant.State, p.Readable(p.Follow("#FFD166", "gpu"), ground), ground);
            Halo(c, m, warm, coolant.State, 240, 366, 80);
            var width = c.Text("COOLANT", 240, 336, new(ArtFont.InterBold, 18, label) { Anchor = ArtAnchor.Middle, Spacing = 1 });
            c.Mark(coolant.State, 240 - (width / 2) - 26, 319.5, 20, warm);
            var number = new ArtText(ArtFont.InterBold, 48, coolant.HasValue ? warm : label) { Spacing = -1, EqualDigits = true };
            ArtRun[] runs = coolant.HasValue
                ? [new(coolant.Number, number), new(coolant.Unit, new(ArtFont.InterSemiBold, 18, coolant.IsTrouble ? warm : p.Follow("#D4A359", "gpu")), 2, -21)]
                : [new(coolant.Number, number)];
            c.Runs(240, 388, ArtAnchor.Middle, 150, runs);
            if (coolant.HasScale)
            {
                var track = ArtPath.RoundRect(170, 406, 140, 8, 4);
                c.Fill(track, p.Follow("#2B2219", "background"));
                var filled = 140 * Math.Clamp(coolant.Fraction, 0, 1);
                if (coolant.HasValue && filled >= 0.5)
                {
                    using (c.Clip(track))
                    {
                        var length = Math.Max(8, filled);
                        c.Rect(170 + filled - length, 406, length, 8, coolant.IsTrouble
                            ? (ArtPaint)warm
                            : ArtPaint.LinearInBox(0, 0, 1, 0, new(0, p.Follow("#B45309", "gpu")), new(1, p.Follow("#FFD166", "gpu"))), 4);

                        // The coolant streams with the pump.
                        var shine = p.Follow("#FFF8EB", "numbers");
                        foreach (var (at, strength) in HeliumReading.Lights(m.Motion.PumpTurns * 1.5, 1))
                        {
                            var x = 170 + (filled * at);
                            c.Rect(Math.Max(170, x - 14), 406, Math.Min(filled, x - 156) - Math.Max(0, x - 184), 8, ArtPaint.Linear(x - 14, 0, x + 14, 0,
                                new(0, shine.Alpha(0)), new(0.6, shine.Alpha(0.7 * strength)), new(1, shine.Alpha(0))), 4);
                        }
                    }
                }

                foreach (var x in new[] { 170, 240, 310 })
                {
                    c.Line(x, 417, x, 422, p.Follow("#7D694E", "background"), 1.2);
                }
            }
        }
        else if (first.History.Count > 0)
        {
            c.Text(m.HistoryText.ToUpperInvariant(), 240, 408, new(ArtFont.InterBold, 18, label) { Anchor = ArtAnchor.Middle, Spacing = 1 });
            var past = m.Trace(first.History, 24);
            var (from, span) = HeliumReading.ScaleOf(m, first.History, 0.2);
            var points = past.Select((h, i) => new ArtPoint(170 + (i * 140 / 23d), 378 - (Math.Clamp((h.Share - from) / span, 0, 1) * 40))).ToList();
            var own = ArtPalette.ForState(first.State, p[first.Slot], ground);
            c.Stroke(ArtPath.Polyline(points), ArtPaint.Linear(170, 0, 310, 0, new(0, own.Alpha(0.25)), new(1, own)), ArtStroke.Round(2.6));
            c.Circle(points[^1].X, points[^1].Y, 4, own);
        }
    }

    private static void DrawCorners(IArtCanvas c, ArtModel m, ArtPalette p, Rgba label)
    {
        var ground = p["background"];
        var ink = p["numbers"];
        var name = new ArtText(ArtFont.InterSemiBold, 18, label);
        c.Text(m.FullTime, 28, 46, new(ArtFont.InterSemiBold, 24, ink) { Spacing = -0.3, EqualDigits = true, MaxWidth = 118 });
        if (m.Memory is { } memory)
        {
            c.Text(memory.OfTotal, 452, 46, new(ArtFont.InterSemiBold, 22, memory.HasValue ? ink : label) { Anchor = ArtAnchor.End, Spacing = -0.2, EqualDigits = true, MaxWidth = 116 });
            c.Text("RAM", 452, 68, name.End);
        }
        else
        {
            c.Text(m.Date, 452, 46, new(ArtFont.InterSemiBold, 20, label) { Anchor = ArtAnchor.End, MaxWidth = 112 });
        }

        if (m.Pump is { } pump && m.Main != pump)
        {
            var colour = ArtPalette.ForState(pump.State, pump.HasValue ? p.Readable(p.Follow("#FFD166", "gpu"), ground) : label, ground);
            c.Text(pump.Number, 28, 428, new(ArtFont.InterSemiBold, 24, colour) { EqualDigits = true, MaxWidth = 80 });
            var width = c.Text("PUMP", 28, 452, name);
            c.Mark(pump.State, 28 + width + 4, 436.5, 18, colour);
        }

        if (m.Fans is { } fans)
        {
            c.Text(fans.Number, 452, 428, new(ArtFont.InterSemiBold, 24, fans.HasValue ? ink : label) { Anchor = ArtAnchor.End, EqualDigits = true, MaxWidth = 80 });
            c.Text("FANS", 452, 452, name.End);
        }
    }

    /// <summary>One shape per block; the gaps between them have straight sides, 3.2 wide.</summary>
    private static ArtPath Wedges()
    {
        var all = new ArtPath();
        for (var i = 0; i < Blocks; i++)
        {
            var (from, to) = (From + (i * Sweep / Blocks), From + ((i + 1) * Sweep / Blocks));
            var (before, after) = (i == 0 ? 0 : 1.6, i == Blocks - 1 ? 0 : -1.6);
            all.Append(ArtPath.Polygon(At(from, 130, before), At(from, 215, before), At(to, 215, after), At(to, 130, after)));
        }

        return all;
    }

    /// <summary>A point beside a ray from the middle, so far to its clockwise side.</summary>
    private static ArtPoint At(double degrees, double radius, double beside)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(240 + (radius * cos) - (beside * sin), 240 + (radius * sin) + (beside * cos));
    }

    private static ArtPath Ticks(bool isLarge)
    {
        var all = new ArtPath();
        for (var i = 0; i <= Blocks; i++)
        {
            if (i % 5 == 0 == isLarge)
            {
                var (a, b) = (At(From + (i * Sweep / Blocks), isLarge ? 199 : 201, 0), At(From + (i * Sweep / Blocks), isLarge ? 210 : 208, 0));
                all.MoveTo(a.X, a.Y).LineTo(b.X, b.Y);
            }
        }

        return all;
    }
}
