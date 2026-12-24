namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// Three glass dials that overlap like planets: the processor behind, the graphics card in front of it, the coolant as their
/// moon. The rings of the first two show the load, the moon's its temperature.
/// </summary>
internal sealed class HeliumOrbitsDesign : IArtDesign
{
    private static readonly ArtPath Grid = ArtPath.Dots(new(0, 0, 480, 480), 24, 1);

    public string Id => "helium-orbits";

    public string Name => "Helium Orbits";

    public string Group => "Helium";

    public int Order => 24;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "CPU", "#2DD4BF"),
        new("gpu", "GPU", "#FACC15"),
        new("liquid", "Coolant", "#38BDF8"),
        new("numbers", "Numbers", "#F8FAFC"),
        new("background", "Background", "#0B1118"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(240, 240, 346,
        new(0, p.Follow("#111922", "background")), new(1, p.Follow("#070A0E", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var first = m.Main;
        var second = m.Gpu is { } gpu && first.Part != PumpDisplayPart.Gpu ? gpu : null;
        var moon = m.Coolant is { } coolant && first.Part != PumpDisplayPart.Coolant ? coolant : null;

        c.Fill(Grid, p.Follow("#475C75", "background").Alpha(0.22));
        Ambient(c, 163, 168, 211, p[SlotOf(first)].Alpha(0.14 + (0.05 * m.Motion.Wave(6.1))));
        if (second is not null)
        {
            Ambient(c, 346, 278, 182, p["gpu"].Alpha(0.11 + (0.05 * m.Motion.Wave(7.3))));
        }

        DrawCorner(c, m, p);
        var hasFooter = DrawFooter(c, m, p, first.Part);

        // Alone, the first dial is bigger and its ring goes further round: nothing covers it then.
        var (x, y, scale) = second is not null ? (174d, 168d, 1d) : hasFooter ? (188d, 232d, 1.13) : (206d, 268d, 1.28);
        var (moonX, moonY) = second is not null ? (91d, 330d) : (390d, 320d);
        var big = new Dial(p, first, SlotOf(first), 136, 118, 12);
        var ring = second is not null ? 225 : 270;
        var (load, power) = ExtrasOf(m, first);
        using (c.Transform(new(scale, 0, 0, scale, x, y)))
        {
            DrawGlass(c, m.Motion, p, big, "#1A2632", "#0D141B", "#080C10");
        }

        if (moon is not null)
        {
            // Before the big ring, so that its shadow never lies on the ring's start.
            using (c.Translate(moonX, moonY))
            {
                DrawMoon(c, m.Motion, p, moon);
            }
        }

        using (c.Transform(new(scale, 0, 0, scale, x, y)))
        {
            var share = load is null ? first.Fraction : load.Share ?? 0;
            DrawTicks(c, p, big, ring, share);
            DrawRing(c, m.Motion, big, 135, ring, share, isTemperature: load is null);
            DrawReadout(c, p, big, load, power, 76, -66);
        }

        if (second is not null)
        {
            var small = new Dial(p, second, "gpu", 106, 90, 10);
            (load, power) = ExtrasOf(m, second);
            using (c.Translate(346, 280))
            {
                DrawGlass(c, m.Motion, p, small, "#1F252E", "#10141A", "#080A0E");
                DrawRing(c, m.Motion, small, 120, 300, load is null ? second.Fraction : load.Share ?? 0, isTemperature: load is null);
                DrawReadout(c, p, small, load, power, 60, -52);
            }
        }
    }

    private static string SlotOf(PumpDisplayValue value) => value.Part switch
    {
        PumpDisplayPart.Cpu => "cpu",
        PumpDisplayPart.Gpu => "gpu",
        _ => "liquid",
    };

    private static (ArtReading? Load, ArtReading? Power) ExtrasOf(ArtModel m, PumpDisplayValue value) => value.Part switch
    {
        PumpDisplayPart.Cpu => (m.CpuLoad, m.CpuPower),
        PumpDisplayPart.Gpu => (m.GpuLoad, m.GpuPower),
        _ => (null, null),
    };

    private static Rgba Muted(ArtPalette p) => p.Readable(p.Follow("#9AA9BC", "numbers"), p["background"]);

    private static void Ambient(IArtCanvas c, double x, double y, double radius, Rgba colour) =>
        c.Fill(ArtPath.Circle(x, y, radius), ArtPaint.Radial(x, y, radius, new(0, colour), new(1, colour.Alpha(0))));

    /// <summary>The dial's glass with its shadow, about 0, 0; past a limit its rim lights up.</summary>
    private static void DrawGlass(IArtCanvas c, ArtMotion motion, ArtPalette p, Dial dial, string light, string middle, string dark)
    {
        var r = dial.Radius;
        c.Circle(0, 8, r + 14, Rgba.Black.Alpha(0.16));
        c.Circle(0, 6, r + 8, Rgba.Black.Alpha(0.28));
        c.Circle(0, 4, r + 3, Rgba.Black.Alpha(0.40));
        var body = ArtPath.Circle(0, 0, r);
        c.Fill(body, ArtPaint.Radial(r * -0.28, r * -0.44, r * 1.4,
            new(0, p.Follow(light, "background")), new(0.68, p.Follow(middle, "background")), new(1, p.Follow(dark, "background"))));
        c.Stroke(body, ArtPaint.Linear(-r, -r, r, r,
            new(0, p.Follow("#CBD5E1", "numbers").Alpha(0.38)), new(0.45, p.Follow("#64748B", "numbers").Alpha(0.18)), new(1, p.Follow("#0F172A", "background").Alpha(0.52))), 1.5);
        c.Stroke(ArtPath.Circle(0, 0, r - (r > 120 ? 9 : 7)), p.Follow("#334155", "background").Alpha(0.45), 0.75);
        if (dial.Value.IsTrouble)
        {
            c.Glow(body, dial.Colour, 3, (dial.IsCritical ? 18 : 10) * (1 + (0.5 * motion.Pulse(dial.Value.State))), (dial.IsCritical ? 0.6 : 0.35) * (1 + (0.6 * motion.Pulse(dial.Value.State))));
            c.Stroke(body, dial.Colour, (dial.IsCritical ? 4.5 : 2.5) * (1 + (0.35 * motion.Pulse(dial.Value.State))));
        }

        DrawSatellite(c, motion, dial);
    }

    /// <summary>A point of light that circles in the rim: the fans drive the big dials', the pump the coolant's.</summary>
    private static void DrawSatellite(IArtCanvas c, ArtMotion motion, Dial dial)
    {
        var presence = HeliumTrio.Presence(motion);
        if (presence <= 0 || !dial.Value.HasValue)
        {
            return;
        }

        // Neighbours turn against each other, like gears.
        var (turns, start) = dial.Slot switch { "cpu" => (motion.FanTurns * 0.5, 250d), "gpu" => (motion.FanTurns * -0.66, 20d), _ => (motion.PumpTurns, 200d) };
        var at = start + (360 * (turns % 1));
        var radius = dial.Radius - 1;
        for (var i = 1; i <= 4; i++)
        {
            c.Arc(0, 0, radius, at - (Math.Sign(turns) * 13 * i), at, dial.OwnLight.Alpha(0.17 * presence), ArtStroke.Round(2));
        }

        var point = ArtPath.On(0, 0, radius, at);
        HeliumTrio.Patch(c, point.X, point.Y, 9, 9, dial.OwnLight.Alpha(0.7 * presence));
        c.Circle(point.X, point.Y, 2.2, dial.Spark.Alpha(presence));
    }

    private static void DrawTicks(IArtCanvas c, ArtPalette p, Dial dial, int sweep, double share)
    {
        for (var at = 0; at <= sweep; at += 15)
        {
            var isLong = at % 45 == 0;
            var isReached = dial.Value.HasValue && share > 0 && at <= sweep * share;
            var angle = (135 + at) * Math.PI / 180;
            var (dx, dy) = (Math.Cos(angle), Math.Sin(angle));
            var inner = isLong ? 102 : 104;
            var colour = isReached ? p[dial.Slot].Alpha(isLong ? 0.75 : 0.55) : Muted(p).Alpha(isLong ? 0.50 : 0.34);
            c.Line(dx * inner, dy * inner, dx * 108, dy * 108, colour, ArtStroke.Round(isLong ? 1.6 : 1.2));
        }
    }

    private static void DrawRing(IArtCanvas c, ArtMotion motion, Dial dial, double from, double sweep, double share, bool isTemperature)
    {
        var (r, width) = (dial.Ring, dial.Width);
        c.Arc(0, 0, r, from, from + sweep, dial.Track, ArtStroke.Round(width));
        if (share <= 0.002 || (isTemperature && !dial.Value.HasValue))
        {
            return;
        }

        // A ring that shows the load keeps its colour when it is the temperature that is too high.
        var isTrouble = isTemperature && dial.Value.IsTrouble;
        var colour = isTrouble ? dial.Colour : dial.Own;
        var end = from + (sweep * Math.Min(1, share));
        var arc = ArtPath.Arc(0, 0, r, from, end);
        c.Stroke(arc, colour.Alpha(0.12), ArtStroke.Round(width * 2));
        c.Stroke(arc, colour.Alpha(0.23), ArtStroke.Round(width * 1.42));
        c.Stroke(arc, isTrouble ? (ArtPaint)colour : dial.Sweep(), ArtStroke.Round(width));
        var flow = dial.Slot switch { "cpu" => motion.CpuFlow, "gpu" => motion.GpuFlow, _ => motion.PumpTurns * 0.6 };
        HeliumTrio.RunAlong(c, 0, 0, r, from, end, flow, dial.Spark, width);
        var tip = ArtPath.On(0, 0, r, end);
        HeliumTrio.Patch(c, tip.X, tip.Y, width * 1.9, width * 1.9, (isTrouble ? colour : dial.OwnLight).Alpha(0.5 * motion.Wave(3.3)));
        c.Circle(tip.X, tip.Y, width * 0.27, dial.Spark);
    }

    private static void DrawReadout(IArtCanvas c, ArtPalette p, Dial dial, ArtReading? load, ArtReading? power, double size, double top)
    {
        // Every line that is missing lets the rest sink towards the middle.
        var value = dial.Value;
        using (c.Translate(0, ((load is null ? 1 : 0) + (power is null ? 1 : 0)) * (size > 70 ? 13 : 11)))
        {
            var label = new ArtText(ArtFont.MonoBold, 18, dial.Light) { Spacing = 1.8 };
            var name = value.Name.ToUpperInvariant();
            var width = ArtFonts.Measure(name, label) - 1.8;
            var mark = value.IsTrouble ? 22 : 8;
            var start = (width + mark + 7) / -2;
            if (value.IsTrouble)
            {
                c.Mark(value.State, start, top - 18, mark, dial.Colour);
            }
            else
            {
                c.Circle(start + 4, top - 6, 4, dial.Own);
            }

            c.Text(name, start + mark + 7, top, label);

            var baseline = size > 70 ? 6 : 7;
            var isDegrees = value.Unit.StartsWith('°');
            c.Runs(0, baseline, ArtAnchor.Middle, dial.Ring * 1.58,
                new(value.Number, new(ArtFont.InterBold, size, dial.IsCritical ? dial.Light : value.HasValue ? p["numbers"] : Muted(p)) { EqualDigits = true }),
                new(isDegrees && value.HasValue ? "°" : "", new(ArtFont.InterMedium, size * 0.355, dial.Light), Dx: isDegrees && value.HasValue ? size * 0.05 : 0, Dy: size * -0.45));

            var y = baseline + (size > 70 ? 36 : 31);
            if (!isDegrees)
            {
                c.Text(value.Unit, 0, y, new(ArtFont.Mono, 18, Muted(p)) { Anchor = ArtAnchor.Middle });
            }

            if (load is not null)
            {
                c.Text(load.Text, 0, y, new(ArtFont.MonoBold, 24, load.HasValue ? dial.OwnLight : Muted(p)) { Anchor = ArtAnchor.Middle });
                y += size > 70 ? 26 : 24;
            }

            if (power is not null)
            {
                c.Text(power.Text, 0, y, new(ArtFont.Mono, 18, p.Readable(p.Follow("#CBD5E1", "numbers"), p["background"])) { Anchor = ArtAnchor.Middle });
            }
        }
    }

    private static void DrawMoon(IArtCanvas c, ArtMotion motion, ArtPalette p, PumpDisplayValue value)
    {
        var dial = new Dial(p, value, "liquid", 60, 51, 6);
        DrawGlass(c, motion, p, dial, "#142330", "#0A1219", "#060B10");
        DrawRing(c, motion, dial, 135, 270, value.Fraction, isTemperature: true);
        if (value.IsTrouble)
        {
            c.Mark(value.State, -12, -40, 24, dial.Colour);
        }
        else
        {
            c.Text("LIQUID", 0, -17, new(ArtFont.MonoBold, 18, dial.Light) { Anchor = ArtAnchor.Middle, MaxWidth = 70 });
        }

        c.Runs(0, 24, ArtAnchor.Middle, 80,
            new(value.Number, new(ArtFont.InterBold, 46, dial.IsCritical ? dial.Light : value.HasValue ? p["numbers"] : Muted(p)) { EqualDigits = true }),
            new(value.HasValue ? "°" : "", new(ArtFont.InterMedium, 17, dial.Light), Dx: value.HasValue ? 2.5 : 0, Dy: -21));
    }

    /// <summary>Time, date and memory.</summary>
    private static void DrawCorner(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var muted = Muted(p);
        c.Runs(452, 52, ArtAnchor.End, 136,
            new(m.Time, new(ArtFont.MonoBold, 30, p["numbers"])),
            new(m.AmPm, new(ArtFont.Mono, 18, muted), Dx: m.AmPm.Length > 0 ? 4 : 0));
        c.Text(m.Date.ToUpperInvariant().Replace(", ", "·", StringComparison.Ordinal), 452, 78, new(ArtFont.Mono, 18, muted) { Anchor = ArtAnchor.End, MaxWidth = 130 });
        if (m.Memory is not { } memory)
        {
            return;
        }

        c.Rect(322, 89.5, 130, 1, p.Follow("#334155", "numbers"));
        c.Runs(452, 114, ArtAnchor.End, 130,
            new("MEM ", new(ArtFont.Mono, 18, muted)),
            new(memory.HasValue && memory.Total.Length > 0 ? $"{memory.Number}/{memory.Total}" : memory.Text, new(ArtFont.MonoBold, 18, p.Readable(p.Follow("#CBD5E1", "numbers"), p["background"]))));
        var bar = ArtPath.RoundRect(322, 124, 130, 6, 3);
        c.Fill(bar, p.Follow("#1C2A39", "liquid"));
        using (c.Clip(bar))
        {
            c.Rect(322, 124, 130 * Math.Clamp(memory.Share ?? 0, 0, 1), 6, p["liquid"], memory.Share > 0.05 ? 3 : 0);
        }
    }

    /// <summary>Pump, fans and graphics memory; what is wrong takes the place of the last two, a notice that of all.</summary>
    /// <returns>False when there is nothing to show.</returns>
    private static bool DrawFooter(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayPart shown)
    {
        var (ground, numbers) = (p["background"], p["numbers"]);
        var parts = new List<(string Label, string Number, string Unit, Rgba Dot, PumpDisplayState State)>();
        if (m.Pump is { } pump && shown != PumpDisplayPart.Pump)
        {
            parts.Add(("PUMP", pump.Number, pump.HasValue ? "RPM" : "", p["liquid"], pump.State));
        }

        if (m.Fans is { } fans)
        {
            parts.Add(("FANS", fans.Number, fans.HasValue ? fans.Unit : "", p.Follow("#94A3B8", "numbers"), PumpDisplayState.Normal));
        }

        if (m.VideoMemory is { } video)
        {
            parts.Add(("VRAM", video.HasValue && video.Total.Length > 0 ? $"{video.Number}/{video.Total}" : video.Number, video.HasValue ? video.Unit : "", p["gpu"], PumpDisplayState.Normal));
        }

        var alert = m.Alert;
        if (parts.Count == 0 && alert is null && m.Notice.Length == 0)
        {
            return false;
        }

        c.Rect(28, 399.5, 424, 1, p.Follow("#334155", "numbers"));
        if (m.Notice.Length > 0)
        {
            c.Text(m.Notice, 240, 438, new(ArtFont.MonoBold, 21, numbers) { Anchor = ArtAnchor.Middle, MaxWidth = 424 });
            return true;
        }

        if (alert is not null)
        {
            var hasPump = parts.Count > 0 && parts[0].Label == "PUMP";
            var colour = ArtPalette.ForState(alert.State, numbers, ground);
            var room = hasPump ? 268 : 424;
            var isCritical = alert.State == PumpDisplayState.Critical;
            var style = new ArtText(ArtFont.MonoBold, 19, isCritical ? ArtPalette.InkOn(colour) : colour) { Anchor = ArtAnchor.Middle, MaxWidth = room - 26 };
            var box = ArtPath.RoundRect(452 - room, 412, room, 42, 10);
            c.Fill(box, isCritical ? colour : colour.Alpha(0.12));
            c.Stroke(box, colour, 1.5);
            c.Text(HeliumTrio.AlertText(m, style), 452 - (room / 2d), 440, style);
            parts = hasPump ? [parts[0]] : [];
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var (x, anchor) = i == 0 ? (28d, ArtAnchor.Start) : i == parts.Count - 1 ? (452d, ArtAnchor.End) : (240d, ArtAnchor.Middle);
            var isTrouble = part.State is PumpDisplayState.Warning or PumpDisplayState.Critical;
            var label = new ArtText(ArtFont.Mono, 18, ArtPalette.ForState(part.State, Muted(p), ground));
            var lead = isTrouble ? 26 : 16;
            var width = ArtFonts.Measure(part.Label, label) + lead;
            var start = anchor switch { ArtAnchor.Start => x, ArtAnchor.End => x - width, _ => x - (width / 2) };
            if (isTrouble)
            {
                c.Mark(part.State, start, 408, 21, ArtPalette.ForState(part.State, ground, ground));
            }
            else
            {
                c.Circle(start + 4, 419, 4, part.Dot);
            }

            c.Text(part.Label, start + lead, 425, label);
            c.Runs(x, 452, anchor, 136,
                new(part.Number, new(ArtFont.MonoBold, 24, ArtPalette.ForState(part.State, numbers, ground))),
                new(part.Unit, new(ArtFont.Mono, 18, Muted(p)), Dx: part.Unit.Length > 0 ? 4 : 0));
        }

        return true;
    }

    /// <summary>A dial's measures and colours.</summary>
    private sealed record Dial(ArtPalette P, PumpDisplayValue Value, string Slot, double Radius, double Ring, double Width)
    {
        public bool IsCritical => Value.State == PumpDisplayState.Critical;

        public Rgba Own => P[Slot];

        /// <summary>Amber or red past a limit.</summary>
        public Rgba Colour => ArtPalette.ForState(Value.State, Own, P["background"]);

        public Rgba OwnLight => P.Readable(P.Follow(Pick("#5EEAD4", "#FDE047", "#7DD3FC"), Slot), P["background"]);

        public Rgba Light => Value.IsTrouble ? Colour.Lighter(0.05) : OwnLight;

        public Rgba Track => P.Follow(Pick("#1E2D3B", "#3A3020", "#182738"), Slot);

        public Rgba Spark => P.Follow(Pick("#ECFEFF", "#FEFCE8", "#E0F2FE"), Slot);

        public ArtPaint Sweep() => ArtPaint.Linear(-Ring * 0.85, Ring * 0.75, Ring * (Slot == "cpu" ? 0.1 : 0.85), -Ring * 0.9,
            new(0, P.Follow(Pick("#0D9488", "#D97706", "#0284C7"), Slot)), new(0.57, Own), new(1, P.Follow(Pick("#99F6E4", "#FEF08A", "#7DD3FC"), Slot)));

        private string Pick(string cpu, string gpu, string liquid) => Slot switch { "cpu" => cpu, "gpu" => gpu, _ => liquid };
    }
}
