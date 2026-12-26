namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A twisting ribbon of fine lines between two big, light numbers. Its sweep is fixed; its edges follow the last minutes of the
/// two temperatures (each against its own average) and it opens with the load.
/// It sways like silk in a slow wind, and a shine runs along it, faster with the load.
/// </summary>
internal sealed class SilkDesign : IArtDesign
{
    private const int Strands = 34;
    private const int Points = 56;

    public string Id => "opus-silk";

    public string Name => "Opus Silk";

    public string Group => "Opus";

    public int Order => 1;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("start", "Ribbon start", "#1FD1FF"),
        new("middle", "Ribbon middle", "#C65CFF"),
        new("end", "Ribbon end", "#FF7EB6"),
        new("numbers", "Numbers", "#FFFFFF"),
        new("background", "Background", "#0B0A26"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(298, 240, 360,
        new(0, p.Follow("#1C1450", "background")), new(0.5, p["background"]), new(1, p.Follow("#04040D", "background")));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var first = DuoReadings.First(m);
        var second = DuoReadings.Second(m);
        var isStill = m.Notice.Length > 0;
        using (c.Opacity(isStill ? 0.4 : 1))
        {
            Ribbon(c, m, first, second, p, isStill);
        }

        var ground = p["background"];
        var numbers = p.Readable(p["numbers"], ground, 4.5);

        // The first reading, top left.
        var own = ArtPalette.ForState(first.Value.State, numbers, ground);
        var tint = ArtPalette.ForState(first.Value.State, p.Readable(p.Follow("#C3C8FF", "start", "middle", 0.5), ground), ground);
        var big = new ArtText(ArtFont.InterRegular, 136, own) { Spacing = -10, EqualDigits = true, MaxWidth = 330 };
        own = m.Motion.Beat(first.Value.State, own, ground);
        big = big with { Fill = own };
        var width = c.Text(first.Value.Number, first.Value.HasValue ? 20 : 28, 127, big);
        if (first.IsTemperature && first.Value.HasValue)
        {
            Degree(c, 20 + width + 21, 43, tint);
        }

        var label = new ArtText(ArtFont.InterBold, 26, numbers) { Spacing = 1 };
        var share = new ArtText(ArtFont.InterMedium, 28, p.Readable(p.Follow("#B9C0FF", "start", "middle", 0.5), ground)) { EqualDigits = true };
        var end = 28 + c.Text(first.Value.Name, 28, 167, label);
        if (first.Load is { HasValue: true } load)
        {
            end += 8 + c.Text(load.Text, end + 8, 167, share);
        }

        c.Mark(first.Value.State, end + 10, 144, 27, own);

        // The second, bottom right; the clock on a PC with a single reading.
        double left = 452;
        if (second is not null)
        {
            var other = ArtPalette.ForState(second.Value.State, numbers, ground);
            other = m.Motion.Beat(second.Value.State, other, ground);
            var isDegrees = second.IsTemperature && second.Value.HasValue;
            c.Text(second.Value.Number, isDegrees ? 414 : 442, 410, (big with { Fill = other }).End);
            if (isDegrees)
            {
                Degree(c, 438, 326, ArtPalette.ForState(second.Value.State, p.Readable(p.Follow("#FFC4E4", "end"), ground), ground));
            }

            if (second.Load is { HasValue: true } its)
            {
                left -= c.Text(its.Text, left, 451, (share with { Fill = p.Readable(p.Follow("#FFC4E4", "end"), ground) }).End) + 8;
            }

            left -= c.Text(second.Value.Name, left + 1, 451, label.End);
            if (second.Value.IsTrouble)
            {
                left -= 37;
                c.Mark(second.Value.State, left, 428, 27, other);
            }
        }
        else if (!isStill)
        {
            c.Text(m.Time, 452, 410, (big with { Size = 104, Spacing = -4, MaxWidth = 280 }).End);
            left -= c.Text(m.Date, 452, 451, (share with { Size = 26, MaxWidth = 200, Fill = p.Readable(p.Follow("#FFC4E4", "end"), ground) }).End);
        }

        // Words only when something is wrong.
        var words = isStill ? m.Notice : m.Alert?.Text ?? "";
        if (words.Length > 0)
        {
            var state = m.Alert?.State ?? PumpDisplayState.Normal;
            var colour = ArtPalette.ForState(state, numbers, ground);
            double x = 28;
            if (DuoReadings.IsAlertElsewhere(m))
            {
                c.Mark(state, x, 430, 24, colour);
                x += 32;
            }

            var style = new ArtText(ArtFont.InterSemiBold, 22, colour) { MaxWidth = left - 14 - x };
            c.Text(AlertWords.Fitting(words, style), x, 451, style);
        }
    }

    private static void Degree(IArtCanvas c, double x, double y, Rgba colour) => c.Stroke(ArtPath.Circle(x, y, 10.6), colour, 4.5);

    private static void Ribbon(IArtCanvas c, ArtModel m, DuoSide first, DuoSide? second, ArtPalette p, bool isStill)
    {
        var ground = p["background"];
        var shares = new[] { first.Load?.Share, second?.Load?.Share }.OfType<double>().ToArray();
        var load = isStill ? 0 : shares.Length > 0 ? shares.Average() : 0.6;
        var upper = Swing(m.Trace(first.History, 18));
        var lower = Swing(m.Trace(second?.History ?? [], 18));
        var paths = new ArtPath[Strands];
        var places = Now(load, upper, lower, m.Motion);
        for (var k = 0; k < Strands; k++)
        {
            paths[k] = Strand(k / (Strands - 1.0), places);
        }

        // One side of the ribbon leans to the first reading's colours, the other to the second's; a passed limit colours its newest end.
        var one = Ends(first.Value.State, p["middle"], p["end"], 0.68, ground,
            new(0, p.Follow("#2A5BFF", "start")), new(0.35, p.Follow("#5B6BFF", "start", "middle", 0.4)));
        var two = Ends(second?.Value.State ?? PumpDisplayState.Normal, p.Follow("#8F8BFF", "middle"), p.Follow("#FFD0E6", "end"), 0.75, ground,
            new(0, p["start"]), new(0.45, p.Follow("#38A5FF", "start")));

        foreach (var (k, strength) in new[] { (0, 0.3), (Strands - 1, 0.3), (16, 0.24) })
        {
            c.Glow(paths[k], k < Strands / 2 ? one : two, 2, 15, strength);
        }

        for (var k = 0; k < Strands; k++)
        {
            var edge = Math.Abs((2 * k / (Strands - 1.0)) - 1);
            var paint = k < Strands / 2 ? one : two;
            c.Stroke(paths[k], paint.Fainter(0.45 + (0.55 * Math.Pow(edge, 1.4))), new ArtStroke(1.25 + (0.55 * edge), ArtCap.Butt, ArtJoin.Round));
        }

        // The shine: a moving patch of light on some of the lines, beyond the edges between two passes.
        var phase = second is null ? first.Flow : (first.Flow + second.Flow) / 2;
        var at = 480 * (-0.35 + (1.7 * (phase - Math.Floor(phase))));
        if (phase > 0 && !isStill && at is > -160 and < 640)
        {
            var light = p.Follow("#FFFFFF", "numbers");
            var shine = ArtPaint.Linear(at - 150, 0, at + 150, 0, new(0, light.Alpha(0)), new(0.5, light.Alpha(0.6)), new(1, light.Alpha(0)));
            for (var k = 0; k < Strands; k += 4)
            {
                c.Stroke(paths[k], shine, new ArtStroke(2, ArtCap.Butt, ArtJoin.Round));
            }
        }
    }

    private static ArtPaint Ends(PumpDisplayState state, Rgba middle, Rgba end, double place, Rgba ground, params ArtStop[] start)
    {
        var alarm = ArtPalette.ForState(state, end, ground);
        return ArtPaint.Linear(0, 0, 480, 0,
            [.. start, new(place, state == PumpDisplayState.Critical ? alarm : middle), new(1, alarm)]);
    }

    /// <summary>The ribbon at one place along it: everything its lines share there.</summary>
    private readonly record struct Place(double X, double Middle, double Half, double Turn, double Upper, double Lower, double Ripple, double Wave, double Ceiling, double Floor);

    // The fixed part: middle line, half width when fully open, twist, and the room between the numbers.
    private static readonly Place[] Still =
    [
        .. Enumerable.Range(0, Points).Select(j =>
        {
            var t = j / (Points - 1.0);
            var x = -10 + (500 * t);
            var left = DuoReadings.On(205 - x, 0, 145);
            return new Place(
                x,
                Middle: 418 - (206 * (1 - Math.Pow(1 - t, 2.7))) - (6 * Math.Sin(Math.PI * t)),
                Half: 9 + (58 * Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 1.2)), 2)) + (26 * t),
                Turn: (t * 5.6) - 0.5, 0, 0, 0, 0,
                Ceiling: 132 + (52 * DuoReadings.On(230 - x, 0, 45)),
                Floor: 299 + (150 * left * left));
        }),
    ];

    private static Place[] Now(double load, double[] upper, double[] lower, ArtMotion motion)
    {
        // The wind: the twist sways, and small waves run through it; none in a still picture.
        var sway = 0.2 * motion.Sway(11);
        var ripple = 5 * motion.Seconds / (motion.Seconds + 2);
        var places = new Place[Points];
        for (var j = 0; j < Points; j++)
        {
            var t = j / (Points - 1.0);
            var follow = Math.Min(1, (t * 3) + 0.1);
            places[j] = Still[j] with
            {
                Half = Still[j].Half * (0.5 + (0.5 * load)),
                Turn = Still[j].Turn + (sway * (0.4 + t)),
                Upper = follow * At(upper, t),
                Lower = follow * At(lower, t),
                Ripple = ripple * Math.Min(1, t * 2),
                Wave = (t * 9) - (motion.Seconds * 1.1),
            };
        }

        return places;
    }

    private static ArtPath Strand(double u, Place[] places)
    {
        var points = new ArtPoint[Points];
        for (var j = 0; j < Points; j++)
        {
            ref readonly var at = ref places[j];
            var y = at.Middle + (at.Half * Math.Cos((u * Math.PI * 1.15) + at.Turn)) - (at.Upper * (1 - u)) - (at.Lower * u)
                + (at.Ripple * Math.Sin(at.Wave + (u * 1.4)));

            // Never into the numbers, not even at "100" and full load: the ribbon gathers softly at an edge.
            y += Gather(at.Ceiling - y);
            y -= Gather(y - at.Floor);
            points[j] = new(at.X, y);
        }

        return ArtPath.Polyline(points);
    }

    /// <summary>What to move a point that is this far beyond an edge; next to nothing well inside.</summary>
    private static double Gather(double beyond) => beyond < -30 ? 0 : 5 * Math.Log(1 + Math.Exp(beyond / 5));

    /// <summary>How far each part of a past lies above or below its average, in units of the drawing; still without a past.</summary>
    private static double[] Swing(IReadOnlyList<ArtPast> history)
    {
        double[] v = [.. history.Select(h => h.Share * 100)];
        if (v.Length < 2)
        {
            return [0, 0];
        }

        for (var round = 0; round < 8; round++)
        {
            v = [.. v.Select((now, i) => i == 0 || i == v.Length - 1 ? now : (v[i - 1] + (2 * now) + v[i + 1]) / 4)];
        }

        var average = v.Average();
        return [.. v.Select(now => Math.Clamp((now - average) * 3, -24, 24))];
    }

    /// <summary>The value at a place between the points, on a smooth line.</summary>
    private static double At(double[] v, double t)
    {
        var x = t * (v.Length - 1);
        var i = Math.Min((int)x, v.Length - 2);
        var f = x - i;
        double P(int k) => v[Math.Clamp(i + k, 0, v.Length - 1)];
        return 0.5 * ((2 * P(0)) + ((P(1) - P(-1)) * f) + (((2 * P(-1)) - (5 * P(0)) + (4 * P(1)) - P(2)) * f * f)
            + (((3 * P(0)) - P(-1) - (3 * P(1)) + P(2)) * f * f * f));
    }
}
