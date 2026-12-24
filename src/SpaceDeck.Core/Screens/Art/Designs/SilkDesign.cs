namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A twisting ribbon of fine lines between two big, light numbers. Its sweep is fixed; its edges follow the last minutes of the
/// two temperatures (each against its own average) and it opens with the load.
/// </summary>
internal sealed class SilkDesign : IArtDesign
{
    private const int Strands = 34;
    private const int Points = 72;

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
            Ribbon(c, first, second, p, isStill);
        }

        var ground = p["background"];
        var numbers = p.Readable(p["numbers"], ground, 4.5);

        // The first reading, top left.
        var own = ArtPalette.ForState(first.Value.State, numbers, ground);
        var tint = ArtPalette.ForState(first.Value.State, p.Readable(p.Follow("#C3C8FF", "start", "middle", 0.5), ground), ground);
        var big = new ArtText(ArtFont.InterRegular, 136, own) { Spacing = -10, EqualDigits = true, MaxWidth = 330 };
        var width = c.Text(first.Value.Number, 20, 127, big);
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

            c.Text(words, x, 451, new(ArtFont.InterSemiBold, 22, colour) { MaxWidth = left - 14 - x });
        }
    }

    private static void Degree(IArtCanvas c, double x, double y, Rgba colour) => c.Stroke(ArtPath.Circle(x, y, 10.6), colour, 4.5);

    private static void Ribbon(IArtCanvas c, DuoSide first, DuoSide? second, ArtPalette p, bool isStill)
    {
        var ground = p["background"];
        var shares = new[] { first.Load?.Share, second?.Load?.Share }.OfType<double>().ToArray();
        var load = isStill ? 0 : shares.Length > 0 ? shares.Average() : 0.6;
        var upper = Swing(first.History);
        var lower = Swing(second?.History ?? []);
        var paths = new ArtPath[Strands];
        for (var k = 0; k < Strands; k++)
        {
            paths[k] = Strand(k / (Strands - 1.0), load, upper, lower);
        }

        // One side of the ribbon leans to the first reading's colours, the other to the second's; a passed limit colours its newest end.
        var one = Ends(first.Value.State, p["middle"], p["end"], 0.68, ground,
            new(0, p.Follow("#2A5BFF", "start")), new(0.35, p.Follow("#5B6BFF", "start", "middle", 0.4)));
        var two = Ends(second?.Value.State ?? PumpDisplayState.Normal, p.Follow("#8F8BFF", "middle"), p.Follow("#FFD0E6", "end"), 0.75, ground,
            new(0, p["start"]), new(0.45, p.Follow("#38A5FF", "start")));

        foreach (var (k, strength) in new[] { (0, 0.3), (Strands - 1, 0.3), (8, 0.14), (16, 0.14), (24, 0.14) })
        {
            c.Glow(paths[k], k < Strands / 2 ? one : two, 2, 15, strength);
        }

        for (var k = 0; k < Strands; k++)
        {
            var edge = Math.Abs((2 * k / (Strands - 1.0)) - 1);
            var paint = k < Strands / 2 ? one : two;
            c.Stroke(paths[k], paint.Fainter(0.45 + (0.55 * Math.Pow(edge, 1.4))), new ArtStroke(1.25 + (0.55 * edge), ArtCap.Butt, ArtJoin.Round));
        }
    }

    private static ArtPaint Ends(PumpDisplayState state, Rgba middle, Rgba end, double place, Rgba ground, params ArtStop[] start)
    {
        var alarm = ArtPalette.ForState(state, end, ground);
        return ArtPaint.Linear(0, 0, 480, 0,
            [.. start, new(place, state == PumpDisplayState.Critical ? alarm : middle), new(1, alarm)]);
    }

    private static ArtPath Strand(double u, double load, double[] upper, double[] lower)
    {
        var opened = 0.5 + (0.5 * load);
        var points = new ArtPoint[Points];
        for (var j = 0; j < Points; j++)
        {
            var t = j / (Points - 1.0);
            var x = -10 + (500 * t);
            var sweep = 418 - (206 * (1 - Math.Pow(1 - t, 2.7))) - (6 * Math.Sin(Math.PI * t));
            var half = (9 + (58 * Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 1.2)), 2)) + (26 * t)) * opened;
            var follow = Math.Min(1, (t * 3) + 0.1) * ((At(upper, t) * (1 - u)) + (At(lower, t) * u));
            var y = sweep + (half * Math.Cos((u * Math.PI * 1.15) + (t * 5.6) - 0.5)) - follow;

            // Never into the numbers, not even at "100" and full load: the ribbon gathers softly at an edge.
            var ceiling = 132 + (52 * DuoReadings.On(230 - x, 0, 45));
            y = ceiling + (5 * Math.Log(1 + Math.Exp((y - ceiling) / 5)));
            if (x > 60)
            {
                var left = DuoReadings.On(205 - x, 0, 145);
                var floor = 299 + (150 * left * left);
                y = floor - (5 * Math.Log(1 + Math.Exp((floor - y) / 5)));
            }

            points[j] = new(x, y);
        }

        return ArtPath.Polyline(points);
    }

    /// <summary>How far each part of a past lies above or below its average, in units of the drawing; still without a past.</summary>
    private static double[] Swing(IReadOnlyList<ArtPast> history)
    {
        double[] v = [.. ArtModel.Resample(history, 18).Select(h => h.Share * 100)];
        if (v.Length == 0)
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
