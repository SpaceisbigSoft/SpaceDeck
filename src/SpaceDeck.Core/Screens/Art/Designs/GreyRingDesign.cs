using static SpaceDeck.Core.Screens.Art.Designs.OwnRings;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A wide arch with a ruler for the main reading and a straight ruler for each other one: light marks for the peaks, colour only
/// for limits and trouble. A light runs along each bar, faster with the load, and the ruler's lines stretch as it passes; the
/// lines of the pump ripple as fast as it turns; the arch's tip breathes.
/// </summary>
internal sealed class GreyRingDesign : IArtDesign
{
    private const double Left = 16;
    private const double Right = 464;

    private const double CentreX = 240;
    private const double CentreY = 227;
    private const double Radius = 196;
    private const double Thickness = 30;

    private const double BarLeft = 54;
    private const double BarWidth = 332;

    private static readonly ArtPath Track = Arc(0, 1);

    public string Id => "grey-ring";

    public string Name => "Gray ring";

    public string Group => "SpaceDeck";

    public int Order => 2;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "Ring", "#C9D1DC"),
        new("bars", "Bars", "#C9D1DC"),
        new("numbers", "Numbers", "#F5F7FA"),
        new("track", "Empty bars", "#39434E"),
        new("background", "Background", "#0C0F12"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var others = m.Readings.Others;
        c.Mark(m.Main.State, Left, 16, 52, ArtPalette.ForState(m.Main.State, p["cpu"], p["background"]));
        using (c.Translate(0, others.Count == 0 ? 116 : 0)) // alone it stands in the middle
        {
            DrawArch(c, m, p);
            DrawLineUnderIt(c, m, p);
        }

        for (var i = 0; i < others.Count; i++)
        {
            DrawRow(c, m, p, others[i], 272 + (76 * i) + (38 * (3 - others.Count))); // fewer rows stand in the middle
        }
    }

    private static double Angle(double share) => 190 + (160 * share);

    private static ArtPath Arc(double from, double to) => ArtPath.Arc(CentreX, CentreY, Radius, Angle(from), Angle(to));

    private static ArtPath Across(double share, double inner, double outer)
    {
        var (a, b) = (ArtPath.On(CentreX, CentreY, inner, Angle(share)), ArtPath.On(CentreX, CentreY, outer, Angle(share)));
        return ArtPath.Line(a.X, a.Y, b.X, b.Y);
    }

    private static void DrawArch(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var (main, ground) = (m.Main, p["background"]);
        var isFilled = main.HasValue && main.Fraction > 0.001;
        var fill = FillOf(main, p["cpu"], ground, m.Motion);
        var filled = Arc(0, main.Fraction);
        var (breath, pulse) = (m.Motion.Wave(5), m.Motion.Pulse(main.State));
        if (isFilled && main.Fraction > 0.06)
        {
            // Under the track and a little shorter, as its ends are round: it never looks like more than the reading.
            c.Glow(Arc(0.028, main.Fraction - 0.028), fill, Thickness, 14, Math.Min(0.7, (0.25 * breath) + (0.35 * pulse)));
        }

        c.Stroke(Track, p["track"], Thickness);
        if (isFilled)
        {
            c.Stroke(filled, fill, Thickness);

            var run = FlowOf(m.Motion, main) % 1;
            var tip = ArtPath.On(CentreX, CentreY, Radius, Angle(main.Fraction));
            c.Stroke(filled, Light(ArtPath.On(CentreX, CentreY, Radius, Angle(main.Fraction * run)), 80, 0.8 * Math.Sin(Math.PI * run)), Thickness);
            c.Stroke(filled, Light(tip, 46, 0.7 * breath), Thickness);
        }

        var (tenths, between) = (new ArtPath(), new ArtPath());
        for (var i = 1; i < 20; i++)
        {
            var isTenth = i % 2 == 0;
            var inner = (i == 10 ? 190 : isTenth ? 194 : 202) - (9 * Stretch(m.Motion, main, i / 20.0));
            (isTenth ? tenths : between).Append(Across(i / 20.0, inner, 212));
        }

        c.Stroke(tenths, ground, 4);
        c.Stroke(between, ground, 3);
        foreach (var (limit, colour) in Limits(main, ground))
        {
            var mark = Across(limit, 173, 214);
            c.Stroke(mark, ground, 12);
            c.Stroke(mark, colour, 7);
        }

        if (main.Peak is { } peak)
        {
            var mark = Across(peak, 169, 192);
            c.Stroke(mark, ground, 12);
            c.Stroke(mark, p["numbers"], 5);
        }

        Write(c, $"{main.Name} {main.Unit}", CentreX, 94, 34, ArtFont.InterSemiBold, Muted(p), ArtAnchor.Middle, 150);
        Write(c, main.Number, CentreX, 202, 132, ArtFont.InterBold, p["numbers"], ArtAnchor.Middle, 240);
    }

    /// <summary>How far a line of the ruler stretches, 0–1: as the light passes it, for a pump in ripples; 0 where the bar isn't filled.</summary>
    private static double Stretch(ArtMotion motion, PumpDisplayValue value, double share)
    {
        if (!value.HasValue || share > value.Fraction)
        {
            return 0;
        }

        var flow = FlowOf(motion, value);
        if (value.Part == PumpDisplayPart.Pump)
        {
            return Arrived(motion) * (1 + Math.Sin(2 * Math.PI * ((share * 2.5) - (flow * 2)))) / 2;
        }

        var run = flow % 1;
        var away = (share - (value.Fraction * run)) / 0.09;
        return Math.Sin(Math.PI * run) * Math.Exp(-away * away);
    }

    /// <summary>The ends of the scale, and between them the passed limit, why there is no reading, or the peak.</summary>
    private static void DrawLineUnderIt(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        const double baseline = 230;
        const double size = 26;
        var (main, ground) = (m.Main, p["background"]);
        var minimum = Write(c, main.MinimumText, Left, baseline, size, ArtFont.InterRegular, Scale(p));
        var maximum = Write(c, main.MaximumText, Right, baseline, size, ArtFont.InterRegular, Scale(p), ArtAnchor.End);
        var room = 2 * (CentreX - Left - Math.Max(minimum, maximum) - 12); // clear of the scale's ends
        if (m.Alert is { } alert)
        {
            Write(c, alert.Text, CentreX, baseline, size, ArtFont.InterSemiBold, ArtPalette.ForState(alert.State, p["numbers"], ground), ArtAnchor.Middle, room);
        }
        else if (m.Notice.Length > 0)
        {
            // Too long for one line: the first half goes up under the dash.
            var since = m.Notice.IndexOf(" since ", StringComparison.Ordinal);
            var last = m.Notice;
            if (since > 0 && ArtFonts.Measure(last, new(ArtFont.InterRegular, size, ground) { EqualDigits = true }) > room)
            {
                Write(c, last[..since], CentreX, 200, size, ArtFont.InterRegular, p["numbers"], ArtAnchor.Middle, room);
                last = last[(since + 1)..];
            }

            Write(c, last, CentreX, baseline, size, ArtFont.InterRegular, p["numbers"], ArtAnchor.Middle, room);
        }
        else if (main.PeakText.Length > 0)
        {
            c.Runs(CentreX, baseline, ArtAnchor.Middle, room,
                new("Peak ", new(ArtFont.InterRegular, size, Muted(p))),
                new(main.PeakText, new(ArtFont.InterSemiBold, size, p["numbers"]) { EqualDigits = true }));
        }
    }

    /// <param name="baseline">Of the name and value; the ruler's middle is 25 below.</param>
    private static void DrawRow(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue row, double baseline)
    {
        var ground = p["background"];
        var middle = baseline + 25;
        var name = Write(c, row.Name, Left, baseline, 28, ArtFont.InterRegular, Muted(p));
        c.Mark(row.State, Left + name + 10, baseline - 22, 24, ArtPalette.ForState(row.State, p["bars"], ground));
        Write(c, row.Number, BarLeft + BarWidth, baseline, 36, ArtFont.InterBold, p["numbers"], ArtAnchor.End, 180);
        Write(c, row.Unit, 397, baseline, 26, ArtFont.InterRegular, Muted(p), room: 67);
        if (!row.HasScale)
        {
            return;
        }

        Write(c, row.MinimumText, Left, middle + 8.5, 24, ArtFont.InterRegular, Scale(p), room: 30);
        Write(c, row.MaximumText, Right, middle + 8.5, 24, ArtFont.InterRegular, Scale(p), ArtAnchor.End, 68);
        c.Rect(BarLeft, middle - 7, BarWidth, 14, p["track"]);
        DrawFill(c, m.Motion, row, FillOf(row, p["bars"], ground, m.Motion), middle);
        var lines = new ArtPath();
        for (var i = 1; i < 10; i++)
        {
            var top = (i == 5 ? 0 : 2) - (5 * Stretch(m.Motion, row, i / 10.0));
            lines.Append(ArtPath.Rect(BarLeft + (BarWidth * i / 10) - 1.5, middle + top, 3, 7 - top));
        }

        c.Fill(lines, ground);

        // Peaks come in from above, limits from below, so two close together stay apart.
        if (row.Peak is { } peak)
        {
            c.Rect(BarLeft + (BarWidth * peak) - 6, middle - 14, 12, 13, ground);
            c.Rect(BarLeft + (BarWidth * peak) - 2.5, middle - 14, 5, 13, p["numbers"]);
        }

        foreach (var (limit, _) in Limits(row, ground))
        {
            c.Rect(BarLeft + (BarWidth * limit) - 6, middle + 1, 12, 14, ground);
        }

        foreach (var (limit, colour) in Limits(row, ground))
        {
            c.Rect(BarLeft + (BarWidth * limit) - 3.5, middle + 1, 7, 14, colour);
        }
    }

    private static void DrawFill(IArtCanvas c, ArtMotion motion, PumpDisplayValue row, Rgba fill, double middle)
    {
        var length = BarWidth * row.Fraction;
        if (!row.HasValue || length < 0.5)
        {
            return;
        }

        var bar = ArtPath.Rect(BarLeft, middle - 7, length, 14);
        c.Glow(bar, fill, 0, 10, 0.4 * motion.Pulse(row.State));
        c.Fill(bar, fill);
        var run = FlowOf(motion, row) % 1;
        c.Fill(bar, Light(new(BarLeft + (length * run), middle), 64, 0.8 * Math.Sin(Math.PI * run)));
    }

    private static Rgba Muted(ArtPalette p) => p.Readable(p.Follow("#BDC8D5", "numbers"), p["background"], 4.5);

    private static Rgba Scale(ArtPalette p) => p.Readable(p.Follow("#D8E0E9", "numbers"), p["background"], 4.5);

    private static IEnumerable<(double At, Rgba Colour)> Limits(PumpDisplayValue value, Rgba ground)
    {
        if (value.Warning is { } warning)
        {
            yield return (warning, ArtPalette.Warning(ground));
        }

        if (value.Critical is { } critical)
        {
            yield return (critical, ArtPalette.Critical(ground));
        }
    }
}
