namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A sweep of slanted bars that climbs with the graphics card's load, its temperature huge below, and the processor small beside
/// it. Without a graphics card the processor has the sweep.
/// </summary>
internal sealed class OpusSlipstreamDesign : IArtDesign
{
    private const int Bars = 44;

    private static readonly ArtPath[] Sweep = [.. Enumerable.Range(0, Bars).Select(i =>
    {
        var t = i / (Bars - 1d);
        var (x, y, height) = (30 + (t * 400), BaseOf(t), 18 + (76 * Math.Pow(t, 1.25)));
        var slant = height * 0.2;
        return ArtPath.Polygon(new(x, y), new(x + 6.2, y), new(x + 6.2 + slant, y - height), new(x + slant, y - height));
    })];

    private static readonly ArtPath Rail = ArtPath.Polyline(Enumerable.Range(0, 41).Select(i => new ArtPoint(30 + (i / 40d * 406), BaseOf(i / 40d) + 11)));

    public string Id => "opus-slipstream";

    public string Name => "Opus Slipstream";

    public string Group => "Opus";

    public int Order => 6;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("sweep", "Sweep", "#12D6C8"),
        new("tip", "Sweep tip", "#E6FFF2"),
        new("numbers", "Numbers", "#FFFFFF"),
        new("background", "Background", "#04181D"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Linear(0, 0, 480, 480,
        new(0, p["background"]), new(0.6, p.Follow("#03090C", "background")), new(1, p.Follow("#04252A", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var label = p.Readable(p.Follow("#7FE9DF", "sweep"), ground);
        var numbers = p["numbers"];
        var lead = m.Gpu ?? m.Cpu ?? m.Main;
        var second = lead == m.Gpu ? m.Cpu : null;
        var load = lead == m.Gpu ? m.GpuLoad : lead == m.Cpu ? m.CpuLoad : null;

        // Without a load the sweep shows the temperature below it.
        Bar(c, p, !lead.HasValue ? 0 : Math.Clamp(load is null ? lead.Fraction : load.Share ?? 0, 0, 1));
        var title = new ArtText(ArtFont.FiraSemiBoldItalic, 27, label);
        if (load is not null)
        {
            c.Text($"{lead.Name} LOAD", 32, 56, title with { MaxWidth = 200 });
            c.Runs(31, 120, ArtAnchor.Start, 200,
                new(load.Number, new(ArtFont.FiraSemiBoldItalic, 66, numbers)),
                new(load.HasValue ? "%" : "", new(ArtFont.FiraSemiBoldItalic, 38, label), Dx: 2));
        }
        else
        {
            c.Text(m.FullTime, 31, 74, new(ArtFont.FiraSemiBoldItalic, 46, numbers) { MaxWidth = 220 });
        }

        Lead(c, p, lead, second is not null, title);
        if (second is not null)
        {
            Second(c, p, second, m.CpuLoad, title);
        }

        if (m.Notice.Length > 0)
        {
            c.Text(m.Notice, 32, 290, new(ArtFont.FiraSemiBoldItalic, 24, numbers) { MaxWidth = 214 });
        }
        else if (m.Alert is { } alert)
        {
            var colour = ArtPalette.ForState(alert.State, numbers, ground);
            var isShown = AlertWords.Owner(m) is var owner && (owner == lead || owner == second);
            // Coolant or pump aren't on this screen: their sign stands with the words.
            var mark = isShown ? 0 : 30;
            c.Mark(isShown ? PumpDisplayState.Normal : alert.State, 32, 270, 24, colour);
            c.Text(alert.Text, 32 + mark, 290, new(ArtFont.FiraSemiBoldItalic, 24, colour) { MaxWidth = 208 - mark });
        }
    }

    private static double BaseOf(double t) => 246 - (128 * Math.Pow(t, 1.7));

    private static void Bar(IArtCanvas c, ArtPalette p, double share)
    {
        // The last bar lights only at a full load, the first as soon as there is any.
        var count = share <= 0 ? 0 : share >= 0.995 ? Bars : Math.Clamp((int)Math.Round(share * Bars), 1, Bars - 1);
        var (lit, dim) = (new ArtPath(), new ArtPath());
        for (var i = 0; i < Bars; i++)
        {
            (i < count ? lit : dim).Append(Sweep[i]);
        }

        var paint = ArtPaint.Linear(30, 0, 450, 0, new(0, p.Follow("#0F98A0", "sweep")), new(0.5, p["sweep"]), new(1, p["tip"]));
        c.Glow(lit, paint, 0, 20, 0.42);
        c.Fill(dim, p.Follow("#1D4A52", "sweep"));
        c.Fill(lit, paint);
        c.Stroke(Rail, p["sweep"].Alpha(0.45), 2);
    }

    private static void Lead(IArtCanvas c, ArtPalette p, PumpDisplayValue value, bool hasSecond, ArtText title)
    {
        var colour = ArtPalette.ForState(value.State, p["numbers"], p["background"]);
        var size = value.Number.Length < 3 ? (hasSecond ? 216 : 250) : hasSecond ? 146 : 200;
        var y = size switch { 216 or 200 => 436, 146 => 420, _ => 446 };
        var number = new ArtText(ArtFont.FiraExtraBoldItalic, size, colour) { Anchor = ArtAnchor.End, Spacing = -size * 0.035, MaxWidth = hasSecond ? 226 : 414 };
        if (value.State == PumpDisplayState.Critical)
        {
            c.Circle(350, 370, 230, ArtPaint.Radial(350, 370, 230, new(0, colour.Alpha(0.38)), new(1, colour.Alpha(0))));
            c.GlowText(value.Number, 446, y, number, colour, 16, 0.35);
        }

        c.Text(value.Number, 446, y, number);
        var x = hasSecond ? 262 : 32;
        var labelY = hasSecond ? 266 : 436;
        c.Runs(x, labelY, ArtAnchor.Start, 150, new(value.Name, title), new(value.Unit, title, Dx: 7));
        c.Mark(value.State, hasSecond ? 418 : 32, hasSecond ? 240 : 380, 32, colour);
    }

    private static void Second(IArtCanvas c, ArtPalette p, PumpDisplayValue value, ArtReading? load, ArtText title)
    {
        var colour = ArtPalette.ForState(value.State, p["numbers"], p["background"]);
        var down = load is null ? 28 : 0;
        c.Runs(32, 326 + down, ArtAnchor.Start, 140, new(value.Name, title), new(value.Unit, title, Dx: 7));
        c.Mark(value.State, 156, 302 + down, 28, colour);
        var size = value.Number.Length < 3 ? 94 : 78;
        c.Text(value.Number, 30, 406 + down, new(ArtFont.FiraSemiBoldItalic, size, colour) { Spacing = -3, MaxWidth = 170 });
        if (load is null)
        {
            return;
        }

        const double full = 114;
        c.Fill(Slanted(full), p.Follow("#2A626B", "sweep"));
        if (load.HasValue && load.Share is > 0 and var share)
        {
            c.Fill(Slanted(Math.Max(3, full * Math.Min(1, share))), p["sweep"]);
        }

        c.Text(load.Text, 160, 442, new(ArtFont.FiraSemiBoldItalic, 28, p["numbers"]) { MaxWidth = 62 });
    }

    private static ArtPath Slanted(double width) => ArtPath.Polygon(new(35, 422), new(35 + width, 422), new(31.4 + width, 440), new(31.4, 440));
}
