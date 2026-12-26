namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// Two fans of light around a dark middle, the processor on the left and the graphics card on the right. Each fills with its load
/// from the bottom to the top; the length of its rays is the temperature of the last minutes, the newest at the tip. Light and a
/// slight ripple travel up the rays, faster with more load.
/// </summary>
internal sealed class HaloDesign : IArtDesign
{
    private const double X = 240;
    private const double Y = 252;
    private const double Inner = 140;

    public string Id => "opus-halo";

    public string Name => "Opus Halo";

    public string Group => "Opus";

    public int Order => 9;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Background", "#05040C"),
        new("cpu", "CPU", "#17B7E8"),
        new("gpu", "GPU", "#D62BD0"),
        new("tip", "GPU tip", "#FFC46B"),
        new("numbers", "Numbers", "#FFFFFF"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var left = m.Main;
        var right = new[] { m.Gpu, m.Coolant }.FirstOrDefault(v => v is not null && v != left);
        Fan[] fans = right is null
            ? [new(m, p, left, 14, 346, 128)]
            : [new(m, p, left, 14, 174, 64), new(m, p, right, -14, -174, 64)];
        foreach (var fan in fans)
        {
            fan.DrawGlow(c);
        }

        c.Circle(X, Y, 152, ArtPaint.Radial(X, Y, 152, new(0, ground), new(0.55, ground), new(1, ground.Alpha(0))));
        foreach (var fan in fans)
        {
            fan.DrawRays(c);
        }

        if (right is null)
        {
            DrawOne(c, p, fans[0]);
        }
        else
        {
            DrawHalf(c, p, fans[0], 164);
            DrawHalf(c, p, fans[1], 300);
        }

        var words = m.Notice;
        var grey = p.Readable(p.Follow("#D5DAEE", "numbers"), ground, 4.5);
        var colour = grey;
        if (words.Length == 0 && m.Alert is { } alert)
        {
            words = alert.Text;
            colour = ArtPalette.ForState(alert.State, grey, ground);
            c.Mark(alert.State, X - 27, 322, 54, colour);
        }
        else
        {
            // With AM or PM it is longer: higher up the circle is wide enough.
            var isLong = m.AmPm.Length > 0;
            c.Text(m.FullTime, X, isLong ? 354 : 368, new ArtText(ArtFont.InterRegular, isLong ? 30 : 32, grey) { MaxWidth = isLong ? 144 : 120 }.Middle);
        }

        if (words.Length > 0)
        {
            c.Text(words, X, 458, new ArtText(ArtFont.InterSemiBold, 25, colour) { MaxWidth = 424 }.Middle);
        }
    }

    private static void DrawHalf(IArtCanvas c, ArtPalette p, Fan fan, double x)
    {
        var isLong = fan.Value.Number.Length > 2;
        var size = isLong ? 60 : 84;
        var number = new ArtText(ArtFont.InterLight, size, fan.NumberColour) { Spacing = isLong ? 0 : -1, MaxWidth = 98 }.Middle;
        c.Text(fan.Value.Number, x, 258, number);
        if (fan.Value is { HasValue: true, Unit: "°C" or "°F" })
        {
            c.Stroke(ArtPath.Circle(x + 56, 258 - ArtFonts.CapHeight(ArtFont.InterLight, size) + 6.5, 6), fan.NumberColour, 3);
        }

        c.Text(fan.Value.Name, x, 180, new ArtText(ArtFont.InterSemiBold, 27, fan.LabelColour) { MaxWidth = 106 }.Middle);
        if (fan.Load is { } load)
        {
            c.Text(load.Text, x, 295, new ArtText(ArtFont.InterSemiBold, 26, fan.LabelColour) { MaxWidth = 90 }.Middle);
        }
    }

    /// <summary>A PC with one of the two only: its number takes the whole middle.</summary>
    private static void DrawOne(IArtCanvas c, ArtPalette p, Fan fan)
    {
        var number = new ArtText(ArtFont.InterLight, 132, fan.NumberColour) { Spacing = -2, MaxWidth = 196 }.Middle;
        var width = c.Text(fan.Value.Number, X, 276, number);
        if (fan.Value is { HasValue: true, Unit: "°C" or "°F" })
        {
            var cap = ArtFonts.CapHeight(ArtFont.InterLight, ArtFonts.SizeOf(fan.Value.Number, number));
            c.Stroke(ArtPath.Circle(X + (width / 2) + 14, 276 - cap + 10, 9), fan.NumberColour, 4);
        }

        c.Text(fan.Value.Name, X, 160, new ArtText(ArtFont.InterSemiBold, 30, fan.LabelColour) { MaxWidth = 150 }.Middle);
        if (fan.Load is { } load)
        {
            c.Text(load.Text, X, 316, new ArtText(ArtFont.InterSemiBold, 28, fan.LabelColour) { MaxWidth = 110 }.Middle);
        }
    }

    /// <summary>One reading's rays from the bottom to its end; a negative angle goes up on the right.</summary>
    private sealed class Fan
    {
        private readonly ArtPalette _palette;
        private readonly bool _isGpu;
        private readonly double _from;
        private readonly double _to;
        private readonly int _count;
        private readonly double _filled;
        private readonly int _lit;
        private readonly double _light;
        private readonly double _shine;
        private readonly double _pulse;
        private readonly double[] _lengths;

        public Fan(ArtModel m, ArtPalette palette, PumpDisplayValue value, double from, double to, int count)
        {
            (_palette, Value, _from, _to, _count) = (palette, value, from, to, count);
            _isGpu = value.Part == PumpDisplayPart.Gpu || (value.Part != PumpDisplayPart.Cpu && value != m.Main);
            Load = value.Part switch { PumpDisplayPart.Cpu => m.CpuLoad, PumpDisplayPart.Gpu => m.GpuLoad, _ => null };

            // Without a load the fan fills with the reading itself.
            var share = !value.HasValue ? 0 : Load is null ? value.Fraction : Load.Share ?? 0;
            _filled = Math.Clamp(share, 0, 1) * count;
            _lit = (int)Math.Ceiling(_filled - 0.02);
            var past = m.Trace(value.Part switch { PumpDisplayPart.Cpu => m.CpuHistory, PumpDisplayPart.Gpu => m.GpuHistory, _ => [] }, 18);

            // The light starts and ends beyond the lit rays; the ripple grows from nothing in the first seconds.
            var flow = value.Part == PumpDisplayPart.Gpu ? m.Motion.GpuFlow : m.Motion.CpuFlow;
            _light = ((flow % 1) * 1.5) - 0.25;
            _shine = m.Notice.Length > 0 ? 0 : 0.42;
            _pulse = m.Motion.Pulse(value.State);
            var ripple = 0.075 * Math.Min(1, m.Motion.Seconds / 2);
            _lengths = [.. Enumerable.Range(0, _lit).Select(i =>
            {
                var at = Math.Min(1, (i + 0.5) / _filled);
                return (1 + (ripple * Math.Sin(2 * Math.PI * ((i / 21.0) - flow)))) * (6 + (66 * Math.Clamp((ShareAt(past, at, value.Fraction) - 0.4) / 0.38, 0, 1) * (0.45 + (0.55 * at))));
            })];
        }

        public PumpDisplayValue Value { get; }

        public ArtReading? Load { get; }

        public Rgba NumberColour => !Value.HasValue ? _palette.Follow("#8088A2", "numbers") : ArtPalette.ForState(Value.State, _palette["numbers"], Ground).Mix(Rgba.White, 0.35 * _pulse);

        public Rgba LabelColour => Value.IsTrouble ? ArtPalette.ForState(Value.State, Ground, Ground)
            : _palette.Readable(_isGpu ? _palette.Follow("#FF7FA6", "gpu") : _palette.Follow("#5FE6EC", "cpu"), Ground, 4.5);

        private Rgba Ground => _palette["background"];

        /// <summary>The light around the lit part, in the rays' colours from the bottom to the top.</summary>
        public void DrawGlow(IArtCanvas c)
        {
            if (_lit < 2)
            {
                return;
            }

            // Halves glow in one piece each, as a gradient goes only one way.
            var halves = _count > 64 && _lit > _count / 2 ? new[] { (0, _count / 2), (_count / 2, _lit - 1) } : [(0, _lit - 1)];
            foreach (var (a, b) in halves)
            {
                int[] steps = [.. Enumerable.Range(a, b - a + 1).Where(i => (b - i) % 4 == 0 || i == a)];
                var outline = ArtPath.Polyline(steps.Select(i => On(i, 0)).Concat(Enumerable.Reverse(steps).Select(i => On(i, _lengths[i]))), isClosed: true);
                var (low, high) = (On(a, 0).Y, On(b, 0).Y);
                if (Math.Abs(low - high) < 1)
                {
                    c.Glow(outline, Colour((b + 0.5) / _lit), 0, 52, 0.34);
                    continue;
                }

                var stops = Enumerable.Range(0, 9).Select(i => a + (int)Math.Round((b - a) * i / 8.0))
                    .Select(i => new ArtStop(Math.Clamp((On(i, 0).Y - low) / (high - low), 0, 1), Colour((i + 0.5) / _lit)));
                c.Glow(outline, ArtPaint.Linear(0, low, 0, high, [.. stops]), 0, 52, 0.34 + (Value.State == PumpDisplayState.Critical ? 0.08 + (0.3 * _pulse) : 0.18 * _pulse));
            }
        }

        public void DrawRays(IArtCanvas c)
        {
            var dots = new ArtPath();
            for (var i = _lit; i < _count; i++)
            {
                var at = On(i, 3);
                dots.Append(ArtPath.Circle(at.X, at.Y, 2.6));
            }

            // Neighbours share a path: their colours can't be told apart, and it is drawn 30 times a second.
            var step = _count > 64 ? 4 : 3;
            for (var i = 0; i < _lit - 1; i += step)
            {
                var rays = new ArtPath();
                var end = Math.Min(i + step, _lit - 1);
                for (var k = i; k < end; k++)
                {
                    AddRay(rays, k);
                }

                c.Stroke(rays, Lit((i + end) / 2.0 / _filled), ArtStroke.Round(4));
            }

            if (_lit > 0)
            {
                // The last ray comes up as the load reaches it.
                var last = new ArtPath();
                AddRay(last, _lit - 1);
                c.Stroke(last, Lit(1).Alpha(0.35 + (0.65 * Math.Clamp(_filled - _lit + 1, 0, 1))), ArtStroke.Round(4));
            }

            if (_lit < _count)
            {
                c.Fill(dots, Ground.Mix(Value.IsTrouble ? ArtPalette.ForState(Value.State, Ground, Ground) : _isGpu ? _palette["gpu"] : _palette["cpu"], 0.62));
            }
        }

        private void AddRay(ArtPath path, int ray)
        {
            var (a, b) = (On(ray, 0), On(ray, _lengths[ray]));
            path.MoveTo(a.X, a.Y).LineTo(b.X, b.Y);
        }

        /// <summary>A ray's colour with the light that is passing.</summary>
        private Rgba Lit(double at)
        {
            var away = (at - _light) / 0.075;
            return Colour(at).Mix(Rgba.White, Math.Max(_shine * Math.Exp(-away * away / 2), 0.3 * _pulse));
        }

        /// <summary>History shares between their points, softly; the reading now when there is no history.</summary>
        private static double ShareAt(IReadOnlyList<ArtPast> past, double at, double now)
        {
            if (past.Count < 2)
            {
                return now;
            }

            var x = at * (past.Count - 1);
            var i = Math.Min((int)x, past.Count - 2);
            var s = x - i;
            s = s * s * (3 - (2 * s));
            return past[i].Share + ((past[i + 1].Share - past[i].Share) * s);
        }

        private ArtPoint On(int ray, double beyond) =>
            ArtPath.On(X, Y, Inner + beyond, 90 + _from + ((ray + 0.5) / _count * (_to - _from)));

        private Rgba Colour(double at)
        {
            if (Value.IsTrouble)
            {
                var state = ArtPalette.ForState(Value.State, Ground, Ground);
                return state.Darker(0.2).Mix(state.Lighter(0.08), at);
            }

            var p = _palette;
            (double At, Rgba Colour)[] ramp = _isGpu
                ? [(0, p.Follow("#5A1FD0", "gpu")), (0.45, p["gpu"]), (0.8, p.Follow("#FF5D7E", "gpu", "tip", 0.5)), (1, p["tip"])]
                : [(0, p.Follow("#1B4BD8", "cpu")), (0.5, p["cpu"]), (1, p.Follow("#7DFFE0", "cpu"))];
            var i = 1;
            while (i < ramp.Length - 1 && at > ramp[i].At)
            {
                i++;
            }

            var (a, b) = (ramp[i - 1], ramp[i]);
            return a.Colour.Mix(b.Colour, Math.Clamp((at - a.At) / (b.At - a.At), 0, 1));
        }
    }
}
