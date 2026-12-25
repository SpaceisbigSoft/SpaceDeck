namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>The processor and the graphics card in two halves of the screen, the coolant loop as the diagonal between them.</summary>
internal sealed class HeliumDiagonalDesign : IArtDesign
{
    private const double BarLength = 350;

    private static readonly ArtPath Whole = ArtPath.Rect(0, 0, 480, 480);
    private static readonly ArtPath TopHalf = ArtPath.Polygon(new(0, 0), new(448, 0), new(0, 448));
    private static readonly ArtPath BottomHalf = ArtPath.Polygon(new(480, 32), new(480, 480), new(32, 480));
    private static readonly ArtPath Sash = ArtPath.Polygon(new(448, 0), new(480, 0), new(480, 32), new(32, 480), new(0, 480), new(0, 448));
    private static readonly ArtPath TopEdge = ArtPath.Line(448, 0, 0, 448);
    private static readonly ArtPath BottomEdge = ArtPath.Line(480, 32, 32, 480);
    private static readonly ArtPath Dots = ArtPath.Hatch(new(1.2, 2, 480, 448), 16, 0); // dashed: far cheaper than 900 circles
    private static readonly ArtPath Threads = ArtPath.Hatch(new(0, 0, 480, 480), 14, 45);
    private static readonly ArtPath TopBar = ArtPath.Polygon(new(28, 28), new(378, 28), new(360, 46), new(28, 46));
    private static readonly ArtPath BottomBar = ArtPath.Polygon(new(120, 434), new(452, 434), new(452, 452), new(102, 452));
    private static readonly ArtPath TopHatch = ArtPath.Hatch(new(8, 28, 390, 18), 10, -45);
    private static readonly ArtPath BottomHatch = ArtPath.Hatch(new(82, 434, 390, 18), 10, -45);
    private static readonly ArtPath Chevron = ArtPath.Parse("M-3 -6 3 0 -3 6");

    private static readonly Look CpuLook = new("cpu", "#0B1523", "#0F1F32", "#091018", "#081523", "#BAE6FD", "#7DD3FC", "#93C5FD");
    private static readonly Look GpuLook = new("gpu", "#19100B", "#27150B", "#100805", "#1B0D06", "#FED7AA", "#FDBA74", "#FDBA74");

    public string Id => "helium-diagonal";

    public string Name => "Helium Diagonal";

    public string Group => "Helium";

    public int Order => 28;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "CPU", "#38BDF8"),
        new("gpu", "GPU", "#FB923C"),
        new("coolant", "Coolant", "#14B8A6"),
        new("numbers", "Numbers", "#F8FAFC"),
        new("background", "Background", "#0B121B"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        // The main reading above; below the graphics card or, without a second one, the clock.
        var main = m.Main;
        var other = m.Cpu is not null ? m.Gpu : null;
        var (above, below) = main.Part == PumpDisplayPart.Gpu ? (GpuLook, CpuLook) : (CpuLook, GpuLook);

        DrawGround(c, m, p, above, main.State, isTop: true);
        DrawGround(c, m, p, below, other?.State ?? PumpDisplayState.Normal, isTop: false);
        DrawSash(c, m, p, hasClockBelow: other is null);

        var size = Math.Max(main.Number.Length, other?.Number.Length ?? 0) > 2 ? 88 : 96;
        var isGpu = main.Part == PumpDisplayPart.Gpu;
        var isCpu = main.Part == PumpDisplayPart.Cpu;
        DrawTop(c, m, p, above, main, size,
            isCpu ? m.CpuLoad : isGpu ? m.GpuLoad : null, isCpu ? m.CpuClock : isGpu ? m.GpuClock : null,
            isCpu ? m.CpuPower : isGpu ? m.GpuPower : null, isGpu ? "VRAM" : "RAM", isGpu ? m.VideoMemory : m.Memory);
        if (other is not null)
        {
            DrawBottom(c, p, below, other, size, m);
        }
        else
        {
            DrawClock(c, p, below, m);
        }

        c.Stroke(ArtPath.Rect(0.5, 0.5, 479, 479), p["numbers"].Alpha(0.06), 1);
    }

    private static void DrawGround(IArtCanvas c, ArtModel m, ArtPalette p, Look look, PumpDisplayState state, bool isTop)
    {
        Rgba Dark(string colour) => p.Follow(colour, "background", look.Slot, 0.6);
        var light = ArtPalette.ForState(state, p[look.Slot], p["background"]);
        var strength = state switch { PumpDisplayState.Critical => 1.6, PumpDisplayState.NoReading => 0.35, _ => 1 }
            * (1 + (0.2 * m.Motion.Wave(isTop ? 5 : 6)) + (0.3 * m.Motion.Pulse(state)));
        using (c.Clip(isTop ? TopHalf : BottomHalf))
        {
            c.Fill(Whole, ArtPaint.Linear(0, 0, 480, 480, new(0, Dark(look.DarkA)), new(isTop ? 0.55 : 0.45, Dark(look.DarkB)), new(1, Dark(look.DarkC))));
            c.Fill(Whole, isTop
                ? ArtPaint.Radial(105.6, 144, 278.4, new(0, light.Alpha(0.24 * strength)), new(0.6, light.Alpha(0.06 * strength)), new(1, light.Alpha(0)))
                : ArtPaint.Radial(374.4, 345.6, 278.4, new(0, light.Alpha(0.26 * strength)), new(0.55, light.Alpha(0.07 * strength)), new(1, light.Alpha(0))));
            if (isTop)
            {
                c.Stroke(Dots, light.Alpha(0.16), new ArtStroke(1.6) { Dashes = [1.6, 14.4] });
            }
            else
            {
                c.Stroke(Threads, light.Alpha(0.1), 0.6);
            }
        }
    }

    private static void DrawSash(IArtCanvas c, ArtModel m, ArtPalette p, bool hasClockBelow)
    {
        var teal = p["coolant"];
        Rgba Tint(string colour) => p.Follow(colour, "coolant");
        c.Fill(Sash, ArtPaint.LinearInBox(0, 1, 1, 0, new(0, Tint("#042B2A")), new(0.35, Tint("#0F766E")), new(0.55, teal), new(1, Tint("#073140"))));

        // A soft light drifts along with the coolant, and the arrows with it.
        var run = m.Motion.PumpTurns * 0.6 % 1;
        var (middle, shine) = (-60 + (600 * run), Tint("#99F6E4").Alpha(0.24 * Math.Sin(Math.PI * run)));
        c.Fill(Sash, ArtPaint.Linear(middle - 90, 480 - middle + 90, middle + 90, 480 - middle - 90, new(0, shine.Alpha(0)), new(0.5, shine), new(1, shine.Alpha(0))));
        var step = m.Motion.PumpTurns * 6 % 1;
        var isTopCritical = m.Main.State == PumpDisplayState.Critical;
        var isBottomCritical = !hasClockBelow && m.Gpu?.State == PumpDisplayState.Critical;
        foreach (var (edge, isCritical) in new[] { (TopEdge, isTopCritical), (BottomEdge, isBottomCritical) })
        {
            var glow = isCritical ? ArtPalette.Critical(p["background"]) : teal;
            var pulse = isCritical ? 1 + (0.6 * m.Motion.Pulse(PumpDisplayState.Critical)) : 1;
            c.Stroke(edge, glow.Alpha((isCritical ? 0.3 : 0.16) * pulse), isCritical ? 10 : 7);
            c.Stroke(edge, glow.Alpha((isCritical ? 0.6 : 0.32) * pulse), isCritical ? 5 : 3.5);
            c.Stroke(edge, isCritical ? glow : ArtPaint.LinearInBox(0, 1, 1, 0, new(0, teal.Alpha(0.45)), new(0.5, Tint("#99F6E4").Alpha(0.95)), new(1, p.Follow("#38BDF8", "cpu").Alpha(0.58))), isCritical ? 2.6 : 1.6);
        }

        var ground = Tint("#062224");
        var white = p.Readable(p["numbers"], Tint("#0F766E"));
        var label = p.Readable(Tint("#99F6E4"), Tint("#0F766E"));
        var words = m.Notice.Length > 0 ? m.Notice : m.Alert?.Text;
        var coolant = m.Coolant is { } own && own != m.Main ? own : null;
        var pump = m.Pump is { } turning && turning != m.Main ? turning : null;

        using (c.Transform(ArtMatrix.Translate(240, 240).Around(ArtMatrix.Rotate(-45))))
        {
            // What the pill says: trouble in words, else the coolant, else the time.
            var half = 0d;
            var hasTimeInPill = words is null && coolant is null && !hasClockBelow;
            if (words is not null)
            {
                half = 130;
                var state = m.Alert?.State ?? PumpDisplayState.Normal;
                var isCritical = state == PumpDisplayState.Critical;
                var rim = ArtPalette.ForState(state, Tint("#5EEAD4"), ground).Lighter(0.09 * m.Motion.Pulse(state));
                var fill = isCritical ? rim : ground;
                c.Rect(-half, -20, 2 * half, 40, fill, 20);
                c.Stroke(ArtPath.RoundRect(-half, -20, 2 * half, 40, 20), isCritical ? rim.Lighter(0.18) : rim, state == PumpDisplayState.Normal ? 1.8 : 2.6);
                var ink = isCritical ? ArtPalette.InkOn(fill) : state == PumpDisplayState.Warning ? rim : p.Readable(p["numbers"], ground);
                var style = new ArtText(ArtFont.InterBold, 19, ink) { Anchor = ArtAnchor.Middle, MaxWidth = 232 };
                c.Text(AlertWords.Fitting(words, style), 0, 6.8, style);
            }
            else if (coolant is not null || hasTimeInPill)
            {
                half = 102;
                c.Rect(-half, -20, 2 * half, 40, ground, 20);
                c.Stroke(ArtPath.RoundRect(-half, -20, 2 * half, 40, 20), Tint("#5EEAD4"), 1.8);
                var big = new ArtText(ArtFont.InterBold, 24, p.Readable(p["numbers"], ground)) { EqualDigits = true };
                if (coolant is null)
                {
                    c.Text(m.FullTime, 0, 8.7, big with { Anchor = ArtAnchor.Middle, MaxWidth = 176 });
                }
                else
                {
                    c.Runs(0, 7, ArtAnchor.Middle, 182,
                        new("COOLANT ", new(ArtFont.InterBold, 18, Tint("#5EEAD4")) { Spacing = 0.8 }),
                        new(coolant.Number + (coolant.HasValue ? coolant.Unit : ""), big));
                }
            }

            // The wings. While words are in the pill, the coolant takes the fans' place.
            var value = new ArtText(ArtFont.InterBold, 18, white) { EqualDigits = true };
            var name = new ArtText(ArtFont.InterBold, 18, label);
            void Wing(double x, string text, string number, PumpDisplayState state)
            {
                var hasMark = state is PumpDisplayState.Warning or PumpDisplayState.Critical;
                if (hasMark && x > half)
                {
                    // Clear of the pill: "COOLANT 126°F" and its mark are wider than their usual place.
                    var taken = Math.Min(150, ArtFonts.Measure(text + " ", name) + ArtFonts.Measure(number, value));
                    x = Math.Max(x, half + 24 + (taken / 2));
                }

                var width = c.Runs(x + (hasMark ? 12 : 0), 6, ArtAnchor.Middle, 150, new(text + " ", name), new(number, value));
                if (hasMark)
                {
                    c.Circle(x - (width / 2) - 4, 0, 13, ground);
                    using (c.Transform(ArtMatrix.Translate(x - (width / 2) - 4, 0).Around(ArtMatrix.Rotate(45)))) // upright: a turned × is a +
                    {
                        c.Mark(state, -9, -9, 18, ArtPalette.ForState(state, white, ground));
                    }
                }
            }

            var hasLeft = pump is not null;
            if (pump is not null)
            {
                Wing(-200, "PUMP", pump.Number, pump.State);
            }

            var hasRight = true;
            if (words is not null && coolant is { HasValue: true })
            {
                Wing(209, "COOLANT", coolant.Number + coolant.Unit, coolant.State);
            }
            else if (m.Fans is { } fans)
            {
                Wing(200, "FANS", fans.Number, PumpDisplayState.Normal);
            }
            else
            {
                hasRight = false;
            }

            // Arrows in the flow's direction; they take the room of whatever is missing.
            void Arrow(double x, string colour, double opacity)
            {
                using (c.Translate(x, 0))
                {
                    c.Stroke(Chevron, Tint(colour).Alpha(opacity), ArtStroke.Round(2));
                }
            }

            void Arrows(double from, double to)
            {
                for (var x = from - 14; x <= to; x += 14)
                {
                    // One fades in at the start while the last one fades out.
                    var edge = x < from ? step : x > to - 14 ? 1 - step : 1;
                    Arrow(x + (14 * step), "#CCFBF1", edge * Math.Clamp(1.2 - (Math.Abs(x + (14 * step)) / 330), 0.3, 0.92));
                }
            }

            if (half is > 0 and < 110)
            {
                double Between(double a, double b) => a + ((b - a) * step);
                var shift = 14 * step;
                Arrow(-141 + shift, "#99F6E4", Between(0, 0.48));
                Arrow(-127 + shift, step > 0 ? "#CCFBF1" : "#99F6E4", Between(0.48, 0.92));
                Arrow(-113 + shift, "#CCFBF1", Between(0.92, 0));
                Arrow(99 + shift, "#CCFBF1", Between(0, 0.92));
                Arrow(113 + shift, "#CCFBF1", Between(0.92, 0.48));
                Arrow(127 + shift, "#99F6E4", Between(0.48, 0));
            }

            if (half == 0)
            {
                Arrows(hasLeft ? -119 : -231, hasRight ? 119 : 231);
            }
            else
            {
                if (!hasLeft)
                {
                    Arrows(-239, -half - 25);
                }

                if (!hasRight)
                {
                    Arrows(half + 25, 239);
                }
            }
        }
    }

    private static void DrawTop(IArtCanvas c, ArtModel m, ArtPalette p, Look look, PumpDisplayValue value, double size,
        ArtReading? load, ArtReading? clock, ArtReading? power, string memoryName, ArtReading? memory)
    {
        var tint = new Tints(p, look, value.State, m.Motion.Pulse(value.State));
        if (load is not null || value.HasScale)
        {
            // Without a load the bar is the reading's own, and so are its colours.
            DrawBar(c, m.Motion, p, look, load is null ? value.Fraction : load.Share ?? 0, load is null ? tint.Own : p[look.Slot], isTop: true);
        }

        c.Rect(28, 66, 10, 10, tint.Own.Alpha(0.28), 2);
        c.Rect(30, 68, 6, 6, tint.Own, 1);
        var width = c.Text(value.Name.ToUpperInvariant(), 48, 80, new(ArtFont.InterExtraBold, 24, tint.Label) { Spacing = 1.6, MaxWidth = 150 });
        c.Mark(value.State, 52 + width, 59, 24, tint.Own);
        LoadText(c, 342, ArtAnchor.End, tint, load, value);

        if (clock is not null || power is not null || memory is not null)
        {
            DrawHero(c, value.Number, value.Unit, 26, 186, size, ArtAnchor.Start, 236, tint, value.HasValue);
            c.Line(28, 208, 198, 208, tint.Own.Alpha(0.48), 1.4);
            Specs(c, 28, 238, ArtAnchor.Start, 172, tint, clock, power);
            var isFirst = clock is null && power is null;
            Memory(c, 28, isFirst ? 238 : 266, ArtAnchor.Start, isFirst ? 172 : 140, tint, memoryName, memory);
        }
        else
        {
            DrawHero(c, value.Number, value.Unit, 25, 212, size + 26, ArtAnchor.Start, 236, tint, value.HasValue);
        }
    }

    private static void DrawBottom(IArtCanvas c, ArtPalette p, Look look, PumpDisplayValue value, double size, ArtModel m)
    {
        var tint = new Tints(p, look, value.State, m.Motion.Pulse(value.State));
        DrawBar(c, m.Motion, p, look, m.GpuLoad is null ? value.Fraction : m.GpuLoad.Share ?? 0, m.GpuLoad is null ? tint.Own : p[look.Slot], isTop: false);
        c.Rect(442, 406, 10, 10, tint.Own.Alpha(0.28), 2);
        c.Rect(444, 408, 6, 6, tint.Own, 1);
        var width = c.Text(value.Name.ToUpperInvariant(), 435.6, 420, new(ArtFont.InterExtraBold, 24, tint.Label) { Spacing = 1.6, Anchor = ArtAnchor.End });
        c.Mark(value.State, 435 - width - 33, 399, 24, tint.Own);
        LoadText(c, 128, ArtAnchor.Start, tint, m.GpuLoad, value);

        if (m.GpuClock is not null || m.GpuPower is not null || m.VideoMemory is not null)
        {
            var hasSpecs = m.GpuClock is not null || m.GpuPower is not null;
            Memory(c, 452, hasSpecs ? 236 : 264, ArtAnchor.End, 154, tint, "VRAM", m.VideoMemory);
            Specs(c, 452, 264, ArtAnchor.End, 180, tint, m.GpuClock, m.GpuPower);
            c.Line(280, 282, 452, 282, tint.Own.Alpha(0.48), 1.4);
            DrawHero(c, value.Number, value.Unit, 452, 376, size, ArtAnchor.End, 232, tint, value.HasValue);
        }
        else
        {
            DrawHero(c, value.Number, value.Unit, 452, 362, size + 14, ArtAnchor.End, 232, tint, value.HasValue);
        }
    }

    /// <summary>In the lower half of a PC with one temperature only.</summary>
    private static void DrawClock(IArtCanvas c, ArtPalette p, Look look, ArtModel m)
    {
        var tint = new Tints(p, look, PumpDisplayState.Normal, 0);
        DrawHero(c, m.Time, m.AmPm, 452, 392, 88, ArtAnchor.End, 236, tint, hasValue: true);
        c.Line(232, 414, 452, 414, tint.Own.Alpha(0.48), 1.4);
        c.Text(m.Date.ToUpperInvariant(), 452, 446, new(ArtFont.InterBold, 24, tint.Label) { Anchor = ArtAnchor.End, Spacing = 0.6, MaxWidth = 300 });
    }

    /// <summary>The unit stands at the top right of the number with the same small gap whatever its digits.</summary>
    private static void DrawHero(IArtCanvas c, string number, string unit, double x, double y, double size, ArtAnchor anchor, double room, Tints tint, bool hasValue)
    {
        var digits = new ArtText(ArtFont.InterBold, size, hasValue ? tint.Number : tint.Number.Alpha(0.5)) { Spacing = -2, EqualDigits = true };
        var mark = new ArtText(ArtFont.InterSemiBold, size * 0.3, hasValue ? tint.Own : tint.Own.Alpha(0.6));
        c.Runs(x, y, anchor, room, new(number, digits), new(unit, mark, Dx: unit.Length == 0 ? 0 : size * 0.06, Dy: size * -0.48));
    }

    private static void LoadText(IArtCanvas c, double x, ArtAnchor anchor, Tints tint, ArtReading? load, PumpDisplayValue value)
    {
        var word = new ArtText(ArtFont.InterBold, 18, tint.Word) { Spacing = 0.6 };
        if (load is not null)
        {
            c.Runs(x, 81 + (anchor == ArtAnchor.Start ? 340 : 0), anchor, 190, new(load.Text, tint.Bold(26)), new(" LOAD", word));
        }
        else if (value.PeakText.Length > 0)
        {
            c.Runs(x, 81 + (anchor == ArtAnchor.Start ? 340 : 0), anchor, 190, new("PEAK ", word), new(value.PeakText, tint.Bold(26)));
        }
    }

    private static void Specs(IArtCanvas c, double x, double y, ArtAnchor anchor, double room, Tints tint, ArtReading? clock, ArtReading? power)
    {
        var runs = new List<ArtRun>();
        foreach (var reading in new[] { clock, power })
        {
            if (reading is null)
            {
                continue;
            }

            if (runs.Count > 0)
            {
                runs.Add(new(" · ", new(ArtFont.InterRegular, 18, tint.Own)));
            }

            runs.Add(new(reading.Number, tint.Bold(20)));
            runs.Add(new(" " + reading.Unit, new(ArtFont.InterSemiBold, 18, tint.Unit)));
        }

        if (runs.Count > 0)
        {
            c.Runs(x, y, anchor, room, [.. runs]);
        }
    }

    private static void Memory(IArtCanvas c, double x, double y, ArtAnchor anchor, double room, Tints tint, string name, ArtReading? memory)
    {
        if (memory is not null)
        {
            c.Runs(x, y, anchor, room, new(name + " ", new(ArtFont.InterSemiBold, 18, tint.Unit)), new(memory.OfTotal, tint.Bold(18)));
        }
    }

    private static void DrawBar(IArtCanvas c, ArtMotion motion, ArtPalette p, Look look, double share, Rgba colour, bool isTop)
    {
        var bar = isTop ? TopBar : BottomBar;
        var hatch = isTop ? TopHatch : BottomHatch;
        var (left, top) = isTop ? (28d, 28d) : (102d, 434d);
        c.Fill(bar, p.Follow(look.Track, look.Slot));
        using (c.Clip(bar))
        {
            c.Stroke(hatch, p["numbers"].Alpha(0.1), 1.6);
            if (share > 0.001)
            {
                // The needle stands upright and leans only where the bar's end does.
                var x = left + (BarLength * Math.Min(1, share));
                var (high, low) = isTop ? (x, Math.Min(x, 360)) : (Math.Max(x, 120), x);
                var filled = ArtPath.Polygon(new(left, top), new(high, top), new(low, top + 18), new(left, top + 18));
                c.Fill(filled, colour.Alpha(0.2));
                var flow = look.Slot == "gpu" ? motion.GpuFlow : motion.CpuFlow;
                using (c.Clip(filled))
                using (c.Translate(flow * 20 % 10, 0)) // the stripes run on, faster with the load
                {
                    c.Stroke(hatch, colour, 3.2);
                }

                var needle = ArtPath.Line(high, top, low, top + 18);
                var breath = motion.Wave(2.6);
                c.Stroke(needle, colour.Alpha(0.22 + (0.14 * breath)), 7 + (7 * breath));
                c.Stroke(needle, colour.Lighter(0.14).Alpha(0.85), 3);
                c.Stroke(needle, p["numbers"], 1.4);
            }
        }

        c.Stroke(bar, colour.Alpha(0.46), 1.2);
    }

    /// <summary>A half's colours in the original.</summary>
    private sealed record Look(string Slot, string DarkA, string DarkB, string DarkC, string Track, string Label, string Word, string Unit);

    /// <summary>The same as they are now.</summary>
    private sealed class Tints(ArtPalette p, Look look, PumpDisplayState state, double pulse)
    {
        private readonly Rgba _ground = p.Follow(look.DarkB, "background", look.Slot, 0.6);

        public Rgba Own => ArtPalette.ForState(state, p[look.Slot], _ground).Mix(White, 0.28 * pulse);

        public Rgba Number => ArtPalette.ForState(state, White, _ground).Mix(White, 0.28 * pulse);

        public Rgba Label => p.Readable(p.Follow(look.Label, look.Slot), _ground, 4.5);

        public Rgba Word => p.Readable(p.Follow(look.Word, look.Slot), _ground, 4.5);

        public Rgba Unit => p.Readable(p.Follow(look.Unit, look.Slot), _ground, 4.5);

        private Rgba White => p.Readable(p["numbers"], _ground, 4.5);

        public ArtText Bold(double size) => new(ArtFont.InterBold, size, White) { EqualDigits = true };
    }
}
