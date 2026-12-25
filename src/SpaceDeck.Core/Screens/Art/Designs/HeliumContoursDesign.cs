namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A heat map: the graphics card and the processor are its two peaks, and lines of equal temperature run around them. The hotter
/// a peak, the more and the brighter its rings.
/// </summary>
internal sealed class HeliumContoursDesign : IArtDesign
{
    private static readonly ArtPath Whole = ArtPath.Rect(0, 0, 480, 480);
    private static readonly ArtPath Corners = ArtPath.Parse("M16 34V16H34M446 16H464V34M464 446V464H446M34 464H16V446");
    private static readonly ArtPath Ridge = ArtPath.Parse("M218 274Q240 252 258 236");

    private static readonly Look GpuLook = new("gpu", "#FED7AA", "#FDE68A", "#FED7AA", 0.28);
    private static readonly Look CpuLook = new("cpu", "#FEF08A", "#FEF08A", "#FEF08A", 0.20);

    public string Id => "helium-contours";

    public string Name => "Helium Contours";

    public string Group => "Helium";

    public int Order => 29;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("gpu", "GPU", "#F59E0B"),
        new("cpu", "CPU", "#EAB308"),
        new("coolant", "Coolant", "#2DD4BF"),
        new("numbers", "Numbers", "#FFF8EB"),
        new("background", "Background", "#120D09"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(250, 230, 346,
        new(0, p.Follow("#22170E", "background")), new(0.48, p.Follow("#140E0A", "background")), new(0.85, p.Follow("#0D1014", "background")), new(1, p.Follow("#090C10", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        // The graphics card above, the processor below; whatever is the only one stands in the middle, larger.
        var ground = p["background"];
        var peaks = new List<Peak>();
        if (m is { Cpu: { } cpu, Gpu: { } gpu })
        {
            peaks.Add(new(gpu, GpuLook, 322, 182, 1, m.GpuLoad, m.GpuPower, m.GpuClock));
            peaks.Add(new(cpu, CpuLook, 150, 322, 1, m.CpuLoad, m.CpuPower, m.CpuClock));
        }
        else
        {
            var isGpu = m.Main.Part == PumpDisplayPart.Gpu;
            var isCpu = m.Main.Part == PumpDisplayPart.Cpu;
            peaks.Add(new(m.Main, isGpu ? GpuLook : CpuLook, 240, 246, 1.36,
                isGpu ? m.GpuLoad : isCpu ? m.CpuLoad : null, isGpu ? m.GpuPower : isCpu ? m.CpuPower : null, isGpu ? m.GpuClock : isCpu ? m.CpuClock : null));
        }

        c.Fill(Whole, Background(p));
        c.Fill(Whole, ArtPaint.Radial(0, 0, 278, new(0, p["coolant"].Alpha(0.18)), new(1, p["coolant"].Alpha(0))));
        foreach (var peak in peaks)
        {
            var hot = ArtPalette.ForState(peak.Value.State, p[peak.Look.Slot], ground);
            var strength = peak.Look.Glow * Warmth(peak) * (peak.Value.State == PumpDisplayState.Critical ? 1.6 : 1)
                * (1 + (0.18 * m.Motion.Wave(5)) + (0.55 * m.Motion.Pulse(peak.Value.State)));
            var reach = 172 * peak.Scale;
            c.Fill(Whole, ArtPaint.Radial(peak.X, peak.Y, reach, new(0, hot.Alpha(strength)), new(0.44, hot.Alpha(strength * 0.38)), new(1, hot.Alpha(0))));
        }

        DrawLines(c, m, p, peaks);
        c.Stroke(Corners, p["numbers"].Alpha(0.28), 1.2);
        foreach (var peak in peaks)
        {
            DrawPeak(c, m, p, peak);
        }

        DrawCorners(c, m, p, peaks);
    }

    /// <summary>0 when cool, 1 at the original's 74 °C, more when hotter.</summary>
    private static double Warmth(Peak peak) => peak.Value.HasValue && peak.Value.HasScale
        ? Math.Clamp((peak.Celsius - 30) / 44, 0.15, 1.5) : 0;

    private static void DrawLines(IArtCanvas c, ArtModel m, ArtPalette p, List<Peak> peaks)
    {
        var ground = p["background"];
        var isAtRest = !peaks.Exists(k => k.Value.HasValue && k.Value.HasScale);
        var isFahrenheit = peaks[0].Scale0.IsFahrenheit;
        var hottest = isAtRest ? 58 : peaks.Max(k => k.Celsius);
        var coolant = m.Coolant is { HasValue: true, HasScale: true } own ? new TemperatureScale(own).Celsius(own.Fraction) : 30;
        var ambient = Math.Min(Math.Clamp(coolant, 10, 40), hottest - 12);
        HeatPeak[] places = [.. peaks.Select(k => new HeatPeak(k.X, k.Y, isAtRest ? hottest : k.Celsius, (k.Look == GpuLook ? 176 : 162) * k.Scale))];
        var field = new HeatField(ambient, m.Motion.Seconds, places);

        // Every 5 °C (10 °F), and twice as close from 65 °C (150 °F) up.
        var levels = new List<double>();
        var (step, dense, first) = isFahrenheit ? (10d, 150d, 60d) : (5d, 65d, 15d);
        for (var level = first; levels.Count < 40; level += level < dense || isAtRest ? step : step / 2)
        {
            var celsius = TemperatureScale.ToCelsius(level, isFahrenheit);
            if (celsius >= hottest - 0.4)
            {
                break;
            }

            if (celsius > ambient + 2.5)
            {
                levels.Add(level);
            }
        }

        var (from, to) = (peaks[^1], peaks[0]);
        var allInTrouble = peaks.TrueForAll(k => k.Value.IsTrouble) ? peaks.MaxBy(k => k.Value.State) : null;
        foreach (var level in levels)
        {
            var celsius = TemperatureScale.ToCelsius(level, isFahrenheit);
            var isMain = level % (isFahrenheit ? 20 : 10) == 0;
            var heat = Math.Clamp((celsius - 30) / 45, 0, 1);
            var opacity = isAtRest ? 0.16 : (0.3 + (0.42 * heat)) * (isMain ? 1.25 : 1);
            foreach (var line in field.Lines(level: celsius))
            {
                // A ring around one peak alone takes that one's colour, amber or red past its limit.
                var owner = line.IsClosed ? peaks.Find(k => Math.Abs(k.X - line.Centre.X) + Math.Abs(k.Y - line.Centre.Y) < 60) : null;
                owner ??= celsius > 65 ? allInTrouble : null;
                var isTrouble = owner is { Value.IsTrouble: true };

                // Light travels outwards from ring to ring, faster with the load.
                var flow = (owner ?? to).Look == GpuLook ? m.Motion.GpuFlow : m.Motion.CpuFlow;
                var phase = (hottest - celsius) / 26;
                var light = 1 + (0.24 * (Math.Sin(2 * Math.PI * (flow - phase)) + Math.Sin(2 * Math.PI * phase)));
                var strength = Math.Min(1, opacity * light * (isTrouble ? 1.25 + (0.5 * m.Motion.Pulse(owner!.Value.State)) : 1));
                ArtPaint paint;
                Rgba glow;
                if (isTrouble)
                {
                    glow = ArtPalette.ForState(owner!.Value.State, ground, ground);
                    paint = glow.Alpha(strength);
                }
                else if (owner is not null || peaks.Count == 1)
                {
                    var slot = (owner ?? peaks[0]).Look.Slot;
                    glow = LineColour(p, celsius, slot);
                    paint = glow.Alpha(strength);
                }
                else
                {
                    glow = LineColour(p, celsius, to.Look.Slot);
                    paint = ArtPaint.Linear(from.X, from.Y, to.X, to.Y, new(0, LineColour(p, celsius, from.Look.Slot).Alpha(strength)), new(1, glow.Alpha(strength)));
                }

                if (isMain && celsius >= 59 && !isAtRest)
                {
                    c.Stroke(line.Path, glow.Alpha((isTrouble ? 0.14 : 0.08) * light), ArtStroke.Round(isTrouble ? 9 : 7.5));
                    c.Stroke(line.Path, glow.Alpha((isTrouble ? 0.26 : 0.16) * light), ArtStroke.Round(3.8));
                }

                c.Stroke(line.Path, paint, ArtStroke.Round((isMain ? 1.4 : 1.1) + (isTrouble ? 0.5 : 0)));
            }
        }

        if (peaks.Count == 2 && !isAtRest)
        {
            c.Stroke(Ridge, p.Follow("#FDE68A", "gpu").Alpha(0.36), ArtStroke.Round(1.1) with { Dashes = [3, 5] });
        }

        // The lines fade behind the texts.
        foreach (var peak in peaks)
        {
            using (c.Transform(new(1.22 * peak.Scale, 0, 0, 0.94 * peak.Scale, peak.X, peak.Y - (6 * peak.Scale))))
            {
                c.Circle(0, 0, 96, ArtPaint.Radial(0, 0, 96, new(0, ground.Alpha(0.9)), new(0.6, ground.Alpha(0.62)), new(1, ground.Alpha(0))));
            }
        }

        if (!isAtRest)
        {
            // On the map at rest: the numbers stand still while the lines wander by a hair.
            DrawLabels(c, p, new HeatField(ambient, 0, places), levels, peaks, isFahrenheit);
        }
    }

    /// <summary>A few lines carry their temperature, where there is free room on them.</summary>
    private static void DrawLabels(IArtCanvas c, ArtPalette p, HeatField field, List<double> levels, List<Peak> peaks, bool isFahrenheit)
    {
        var taken = new List<ArtBox> { new(14, 18, 128, 74), new(310, 18, 156, 66), new(14, 408, 200, 60), new(280, 398, 186, 70) };
        taken.AddRange(peaks.Select(k => new ArtBox(k.X - (92 * k.Scale), k.Y - (100 * k.Scale), 184 * k.Scale, 152 * k.Scale)));
        var (last, first) = (peaks[^1], peaks[0]);
        double[] wanted = isFahrenheit ? [160, 140, 110, 180, 200] : [70, 60, 45, 80, 90];
        foreach (var level in wanted)
        {
            if (!levels.Contains(level))
            {
                continue;
            }

            var celsius = TemperatureScale.ToCelsius(level, isFahrenheit);
            var isCool = celsius < 55;
            var from = isCool ? last : first;
            double[] angles = isCool ? [240, 225, 255, 210, 270] : [44, 52, 60, 34, 72, 24, 12, 350, 86, 100, 320, 300];
            foreach (var angle in angles)
            {
                // Outwards from the peak to where it has cooled down to the line's temperature.
                var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
                var (near, far) = (0d, 400d);
                for (var i = 0; i < 18; i++)
                {
                    var middle = (near + far) / 2;
                    (near, far) = field.At(from.X + (middle * cos), from.Y + (middle * sin)) > celsius ? (middle, far) : (near, middle);
                }

                var (x, y) = (from.X + (near * cos), from.Y + (near * sin));
                var box = new ArtBox(x - 24, y - 12, 48, 24);
                if (near < 20 || box.X < 14 || box.Right > 466 || box.Y < 14 || box.Bottom > 466 || taken.Exists(t => Overlaps(t, box)))
                {
                    continue;
                }

                taken.Add(box);
                var ground = p["background"];
                var colour = p.Readable(isCool ? p.Follow("#5EEAD4", "coolant") : celsius < 65 ? p[from.Look.Slot] : p.Follow("#FDE68A", from.Look.Slot), ground, 4.5);
                Halo(c, level.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "°", x + 2, y + 6.5, new(ArtFont.InterBold, 18, colour) { Anchor = ArtAnchor.Middle }, ground, 9);
                break;
            }
        }
    }

    private static void DrawPeak(IArtCanvas c, ArtModel m, ArtPalette p, Peak peak)
    {
        var (value, look, ground) = (peak.Value, peak.Look, p["background"]);
        Rgba Tint(string colour) => p.Readable(p.Follow(colour, look.Slot), ground, 4.5);
        var own = ArtPalette.ForState(value.State, p[look.Slot], ground).Mix(p["numbers"], 0.28 * m.Motion.Pulse(value.State));
        using (c.Transform(new(peak.Scale, 0, 0, peak.Scale, peak.X, peak.Y)))
        {
            var label = value.Name.ToUpperInvariant() + (peak.Load is { } load ? " · " + load.Text : "");
            var small = new ArtText(ArtFont.InterBold, 18, Tint(look.Label)) { Spacing = 0.8, Anchor = ArtAnchor.Middle, EqualDigits = true };
            var width = ArtFonts.Measure(label, small);
            var hasMark = value.IsTrouble;
            var centre = hasMark ? 13 : 6;
            Halo(c, label, centre, -78, small, ground, 9);
            var dot = centre - (width / 2) - 11.5;
            if (hasMark)
            {
                c.Circle(dot - 3, -84, 16, ArtPaint.Radial(dot - 3, -84, 16, new(0, ground.Alpha(0.9)), new(0.6, ground.Alpha(0.7)), new(1, ground.Alpha(0))));
                c.Mark(value.State, dot - 15, -96, 23, own);
            }
            else
            {
                c.Circle(dot, -84, 5.5, own);
                c.Circle(dot, -84, 3.5, ground);
                c.Circle(dot, -84, 1.6, p.Follow("#FDE68A", look.Slot));
            }

            var numbers = value.HasValue ? p.Readable(p["numbers"], ground, 4.5) : p["numbers"].Alpha(0.5);
            var hero = new ArtText(ArtFont.FiraExtraBoldItalic, 98, value.IsTrouble ? own : numbers) { Spacing = -2, EqualDigits = true };
            var unit = new ArtText(ArtFont.FiraSemiBoldItalic, 29, value.HasValue ? value.IsTrouble ? own : Tint(look.Unit) : Tint(look.Unit).Alpha(0.6));
            var (wide, gap) = (ArtFonts.Measure(value.Number, hero), 4d);
            var room = wide + gap + ArtFonts.Measure(value.Unit, unit);
            using (c.Transform(room > 216 ? new(216 / room, 0, 0, 216 / room, 0, 0) : ArtMatrix.Identity))
            {
                var left = -6 - (room / 2);
                Halo(c, value.Number, left, 14, hero, ground, 13);
                Halo(c, value.Unit, left + wide + gap, -33, unit, ground, 10);
            }

            // Under the number the words for trouble with it, else power and clock.
            if (m.Alert is { } alert && Concerned(m) == value)
            {
                Halo(c, alert.Text, 0, 44, new(ArtFont.InterBold, 18, own) { Anchor = ArtAnchor.Middle, MaxWidth = 234 / Math.Max(1, peak.Scale * 0.8) }, ground, 9);
                return;
            }

            var more = string.Join(" · ", new[] { peak.Power, peak.Clock }.Where(r => r is not null).Select(r => r!.HasValue ? r.Text : $"{r.Number} {r.Unit}"));
            if (more.Length > 0)
            {
                Halo(c, more, 0, 44, new(ArtFont.InterBold, 18, Tint(look.More)) { Anchor = ArtAnchor.Middle, EqualDigits = true, MaxWidth = 196 }, ground, 9);
            }
        }
    }

    private static void DrawCorners(IArtCanvas c, ArtModel m, ArtPalette p, List<Peak> peaks)
    {
        var ground = p["background"];
        var numbers = p.Readable(p["numbers"], ground, 4.5);
        var grey = p.Readable(p.Follow("#D6D0C4", "numbers"), ground, 4.5);
        var teal = p.Readable(p.Follow("#5EEAD4", "coolant"), ground, 4.5);
        var date = m.Date.ToUpperInvariant();

        // The coolant, or the time in its place.
        if (m.Coolant is { } coolant && coolant != m.Main)
        {
            var own = ArtPalette.ForState(coolant.State, numbers, ground);
            Halo(c, "COOLANT", 28, 44, new(ArtFont.InterBold, 18, teal) { Spacing = 1.2 }, ground, 8);
            c.Mark(coolant.State, 134, 27, 22, own);
            var number = new ArtText(ArtFont.InterBold, 34, own) { EqualDigits = true };
            c.Runs(28, 78, ArtAnchor.Start, 150, new(coolant.Number, number), new(coolant.Unit, new(ArtFont.InterSemiBold, 22, coolant.IsTrouble ? own : teal), Dx: 3, Dy: -6));
            Halo(c, m.FullTime, 452, 46, new(ArtFont.InterBold, 24, numbers) { Anchor = ArtAnchor.End, EqualDigits = true, MaxWidth = 170 }, ground, 8);
            Halo(c, date, 452, 72, new(ArtFont.InterSemiBold, 18, grey) { Anchor = ArtAnchor.End, Spacing = 0.4, MaxWidth = 170 }, ground, 8);
        }
        else
        {
            Halo(c, m.FullTime, 28, 48, new(ArtFont.InterBold, 26, numbers) { EqualDigits = true, MaxWidth = 200 }, ground, 8);
            Halo(c, date, 452, 47, new(ArtFont.InterSemiBold, 20, grey) { Anchor = ArtAnchor.End, Spacing = 0.4, MaxWidth = 200 }, ground, 8);
        }

        // Pump and fans at the bottom right.
        var hasPump = m.Pump is { } turning && turning != m.Main;
        void Speed(double y, string name, string number, PumpDisplayState state)
        {
            var own = ArtPalette.ForState(state, numbers, ground);
            var width = c.Runs(452, y, ArtAnchor.End, 176, new(name + " ", new(ArtFont.InterSemiBold, 18, grey)),
                new(number, new(ArtFont.InterBold, 20, own) { EqualDigits = true }), new(" RPM", new(ArtFont.InterSemiBold, 18, grey)));
            c.Mark(state, 452 - width - 26, y - 17, 20, own);
        }

        if (hasPump)
        {
            Speed(m.Fans is null ? 451 : 426, "PUMP", m.Pump!.Number, m.Pump.State);
        }

        if (m.Fans is { } fans)
        {
            Speed(451, "FANS", fans.Number, PumpDisplayState.Normal);
        }

        // The key to the colours; in its place why there are no numbers, or trouble with a reading that isn't a peak.
        if (m.Notice.Length > 0)
        {
            Halo(c, m.Notice, 28, 451, new(ArtFont.InterBold, 19, numbers) { MaxWidth = hasPump || m.Fans is not null ? 236 : 420 }, ground, 9);
            return;
        }

        if (m.Alert is { } alert && !peaks.Exists(k => k.Value == Concerned(m)))
        {
            var trouble = new ArtText(ArtFont.InterBold, 19, ArtPalette.ForState(alert.State, numbers, ground)) { MaxWidth = 236 };
            Halo(c, AlertWords.Fitting(alert.Text, trouble), 28, 451, trouble, ground, 9);
            return;
        }

        if (!m.Main.HasScale || !m.Main.Unit.Contains('°', StringComparison.Ordinal))
        {
            return;
        }

        var isFahrenheit = peaks[0].Scale0.IsFahrenheit;
        var left = hasPump || m.Fans is not null ? 28d : 134d;
        var width = left > 28 ? 212d : 172d;
        var slot = peaks[0].Look.Slot;
        string[] words = isFahrenheit ? ["90°", "130°", "170°F"] : ["30°", "55°", "75°C"];
        var style = new ArtText(ArtFont.InterBold, 18, teal);
        Halo(c, words[0], left, 434, style, ground, 8);
        Halo(c, words[1], left + (width / 2), 434, new(ArtFont.InterSemiBold, 18, grey) { Anchor = ArtAnchor.Middle }, ground, 8);
        Halo(c, words[2], left + width, 434, style with { Fill = p.Readable(p.Follow("#FDE68A", slot), ground, 4.5), Anchor = ArtAnchor.End }, ground, 8);
        var (low, high) = isFahrenheit ? (90d, 170d) : (30d, 75d);
        var stops = Enumerable.Range(0, 10).Select(i => i / 9d)
            .Select(s => new ArtStop(s, LineColour(p, TemperatureScale.ToCelsius(low + ((high - low) * s), isFahrenheit), slot))).ToArray();
        c.Rect(left, 444, width, 8, ArtPaint.Linear(left, 0, left + width, 0, stops), 4);
        foreach (var x in new[] { left, left + ((isFahrenheit ? 40 / 80d : 25 / 45d) * width), left + width })
        {
            c.Line(x, 442, x, 454, numbers, 1.4);
        }
    }

    /// <summary>The colour of a temperature: the coolant's, then the peak's, then paler.</summary>
    private static Rgba LineColour(ArtPalette p, double celsius, string slot)
    {
        var (teal, slate, brown) = (p["coolant"], p.Follow("#4E7B8C", "coolant"), p.Follow("#A56A22", slot));
        var (warm, pale) = (p[slot], p.Follow("#FDE68A", slot));
        (double At, Rgba Colour)[] stops = [(45, teal), (50, slate), (55, brown), (60, warm), (68, warm), (75, pale)];
        if (celsius <= stops[0].At)
        {
            return teal;
        }

        for (var i = 1; i < stops.Length; i++)
        {
            if (celsius <= stops[i].At)
            {
                return stops[i - 1].Colour.Mix(stops[i].Colour, (celsius - stops[i - 1].At) / (stops[i].At - stops[i - 1].At));
            }
        }

        return pale;
    }

    /// <summary>The reading the alert is about: the worst, of equals the first.</summary>
    private static PumpDisplayValue? Concerned(ArtModel m) => m.Alert is { } alert
        ? new[] { m.Main }.Concat(m.Readings.Others).FirstOrDefault(v => v.State == alert.State) : null;

    /// <summary>A text with the ground's soft shadow around it, so that the lines fade before they reach it.</summary>
    private static void Halo(IArtCanvas c, string text, double x, double y, ArtText style, Rgba ground, double reach)
    {
        c.GlowText(text, x, y, style, ground, reach, 0.94);
        c.Text(text, x, y, style);
    }

    private static bool Overlaps(ArtBox a, ArtBox b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    /// <summary>A peak's colours in the original, and how much it lights up the ground.</summary>
    private sealed record Look(string Slot, string Label, string Unit, string More, double Glow);

    private sealed record Peak(PumpDisplayValue Value, Look Look, double X, double Y, double Scale, ArtReading? Load, ArtReading? Power, ArtReading? Clock)
    {
        public TemperatureScale Scale0 { get; } = new(Value);

        public double Celsius => Scale0.Celsius(Value.Fraction);
    }
}
