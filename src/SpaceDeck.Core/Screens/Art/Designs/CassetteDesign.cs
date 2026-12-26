namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// A cassette sleeve of the seventies: the main temperature as a ribbon of four stripes, and four bars in the same colours. A sheen
/// passes over them now and then, over the load bars faster with more load.
/// </summary>
internal sealed class CassetteDesign : IArtDesign
{
    private const double Left = 122;
    private const double Right = 452;
    private const double Top = 28;
    private const double Bottom = 304;
    private const double BarsTop = 318;
    private const double BarsBottom = 450;

    private static readonly string[] Stripes = ["cream", "amber", "orange", "teal"];

    // The last number's paths: it changes far less often than it is drawn.
    private volatile Digits? _digits;

    public string Id => "opus-cassette";

    public string Name => "Opus Cassette";

    public string Group => "Opus";

    public int Order => 8;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Background", "#1D1115"),
        new("cream", "Stripe 1", "#F7E3B5"),
        new("amber", "Stripe 2", "#FFAE2B"),
        new("orange", "Stripe 3", "#F2572B"),
        new("teal", "Stripe 4", "#1FA79A"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var main = m.Main;
        var trouble = ArtPalette.ForState(main.State, p["cream"], ground);
        var pulse = m.Motion.Pulse(main.State) * (main.State == PumpDisplayState.Critical ? 0.45 : 0.3);
        Rgba[] own = [.. Stripes.Select(s => p[s])];
        Rgba[] ribbon = main.IsTrouble ? [trouble.Lighter(0.2), trouble.Lighter(0.08), trouble, trouble.Darker(0.14)]
            : main.HasValue ? own : [.. own.Select(s => ground.Mix(s, 0.38))];
        var digits = _digits;
        if (digits is null || digits.Number != main.Number)
        {
            _digits = digits = new(main.Number, PiecesOf(main.Number));
        }

        // The sheen crosses the ribbon in three of ten seconds, aslant.
        var pass = m.Motion.Seconds % 10 / 3;
        var sheen = main.HasValue && pass is > 0 and < 1 ? (pass * 960) - 160 : (double?)null;
        ArtPaint[] paints = [.. ribbon.Select(s => Sheen(s.Mix(Rgba.White, pulse), sheen, 110, 0.4))];
        foreach (var piece in digits.Pieces)
        {
            var paint = piece.Stripe < 0 ? ground : paints[piece.Stripe];
            if (piece.Width > 0)
            {
                c.Stroke(piece.Path, paint, piece.Width);
            }
            else
            {
                c.Fill(piece.Path, paint);
            }
        }


        c.Runs(28, 132, ArtAnchor.Start, 88,
            new(main.Name, new(ArtFont.InterBold, 22, main.IsTrouble ? trouble : p.Readable(own[0], ground, 4.5))),
            new(main.Unit, new(ArtFont.InterBold, 22, main.IsTrouble ? trouble : p.Readable(own[1], ground, 4.5)), Dx: 6));
        c.Mark(main.State, 28, 148, 58, trouble);

        var other = new[] { m.Cpu, m.Gpu, m.Coolant }.FirstOrDefault(v => v is not null && v != main && v.Part != PumpDisplayPart.Cpu);
        if (other is not null)
        {
            var colour = ArtPalette.ForState(other.State, own[2], ground).Mix(Rgba.White, (other.State == PumpDisplayState.Critical ? 0.5 : 0.35) * m.Motion.Pulse(other.State));
            c.Text(other.Name, 28, 262, new(ArtFont.InterBold, 24, other.IsTrouble ? colour : p.Readable(colour, ground, 4.5)) { MaxWidth = 88 });
            var size = new ArtText(ArtFont.InterBold, other.Number.Length > 2 ? 32 : 42, other.IsTrouble ? colour : p.Readable(own[0], ground, 4.5)) { MaxWidth = 90 };
            c.Text(other.Number + (other.HasValue ? "°" : ""), 27, 302, size);
            c.Mark(other.State, 86, 239, 27, colour);
        }

        DrawBars(c, m, p, own);
    }

    private static void DrawBars(IArtCanvas c, ArtModel m, ArtPalette p, Rgba[] own)
    {
        var ground = p["background"];
        List<(string Name, ArtReading Load, Rgba Colour, double Flow)> bars = [];
        void Add(string name, ArtReading? load, Rgba colour, double flow)
        {
            if (load is not null && (load.Share is not null || !load.HasValue))
            {
                bars.Add((name, load, colour, flow));
            }
        }

        Add("Memory", m.Memory, own[0], m.Motion.Seconds / 10);
        Add("CPU", m.CpuLoad, own[1], m.Motion.CpuFlow);
        Add("GPU", m.GpuLoad, own[2], m.Motion.GpuFlow);
        Add("VRAM", m.VideoMemory, own[3], m.Motion.Seconds / 10);

        // Words for trouble take a stripe of their own, in place of the first bar.
        var words = m.Notice.Length > 0 ? m.Notice : m.Alert?.Text ?? "";
        if (bars.Count == 4 && words.Length > 0)
        {
            bars.RemoveAt(0);
        }

        var rows = bars.Count + (words.Length > 0 ? 1 : 0);
        if (bars.Count == 0)
        {
            DrawClock(c, m, p, own, words.Length > 0);
        }

        var height = Math.Min(40, (BarsBottom - BarsTop - (4 * Math.Max(0, rows - 1))) / Math.Max(1, rows));
        var y = bars.Count == 0 ? BarsTop : BarsTop + ((BarsBottom - BarsTop - (rows * height) - (4 * (rows - 1))) / 2);
        if (words.Length > 0)
        {
            var colour = m.Notice.Length == 0 && m.Alert is { } alert ? ArtPalette.ForState(alert.State, own[0], ground) : own[0];
            c.Rect(0, y, 480, height, colour);
            c.Text(words, 28, y + (height / 2) + 8, new(ArtFont.InterBold, 22, ArtPalette.InkOn(colour) is var ink && ink.Luminance < 0.2 ? p.Readable(ground, colour, 4.5) : ink) { MaxWidth = 424 });
            y += height + 4;
        }

        foreach (var (name, load, colour, flow) in bars)
        {
            DrawBar(c, p, name, load, colour, flow % 1, y, height);
            y += height + 4;
        }
    }

    private static void DrawBar(IArtCanvas c, ArtPalette p, string name, ArtReading load, Rgba colour, double flow, double y, double height)
    {
        var ground = p["background"];
        var track = ground.Mix(colour, 0.17);
        c.Fill(Bar(Right, y, height), track);
        var width = Right * Math.Clamp(load.Share ?? 0, 0, 1);
        if (width > 0)
        {
            // The sheen starts and ends beyond the bar.
            c.Fill(Bar(width, y, height), Sheen(colour, flow > 0 ? (flow * (width + 180)) - 90 : null, 80, 0.32));
        }

        var style = new ArtText(ArtFont.InterBold, 22, p.Readable(ground, colour, 4.5));
        var value = !load.HasValue || load.Unit == "%" ? load.Text : load.Percent + "%"; // the reading itself: the share still glides to it
        var (nameWidth, valueWidth) = (ArtFonts.Measure(name, style), ArtFonts.Measure(value, style));
        var line = y + (height / 2) + 8;
        if (width >= 28 + nameWidth + 14 + valueWidth + 17)
        {
            c.Text(name, 28, line, style);
            c.Text(value, width - 17, line, style.End);
        }
        else
        {
            // Too short for its words: they stand beside it, in its colour.
            var beside = style with { Fill = p.Readable(colour, track, 4.5) };
            var x = Math.Max(width + 12, 28);
            c.Text(name, x, line, beside);
            c.Text(value, x + nameWidth + 12, line, beside);
        }
    }

    /// <summary>A bar from the left edge with a round end; a very short one is only that end.</summary>
    private static ArtPath Bar(double width, double y, double height)
    {
        var r = Math.Min(height / 2, width / 2);
        return new ArtPath().MoveTo(0, y).LineTo(width - r, y).ArcTo(r, height / 2, 0, false, true, width - r, y + height).LineTo(0, y + height).Close();
    }

    /// <summary>Without any bar: the time and the date in the room below the ribbon.</summary>
    private static void DrawClock(IArtCanvas c, ArtModel m, ArtPalette p, Rgba[] own, bool isLow)
    {
        var ground = p["background"];
        c.Runs(27, isLow ? 440 : 396, ArtAnchor.Start, 424,
            new(m.Time, new(ArtFont.InterBold, isLow ? 60 : 78, p.Readable(own[0], ground, 4.5))),
            new(m.AmPm, new(ArtFont.InterBold, 32, p.Readable(own[1], ground, 4.5)), Dx: m.AmPm.Length > 0 ? 10 : 0));
        if (!isLow)
        {
            c.Text(m.Date, 29, 440, new(ArtFont.InterBold, 28, p.Readable(own[3], ground, 3)) { MaxWidth = 424 });
        }
    }

    // The ribbon digits.

    /// <summary>A colour with a soft lighter band across it; null = none.</summary>
    private static ArtPaint Sheen(Rgba colour, double? at, double width, double strength) => at is { } x
        ? ArtPaint.Linear(x - width, 0, x + width, width * 0.6, new(0, colour), new(0.5, colour.Mix(Rgba.White, strength)), new(1, colour))
        : colour;

    private sealed record Digits(string Number, IReadOnlyList<Piece> Pieces);

    /// <summary>A stripe (0–3) or, at −1, the ground under a ribbon that lies on another. Width 0 = filled.</summary>
    private readonly record struct Piece(ArtPath Path, int Stripe, double Width);

    private static List<Piece> PiecesOf(string number)
    {
        var pieces = new List<Piece>();
        var signs = string.Concat(number.Where(s => char.IsAsciiDigit(s) || s is '-' or '−' or '—'));
        if (signs is "—" or "")
        {
            signs = "——";
        }

        // Two places of one size; three or four signs get slimmer stripes, and a 1 no more than its own width.
        var count = Math.Max(2, signs.Length);
        var ones = count > 2 ? signs.Count(s => s == '1') : 0;
        var step = count switch { 2 => 17, 3 => ones > 0 ? 12 : 10.5, _ => 8.5 };
        var gap = count == 2 ? 9 : 8;
        var half = HalfOf(step);
        var place = ones == count ? 0 : (Right - Left - (gap * (count - 1)) - (ones * 2 * half)) / (count - ones);
        var x = Left + (signs.Length == 1 ? place + gap : 0);
        for (var i = 0; i < signs.Length; i++)
        {
            var isSlim = signs[i] == '1' && count > 2;
            var width = isSlim ? 2 * half : place;
            var digit = new Ribbon(pieces, x + half, Top + half, width - (2 * half), Bottom - Top - (2 * half), step);
            digit.Draw(signs[i], isFirst: i == 0 && count == signs.Length, isLast: i == signs.Length - 1);
            x += width + gap;
        }

        return pieces;
    }

    /// <summary>From the ribbon's middle to its edge.</summary>
    private static double HalfOf(double step) => (1.5 * step) + (step * StripeShare / 2);

    private const double StripeShare = 0.735;

    /// <summary>
    /// One digit along the middle of its ribbon, a box of <paramref name="W"/> × <paramref name="H"/>. The fourth stripe lies outside.
    /// The first digit's open arm comes in from the screen's left edge, the last one's runs out at the right.
    /// </summary>
    private sealed record Ribbon(List<Piece> Pieces, double X, double Y, double W, double H, double Step)
    {
        private double Half => HalfOf(Step);

        private double Radius => Math.Min(W, H / 2) / 2;

        private double Line => Step * StripeShare;

        public void Draw(char sign, bool isFirst, bool isLast)
        {
            var (w, h, middle, half) = (W, H, H / 2, Half);
            var from = isFirst ? -X - 10 : 0;
            var to = isLast ? 490 - X : w;
            switch (sign)
            {
                case '0':
                    Ring(0, h);
                    break;
                case '1':
                    One();
                    break;
                case '2':
                    Along(1, (from, 0), (w, 0), (w, middle), (0, middle), (0, h), (to, h));
                    break;
                case '3':
                    Along(1, (w * 0.1, middle), (w, middle), (w, h), (0, h));
                    Under((from, 0), (w, 0), (w, middle), (w * 0.1, middle));
                    Along(1, (from, 0), (w, 0), (w, middle), (w * 0.1, middle));
                    break;
                case '4':
                    Along(-1, (0, -half), (0, middle), (w - half, middle));
                    Along(1, (w, -half), (w, h + half));
                    break;
                case '5':
                    Along(-1, (to, 0), (0, 0), (0, middle), (w, middle), (w, h), (0, h));
                    break;
                case '6':
                    Along(-1, (to, 0), (0, 0), (0, h), (w, h), (w, middle), (half, middle));
                    break;
                case '7':
                    Seven(isFirst ? from : -half);
                    break;
                case '8':
                    Ring(middle, middle);
                    Pieces.Add(new(ArtPath.RoundRect(X, Y, w, middle, Radius), -1, (4 * Step) + (Step * (1 - StripeShare))));
                    Ring(0, middle);
                    break;
                case '9':
                    Along(-1, (0, h), (w, h), (w, 0), (0, 0), (0, middle), (w - half, middle));
                    break;
                default:
                    Along(1, (-half, middle), (w + half, middle));
                    break;
            }
        }

        private void One()
        {
            for (var i = 0; i < 4; i++)
            {
                var x = X + (W / 2) + ((i - 1.5) * Step) - (Line / 2);
                var top = Y - Half + ((3 - i) * Step * 0.8);
                Pieces.Add(new(new ArtPath().MoveTo(x, top + (Line * 0.8)).LineTo(x + Line, top).LineTo(x + Line, Y + H + Half).LineTo(x, Y + H + Half).Close(), i, 0));
            }
        }

        /// <summary>A slanted stem under a long arm: with an upright one a 7 passes for a 1 from a desk chair.</summary>
        private void Seven(double from)
        {
            // The stem runs from the turn at the top right to its foot at the left; the turn's stripes share one middle.
            var (r, end) = (Radius, H + Half);
            var (x, y) = (W - r, r);
            var (footX, footY) = ((W * 0.18) - x, end - y);
            var lean = Math.Atan2(footY, footX) - Math.Acos(r / Math.Sqrt((footX * footX) + (footY * footY)));
            var (sin, cos) = Math.SinCos(lean);
            for (var i = 0; i < 4; i++)
            {
                var inner = r + ((i - 1.5) * Step) - (Line / 2);
                var outer = inner + Line;
                double Foot(double radius) => X + x + ((radius - (footY * sin)) / cos);
                Pieces.Add(new(new ArtPath().MoveTo(X + from, Y + y - outer).LineTo(X + x, Y + y - outer)
                    .ArcTo(outer, outer, 0, false, true, X + x + (outer * cos), Y + y + (outer * sin))
                    .LineTo(Foot(outer), Y + end).LineTo(Foot(inner), Y + end)
                    .LineTo(X + x + (inner * cos), Y + y + (inner * sin))
                    .ArcTo(inner, inner, 0, false, false, X + x, Y + y - inner)
                    .LineTo(X + from, Y + y - inner).Close(), i, 0));
            }
        }

        private void Ring(double top, double height)
        {
            for (var i = 0; i < 4; i++)
            {
                var d = (i - 1.5) * Step;
                Pieces.Add(new(ArtPath.RoundRect(X - d, Y + top - d, W + (2 * d), height + (2 * d), Radius + d), i, Line));
            }
        }

        private void Under(params (double X, double Y)[] corners) =>
            Pieces.Add(new(Beside(corners, 0), -1, (4 * Step) + (Step * (1 - StripeShare))));

        private void Along(int side, params (double X, double Y)[] corners)
        {
            for (var i = 0; i < 4; i++)
            {
                Pieces.Add(new(Beside(corners, (i - 1.5) * -Step * side), i, Line));
            }
        }

        /// <summary>The way through the corners with rounded turns, moved sideways (to the right of its direction).</summary>
        private ArtPath Beside((double X, double Y)[] corners, double by)
        {
            (double X, double Y) Direction(int i)
            {
                var (dx, dy) = (corners[i + 1].X - corners[i].X, corners[i + 1].Y - corners[i].Y);
                return (Math.Sign(dx), Math.Sign(dy));
            }

            var first = Direction(0);
            var path = new ArtPath().MoveTo(X + corners[0].X - (first.Y * by), Y + corners[0].Y + (first.X * by));
            for (var i = 1; i < corners.Length - 1; i++)
            {
                var (a, b) = (Direction(i - 1), Direction(i));
                var isRight = (a.X * b.Y) - (a.Y * b.X) > 0;
                var x = X + corners[i].X - ((a.Y + b.Y) * by);
                var y = Y + corners[i].Y + ((a.X + b.X) * by);
                var r = Radius + (isRight ? -by : by);
                path.LineTo(x - (a.X * r), y - (a.Y * r)).ArcTo(r, r, 0, false, isRight, x + (b.X * r), y + (b.Y * r));
            }

            var last = Direction(corners.Length - 2);
            return path.LineTo(X + corners[^1].X - (last.Y * by), Y + corners[^1].Y + (last.X * by));
        }
    }
}
