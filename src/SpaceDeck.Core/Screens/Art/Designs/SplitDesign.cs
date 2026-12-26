namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>A racing poster: two halves cut by a slope, a huge number in each, and along the cut a row of cells for each load.
/// A light runs along the lit cells, faster with the load, and now and then a sheen crosses the bright half.</summary>
internal sealed class SplitDesign : IArtDesign
{
    private const int Cells = 24;
    private const double Slope = -88.0 / 480;
    private const double Size = 218;

    private static readonly ArtPath Upper = ArtPath.Parse("M0 0H480V196L0 284Z");
    private static readonly ArtPath Lower = ArtPath.Parse("M0 284L480 196V480H0Z");
    private static readonly ArtPath[] UpperCells = Row(-26);
    private static readonly ArtPath[] LowerCells = Row(9);

    public string Id => "opus-split";

    public string Name => "Opus Split";

    public string Group => "Opus";

    public int Order => 3;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("bright", "Bright half", "#D8FF3E"),
        new("dark", "Dark half", "#0C0E0B"),
    ];

    public ArtPaint Background(ArtPalette p) => p["dark"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var first = DuoReadings.First(m);
        var second = DuoReadings.Second(m);
        Rgba bright = p["bright"], dark = p["dark"];

        // A warning takes the ground of the bright half and the ink of the dark one; past a critical limit either half is red.
        var top = Ground(m, first, bright, dark);
        var topInk = first.Value.IsTrouble ? ArtPalette.InkOn(top) : p.Readable(dark, top, 4.5);
        var isRed = second?.Value.State == PumpDisplayState.Critical;
        var bottom = isRed ? Ground(m, second!, dark, bright) : dark;
        var bottomInk = isRed ? ArtPalette.InkOn(bottom) : p.Readable(bright, dark, 4.5);
        var bottomNumber = second?.Value.State == PumpDisplayState.Warning ? m.Motion.Beat(PumpDisplayState.Warning, ArtPalette.Warning(dark), dark) : bottomInk;
        c.Fill(Upper, top);
        var pass = m.Motion.Seconds / 12 % 1 * 4;
        if (pass is > 0 and < 1)
        {
            var x = -260 + (1000 * pass);
            var light = Rgba.White;
            c.Fill(Upper, ArtPaint.Linear(x - 90, 0, x + 90, 30, new(0, light.Alpha(0)), new(0.5, light.Alpha(0.4)), new(1, light.Alpha(0))));
        }

        if (isRed)
        {
            c.Fill(Lower, bottom);
            if (first.Value.State == PumpDisplayState.Critical)
            {
                c.Line(-10, 284 - (Slope * 10), 490, 284 + (Slope * 490), bottomInk, 4);
            }
        }

        // The first reading.
        Number(c, first.Value.Number, 16, 190, 300, ArtAnchor.Start, topInk);
        var name = new ArtText(ArtFont.InterBlack, 34, topInk) { MaxWidth = 140 };
        var share = new ArtText(ArtFont.InterBold, 32, topInk);
        c.Text(first.Value.Name, 452, 56, name.End);
        if (first.Load is { HasValue: true } load)
        {
            c.Text(load.Text, 452, 92, share.End);
        }

        c.Mark(first.Value.State, 414, 108, 38, m.Motion.Beat(first.Value.State, topInk, top));

        // The second; the clock on a PC with a single reading.
        if (second is not null)
        {
            Number(c, second.Value.Number, 426, 449, 288, ArtAnchor.End, bottomNumber);
            var baseline = second.Load is { HasValue: true } ? 413 : 449;
            c.Text(second.Value.Name, 28, baseline, name with { Fill = bottomNumber });
            c.Mark(second.Value.State, 28, baseline - 72, 38, isRed ? m.Motion.Beat(second.Value.State, bottomInk, bottom) : bottomNumber);
            if (second.Load is { HasValue: true } its)
            {
                c.Text(its.Text, 28, 449, share with { Fill = bottomInk });
            }
        }
        else
        {
            Number(c, m.Time, 426, 449, 310, ArtAnchor.End, bottomInk);
            c.Text(m.AmPm, 28, 449, name with { Fill = bottomInk, MaxWidth = 74 });
        }

        // The rows; words about trouble take the place of one.
        var words = m.Notice.Length > 0 ? m.Notice : m.Alert?.Text ?? "";
        var isWordsBelow = m.Notice.Length > 0 || (m.Alert is not null && !first.Value.IsTrouble);
        if (words.Length > 0 && !isWordsBelow)
        {
            Along(c, words, -9, topInk, PumpDisplayState.Normal);
        }
        else
        {
            Row(c, UpperCells, first, topInk, top, first.Value.IsTrouble ? topInk.Alpha(0.25) : p.Follow("#A6C92B", "bright"));
        }

        if (words.Length > 0 && isWordsBelow)
        {
            var isElsewhere = DuoReadings.IsAlertElsewhere(m);
            var ink = isElsewhere ? ArtPalette.ForState(m.Alert!.State, bottomInk, dark) : bottomNumber;
            Along(c, words, 26, ink, isElsewhere ? m.Alert!.State : PumpDisplayState.Normal);
        }
        else if (second is null)
        {
            Along(c, m.Date, 26, bottomInk, PumpDisplayState.Normal);
        }
        else
        {
            Row(c, LowerCells, second, bottomInk, isRed ? bottom : Rgba.White, isRed ? bottomInk.Alpha(0.25) : p.Follow("#363D1B", "bright"));
        }
    }

    /// <summary>The ground of a half: its own, or amber or red past a limit, moving a little lighter and back.</summary>
    private static Rgba Ground(ArtModel m, DuoSide side, Rgba own, Rgba other)
    {
        var state = side.Value.State;
        return !side.Value.IsTrouble ? own
            : ArtPalette.ForState(state, own, other).Mix(Rgba.White, (state == PumpDisplayState.Critical ? 0.3 : 0.22) * m.Motion.Pulse(state));
    }

    /// <summary>A slanted number; one with more digits gets smaller, about the same middle.</summary>
    private static void Number(IArtCanvas c, string text, double x, double baseline, double width, ArtAnchor anchor, Rgba colour)
    {
        var style = new ArtText(ArtFont.InterBlack, Size, colour) { Anchor = anchor, Spacing = -12, MaxWidth = width };
        var less = ArtFonts.CapHeight(ArtFont.InterBlack, Size) - ArtFonts.CapHeight(ArtFont.InterBlack, ArtFonts.SizeOf(text, style));
        using (c.Translate(x, baseline - (less / 2)))
        using (c.SkewX(-9))
        {
            c.Text(text, 0, 0, style);
        }
    }

    /// <summary>A line of words where a row of cells would be.</summary>
    /// <param name="below">Its baseline, from the cut downwards.</param>
    private static void Along(IArtCanvas c, string text, double below, Rgba colour, PumpDisplayState mark)
    {
        using (c.Translate(28, 284 + (Slope * 28) + below))
        using (c.Rotate(Math.Atan(Slope) * 180 / Math.PI))
        {
            c.Mark(mark, 0, -21, 24, colour);
            c.Text(text, mark == PumpDisplayState.Normal ? 0 : 32, 0, new(ArtFont.InterBoldItalic, 25, colour) { MaxWidth = 390 });
        }
    }

    private static void Row(IArtCanvas c, ArtPath[] cells, DuoSide side, Rgba on, Rgba light, Rgba off)
    {
        if (side.Load is not { } load)
        {
            return;
        }

        // The first cell lights with the first percent, the last one only at 100.
        var lit = load.Share is { } share and > 0.004 ? share > 0.995 ? Cells : Math.Clamp((int)Math.Round(share * Cells), 1, Cells - 1) : 0;
        for (var k = 0; k < Cells; k++)
        {
            var shine = k < lit ? (on.Luminance < light.Luminance && on.Luminance < 0.2 ? 0.3 : 0.6) * DuoReadings.Passing(side.Flow * 0.7, (k + 0.5) / Math.Max(lit, 6), 0.3) : 0;
            c.Fill(cells[k], k >= lit ? off : shine > 0 ? on.Mix(light, shine) : on);
        }
    }

    private static ArtPath[] Row(double below)
    {
        const double width = 12.6, height = 17, lean = 4;
        const double step = (424 - width - lean) / (Cells - 1);
        ArtPoint On(double x, double down) => new(x, 284 + (Slope * x) + below + down);
        return [.. Enumerable.Range(0, Cells).Select(k => 28 + (k * step)).Select(x =>
            ArtPath.Polygon(On(x, height), On(x + lean, 0), On(x + lean + width, 0), On(x + width, height)))];
    }
}
