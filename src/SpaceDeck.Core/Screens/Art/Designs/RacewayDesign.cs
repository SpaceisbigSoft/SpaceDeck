namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Two lanes of lit slats sweep between the huge slanted temperatures: each lane fills with its own chip's load.</summary>
internal sealed class RacewayDesign : IArtDesign
{
    private static readonly ArtPath[] Digits =
    [
        ArtPath.Parse("M22 0H68L90 22V123L65 148H22L0 126V22ZM34 31V117H56V31Z"),
        ArtPath.Parse("M12 22L40 0H70V117H89V148H0V117H34V42L12 57Z"),
        ArtPath.Parse("M0 21L21 0H69L90 21V64L73 81L35 101V117H90L64 148H0V88L17 71L56 51V31H34V49H0Z"),
        ArtPath.Parse("M0 0H69L90 21V60L76 74L90 88V123L65 148H0V117H56V89H23V59H56V31H0Z"),
        ArtPath.Parse("M48 0H82V89H90V119H82V148H49V119H0V89ZM49 36L22 89H49Z"),
        ArtPath.Parse("M0 0H90V31H34V55H69L90 76V123L65 148H0V117H56V86H0Z"),
        ArtPath.Parse("M23 0H90V31H34V55H69L90 76V123L65 148H22L0 126V23ZM34 86V117H56V86Z"),
        ArtPath.Parse("M0 0H90V30L45 148H7L53 31H0Z"),
        ArtPath.Parse("M22 0H68L90 22V59L76 74L90 88V123L65 148H22L0 126V88L14 74L0 59V22ZM34 30V59H56V30ZM34 89V118H56V89Z"),
        ArtPath.Parse("M22 0H68L90 22V123L65 148H0V117H56V93H22L0 71V22ZM34 31V62H56V31Z"),
    ];

    private static readonly ArtPath Square = ArtPath.Rect(0, 0, 480, 480);
    private static readonly ArtPath Dash = ArtPath.Parse("M18 59H170V90H18Z");
    private static readonly ArtPath UpperWindow = ArtPath.Parse("M-2-2H191V115L164 150H-2Z");
    private static readonly ArtPath LowerWindow = ArtPath.Parse("M29 0H191V150H-2V37Z");
    private static readonly ArtPath LowerHalf = ArtPath.Parse("M0 382H76Q98 382 114 366L366 114Q382 98 404 98H480V480H0Z");
    private static readonly ArtPath Road = ArtPath.Parse("M-8 382H76Q98 382 114 366L366 114Q382 98 404 98H488");
    private static readonly ArtPath UpperLane = ArtPath.Parse("M28 365H76Q91 365 102 354L354 102Q375 81 404 81H452");
    private static readonly ArtPath LowerLane = ArtPath.Parse("M28 399H76Q105 399 126 378L378 126Q389 115 404 115H452");
    private static readonly ArtPath OnlyLane = ArtPath.Parse("M28 382H76Q98 382 114 366L366 114Q382 98 404 98H452");
    private static readonly ArtPath LightWeave = ArtPath.Hatch(new(0, 0, 480, 480), 3.5355, -45);
    private static readonly ArtPath DarkWeave = LightWeave.Moved(ArtMatrix.Translate(2, 0));

    public string Id => "astra-raceway";

    public string Name => "Astra Raceway";

    public string Group => "Astra";

    public int Order => 19;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "CPU", "#98BCE5"),
        new("gpu", "GPU", "#C5FF18"),
        new("numbers", "Numbers", "#F6FAFF"),
        new("background", "Background", "#080B0E"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Linear(0, 0, 432, 480,
        new(0, p["background"].Mix(p["cpu"], 0.15)), new(0.42, p["background"].Mix(p["cpu"], 0.022)), new(1, p["background"]));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var (ground, steel, lime, frost) = (p["background"], p["cpu"], p["gpu"], p["numbers"]);
        var citron = p.Follow("#EEFFA0", "gpu");
        c.Fill(LowerHalf, ground);
        c.Fill(Square, ArtPaint.Radial(480, 480, 394, new(0, lime.Alpha(0.10)), new(0.63, lime.Alpha(0.021)), new(1, lime.Alpha(0))));
        using (c.Clip(Square))
        {
            c.Stroke(LightWeave, steel.Alpha(0.055), 0.7);
            c.Stroke(DarkWeave, ground.Alpha(0.52), 0.65);
        }

        // The processor above the road, the graphics card below; the coolant or the clock where one is missing.
        var above = m.Cpu ?? (m.Gpu is null ? m.Main : m.Coolant);
        var below = m.Gpu ?? (above == m.Coolant ? null : m.Coolant);
        var cpuLoad = m.Cpu is null ? null : m.CpuLoad;
        var gpuLoad = m.Gpu is null ? null : m.GpuLoad;

        // Without any load the lanes show the temperatures themselves.
        var isLoad = cpuLoad is not null || gpuLoad is not null;
        double? upper = isLoad ? (cpuLoad is null ? null : cpuLoad.Share ?? 0) : above is { HasScale: true } ? above.Fraction : null;
        double? lower = isLoad ? (gpuLoad is null ? null : gpuLoad.Share ?? 0) : below is { HasScale: true } ? below.Fraction : null;
        if (upper is not null || lower is not null)
        {
            var width = upper is not null && lower is not null ? 70 : 42;
            c.Stroke(Road, steel.Alpha(0.13), width + 2);
            c.Stroke(Road, ground, width);
        }

        if (upper is { } up)
        {
            Lane(c, lower is null ? OnlyLane : UpperLane, up, m.Motion.CpuFlow, m.Motion, ground, new(frost.Alpha(0.58), frost, steel.Alpha(0.25), steel, 0.055, 0.11,
                ArtPaint.Linear(28, 365, 244, 212, new(0, steel), new(0.66, steel), new(1, frost)), frost));
        }

        if (lower is { } low)
        {
            Lane(c, upper is null ? OnlyLane : LowerLane, low, m.Motion.GpuFlow, m.Motion, ground, new(citron, frost.Alpha(0.47), citron.Alpha(0.19), lime, 0.045, 0.095,
                ArtPaint.Linear(28, 399, 440, 115, new(0, lime.Alpha(0.84)), new(0.64, lime), new(1, citron)), frost));
        }

        var trouble = ShownTrouble.Of(m);
        var isBelow = trouble is not null && trouble == below;
        DrawAbove(c, m, p, above, cpuLoad, isLoad, isBelow ? null : trouble);
        DrawBelow(c, m, p, below, gpuLoad, isLoad, isBelow);
    }

    private static void DrawAbove(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue? value, ArtReading? load, bool isLoad, PumpDisplayValue? trouble)
    {
        var (ground, steel, frost) = (p["background"], p["cpu"], p["numbers"]);
        var end = 0d;
        if (value is null)
        {
            Clock(c, m, 28, 128, ArtAnchor.Start, frost, steel);
        }
        else
        {
            var own = ArtPalette.ForState(value.State, frost, ground);
            end = 26 + Label(c, value, 26, 54, ArtAnchor.Start, own, own);
            if (value.IsTrouble)
            {
                c.Mark(value.State, end + 12, 26, 32, own);
                end += 48;
            }

            Number(c, value, m.Motion, 50, 83, UpperWindow, value.IsTrouble ? own : (Rgba?)null,
                ArtPaint.Linear(0, 0, 18, 148, new(0, frost), new(0.57, frost), new(1, steel)), frost.Alpha(0.34));
            if (m.Cpu is not null && m.CpuPower is { } watts)
            {
                Watts(c, 27, 286, ArtAnchor.Start, watts, frost);
            }
        }

        var room = 448 - end - 16;
        if (m.Notice.Length > 0)
        {
            c.Text(m.Notice, 449, 51, new(ArtFont.InterSemiBoldItalic, 22, frost) { Anchor = ArtAnchor.End, MaxWidth = room });
        }
        else if (trouble is not null && m.Alert is { } alert)
        {
            // The trouble of a reading that isn't on this display stands here too, with a mark of its own.
            var tone = ArtPalette.ForState(alert.State, frost, ground);
            var isElsewhere = trouble != value;
            var style = new ArtText(ArtFont.InterBoldItalic, 24, tone) { Anchor = ArtAnchor.End, MaxWidth = isElsewhere ? room - 36 : room };
            var taken = c.Text(AlertWords.Fitting(alert.Text, style), 449, 52, style);
            if (isElsewhere)
            {
                c.Mark(alert.State, 449 - taken - 36, 28, 27, tone);
            }
        }
        else if (load is not null)
        {
            c.Text("LOAD", 340, 52, new(ArtFont.InterBoldItalic, 24, frost) { Anchor = ArtAnchor.End, Spacing = 1.1 });
            Percent(c, 448, 54, ArtAnchor.End, load, frost);
        }
        else if (!isLoad && value is { PeakText.Length: > 0 })
        {
            Peak(c, 448, 54, ArtAnchor.End, value.PeakText, frost, frost);
        }
    }

    private static void DrawBelow(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue? value, ArtReading? load, bool isLoad, bool isAlert)
    {
        var (ground, lime) = (p["background"], p["gpu"]);
        var citron = p.Follow("#EEFFA0", "gpu");
        if (value is null)
        {
            Clock(c, m, 449, 392, ArtAnchor.End, lime, citron);
            return;
        }

        var own = ArtPalette.ForState(value.State, lime, ground);
        var start = 449 - Label(c, value, 449, 452, ArtAnchor.End, own, value.IsTrouble ? own : citron);
        if (value.IsTrouble)
        {
            start -= 44;
            c.Mark(value.State, start, 424, 32, own);
        }

        Number(c, value, m.Motion, 268, 249, LowerWindow, value.IsTrouble ? own : (Rgba?)null,
            ArtPaint.Linear(20, 0, 42, 148, new(0, citron), new(0.36, lime), new(1, lime)), lime.Alpha(0.34));
        if (m.Gpu is not null && m.GpuPower is { } watts)
        {
            Watts(c, 449, 219, ArtAnchor.End, watts, citron);
        }

        if (isAlert)
        {
            c.Text(m.Alert!.Text, 27, 450, new(ArtFont.InterBoldItalic, 24, own) { MaxWidth = start - 27 - 12 });
        }
        else if (load is not null)
        {
            Percent(c, 27, 452, ArtAnchor.Start, load, lime);
            c.Text("LOAD", load.HasValue ? 139 : 78, 450, new(ArtFont.InterBoldItalic, 24, citron) { Spacing = 1.1 });
        }
        else if (!isLoad && value.PeakText.Length > 0)
        {
            Peak(c, 27, 452, ArtAnchor.Start, value.PeakText, citron, lime);
        }
    }

    private static void Lane(IArtCanvas c, ArtPath lane, double share, double flow, ArtMotion motion, Rgba ground, LaneLook look)
    {
        share = Math.Clamp(share, 0, 1);
        c.Stroke(lane, look.Track, 26);
        if (share > 0)
        {
            var filled = lane.Part(0, share);
            c.Stroke(filled, look.Glow.Alpha(look.Far), 37);
            c.Stroke(filled, look.Glow.Alpha(look.Near), 31);
            c.Stroke(filled, look.Fill, 26);

            // A light runs from the start to the tip, faster with load; it enters and leaves out of sight.
            const double reach = 0.09;
            var at = (((flow * 0.6) % 1) * (share + (2 * reach))) - reach;
            for (var i = 0; motion != default && i < 4; i++)
            {
                var half = reach * (4 - i) / 4;
                c.Stroke(lane.Part(at - half, Math.Min(share, at + half)), look.Shine.Alpha(0.17), 26);
            }

            var breath = 1 - (0.3 * motion.Wave(3.2));
            c.Stroke(lane.Part(share - 0.06, share), look.Tip.Alpha(look.Tip.A * breath), 26);
            c.Stroke(lane.Part(share - 0.02, share), look.End.Alpha(look.End.A * breath), 26);
        }

        // Fifty slats: a gap in the ground's colour at every second percent.
        var length = lane.Length;
        c.Stroke(lane, ground, new ArtStroke(29) { Dashes = [0.0042 * length, 0.0158 * length], DashOffset = 0.0021 * length });
    }

    /// <summary>One to three slanted digits in the same place, cut along the road.</summary>
    private static void Number(IArtCanvas c, PumpDisplayValue value, ArtMotion motion, double x, double y, ArtPath window, Rgba? trouble, ArtPaint normal, Rgba dim)
    {
        // Past a limit the digits glow up slowly; a critical one also shines around them.
        var pulse = motion.Pulse(value.State);
        var isCritical = value.State == PumpDisplayState.Critical;
        var lit = trouble?.Mix(Rgba.White, pulse * (isCritical ? 0.4 : 0.25));
        var paint = lit is { } t ? ArtPaint.Linear(0, 0, 18, 148, new(0, t.Lighter(0.1)), new(0.5, t), new(1, t)) : normal;
        using (c.Translate(x, y))
        using (c.SkewX(-11))
        {
            if (!value.HasValue)
            {
                c.Fill(Dash, dim);
                return;
            }

            var digits = value.Number.Where(char.IsAsciiDigit).Select(d => d - '0').ToArray();
            var narrow = Math.Min(1, 188 / ((98.0 * digits.Length) - 8));
            var start = digits.Length == 1 ? 49 : 0;
            if (isCritical && pulse > 0)
            {
                Each((d, _) => c.Glow(d, trouble!.Value, 0, 15, 0.45 * pulse));
            }

            using (c.Clip(window))
            {
                Each((d, p) => c.Fill(d, p, evenOdd: true));
            }

            void Each(Action<ArtPath, ArtPaint> draw)
            {
                for (var i = 0; i < digits.Length; i++)
                {
                    using (c.Transform(new(narrow, 0, 0, 1, start + (98 * i * narrow), 0)))
                    {
                        draw(Digits[digits[i]], paint);
                    }
                }
            }
        }
    }

    private static double Label(IArtCanvas c, PumpDisplayValue value, double x, double y, ArtAnchor anchor, Rgba colour, Rgba unit) =>
        c.Runs(x, y, anchor, 215,
            new(value.Name.ToUpperInvariant(), new(ArtFont.InterExtraBoldItalic, 36, colour) { Spacing = 0.6 }),
            new(value.Unit, new(ArtFont.InterBoldItalic, 33, unit), Dx: 7));

    private static void Percent(IArtCanvas c, double x, double y, ArtAnchor anchor, ArtReading load, Rgba colour) =>
        c.Runs(x, y, anchor, 104,
            new(load.Number, new(ArtFont.InterExtraBoldItalic, 37, colour) { Spacing = -0.8, EqualDigits = true }),
            new(load.HasValue ? "%" : "", new(ArtFont.InterExtraBoldItalic, 27, colour)));

    private static void Watts(IArtCanvas c, double x, double y, ArtAnchor anchor, ArtReading watts, Rgba colour) =>
        c.Runs(x, y, anchor, 112,
            new(watts.Number, new(ArtFont.InterBoldItalic, 34, colour) { Spacing = -0.35, EqualDigits = true }),
            new(watts.Unit, new(ArtFont.InterSemiBoldItalic, 26, colour), Dx: 7));

    private static void Peak(IArtCanvas c, double x, double y, ArtAnchor anchor, string peak, Rgba label, Rgba number) =>
        c.Runs(x, y, anchor, 210,
            new("PEAK", new(ArtFont.InterBoldItalic, 24, label) { Spacing = 1.1 }),
            new(peak, new(ArtFont.InterExtraBoldItalic, 37, number) { Spacing = -0.8 }, Dx: 12));

    private static void Clock(IArtCanvas c, ArtModel m, double x, double y, ArtAnchor anchor, Rgba colour, Rgba second)
    {
        c.Text(m.Time, x, y, new(ArtFont.InterBlackItalic, 92, colour) { Anchor = anchor, Spacing = -3, MaxWidth = 215 });
        var words = m.AmPm.Length > 0 ? $"{m.AmPm}  {m.Date}" : m.Date;
        c.Text(words, x, y + 46, new(ArtFont.InterBoldItalic, 27, second) { Anchor = anchor, MaxWidth = 250 });
    }

    /// <param name="Shine">The light that runs along it.</param>
    /// <param name="Tip">Of the last six percent; <paramref name="End"/> of the last two.</param>
    /// <param name="Far">The glow's opacity in its outer band; <paramref name="Near"/> in its inner one.</param>
    private sealed record LaneLook(Rgba Tip, Rgba End, Rgba Track, Rgba Glow, double Far, double Near, ArtPaint Fill, Rgba Shine);
}
