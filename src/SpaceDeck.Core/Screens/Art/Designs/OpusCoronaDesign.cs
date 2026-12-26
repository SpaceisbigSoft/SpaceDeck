namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A crown of rays around a dark disc: the last minutes of the processor's temperature on the left, the graphics card's on the
/// right, now at the top. A white half ring for each load. It moves: heat runs down the rays, faster with load, and the light breathes.
/// </summary>
internal sealed class OpusCoronaDesign : IArtDesign
{
    private const double X = 240;
    private const double Y = 246;
    private const int Rays = 62;
    private const int Band = 3; // rays drawn as one
    private const double RayStart = 158;
    private const double RingRadius = 146;

    // Degrees from the top, on either side.
    private const double Newest = 2.6;
    private const double Oldest = 161;

    private static readonly ArtStroke Ring = ArtStroke.Round(5);

    /// <summary>Where the rays on the right point, the newest first; the left has them mirrored.</summary>
    private static readonly ArtPoint[] Directions = [.. Enumerable.Range(0, Rays).Select(i => ArtPath.On(0, 0, 1, -90 + Newest + ((Oldest - Newest) * i / (Rays - 1))))];

    public string Id => "opus-corona";

    public string Name => "Opus Corona";

    public string Group => "Opus";

    public int Order => 4;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("rays", "Rays", "#6A48FF"),
        new("tips", "Ray tips", "#FF6FAE"),
        new("numbers", "Numbers", "#FFFFFF"),
        new("background", "Background", "#06040D"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var breath = m.Motion.Wave(6);
        var halo = p.Follow("#6A2BE0", "rays");
        c.Circle(X, Y, 300, ArtPaint.Radial(X, Y, 300,
            new(0.48, halo.Alpha(0.62 + (0.16 * breath))), new(0.7, p.Follow("#4A1FB0", "rays").Alpha(0.28 + (0.1 * breath))), new(1, p.Follow("#1A0B4A", "rays").Alpha(0))));

        // One reading alone has both sides.
        var (left, right) = (m.Cpu, m.Gpu);
        var only = left is null || right is null ? left ?? right ?? m.Main : null;
        var (leftLoad, rightLoad) = only is null ? (m.CpuLoad, m.GpuLoad) : only == m.Cpu ? (m.CpuLoad, m.CpuLoad) : only == m.Gpu ? (m.GpuLoad, m.GpuLoad) : (null, null);

        PumpDisplayValue[] sides = [only ?? left!, only ?? right!];
        var pasts = new IReadOnlyList<ArtPast>[2];
        for (var i = 0; i < 2; i++)
        {
            // The light around the rays.
            pasts[i] = PastOf(m, sides[i]);
            var isCritical = sides[i].State == PumpDisplayState.Critical;
            var strength = (isCritical ? 0.6 : sides[i].HasValue ? 0.34 + (0.06 * breath) : 0.1) + (0.3 * m.Motion.Pulse(sides[i].State));
            c.Glow(RaysOf(pasts[i], sides[i], (2 * i) - 1, 0, Rays), RayPaint(p, sides[i], 0), 4.4, isCritical ? 24 : 16, strength);
        }

        c.Circle(X, Y, 152, ArtPaint.Radial(X, Y, 152, new(0, p.Follow("#17102F", "background")), new(1, p.Follow("#07050F", "background"))));
        for (var i = 0; i < 2; i++)
        {
            // What is longer ago is fainter, in steps of a few rays; a wave of light runs from now into the past.
            var paint = RayPaint(p, sides[i], m.Motion.Pulse(sides[i].State));
            var shine = sides[i].IsTrouble ? ArtPalette.ForState(sides[i].State, default, p["background"]).Lighter(0.25) : p.Follow("#FFE9D6", "tips");
            var flow = (sides[i].Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow) * 0.6;
            var crest = -0.2 + (1.4 * (flow - Math.Floor(flow)));
            for (var ray = 0; ray < Rays; ray += Band)
            {
                var band = RaysOf(pasts[i], sides[i], (2 * i) - 1, ray, Math.Min(Band, Rays - ray));
                var faded = (sides[i].HasValue ? 1 : 0.6) * (1 - (0.5 * Math.Pow(ray / (Rays - 1d), 1.3)));
                c.Stroke(band, paint.Fainter(faded), ArtStroke.Round(4.4));
                var away = ((ray / (Rays - 1d)) - crest) / 0.08;
                var light = 0.6 * Math.Exp(-away * away);
                if (light > 0.01 && sides[i].HasValue)
                {
                    c.Stroke(band, shine.Alpha(light), ArtStroke.Round(4.4));
                }
            }
        }

        LoadRing(c, p, leftLoad, -1);
        LoadRing(c, p, rightLoad, 1);

        var owner = AlertWords.Owner(m);
        var words = m.Notice.Length > 0 ? m.Notice : m.Alert?.Text;
        if (only is not null)
        {
            var lift = leftLoad is null ? 18 : 0;
            Reading(c, p, only, leftLoad, X, 146 + lift, 262 + lift, 130, 230);
        }
        else
        {
            var isWide = left!.Number.Length > 2 || right!.Number.Length > 2;
            var (size, baseline) = isWide ? (62, 261) : (88, 270);
            Reading(c, p, left, m.CpuLoad, 168, 180, baseline, size, 118);
            Reading(c, p, right!, m.GpuLoad, 305, 180, baseline, size, 118);
        }

        var ink = p["numbers"];
        if (words is null)
        {
            c.Text(m.FullTime, X, 359, new(ArtFont.InterSemiBold, 26, ink) { Anchor = ArtAnchor.Middle, MaxWidth = 150 });
            return;
        }

        var (first, second) = AlertWords.TwoLines(words);
        var isNotice = m.Notice.Length > 0;
        var colour = m.Alert is { } alert && !isNotice ? ArtPalette.ForState(alert.State, ink, p["background"]) : ink;
        var style = new ArtText(ArtFont.InterSemiBold, isNotice ? 24 : 21, colour) { Anchor = ArtAnchor.Middle };
        var top = isNotice ? 324 : 344;
        c.Text(first, X, top, style with { MaxWidth = isNotice ? 210 : 186 });
        c.Text(second, X, top + (isNotice ? 31 : 25), style with { MaxWidth = isNotice ? 172 : 138 });
        if (owner is not null && owner != left && owner != right && owner != only && m.Alert is { } other)
        {
            // Coolant or pump: its sign stands over the two readings.
            c.Mark(other.State, X - 15, 118, 30, colour);
        }
    }

    private static ArtPaint RayPaint(ArtPalette p, PumpDisplayValue value, double pulse)
    {
        if (value.IsTrouble)
        {
            var colour = ArtPalette.ForState(value.State, default, p["background"]).Lighter(0.1 * pulse);
            return ArtPaint.Radial(X, Y, 214, new(0.72, colour.Darker(0.2)), new(0.86, colour), new(1, colour.Lighter(0.12)));
        }

        return ArtPaint.Radial(X, Y, 214,
            new(0.72, p["rays"]), new(0.82, p.Follow("#C04BFF", "rays", "tips", 0.5)), new(0.91, p["tips"]), new(1, p.Follow("#FFD0A0", "tips")));
    }

    private static IReadOnlyList<ArtPast> PastOf(ArtModel m, PumpDisplayValue value) => !value.HasValue ? [] : value.Part switch
    {
        PumpDisplayPart.Cpu => m.Trace(m.CpuHistory, Rays),
        PumpDisplayPart.Gpu => m.Trace(m.GpuHistory, Rays),
        _ => [],
    };

    private static ArtPath RaysOf(IReadOnlyList<ArtPast> past, PumpDisplayValue value, int side, int first, int count)
    {
        var path = new ArtPath();
        for (var i = first; i < first + count; i++)
        {
            // Without a history yet only the ray for now has a length.
            var share = past.Count == Rays ? past[Rays - 1 - i].Share : i == 0 && value.HasValue ? value.Fraction : 0;
            var (far, end) = (Directions[i], RayStart + LengthOf(share * 100));
            path.MoveTo(X + (side * far.X * RayStart), Y + (far.Y * RayStart)).LineTo(X + (side * far.X * end), Y + (far.Y * end));
        }

        return path;
    }

    /// <summary>Most of the length goes to 40–85 °C, where a PC in use is.</summary>
    private static double LengthOf(double celsius) =>
        5 + (56 * Math.Clamp((celsius - 40) / 45, 0, 1)) + (4 * Math.Clamp((celsius - 85) / 15, 0, 1));

    /// <summary>A half ring that fills from the bottom up.</summary>
    private static void LoadRing(IArtCanvas c, ArtPalette p, ArtReading? load, int side)
    {
        if (load is null)
        {
            return;
        }

        var bottom = -90 + (side * Oldest);
        var length = side * (Oldest - Newest);
        c.Arc(X, Y, RingRadius, bottom, bottom - length, p.Follow("#40327A", "rays"), Ring);
        if (load.HasValue && load.Share is > 0 and var share)
        {
            c.Arc(X, Y, RingRadius, bottom, bottom - (length * Math.Min(1, share)), p["numbers"], Ring);
        }
    }

    private static void Reading(IArtCanvas c, ArtPalette p, PumpDisplayValue value, ArtReading? load, double x, double labelY, double numberY, double size, double width)
    {
        var ground = p["background"];
        var label = p.Readable(p.Follow("#C9BDF5", "rays"), ground);
        var colour = ArtPalette.ForState(value.State, p["numbers"], ground);

        var name = new ArtText(ArtFont.InterSemiBold, 24, label) { Spacing = 0.5 };
        var nameWidth = ArtFonts.Measure(value.Name, name);
        var mark = value.IsTrouble ? 34 : 0;
        c.Text(value.Name, x - ((nameWidth + mark) / 2) + mark, labelY, name);
        c.Mark(value.State, x - ((nameWidth + mark) / 2), labelY - 22, 26, colour);

        var number = new ArtText(value.IsTrouble ? ArtFont.InterRegular : ArtFont.InterLight, size, colour)
        {
            Anchor = ArtAnchor.Middle, Spacing = -size / 30, MaxWidth = width,
        };
        var taken = c.Text(value.Number, x, numberY, number);
        var isDegrees = value.Unit.StartsWith('°');
        if (value.HasValue && isDegrees)
        {
            // The degree sign hangs outside, so that it never moves the number.
            var r = size > 100 ? 7 : 5;
            c.Stroke(ArtPath.Circle(x + (taken / 2) + r + 1, numberY - ArtFonts.CapHeight(number.Font, size) + r, r), label, r * 0.48);
        }

        var below = load is { HasValue: true } ? load.Text : value.HasValue && !isDegrees ? value.Unit : "";
        c.Text(below, x, size > 100 ? 312 : 311, new(ArtFont.InterMedium, 28, p.Follow("#EFEAFF", "numbers")) { Anchor = ArtAnchor.Middle, MaxWidth = width });
    }
}
