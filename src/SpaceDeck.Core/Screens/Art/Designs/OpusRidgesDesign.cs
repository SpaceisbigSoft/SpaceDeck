namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A glowing landscape of fine lines under a big, slim number. Its upper edge is the processor's temperature over the last
/// minutes, its lower edge the graphics card's. The land scrolls with the time, and its folds roll on, faster with the load.
/// </summary>
internal sealed class OpusRidgesDesign : IArtDesign
{
    private const int Lines = 44;
    private const int Step = 10;
    private const int Points = 50; // from x = -8 to past the right edge

    private static readonly Rgba CaptionColour = Rgba.White.Mix("#FF4F8B", 0.22);
    private static readonly Rgba Haze = ((Rgba)"#160822").Mix("#FF4F8B", 0.24);
    private static readonly Rgba Deep = ((Rgba)"#160822").Mix(Rgba.Black, 0.6);

    public string Id => "opus-ridges";

    public string Name => "Opus Ridges";

    public string Group => "Opus";

    public int Order => 10;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("ridge", "Ridge", "#FF4F8B"),
        new("dawn", "Left side", "#8A3DFF"),
        new("crest", "Right side", "#FFB35C"),
        new("numbers", "Numbers", "#FFFFFF"),
        new("background", "Background", "#160822"),
    ];

    public ArtPaint Background(ArtPalette palette) => ArtPaint.Radial(384, 307.2, 408,
        new(0, palette.Follow(Haze, "background", "ridge", 0.24)), new(0.5, palette["background"]), new(1, palette.Follow(Deep, "background")));

    public void Draw(IArtCanvas canvas, ArtModel model, ArtPalette palette)
    {
        var (c, m, p) = (canvas, model, palette);
        var ground = p["background"];
        var caption = p.Readable(p.Follow(CaptionColour, "numbers"), ground, 4.5);
        var main = m.Main;
        var gpu = m.Readings.Others.FirstOrDefault(o => o.Part == PumpDisplayPart.Gpu);
        var coolant = m.Readings.Others.FirstOrDefault(o => o.Part == PumpDisplayPart.Coolant);

        Landscape(c, m, p, main, gpu);

        var number = new ArtText(ArtFont.InterLight, 172, main.HasValue ? ArtPalette.ForState(main.State, p["numbers"], ground) : caption) { Spacing = -9, MaxWidth = 352 };
        var left = main.HasValue ? 20 : 30;
        var numberEnd = left + c.Text(WithDegree(main), left, main.Unit == "RPM" ? 140 : 152, number with { Size = !main.HasValue || main.Unit == "RPM" ? 128 : 172 });
        var small = new ArtText(ArtFont.InterSemiBold, 26, caption);
        var isBare = gpu is null && coolant is null;
        if (!isBare)
        {
            c.Text(m.FullTime, 452, 47, new ArtText(ArtFont.InterMedium, 26, caption) { MaxWidth = m.AmPm.Length > 0 ? 438 - numberEnd : 84 }.End);
        }

        var labelEnd = 30 + c.Text(main.Unit == "RPM" ? "Pump RPM" : main.Name, 30, 194, small);
        if (m.Alert is { } alert)
        {
            var colour = ArtPalette.ForState(alert.State, caption, ground);
            var words = small with { Fill = colour, MaxWidth = 452 - labelEnd - 58 };
            var x = main.IsTrouble && alert.State == main.State ? labelEnd + 44 : 452 - ArtFonts.Measure(alert.Text, words);
            c.Mark(alert.State, x - 32, 173, 25, colour);
            c.Text(alert.Text, x, 194, words);
        }

        if (m.Notice.Length > 0)
        {
            c.Text(m.Notice, 240, 304, new ArtText(ArtFont.InterMedium, 28, p.Readable(p["numbers"], ground)) { MaxWidth = 424 }.Middle);
        }

        // One line at the bottom: the coolant on the left, the graphics card on the right, or the date and the time.
        if (isBare)
        {
            var dateEnd = 28 + c.Text(m.Date, 28, 452, new ArtText(ArtFont.InterRegular, 38, p["numbers"]) { Spacing = -1, MaxWidth = m.AmPm.Length > 0 ? 220 : 260 });
            c.Text(m.FullTime, 452, 452, new ArtText(ArtFont.InterRegular, 52, p["numbers"]) { Spacing = -2, MaxWidth = m.AmPm.Length > 0 ? 432 - dateEnd : 150 }.End);
            return;
        }

        if (coolant is not null)
        {
            var colour = coolant.HasValue ? ArtPalette.ForState(coolant.State, p["numbers"], ground) : caption;
            c.Mark(coolant.State, 28, 431, 24, colour);
            c.Text(coolant.Name, coolant.IsTrouble ? 57 : 28, 452, small with { MaxWidth = coolant.IsTrouble ? 74 : 104 });
            c.Text(WithDegree(coolant), 136, 452, new(ArtFont.InterRegular, 52, colour) { Spacing = -2, MaxWidth = 106 });
        }

        if (gpu is not null)
        {
            var colour = gpu.HasValue ? ArtPalette.ForState(gpu.State, p["numbers"], ground) : caption;
            var width = c.Text(WithDegree(gpu), 452, 452, new ArtText(ArtFont.InterRegular, 52, colour) { Spacing = -2, MaxWidth = 116 }.End);
            var x = 452 - (gpu.HasValue ? Math.Max(width, 76) : width) - 11; // the name stays put with a reading, and beside the dash without one
            x -= c.Text(gpu.Name, x, 452, small.End);
            c.Mark(gpu.State, x - 32, 431, 25, colour);
        }
    }

    private static string WithDegree(PumpDisplayValue value) =>
        value.HasValue && value.Unit.StartsWith('°') ? value.Number + "°" : value.Number;

    private static void Landscape(IArtCanvas c, ArtModel m, ArtPalette p, PumpDisplayValue main, PumpDisplayValue? gpu)
    {
        var ground = p["background"];
        var top = Heights(m, main, main.Part switch { PumpDisplayPart.Cpu => m.CpuHistory, PumpDisplayPart.Gpu => m.GpuHistory, _ => [] }, 0.62, 3.6);
        var bottom = Heights(m, gpu, m.GpuHistory, 1, 3);
        var gradient = new Rgba[] { p["dawn"], p["ridge"], p["crest"] };

        var flow = main.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow;
        var roll = (0.25 * m.Motion.Seconds) + (2.4 * flow);

        // An edge past its limit burns in amber or red; the lines beside it take less and less of that.
        ArtPaint Paint(double u, double opacity)
        {
            var colours = gradient;
            foreach (var (state, away) in new[] { (main.State, u), (gpu?.State ?? PumpDisplayState.Normal, 1 - u) })
            {
                if (state is PumpDisplayState.Warning or PumpDisplayState.Critical)
                {
                    var share = state == PumpDisplayState.Critical ? 1.25 - away - (0.45 * m.Motion.Pulse(state)) : 0.95 - ((1.7 + (0.9 * m.Motion.Pulse(state))) * away);
                    colours = [.. colours.Select(k => k.Mix(ArtPalette.ForState(state, k, ground), share))];
                }
            }

            return ArtPaint.Linear(0, 0, 480, 0, new(0, colours[0].Alpha(opacity)), new(0.5, colours[1].Alpha(opacity)), new(1, colours[2].Alpha(opacity)));
        }

        // The folds are two waves over the width, each with its own shift per line; the sums of angles save most of the sines.
        var along = Enumerable.Range(0, Points).Select(i => ((i * Step) - 8d) / 480)
            .Select(q => (One: Math.SinCos((q * 8.5) - roll), Two: Math.SinCos((q * 19) - (1.4 * roll)))).ToArray();

        ArtPoint[] Line(double u)
        {
            var points = new ArtPoint[Points];
            var (side, middle) = Math.SinCos(Math.PI * u);
            var (one, two) = (Math.SinCos(u * 5.5), Math.SinCos(u * 11));
            for (var i = 0; i < Points; i++)
            {
                var x = (i * Step) - 8d;
                // The folds between the two edges; the shares keep their order, so the lines never cross.
                var at = 0.5 - (0.5 * middle) + (side * ((0.12 * ((along[i].One.Sin * one.Cos) + (along[i].One.Cos * one.Sin)))
                    + (0.05 * ((along[i].Two.Sin * two.Cos) + (along[i].Two.Cos * two.Sin)))));
                var b = 404 - (50 * bottom[i]);
                var a = Math.Min(374 - (162 * top[i]), b - 14); // a cold processor beside a hot graphics card
                points[i] = new(x, a + ((b - a) * at));
            }

            return points;
        }

        using (c.Opacity(main.HasValue ? 1 : 0.4))
        {
            var (first, last) = (Line(0), Line(1));
            c.Fill(ArtPath.Polyline([.. first, .. last.Reverse()], isClosed: true), Paint(0.5, 0.2));
            c.Glow(ArtPath.Polyline(first), Paint(0, 1), 2.8, 24, (main.State == PumpDisplayState.Critical ? 0.5 : 0.25) + (0.08 * m.Motion.Wave(6)) + (0.3 * m.Motion.Pulse(main.State)));
            c.Glow(ArtPath.Polyline(last), Paint(1, 1), 2.8, 24, gpu is null ? 0.15 : (gpu.State == PumpDisplayState.Critical ? 0.5 : 0.15) + (0.3 * m.Motion.Pulse(gpu.State)));
            for (var k = 0; k < Lines; k++)
            {
                var u = k / (Lines - 1d);
                var isEdge = k is 0 or Lines - 1;
                var path = ArtPath.Polyline(isEdge ? (k == 0 ? first : last) : Line(u));
                c.Stroke(path, Paint(u, 0.5 + (0.5 * Math.Pow(Math.Cos(Math.PI * u), 2))), new ArtStroke(isEdge ? 2.8 : 1.05, ArtCap.Butt, ArtJoin.Round));
            }
        }
    }

    /// <summary>How high the edge is at each point, 0-1: 30 to 95 °C on a soft scale, the ups and downs drawn larger.</summary>
    private static double[] Heights(ArtModel m, PumpDisplayValue? now, IReadOnlyList<ArtPast> history, double softness, double relief)
    {
        var heights = new double[Points];
        if (now is not { HasValue: true })
        {
            return heights;
        }

        var past = m.Trace(history, 18).Select(h => h.Share * 100).ToArray();
        if (past.Length == 0)
        {
            past = [now.Fraction * 100];
        }

        var middle = past.Average();
        for (var i = 0; i < Points; i++)
        {
            var at = ((i * Step) - 8d) / 480 * (past.Length - 1);
            double weights = 0, sum = 0;
            for (var k = (int)at - 4; k <= (int)at + 5; k++) // the ones farther away count for nothing
            {
                var w = Math.Exp(-(k - at) * (k - at) / (2 * softness * softness));
                weights += w;
                sum += w * past[Math.Clamp(k, 0, past.Length - 1)];
            }

            var share = ((middle - 30) + (((sum / weights) - middle) * relief)) / 65;
            heights[i] = 0.5 + (0.5 * Math.Tanh((share - 0.5) * 1.7));
        }

        return heights;
    }
}
