namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// The processor above a lit horizon and the graphics card below it, each with its last minutes as bars: they grow away from
/// each other as the PC gets hot. With one of the two alone its bars stand on the horizon and shine on the floor.
/// </summary>
internal sealed class HeliumMirrorDesign : IArtDesign
{
    private const int Bars = 18;
    private const double Left = 28;
    private const double Right = 452;
    private const double FirstBar = 80;
    private const double BarStep = 21;
    private const double BarWidth = 15;

    /// <summary>The bars' scale in °C: fixed, so that a height always means the same.</summary>
    private const double Coolest = 40;
    private const double Hottest = 95;

    public string Id => "helium-mirror";

    public string Name => "Helium Mirror";

    public string Group => "Helium";

    public int Order => 22;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "CPU", "#22D3EE"),
        new("gpu", "GPU", "#F97316"),
        new("numbers", "Numbers", "#F8FAFC"),
        new("background", "Background", "#05070B"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        if (m.Cpu is { } cpu && m.Gpu is { } gpu)
        {
            DrawBoth(c, m, p, new Side(p, cpu, isGpu: false), new Side(p, gpu, isGpu: true));
        }
        else
        {
            DrawOne(c, m, p, new Side(p, m.Main, isGpu: m.Main.Part == PumpDisplayPart.Gpu));
        }
    }

    private static void DrawBoth(IArtCanvas c, ArtModel m, ArtPalette p, Side cpu, Side gpu)
    {
        Wash(c, m.Motion, cpu, 211, 168, 240, 0.18);
        Wash(c, m.Motion, gpu, 269, 259, 240, 0.19);

        // Without coolant, pump and fans the rest moves to the middle.
        var hasFooter = DrawFooter(c, m, p, null);
        using (c.Translate(0, hasFooter ? 0 : 32))
        {
            DrawLabel(c, cpu, Left, 41, isRight: false);
            DrawCorner(c, m, p, 41);
            DrawHero(c, m.Motion, p, cpu, Left, 121, 84, ArtAnchor.Start, 230);
            DrawLoad(c, m.Motion, p, cpu, m.CpuLoad, m.CpuPower, m.CpuClock, Right, 81, ArtAnchor.End);

            DrawHistory(c, m, p, cpu, m.CpuHistory, 203, 72, isUp: true);
            DrawHistory(c, m, p, gpu, m.GpuHistory, 213, 72, isUp: false);
            DrawHorizon(c, m.Motion, p, cpu, gpu, 208);
            DrawNotice(c, m, p, 208);

            DrawLabel(c, gpu, Right, 304, isRight: true);
            DrawLoad(c, m.Motion, p, gpu, m.GpuLoad, m.GpuPower, m.GpuClock, Left, 346, ArtAnchor.Start);
            DrawHero(c, m.Motion, p, gpu, Right, 386, 84, ArtAnchor.End, 230);
        }
    }

    private static void DrawOne(IArtCanvas c, ArtModel m, ArtPalette p, Side side)
    {
        Wash(c, m.Motion, side, 211, 168, 240, 0.18);
        Wash(c, m.Motion, side, 300, 330, 240, 0.12);
        var hasFooter = DrawFooter(c, m, p, side.Value.Part);
        var (load, power, clock) = side.Value.Part switch
        {
            PumpDisplayPart.Cpu => (m.CpuLoad, m.CpuPower, m.CpuClock),
            PumpDisplayPart.Gpu => (m.GpuLoad, m.GpuPower, m.GpuClock),
            _ => (null, null, null),
        };

        DrawLabel(c, side, Left, 41, isRight: false);
        DrawCorner(c, m, p, 41);
        DrawHero(c, m.Motion, p, side, Left, 146, 116, ArtAnchor.Start, 250);
        DrawLoad(c, m.Motion, p, side, load, power, clock, Right, 106, ArtAnchor.End);
        if (load is null && power is null && clock is null && side.Value.PeakText.Length > 0)
        {
            c.Runs(Right, 146, ArtAnchor.End, 170,
                new("PEAK ", new(ArtFont.InterMedium, 18, Muted(p)) { Spacing = 1.2 }),
                new(side.Value.PeakText, new(ArtFont.InterSemiBold, 34, p["numbers"]) { EqualDigits = true }, Dx: 4));
        }

        var floor = hasFooter ? 344 : 384;
        var history = side.Value.Part == PumpDisplayPart.Gpu ? m.GpuHistory : m.CpuHistory;
        if (side.Value.Part is PumpDisplayPart.Cpu or PumpDisplayPart.Gpu)
        {
            // The bars and, below the horizon, their reflection.
            var height = hasFooter ? 150 : 180;
            DrawHistory(c, m, p, side, history, floor - 5, height, isUp: true);
            using (c.Fade(ArtPaint.Linear(0, floor, 0, floor + 40, new(0, Rgba.White.Alpha(0.38)), new(1, Rgba.White.Alpha(0)))))
            using (c.Clip(ArtPath.Rect(0, floor, 480, 44)))
            {
                DrawHistory(c, m, p, side, history, floor + 5, height, isUp: false, isReflection: true);
            }

            if (!hasFooter && history.Count > 1 && side.Value.HasValue)
            {
                var small = new ArtText(ArtFont.InterMedium, 18, Muted(p)) { EqualDigits = true };
                c.Text($"{m.HistoryText} ago", FirstBar, 447, small);
                c.Text("now", Right, 447, small.End);
            }
        }
        else if (side.Value.HasScale)
        {
            c.Rect(Left, floor - 40, Right - Left, 16, side.Track, 8);
            DrawLevel(c, side, Left, floor - 40, Right - Left, 16, side.Value.Fraction);
        }

        DrawHorizon(c, m.Motion, p, side, side, floor);
        DrawNotice(c, m, p, floor);
    }

    private static Rgba Muted(ArtPalette p) => p.Readable(p.Follow("#9AA9BC", "numbers"), p["background"]);

    private static void Wash(IArtCanvas c, ArtMotion motion, Side side, double x, double y, double radius, double strength)
    {
        var light = (side.IsCritical ? strength * 1.7 : strength) * (1 + (0.22 * motion.Wave(6.5)) + (0.55 * motion.Pulse(side.Value.State)));
        c.Fill(ArtPath.Circle(x, y, radius), ArtPaint.Radial(x, y, radius,
            new(0, side.Colour.Alpha(light)), new(0.65, side.Colour.Alpha(light * 0.24)), new(1, side.Colour.Alpha(0))));
    }

    private static void DrawLabel(IArtCanvas c, Side side, double x, double y, bool isRight)
    {
        var style = new ArtText(ArtFont.InterSemiBold, 18, side.Light) { Spacing = 2 };
        var name = side.Value.Name.ToUpperInvariant();
        var start = isRight ? x - ArtFonts.Measure(name, style) + 2 : x + 18;
        if (side.Value.IsTrouble)
        {
            var size = side.IsCritical ? 26 : 23;
            c.Mark(side.Value.State, isRight ? start - size - 7 : x - 2, y - 6.5 - (size / 2d), size, side.Colour);
            start += isRight ? 0 : size - 9;
        }
        else
        {
            c.Circle(start - 13, y - 6, 4.5, side.Colour);
        }

        c.Text(name, start, y, style);
    }

    /// <summary>The clock, or what is wrong.</summary>
    private static void DrawCorner(IArtCanvas c, ArtModel m, ArtPalette p, double y)
    {
        if (m.Alert is not { } alert)
        {
            c.Text(m.FullTime, Right, y, new(ArtFont.InterMedium, 18, Muted(p)) { Anchor = ArtAnchor.End, Spacing = 0.4, EqualDigits = true, MaxWidth = 200 });
            return;
        }

        var ground = p["background"];
        var colour = ArtPalette.ForState(alert.State, p["numbers"], ground);
        var style = new ArtText(ArtFont.InterSemiBold, 18, colour) { Anchor = ArtAnchor.End, MaxWidth = 290 };
        var words = HeliumTrio.AlertText(m, style);
        if (alert.State == PumpDisplayState.Critical)
        {
            var width = ArtFonts.Measure(words, style);
            c.Rect(Right - width - 22, y - 21, width + 22, 29, colour, 14.5);
            c.Text(words, Right - 11, y, style with { Fill = ArtPalette.InkOn(colour) });
            return;
        }

        c.Text(words, Right, y, style);
    }

    private static void DrawHero(IArtCanvas c, ArtMotion motion, ArtPalette p, Side side, double x, double y, double size, ArtAnchor anchor, double room)
    {
        var value = side.Value;
        var middle = x + ((anchor == ArtAnchor.End ? -1 : 1) * size * 1.05);
        HeliumTrio.Patch(c, middle, y - (size * 0.36), size * 1.55, size * 0.85, side.Colour.Alpha((side.IsCritical ? 0.50 : 0.32) * motion.Pulse(value.State)));
        var number = side.IsCritical ? side.Light : value.HasValue ? p["numbers"] : Muted(p);
        c.Runs(x, y, anchor, room,
            new(value.Number, new(ArtFont.InterSemiBold, size, number) { EqualDigits = true }),
            new(value.HasValue ? value.Unit : "", new(ArtFont.InterMedium, size * 0.345, side.Light), Dx: size * 0.048, Dy: size * -0.452));
    }

    private static void DrawLoad(IArtCanvas c, ArtMotion motion, ArtPalette p, Side side, ArtReading? load, ArtReading? power, ArtReading? clock, double x, double y, ArtAnchor anchor)
    {
        var muted = Muted(p);
        if (load is not null)
        {
            c.Runs(x, y, anchor, 180,
                new("LOAD ", new(ArtFont.InterMedium, 18, muted) { Spacing = 1.2 }),
                new(load.Number, new(ArtFont.InterSemiBold, 34, p["numbers"]) { EqualDigits = true }, Dx: 4),
                new(load.HasValue ? "%" : "", new(ArtFont.InterMedium, 22, side.OwnLight)));
            var start = anchor == ArtAnchor.End ? x - 160 : x;
            c.Rect(start, y + 11, 160, 6, side.Track, 3);
            DrawLevel(c, side, start, y + 11, 160, 6, load.Share ?? 0);
            DrawSheen(c, side, start, y + 11, 160 * Math.Clamp(load.Share ?? 0, 0, 1), 6, side.FlowOf(motion));
        }

        // Without readings one dash is enough.
        var text = (power is { } w ? w.Text : "", clock is { } hz && (hz.HasValue || power is null) ? hz.Text : "");
        var small = new ArtText(ArtFont.InterMedium, 18, p.Readable(p.Follow("#CBD5E1", "numbers"), p["background"])) { EqualDigits = true };
        if (text is { Item1.Length: > 0, Item2.Length: > 0 })
        {
            c.Runs(x, y + 40, anchor, 190, new(text.Item1, small), new("·", small with { Fill = p.Follow("#64748B", "numbers") }, Dx: 6), new(text.Item2, small, Dx: 6));
        }
        else
        {
            c.Text(text.Item1 + text.Item2, x, y + 40, small with { Anchor = anchor, MaxWidth = 190 });
        }
    }

    private static void DrawLevel(IArtCanvas c, Side side, double x, double y, double width, double height, double share)
    {
        if (share <= 0.002)
        {
            return;
        }

        // Round ends need some length: under it the bar is cut off instead.
        using (c.Clip(ArtPath.RoundRect(x, y, width, height, height / 2)))
        {
            var length = width * Math.Min(1, share);
            c.Rect(x, y, length, height, side.Level(x, x + length), length < height ? 0 : height / 2);
        }
    }

    /// <summary>A light runs along the filled part of a load bar.</summary>
    private static void DrawSheen(IArtCanvas c, Side side, double x, double y, double length, double height, double flow)
    {
        var (at, strength) = HeliumTrio.Run(flow);
        if (strength < 0.02 || length < 12)
        {
            return;
        }

        var middle = x + (length * at);
        var light = side.CapFor(PumpDisplayState.Normal);
        c.Rect(x, y, length, height, ArtPaint.Linear(middle - 34, 0, middle + 34, 0,
            new(0, light.Alpha(0)), new(0.5, light.Alpha(0.75 * strength)), new(1, light.Alpha(0))), height / 2);
    }

    private static void DrawHistory(IArtCanvas c, ArtModel m, ArtPalette p, Side side, IReadOnlyList<ArtPast> history, double floor, double height, bool isUp, bool isReflection = false)
    {
        var isFahrenheit = side.Value.Unit == "°F";
        var sign = isUp ? -1 : 1;
        var hasNow = m.Notice.Length == 0;
        if (hasNow && !isReflection)
        {
            // 70 °C at its true place.
            var y = floor + (sign * height * HeightOf(70));
            c.Line(74, y, Right, y, p.Follow("#475569", "numbers").Alpha(0.7), new ArtStroke(1) { Dashes = [3, 5] });
            c.Text(isFahrenheit ? "158°" : "70°", Left, y + 6, new(ArtFont.InterMedium, 18, Muted(p)) { MaxWidth = 42 });
        }

        // Just after the start there are fewer bars, at the right end where now is.
        var there = history.Count == 0 ? 0 : Math.Min(history.Count, 1 + (int)Math.Ceiling((Bars - 1) * Math.Min(1, m.HistorySpan.TotalSeconds / 300)));
        var past = m.Trace(history, there);
        var (light, strength) = HeliumTrio.Run(side.FlowOf(m.Motion));
        for (var i = 0; i < Bars; i++)
        {
            var x = FirstBar + (i * BarStep);
            var age = 0.30 + (0.70 * i / (Bars - 1));
            var at = i - (Bars - there);
            if (at < 0)
            {
                c.Rect(x, isUp ? floor - 3 : floor, BarWidth, 3, side.Track, 1.5);
                continue;
            }

            var celsius = isFahrenheit ? (past[at].Value - 32) * 5 / 9 : past[at].Value;
            var state = side.StateAt(past[at].Share);
            var length = Math.Max(3, height * HeightOf(celsius));
            var top = isUp ? floor - length : floor;
            var isNewest = i == Bars - 1;
            if (i >= Bars - 6)
            {
                c.Rect(x - 1.5, isUp ? top - 1.5 : top - 1.5, BarWidth + 3, length + 3, side.ColourFor(state).Alpha(0.14 + (0.02 * (i - (Bars - 6)))), 4.5);
            }

            c.Rect(x, top, BarWidth, length, side.Bar(state, isUp, age), Math.Min(3, length / 2));
            // The load drives a light through the bars, from the past to now.
            var near = Math.Exp(-Math.Pow((i - (light * (Bars - 1))) / 1.9, 2)) * strength;
            if (near > 0.03 && !isReflection)
            {
                c.Rect(x, top, BarWidth, length, side.CapFor(state).Alpha(0.34 * near), Math.Min(3, length / 2));
            }

            if (isNewest)
            {
                HeliumTrio.Patch(c, x + (BarWidth / 2), top + (length / 2), 26, (length / 2) + 18, side.Colour.Alpha(0.5 * m.Motion.Pulse(side.Value.State)));
            }

            if (isNewest && length >= 6)
            {
                c.Rect(x, isUp ? top : top + length - 3, BarWidth, 3, side.CapFor(state), 1.5);
            }
        }
    }

    private static double HeightOf(double celsius) => Math.Clamp((celsius - Coolest) / (Hottest - Coolest), 0, 1);

    private static void DrawHorizon(IArtCanvas c, ArtMotion motion, ArtPalette p, Side from, Side to, double y)
    {
        var white = p["numbers"];
        var glow = ArtPaint.Linear(74, 0, Right, 0, new(0, from.Colour.Alpha(0)), new(0.5, white), new(1, to.Colour.Alpha(0)));
        c.Rect(74, y - 5, Right - 74, 10, glow.Fainter(0.12), 5);
        c.Rect(74, y - 2, Right - 74, 4, glow.Fainter(0.28), 2);
        c.Rect(74, y - 0.9, Right - 74, 1.8, ArtPaint.Linear(74, 0, Right, 0,
            new(0, from.Colour.Alpha(0.15)), new(0.18, from.Light.Alpha(0.75)), new(0.5, white.Alpha(0.95)),
            new(0.82, to.Light.Alpha(0.82)), new(1, to.Colour.Alpha(0.15))));
        foreach (var side in from == to ? [from] : new[] { from, to })
        {
            var (at, strength) = HeliumTrio.Run(side.FlowOf(motion));
            HeliumTrio.Patch(c, FirstBar + ((Right - FirstBar) * at), y, 70, 7, side.Light.Alpha(0.75 * strength));
        }
    }

    private static void DrawNotice(IArtCanvas c, ArtModel m, ArtPalette p, double y)
    {
        if (m.Notice.Length == 0)
        {
            return;
        }

        var style = new ArtText(ArtFont.InterSemiBold, 21, p["numbers"]) { Anchor = ArtAnchor.Middle, MaxWidth = 380 };
        var width = ArtFonts.Measure(m.Notice, style) + 44;
        var box = ArtPath.RoundRect(240 - (width / 2), y - 22, width, 44, 22);
        c.Fill(box, p.Follow("#0D131D", "background"));
        c.Stroke(box, p.Follow("#475569", "numbers"), 1.2);
        c.Text(m.Notice, 240, y + 7.5, style);
    }

    /// <summary>Coolant, pump and fans, as far as there are any.</summary>
    /// <returns>False when there is nothing to show.</returns>
    private static bool DrawFooter(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayPart? shown)
    {
        var parts = new List<(string Label, string Number, string Unit, PumpDisplayState State)>();
        if (m.Coolant is { } coolant && shown != PumpDisplayPart.Coolant)
        {
            parts.Add(("COOLANT", coolant.Number, coolant.HasValue ? coolant.Unit : "", coolant.State));
        }

        if (m.Pump is { } pump && shown != PumpDisplayPart.Pump)
        {
            parts.Add(("PUMP", pump.Number, pump.HasValue ? pump.Unit : "", pump.State));
        }

        if (m.Fans is { } fans)
        {
            parts.Add(("FANS", fans.Number, fans.HasValue ? fans.Unit : "", PumpDisplayState.Normal));
        }

        if (parts.Count == 0)
        {
            return false;
        }

        var ground = p["background"];
        c.Rect(Left, 403.5, Right - Left, 1, p.Follow("#334155", "numbers"));
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var (x, anchor) = i == 0 ? (Left, ArtAnchor.Start) : i == parts.Count - 1 ? (Right, ArtAnchor.End) : (240, ArtAnchor.Middle);
            var isTrouble = part.State is PumpDisplayState.Warning or PumpDisplayState.Critical;
            var label = new ArtText(ArtFont.InterMedium, 18, ArtPalette.ForState(part.State, Muted(p), ground)) { Spacing = 1.2 };
            var width = ArtFonts.Measure(part.Label, label) - 1.2 + (isTrouble ? 25 : 0);
            var start = anchor switch { ArtAnchor.Start => x, ArtAnchor.End => x - width, _ => x - (width / 2) };
            c.Mark(part.State, start, 409, 20, ArtPalette.ForState(part.State, ground, ground));
            c.Text(part.Label, start + (isTrouble ? 25 : 0), 426, label);
            var isDegrees = part.Unit.StartsWith('°');
            c.Runs(x, 454, anchor, 135,
                new(part.Number, new(ArtFont.InterSemiBold, 24, ArtPalette.ForState(part.State, p["numbers"], ground)) { EqualDigits = true }),
                new(part.Unit, new(isDegrees ? ArtFont.InterSemiBold : ArtFont.InterMedium, isDegrees ? 24 : 18, isDegrees ? ArtPalette.ForState(part.State, p["numbers"], ground) : Muted(p)), Dx: isDegrees || part.Unit.Length == 0 ? 0 : 4));
        }

        return true;
    }

    /// <summary>The colours of one of the two, amber or red past a limit; its load keeps its own.</summary>
    private sealed class Side(ArtPalette p, PumpDisplayValue value, bool isGpu)
    {
        private readonly string _slot = isGpu ? "gpu" : "cpu";

        public PumpDisplayValue Value => value;

        public bool IsCritical => value.State == PumpDisplayState.Critical;

        public Rgba Colour => ColourFor(value.State);

        public Rgba OwnLight => p.Readable(p.Follow(isGpu ? "#FDBA74" : "#67E8F9", _slot), p["background"]);

        public Rgba Light => value.IsTrouble ? Colour.Lighter(0.05) : OwnLight;

        public Rgba Track => p.Follow(isGpu ? "#4A3029" : "#22324A", _slot);

        public Rgba ColourFor(PumpDisplayState state) => ArtPalette.ForState(state, p[_slot], p["background"]);

        public Rgba CapFor(PumpDisplayState state) =>
            state is PumpDisplayState.Warning or PumpDisplayState.Critical ? ColourFor(state).Lighter(0.18) : p.Follow(isGpu ? "#FFEDD5" : "#E0F2FE", _slot);

        /// <summary>What a past reading was, by the limits of today.</summary>
        public PumpDisplayState StateAt(double share) =>
            value.Critical is { } critical && share >= critical ? PumpDisplayState.Critical
            : value.Warning is { } warning && share >= warning ? PumpDisplayState.Warning
            : PumpDisplayState.Normal;

        /// <summary>What its lights run with.</summary>
        public double FlowOf(ArtMotion motion) => isGpu ? motion.GpuFlow : motion.CpuFlow;

        public ArtPaint Level(double from, double to) => isGpu
            ? ArtPaint.Linear(from, 0, to, 0, new(0, p.Follow("#E11D48", _slot)), new(0.55, p[_slot]), new(1, p.Follow("#FDBA74", _slot)))
            : ArtPaint.Linear(from, 0, to, 0, new(0, p.Follow("#0284C7", _slot)), new(1, p.Follow("#67E8F9", _slot)));

        /// <summary>From the horizon outwards.</summary>
        public ArtPaint Bar(PumpDisplayState state, bool isUp, double opacity)
        {
            var (root, tip) = isUp ? (1, 0) : (0, 1);
            if (state is PumpDisplayState.Warning or PumpDisplayState.Critical)
            {
                var own = ColourFor(state);
                return ArtPaint.LinearInBox(0, root, 0, tip, new(0, own.Darker(0.25).Alpha(0.8 * opacity)), new(0.6, own.Alpha(opacity)), new(1, own.Lighter(0.1).Alpha(opacity)));
            }

            return isGpu
                ? ArtPaint.LinearInBox(0, root, 0, tip, new(0, p.Follow("#BE123C", _slot).Alpha(0.78 * opacity)), new(0.55, p[_slot].Alpha(opacity)), new(1, p.Follow("#FDBA74", _slot).Alpha(opacity)))
                : ArtPaint.LinearInBox(0, root, 0, tip, new(0, p.Follow("#0369A1", _slot).Alpha(0.72 * opacity)), new(0.65, p[_slot].Alpha(opacity)), new(1, p.Follow("#A5F3FC", _slot).Alpha(opacity)));
        }
    }
}
