namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>A bold clock inside two bands that run round it and back: how far each has come is the graphics card's and the processor's load.</summary>
internal sealed class ReturnLoopDesign : IArtDesign
{
    private static readonly ArtPath OuterLine = ArtPath.Parse("M228 60H240A180 180 0 0 1 240 420H60");
    private static readonly ArtPath InnerLine = ArtPath.Parse("M228 136H240A104 104 0 0 1 240 344H60");
    private static readonly ArtPath OuterBand = ArtPath.Parse("M228 28H240A212 212 0 0 1 240 452H60A32 32 0 0 1 60 388H240A148 148 0 0 0 240 92H228Z");
    private static readonly ArtPath InnerBand = ArtPath.Parse("M228 104H240A136 136 0 0 1 240 376H60A32 32 0 0 1 60 312H240A72 72 0 0 0 240 168H228Z");
    private static readonly ArtPath Window = ArtPath.Parse("M228 0H480V480H0V304H228Z");

    /// <summary>Lines whose dashes are the paper's fine dots: far quicker to draw than thousands of circles.</summary>
    private static readonly ArtPath Stipple = StippleLines();

    public string Id => "astra-return-loop";

    public string Name => "Astra Return Loop";

    public string Group => "Astra";

    public int Order => 21;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("gpu", "GPU", "#FF5023"),
        new("cpu", "CPU", "#7A294B"),
        new("numbers", "Numbers", "#291E21"),
        new("background", "Background", "#FFF0D3"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var (cream, ink, sand) = (p["background"], p["numbers"], p.Follow("#DFCBAE", "background"));
        var vermilion = new BandLook(p["gpu"], p.Readable(p.Follow("#CA4423", "gpu"), cream), p["gpu"]);
        var plum = new BandLook(p["cpu"], p.Readable(p["cpu"], cream), p.Follow("#9E5E70", "cpu"));

        // The loads; without any, the main temperature. A single one takes the outer band.
        var bands = new List<Band>();
        if (m.GpuLoad is { } gpu)
        {
            bands.Add(new("GPU", gpu.Number, gpu.HasValue ? "%" : "", gpu.HasValue ? gpu.Share : null, vermilion, PumpDisplayPart.Gpu, m.Motion.GpuFlow));
        }

        if (m.CpuLoad is { } cpu)
        {
            bands.Add(new("CPU", cpu.Number, cpu.HasValue ? "%" : "", cpu.HasValue ? cpu.Share : null, plum, PumpDisplayPart.Cpu, m.Motion.CpuFlow));
        }

        if (bands.Count == 0)
        {
            var main = m.Main;
            bands.Add(new(main.Name.ToUpperInvariant(), main.Number, main.HasValue ? main.Unit : "", main is { HasValue: true, HasScale: true } ? main.Fraction : null,
                main.Part == PumpDisplayPart.Cpu ? plum : vermilion, main.Part, m.Motion.CpuFlow));
        }

        var trouble = ShownTrouble.Of(m);
        for (var i = 0; i < bands.Count; i++)
        {
            DrawBand(c, m.Motion, p, bands[i], sand, i == 0 ? OuterLine : InnerLine, i == 0 ? OuterBand : InnerBand, 74 + (76 * i),
                trouble?.Part == bands[i].Part ? trouble.State : PumpDisplayState.Normal);
        }

        // "No readings since …" is written on the empty band.
        if (m.Notice.Length > 0)
        {
            var style = new ArtText(ArtFont.InterBold, 25, p.Readable(ink, sand)) { MaxWidth = 210 };
            var (upper, lower) = AstraWords.TwoLines(m.Notice, style);
            var bottom = bands.Count > 1 ? 344 : 420; // the middle of the band
            c.Text(upper, 58, bottom - 5, style);
            c.Text(lower, 58, bottom + 23, style);
        }

        var isWide = bands.Count == 1;
        if (m.Alert is { } alert && trouble is not null)
        {
            Trouble(c, m, ink, alert, trouble);
        }
        else
        {
            Clock(c, m, ink, isWide);
        }

        if (isWide)
        {
            c.Text(m.Date, 27, 344, new(ArtFont.InterExtraBold, 27, ink) { Spacing = -0.4, MaxWidth = 300 });
        }
    }

    private static void DrawBand(IArtCanvas c, ArtMotion motion, ArtPalette p, Band band, Rgba sand, ArtPath line, ArtPath whole, double y, PumpDisplayState state)
    {
        var (cream, ink) = (p["background"], p["numbers"]);
        c.Fill(whole, sand);
        using (c.Clip(whole))
        {
            c.Stroke(Stipple, ink.Alpha(0.13), new ArtStroke(0.95) { Dashes = [0.95, 3.05] });
        }

        var bottom = line.Bounds.Bottom;
        c.Line(40, bottom - 8, 40, bottom + 8, ink.Alpha(0.27), ArtStroke.Round(4));
        var taken = c.Runs(196, y, ArtAnchor.End, 104,
            new(band.Number, new(ArtFont.InterExtraBold, 38, ink) { Spacing = -1, EqualDigits = true }),
            new(band.Unit, new(ArtFont.InterExtraBold, 27, ink), Dy: -4));
        c.Text(band.Name, 26, y - 3.5, new(ArtFont.InterExtraBold, 29, band.Look.Label) { Spacing = -0.8, MaxWidth = 160 - taken });
        if (band.Share is not { } given)
        {
            return;
        }

        var share = Math.Clamp(given, 0, 1);
        var (at, _) = line.At(line.Length * share);
        if (share > 0)
        {
            using (c.Clip(Window))
            {
                c.Stroke(line.Part(0, share), band.Look.Fill, 64);
                Sheen(c, line, share, band.Flow, cream);
                c.Circle(at.X, at.Y, 32, band.Look.Fill);
            }
        }

        c.Circle(at.X, at.Y, 22, cream);
        if (state != PumpDisplayState.Normal)
        {
            c.Mark(state, at.X - 15, at.Y - (state == PumpDisplayState.Warning ? 17 : 15), 30, state == PumpDisplayState.Warning ? ink : Loud(state));
            return;
        }

        c.Circle(at.X, at.Y, 14, ink);
        c.Circle(at.X, at.Y, 5.75 + (2.75 * motion.Wave(2.8)), band.Look.Eye);
    }

    /// <summary>A broad, faint light that passes along the band from its start to its marker, faster with load.</summary>
    private static void Sheen(IArtCanvas c, ArtPath line, double share, double flow, Rgba light)
    {
        const double reach = 0.13;
        var at = (((flow * 0.45) % 1) * (share + (2 * reach))) - reach;
        var fade = Math.Clamp((share + reach - at) / (2 * reach), 0, 1); // gone when it reaches the marker
        const int steps = 12;
        for (var i = 0; flow > 0 && i < steps; i++)
        {
            var half = reach * (steps - i) / steps;
            c.Stroke(line.Part(at - half, Math.Min(share, at + half)), light.Alpha(0.028 * fade), 64);
        }
    }

    /// <summary>The time fills the same field whatever it is; a long one gets lower before it gets too narrow.</summary>
    private static void Clock(IArtCanvas c, ArtModel m, Rgba ink, bool isWide)
    {
        var hasHalf = m.AmPm.Length > 0;
        var room = isWide ? (hasHalf ? 272 : 330) : hasHalf ? 221 : 252;
        var style = new ArtText(ArtFont.InterBlack, 138, ink) { Spacing = -3 };
        var natural = ArtFonts.Measure(m.Time, style) + 3;
        var narrow = Math.Clamp(room / natural, 0.68, 1);
        var size = Math.Min(1, room / (natural * narrow));
        var capital = ArtFonts.CapHeight(ArtFont.InterBlack, 138) * size;
        using (c.Transform(new(narrow * size, 0, 0, size, 24, 240 + (capital / 2))))
        {
            c.Text(m.Time, 0, 0, style);
        }

        if (hasHalf)
        {
            c.Text(m.AmPm, isWide ? 24 + (natural * narrow * size) + 34 : 276, 249, new(ArtFont.InterExtraBold, 24, ink) { Anchor = ArtAnchor.Middle, Spacing = -0.6, MaxWidth = 46 });
        }
    }

    /// <summary>A plate in the clock's place names the reading, which the bands don't show; the time stays, small.</summary>
    private static void Trouble(IArtCanvas c, ArtModel m, Rgba ink, PumpDisplayAlert alert, PumpDisplayValue reading)
    {
        var isCritical = alert.State == PumpDisplayState.Critical;
        var pulse = m.Motion.Pulse(alert.State);
        var plate = alert.State == PumpDisplayState.NoReading ? ink : isCritical ? Loud(alert.State).Darker(0.13 * pulse) : Loud(alert.State).Lighter(0.09 * pulse);
        var words = isCritical ? Rgba.White : ArtPalette.InkOn(plate);
        if (isCritical)
        {
            c.Rect(20 - (3 * pulse), 172 - (3 * pulse), 254 + (6 * pulse), 96 + (6 * pulse), ink, 18 + (3 * pulse));
        }

        c.Rect(24, 176, 246, 88, plate, 14);
        c.Mark(alert.State, 34, 187, 38, words);
        var left = reading.IsTrouble ? 81 : 36; // room for the sign
        c.Runs(left, 222, ArtAnchor.Start, 261 - left,
            new(reading.Name.ToUpperInvariant(), new(ArtFont.InterExtraBold, 31, words) { Spacing = -0.8 }),
            new(ShownTrouble.Text(reading), new(ArtFont.InterBlack, 44, words) { Spacing = -1.5 }, Dx: 8));
        var small = new ArtText(ArtFont.InterBold, 20, words) { MaxWidth = 224 };
        c.Text(AlertWords.Fitting(alert.Text, small), 36, 251, small);
        c.Text(m.FullTime, 26, 299, new(ArtFont.InterBlack, 27, ink) { MaxWidth = 200 });
    }

    /// <summary>The full amber or red, for a filled patch: its words are dark or white on it.</summary>
    private static Rgba Loud(PumpDisplayState state) => state == PumpDisplayState.Critical ? ArtPalette.Critical(Rgba.White) : ArtPalette.Warning(Rgba.Black);

    private static ArtPath StippleLines()
    {
        var path = new ArtPath();
        for (var y = 28; y < 456; y += 4)
        {
            path.MoveTo(24.5, y + 1).LineTo(456, y + 1).MoveTo(26.5, y + 3).LineTo(456, y + 3);
        }

        return path;
    }

    /// <param name="Label">The colour of its name; <paramref name="Eye"/> the one in the middle of its marker.</param>
    private sealed record BandLook(Rgba Fill, Rgba Label, Rgba Eye);

    /// <param name="Share">How far it has come; null without a reading.</param>
    private sealed record Band(string Name, string Number, string Unit, double? Share, BandLook Look, PumpDisplayPart Part, double Flow);
}
