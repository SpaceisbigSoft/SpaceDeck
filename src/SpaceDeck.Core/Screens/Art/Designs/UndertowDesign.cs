using System.Globalization;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>The coolant's temperature over luminous water that rises with it; the pump's speed below.</summary>
internal sealed class UndertowDesign : IArtDesign
{
    private static readonly ArtPath[] Digits =
    [
        ArtPath.Parse("M70 10C30 10 10 43 10 96C10 149 30 182 70 182C110 182 130 149 130 96C130 43 110 10 70 10Z"),
        ArtPath.Parse("M26 46L79 10H87V182M26 182H134"),
        ArtPath.Parse("M12 55C18 26 39 10 71 10C106 10 128 29 128 57C128 80 113 97 86 119L12 177V182H134"),
        ArtPath.Parse("M12 51C18 25 39 10 69 10C102 10 123 26 123 52C123 77 103 93 72 93H55M72 93C108 93 130 109 130 137C130 164 106 182 70 182C37 182 16 167 10 140"),
        ArtPath.Parse("M104 192V10H94L10 132V137H140"),
        ArtPath.Parse("M129 10H25L17 91C31 79 47 73 68 73C106 73 130 94 130 127C130 160 105 182 70 182C39 182 17 166 10 142"),
        ArtPath.Parse("M123 47C115 23 96 10 70 10C29 10 10 46 10 103C10 154 31 182 71 182C106 182 130 159 130 126C130 94 108 73 74 73C41 73 10 84 10 103"),
        ArtPath.Parse("M3 10H132V16L50 188"),
        ArtPath.Parse("M70 92C35 92 16 76 16 51C16 26 37 10 70 10C103 10 124 26 124 51C124 76 105 92 70 92ZM70 92C32 92 10 109 10 137C10 165 34 182 70 182C106 182 130 165 130 137C130 109 108 92 70 92Z"),
        ArtPath.Parse("M17 145C25 169 44 182 70 182C111 182 130 146 130 89C130 38 109 10 69 10C34 10 10 33 10 66C10 98 32 119 66 119C99 119 130 108 130 89"),
    ];

    private static readonly ArtPath[] NarrowDigits = [.. Digits.Select(d => d.Moved(ArtMatrix.Scale(0.7, 1)))];

    // The water's threads as cubic curves: x, y of the start, then of each curve's three points. Zero is the crossing's height.
    private static readonly Thread Crest = new("-12 -69 62 -68 101 17 240 0 319 -10 346 -4 395 -24 439 -42 450 -78 492 -82");
    private static readonly Thread Cross = new("-12 -15 67 26 130 -18 204 -13 264 -9 306 18 369 10 423 3 448 -24 492 -23");
    private static readonly Thread Far = new("-12 -100 32 -96 54 -30 125 -13 201 6 276 20 348 -1 425 -23 440 -100 492 -105");

    private static readonly (Thread Line, double Opacity)[] FarThreads =
    [
        (new("-12 -89 36 -86 61 -27 130 -11 207 7 275 18 346 -2 422 -23 445 -91 492 -94"), 0.35),
        (new("-12 -79 41 -77 66 -25 136 -9 213 9 274 16 344 -3 419 -23 447 -84 492 -86"), 0.42),
        (new("-12 -69 46 -68 71 -23 142 -7 218 10 273 14 342 -4 415 -23 450 -76 492 -78"), 0.35),
        (new("-12 -59 51 -59 76 -21 148 -5 223 11 272 12 340 -5 411 -23 453 -68 492 -70"), 0.29),
        (new("-12 -49 56 -50 81 -19 154 -3 228 12 271 10 338 -6 407 -23 456 -60 492 -62"), 0.22),
    ];

    private static readonly (Thread Line, double Width, double Opacity)[] CrestThreads =
    [
        (new("-12 -77 58 -74 97 18 240 1 320 -9 345 -3 395 -25 438 -44 448 -86 492 -91"), 1, 0.28),
        (new("-12 -73 60 -71 99 17 240 .5 319 -9 346 -3 395 -24.5 439 -43 449 -82 492 -86"), 1.2, 0.45),
        (Crest, 2.1, 0.97),
        (new("-12 -65 64 -65 103 17 240 -.5 318 -11 347 -5 395 -23 439 -40 451 -74 492 -77"), 1.4, 0.75),
        (new("-12 -60 66 -61 105 17 240 -1 317 -12 348 -6 395 -22 439 -38 452 -69 492 -72"), 1.1, 0.57),
        (new("-12 -55 68 -57 107 17 240 -1.5 316 -13 349 -7 395 -21 439 -36 453 -64 492 -67"), 1.05, 0.43),
        (new("-12 -49 70 -52 109 17 240 -2 315 -14 350 -8 395 -20 439 -34 454 -58 492 -61"), 1, 0.32),
        (new("-12 -42 72 -46 111 17 240 -2.5 314 -15 351 -9 395 -19 439 -32 455 -52 492 -55"), 1, 0.24),
        (new("-12 -34 74 -39 113 17 240 -3 313 -16 352 -10 395 -18 439 -30 456 -46 492 -49"), 1, 0.16),
    ];

    private static readonly (Thread Line, double Width, double Opacity)[] CrossThreads =
    [
        (Cross, 1.8, 0.84),
        (new("-12 -10 67 28 130 -15 204 -11 264 -7 306 20 369 13 423 7 448 -18 492 -18"), 1.2, 0.58),
        (new("-12 -5 67 30 130 -12 204 -9 264 -5 306 22 369 16 423 11 448 -12 492 -13"), 1.1, 0.43),
        (new("-12 0 67 32 130 -9 204 -7 264 -3 306 24 369 19 423 15 448 -6 492 -8"), 1, 0.31),
        (new("-12 5 67 34 130 -6 204 -5 264 -1 306 26 369 22 423 19 448 0 492 -3"), 1, 0.22),
        (new("-12 10 67 36 130 -3 204 -3 264 1 306 28 369 25 423 23 448 6 492 2"), 1, 0.14),
    ];

    private static readonly (Thread Line, double Width, double Opacity)[] LowThreads =
    [
        (new("-12 -8 84 -3 106 35 218 29 317 24 385 -12 492 3"), 1.4, 0.46),
        (new("-12 -2 84 3 106 39 218 33 317 28 385 -5 492 10"), 1, 0.31),
        (new("-12 5 84 10 106 43 218 37 317 32 385 2 492 17"), 1, 0.18),
    ];

    private static readonly (ArtPath Line, double Width, double Opacity)[] Rings =
    [
        (ArtPath.Ellipse(239, 4, 208, 27), 1, 0.23),
        (ArtPath.Ellipse(239, 4, 176, 21), 1.1, 0.3),
        (ArtPath.Ellipse(239, 4, 146, 16), 1.15, 0.35),
        (ArtPath.Ellipse(239, 4, 113, 11), 1.2, 0.4),
        (ArtPath.Ellipse(239, 4, 82, 7), 1.25, 0.32),
    ];

    private static readonly ArtPath Square = ArtPath.Rect(0, 0, 480, 480);
    private static readonly ArtPath Mist = ArtPath.Ellipse(238, -4, 334, 93);
    private static readonly ArtPath RightMist = ArtPath.Ellipse(437, -36, 139, 74);
    private static readonly ArtPath MiddleMist = ArtPath.Ellipse(191, 5, 170, 28);

    public string Id => "astra-undertow";

    public string Name => "Astra Undertow";

    public string Group => "Astra";

    public int Order => 20;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("water", "Water", "#1765F7"),
        new("light", "Light", "#65EAFF"),
        new("shade", "Second water color", "#716AFF"),
        new("numbers", "Numbers", "#F2FBFF"),
        new("background", "Background", "#03081D"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var night = p["background"];
        var value = m.Coolant ?? m.Main;
        Sky(c, p);
        var isCritical = m.Alert?.State == PumpDisplayState.Critical;
        using (c.Translate(0, 365 - (50 * value.Fraction)))
        using (c.Opacity(!value.HasValue ? 0.45 : isCritical ? 0.6 : 1))
        {
            Water(c, m.Motion, p);
        }

        c.Rect(0, 365, 480, 115, ArtPaint.Linear(0, 365, 0, 480, new(0, night.Alpha(0)), new(0.47, night.Alpha(0.47)), new(1, night.Alpha(0.84))));
        if (isCritical)
        {
            var red = ArtPalette.Critical(night);
            c.Rect(0, 340, 480, 140, ArtPaint.Linear(0, 340, 0, 480, new(0, red.Alpha(0)), new(1, red.Alpha(0.36 + (0.22 * m.Motion.Pulse(PumpDisplayState.Critical))))));
        }

        // The name.
        var caption = Caption(p);
        var own = Pulsing(m, value.State, p["numbers"], night);
        var width = c.Text(value.Name.ToUpperInvariant(), 243, 51, new(ArtFont.InterSemiBold, 29, value.IsTrouble ? own : caption) { Anchor = ArtAnchor.Middle, Spacing = 6.5, MaxWidth = 300 });
        c.Mark(value.State, 243 - (width / 2) - 44, 25, 31, own);

        Number(c, p, value, own);
        if (m.Notice.Length > 0)
        {
            c.Text(m.Notice, 240, 262, new(ArtFont.InterSemiBold, 27, p["numbers"]) { Anchor = ArtAnchor.Middle, MaxWidth = 430 });
        }

        Bottom(c, m, p, value, caption);
    }

    /// <summary>Amber or red that slowly brightens and falls back; the normal colour stands still.</summary>
    private static Rgba Pulsing(ArtModel m, PumpDisplayState state, Rgba normal, Rgba ground) =>
        ArtPalette.ForState(state, normal, ground).Mix(Rgba.White, m.Motion.Pulse(state) * (state == PumpDisplayState.Critical ? 0.4 : 0.25));

    private static ArtPaint Caption(ArtPalette p) => ArtPaint.LinearInBox(0, 0, 0, 1, new(0, p["numbers"]), new(1, p["light"]));

    private static void Sky(IArtCanvas c, ArtPalette p)
    {
        var (night, ocean, aqua, indigo) = (p["background"], p["water"], p["light"], p["shade"]);
        c.Fill(Square, ArtPaint.Linear(0, 0, 0, 480,
            new(0, night), new(0.23, ocean.Alpha(0.10)), new(0.56, ocean.Alpha(0.18)), new(0.75, ocean.Alpha(0.24)), new(1, night)));
        c.Fill(Square, ArtPaint.Radial(0, 298, 312,
            new(0, indigo.Alpha(0.42)), new(0.35, indigo.Alpha(0.19)), new(0.78, indigo.Alpha(0.035)), new(1, indigo.Alpha(0))));
        c.Fill(Square, ArtPaint.Radial(480, 298, 322,
            new(0, aqua.Alpha(0.29)), new(0.29, ocean.Alpha(0.31)), new(0.66, ocean.Alpha(0.088)), new(1, ocean.Alpha(0))));
        c.Fill(Square, ArtPaint.Radial(240, 187, 254, new(0, night.Alpha(0.79)), new(0.61, night.Alpha(0.47)), new(1, night.Alpha(0))));
    }

    private static void Water(IArtCanvas c, ArtMotion motion, ArtPalette p)
    {
        var (ocean, aqua, indigo, ice) = (p["water"], p["light"], p["shade"], p["numbers"]);
        c.Fill(Mist, ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, ocean.Alpha(0.36)), new(0.32, ocean.Alpha(0.22)), new(0.67, ocean.Alpha(0.09)), new(1, ocean.Alpha(0))));
        ArtPaint Cyan(double strength) => ArtPaint.RadialInBox(0.5, 0.5, 0.5, new(0, aqua.Alpha(0.25 * strength)), new(0.44, aqua.Alpha(0.10 * strength)), new(1, aqua.Alpha(0)));
        c.Fill(RightMist, Cyan(1));
        c.Fill(MiddleMist, Cyan(0.41));

        // The pump drives the waves: the nearer the water, the stronger they are.
        var phase = motion.PumpTurns * 2 * Math.PI;
        var (farWave, crestWave, crossWave, lowWave) = (new Wave(phase * 0.6, 3.5, 0.011, 1), new Wave(phase, 5, 0.0135, 0), new Wave(phase * 1.3, 4.5, 0.016, 2), new Wave(phase, 3.5, 0.013, 4));
        var (far, crest, cross) = (Far.Path(farWave), Crest.Path(crestWave), Cross.Path(crossWave));

        // Folds of light below the threads: the water has a body, not only lines.
        c.Fill(Far.Sheet(farWave, Cross, crossWave), ArtPaint.Linear(0, -100, 0, 30, new(0, indigo.Alpha(0.30)), new(0.6, indigo.Alpha(0.14)), new(1, ocean.Alpha(0.05))));
        c.Fill(Crest.Sheet(crestWave, LowThreads[0].Line, lowWave), ArtPaint.Linear(0, 0, 480, 0,
            new(0, indigo.Alpha(0.42)), new(0.3, ocean.Alpha(0.36)), new(0.6, ocean.Alpha(0.30)), new(1, aqua.Alpha(0.34))));
        c.Fill(Cross.Sheet(crossWave), ArtPaint.Linear(0, -20, 0, 80, new(0, ocean.Alpha(0.30)), new(1, ocean.Alpha(0))));

        c.Stroke(far, indigo.Alpha(0.024), 17);
        c.Stroke(far, indigo.Alpha(0.046), 8);
        c.Stroke(far, indigo.Alpha(0.3), 1.1);
        for (var i = 0; i < FarThreads.Length; i++)
        {
            var (line, opacity) = FarThreads[i];
            c.Stroke(line.Path(farWave.Behind(i + 1)), indigo.Alpha(opacity), 1);
        }

        ArtPaint Ripple(double o) => ArtPaint.Linear(35, 0, 450, 0,
            new(0, indigo.Alpha(0)), new(0.19, indigo.Alpha(0.79 * o)), new(0.45, aqua.Alpha(0.92 * o)), new(0.76, ocean.Alpha(0.73 * o)), new(1, aqua.Alpha(0)));
        foreach (var (line, width, opacity) in Rings)
        {
            c.Stroke(line, Ripple(opacity), width);
        }

        c.Stroke(crest, ocean.Alpha(0.055), 34);
        c.Stroke(crest, ocean.Alpha(0.09), 22);
        c.Stroke(crest, ocean.Alpha(0.15), 13);
        c.Stroke(crest, aqua.Alpha(0.08), 10);
        c.Stroke(crest, aqua.Alpha(0.14), 5);
        c.Stroke(crest, aqua.Alpha(0.19), 3);
        for (var i = 0; i < CrestThreads.Length; i++)
        {
            var (line, width, opacity) = CrestThreads[i];
            c.Stroke(ReferenceEquals(line, Crest) ? crest : line.Path(crestWave.Behind(i - 2)), ArtPaint.Linear(0, 0, 480, 0,
                new(0, indigo.Alpha(opacity)), new(0.15, ice.Alpha(0.83 * opacity)), new(0.38, aqua.Alpha(0.72 * opacity)),
                new(0.57, aqua.Alpha(0.94 * opacity)), new(0.77, ice.Alpha(0.92 * opacity)), new(1, aqua.Alpha(opacity))), width);
        }

        // A glint wanders along the crest with the flow, and is out of sight at both ends of its way.
        if (phase > 0)
        {
            var x = -110 + (((motion.PumpTurns * 0.8) % 1) * 700);
            ArtPaint Glint(double o) => ArtPaint.Linear(x - 100, 0, x + 100, 0, new(0, ice.Alpha(0)), new(0.5, ice.Alpha(o)), new(1, ice.Alpha(0)));
            c.Stroke(crest, Glint(0.10), 13);
            c.Stroke(crest, Glint(0.22), 7);
            c.Stroke(crest, Glint(0.95), 3);
        }

        ArtPaint Reverse(double o) => ArtPaint.Linear(0, 0, 480, 0,
            new(0, aqua.Alpha(o)), new(0.3, aqua.Alpha(0.73 * o)), new(0.63, ocean.Alpha(o)), new(1, indigo.Alpha(0.78 * o)));
        c.Stroke(cross, Reverse(0.045), 19);
        c.Stroke(cross, Reverse(0.085), 10);
        c.Stroke(cross, Reverse(0.12), 5);
        for (var i = 0; i < CrossThreads.Length; i++)
        {
            var (line, width, opacity) = CrossThreads[i];
            c.Stroke(ReferenceEquals(line, Cross) ? cross : line.Path(crossWave.Behind(i)), Reverse(opacity), width);
        }

        foreach (var (line, width, opacity) in LowThreads)
        {
            c.Stroke(line.Path(lowWave), Ripple(opacity), width);
        }
    }

    /// <summary>
    /// Drawn digits with a degree ring. The pair stands a little left of the middle, so that number and ring together look
    /// centred and the ring keeps clear of the edge; three digits get narrower, with lines as strong as before.
    /// </summary>
    private static void Number(IArtCanvas c, ArtPalette p, PumpDisplayValue value, Rgba own)
    {
        var (night, ice, aqua) = (p["background"], p["numbers"], p["light"]);
        if (!value.HasValue)
        {
            c.Line(180, 168, 300, 168, ice.Alpha(0.5), 18);
            return;
        }

        var digits = value.Number.Where(char.IsAsciiDigit).Select(d => d - '0').ToArray();
        var isLong = digits.Length > 2;
        var (set, step, wide) = isLong ? (NarrowDigits, 119.0, 98.0) : (Digits, 160.0, 140.0);
        var total = (step * (digits.Length - 1)) + wide;
        var left = 226 - (total / 2);
        var ring = ArtPath.Circle(total + 38, 24, 18.8);
        ArtPaint paint = value.IsTrouble ? own : ArtPaint.Linear(0, 0, 0, 192, new(0, ice), new(0.67, ice), new(1, aqua.Alpha(0.95)));
        var (halo, line) = (new ArtStroke(29, ArtCap.Butt, ArtJoin.Round), new ArtStroke(20, ArtCap.Butt, ArtJoin.Round));
        using (c.Translate(left, 88))
        {
            for (var pass = 0; pass < 2; pass++)
            {
                for (var i = 0; i < digits.Length; i++)
                {
                    using (c.Translate(step * i, 0))
                    {
                        c.Stroke(set[digits[i]], pass == 0 ? night.Alpha(0.55) : paint, pass == 0 ? halo : line);
                    }
                }
            }

            c.Stroke(ring, night.Alpha(0.45), 17);
            c.Stroke(ring, value.IsTrouble ? own : ice, 10.4);
        }
    }

    /// <summary>The pump, or the clock without one; a passed limit of a reading that isn't shown takes its place.</summary>
    private static void Bottom(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue shown, ArtPaint caption)
    {
        var (night, ice) = (p["background"], p["numbers"]);
        var small = new ArtText(ArtFont.InterSemiBold, 26, caption) { Spacing = 2, MaxWidth = 130 };
        var trouble = ShownTrouble.Of(m);
        var isElsewhere = trouble is not null && trouble != shown && trouble != m.Pump;
        var y = trouble is null ? 444 : 424;
        if (isElsewhere)
        {
            var tone = Pulsing(m, trouble!.State, ice, night);
            var width = c.Runs(262, y, ArtAnchor.Middle, 350,
                new(trouble.Name.ToUpperInvariant(), new(ArtFont.InterBold, 34, tone) { Spacing = 2 }),
                new(ShownTrouble.Text(trouble), new(ArtFont.InterBold, 49, tone) { Spacing = -0.6 }, Dx: 12));
            c.Mark(trouble.State, 262 - (width / 2) - 50, y - 36, 38, tone);
        }
        else if (m.Pump is { } pump && pump != shown)
        {
            var tone = Pulsing(m, pump.State, ice, night);
            ArtPaint side = pump.IsTrouble ? tone : caption;
            var width = c.Text(pump.Number, 240, y, new(ArtFont.InterMedium, 49, tone) { Anchor = ArtAnchor.Middle, Spacing = -0.6, MaxWidth = 150, EqualDigits = true });
            var gap = Math.Max(67, (width / 2) + 1);
            var name = c.Text("PUMP", 240 - gap - 19, y - 9, small with { Fill = side, Anchor = ArtAnchor.End });
            c.Text(pump.Unit, 240 + gap + 19, y - 9, small with { Fill = side });
            c.Mark(pump.State, 240 - gap - 19 - name - 40, y - 33, 30, tone);
        }
        else
        {
            c.Runs(240, y, ArtAnchor.Middle, 400,
                new(m.Time, new(ArtFont.InterMedium, 49, ice) { Spacing = -0.6 }),
                new(m.AmPm, new(ArtFont.InterSemiBold, 26, caption) { Spacing = 2 }, Dx: m.AmPm.Length > 0 ? 12 : 0));
        }

        if (m.Alert is { } alert)
        {
            var words = alert.State == PumpDisplayState.Critical ? ice : ArtPalette.ForState(alert.State, ice, night); // white on the red light
            c.Text(alert.Text, 240, 459, new(ArtFont.InterSemiBold, 23, words) { Anchor = ArtAnchor.Middle, MaxWidth = 400 });
        }
    }

    /// <summary>A wave that travels to the right; at phase 0 it moves nothing.</summary>
    private readonly record struct Wave(double Phase, double Height, double Pace, double Start)
    {
        public double At(double x) => Height * (Math.Sin((Pace * x) + Start - Phase) - Math.Sin((Pace * x) + Start));

        public double Slope(double x) => Height * Pace * (Math.Cos((Pace * x) + Start - Phase) - Math.Cos((Pace * x) + Start));

        /// <summary>The same for a neighbouring thread, which follows a little later: so they fan out and close again.</summary>
        public Wave Behind(int threads) => this with { Start = Start + (0.11 * threads), Height = Height * (1 - (0.03 * threads)) };
    }

    /// <summary>A line of three joined cubic curves across the whole width.</summary>
    private sealed class Thread
    {
        private readonly double[] _v;
        private readonly ArtPath _still;

        public Thread(string points)
        {
            _v = [.. points.Split(' ').Select(n => double.Parse(n, CultureInfo.InvariantCulture))];
            _still = Along(new ArtPath().MoveTo(_v[0], _v[1]), _v);
        }

        public ArtPath Path(Wave wave) => wave.Phase == 0 ? _still : Lifted(wave) is var v ? Along(new ArtPath().MoveTo(v[0], v[1]), v) : _still;

        /// <summary>The surface between this line and another, or down to 80 below the crossing.</summary>
        public ArtPath Sheet(Wave wave, Thread? lower = null, Wave lowerWave = default)
        {
            var top = Lifted(wave);
            var path = Along(new ArtPath().MoveTo(top[0], top[1]), top);
            if (lower is null)
            {
                return path.LineTo(492, 80).LineTo(-12, 80).Close();
            }

            var v = lower.Lifted(lowerWave);
            path.LineTo(v[^2], v[^1]);
            for (var i = v.Length - 8; i >= 0; i -= 6)
            {
                path.CubicTo(v[i + 4], v[i + 5], v[i + 2], v[i + 3], v[i], v[i + 1]);
            }

            return path.Close();
        }

        /// <summary>Its points moved by the wave; the handles turn with the wave's slope, so the joints stay smooth.</summary>
        private double[] Lifted(Wave wave)
        {
            var v = (double[])_v.Clone();
            for (var i = 0; i < v.Length; i += 6)
            {
                var (x, up, slope) = (_v[i], wave.At(_v[i]), wave.Slope(_v[i]));
                v[i + 1] += up;
                if (i >= 2)
                {
                    v[i - 1] += up + (slope * (_v[i - 2] - x));
                }

                if (i + 3 < v.Length)
                {
                    v[i + 3] += up + (slope * (_v[i + 2] - x));
                }
            }

            return v;
        }

        private static ArtPath Along(ArtPath path, double[] v)
        {
            for (var i = 2; i < v.Length; i += 6)
            {
                path.CubicTo(v[i], v[i + 1], v[i + 2], v[i + 3], v[i + 4], v[i + 5]);
            }

            return path;
        }
    }
}
