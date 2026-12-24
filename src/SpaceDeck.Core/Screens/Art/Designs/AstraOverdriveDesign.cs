namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>
/// Racing numbers at a slant, and between them the last minutes of both chips as two banks of bars, back to back. A light runs
/// along each bank, faster with the chip's load.
/// </summary>
internal sealed class AstraOverdriveDesign : IArtDesign
{
    private const double Cell = 80;
    private const int Bars = 18;
    private const double Lean = -10;

    private static readonly ArtPath NarrowOne = ArtPath.Parse("M0 18L19 0H34V112H12V33L0 43Z");
    private static readonly ArtPath Dash = ArtPath.Parse("M13 44H155V68H13Z");

    private static readonly ArtPath[] Digits =
    [
        ArtPath.Parse("M15 0H65L80 15V97L65 112H15L0 97V15ZM30 24V88H50V24Z"),
        ArtPath.Parse("M5 21L34 0H64V112H32V32L5 49Z"),
        ArtPath.Parse("M0 40V15L15 0H66L80 14V52L29 83V88H80V112H0V70L51 40V24H29V40Z"),
        ArtPath.Parse("M0 15L15 0H66L80 14V45L69 56L80 67V98L66 112H15L0 97V75H29V88H51V68H26V44H51V24H29V37H0Z"),
        ArtPath.Parse("M36 0H69V65H80V88H69V112H40V88H0V65ZM40 31L17 65H40Z"),
        ArtPath.Parse("M0 0H80V24H29V43H66L80 57V98L66 112H15L0 97V75H29V88H51V66H0Z"),
        ArtPath.Parse("M15 0H66L80 14V34H51V24H29V45H66L80 59V98L66 112H15L0 97V15ZM29 67V89H51V67Z"),
        ArtPath.Parse("M0 0H80V23L40 112H8L48 24H0Z"),
        ArtPath.Parse("M15 0H65L80 15V45L69 56L80 67V97L65 112H15L0 97V67L11 56L0 45V15ZM29 23V44H51V23ZM29 68V89H51V68Z"),
        ArtPath.Parse("M15 0H66L80 14V34H51V24H29V45H66L80 59V98L66 112H15L0 97V15ZM29 67V89H51V67Z").Moved(new(-1, 0, 0, -1, 80, 112)),
    ];

    public string Id => "astra-overdrive";

    public string Name => "Astra Overdrive";

    public string Group => "Astra";

    public int Order => 15;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("cpu", "CPU", "#C8FF32"),
        new("gpu", "GPU", "#9748FF"),
        new("numbers", "Numbers", "#FCFDFF"),
        new("background", "Background", "#050609"),
    ];

    public ArtPaint Background(ArtPalette p) => p["background"];

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var lime = p["cpu"];
        var top = new Look(lime.Alpha(0.72), lime.Alpha(0.89), lime, lime, lime);
        var orchid = p.Follow("#DA9BFF", "gpu");
        var bottom = new Look(p["gpu"], p["gpu"], orchid, orchid, p["gpu"]);
        var hasMessage = m.Notice.Length > 0;
        if (m is { Cpu: { } cpu, Gpu: { } gpu })
        {
            // Without readings the two baselines move apart and frame the message.
            var apart = hasMessage ? 42 : 0;
            Bank(c, m, cpu, m.CpuHistory, top, p, 235 - apart, -84);
            Bank(c, m, gpu, m.GpuHistory, bottom, p, 245 + apart, 84);
            Number(c, m, cpu, p, 40, 28);
            Number(c, m, gpu, p, 230.8, 340);
            Label(c, m, cpu, m.CpuLoad, top.Name, p, 438, 127, isRight: true);
            Label(c, m, gpu, m.GpuLoad, bottom.Name, p, 28, 439, isRight: false);
            Message(c, m, p, 240);
            return;
        }

        // One chip: the same row on top, and its bars in all of the room below.
        var only = m.Cpu ?? m.Gpu ?? m.Main;
        var isGpu = only.Part == PumpDisplayPart.Gpu;
        var look = isGpu ? bottom : top;
        Bank(c, m, only, isGpu ? m.GpuHistory : only.Part == PumpDisplayPart.Cpu ? m.CpuHistory : [], look, p, 424, -210);
        Number(c, m, only, p, 46, 72);
        Label(c, m, only, isGpu ? m.GpuLoad : only.Part == PumpDisplayPart.Cpu ? m.CpuLoad : null, look.Name, p, 438, 171, isRight: true);
        Message(c, m, p, 300);
    }

    /// <summary>A bank's colours: a bar from its foot to its tip, and the chip's name and light.</summary>
    private readonly record struct Look(Rgba Foot, Rgba Low, Rgba High, Rgba Name, Rgba Light);

    /// <summary>
    /// How high a bar is, 0-1. Always the same scale: 45 to 90 °C take nearly all of it, so that a few degrees show;
    /// an idle chip still has short bars.
    /// </summary>
    private static double Height(double share) => AstraFigures.Along(share, (0, 0), (0.45, 0.06), (0.9, 0.96), (1, 1));

    private static void Bank(IArtCanvas c, ArtModel m, PumpDisplayValue now, IReadOnlyList<ArtPast> history, Look look, ArtPalette p, double baseline, double reach)
    {
        var (ground, white) = (p["background"], p["numbers"]);
        using (c.Translate(42, baseline))
        using (c.SkewX(Lean))
        {
            c.Line(0, 0, 396, 0, look.Name.Alpha(0.32), 2);
            if (!now.HasValue)
            {
                return;
            }

            // Just after the start there are fewer samples than bars: they come in from the right.
            var count = Math.Min(Bars, history.Count);
            var past = m.Trace(history, count);
            var (bars, tips) = (new ArtPath(), new ArtPath());
            for (var i = 0; i < count - 1; i++)
            {
                var x = (Bars - count + i) * 22;
                var y = Height(past[i].Share) * reach;
                if (Math.Abs(y) > 0.5)
                {
                    bars.Append(ArtPath.Rect(x, Math.Min(0, y), 18, Math.Abs(y)));
                    tips.MoveTo(x, y).LineTo(x + 18, y);
                }
            }

            var last = Height(now.Fraction) * reach;
            var newest = ArtPath.Rect(374, Math.Min(0, last), 22, Math.Abs(last));
            var alarm = AstraFigures.Pulsing(ArtPalette.ForState(now.State, look.Light, ground), now.State, m.Motion);
            var breath = (now.IsTrouble ? 1.8 : 1) * (1 + (0.8 * m.Motion.Wave(3.6)));
            foreach (var (width, opacity) in new[] { (24d, 0.03), (15, 0.05), (8, 0.075) })
            {
                c.Stroke(tips, look.Light.Alpha(opacity), new ArtStroke(width, ArtCap.Butt, ArtJoin.Round));
            }

            foreach (var (width, opacity) in new[] { (19d, 0.042), (11, 0.076), (5.5, 0.13) })
            {
                c.Stroke(newest, alarm.Alpha(opacity * breath), ArtStroke.Round(width));
            }

            c.Fill(bars, ArtPaint.Linear(0, 0, 0, reach * 0.72, new(0, look.Foot), new(0.32, look.Low), new(0.85, look.High), new(1, look.High)));
            c.Fill(bars, ArtPaint.Linear(0, 0, 370, 0, new(0, ground.Alpha(0.43)), new(0.3, ground.Alpha(0.23)), new(0.65, ground.Alpha(0.115)), new(1, ground.Alpha(0.045))));

            // From off the left end to off the right one, so that it never appears or ends within the bars.
            var flow = now.Part switch { PumpDisplayPart.Gpu => m.Motion.GpuFlow, PumpDisplayPart.Cpu => m.Motion.CpuFlow, _ => m.Motion.PumpTurns };
            var at = -110 + (616 * (flow - Math.Floor(flow)));
            ArtPaint light = ArtPaint.Linear(at - 110, 0, at + 60, 0,
                new(0, white.Alpha(0)), new(0.4, white.Alpha(0.12)), new(0.68, white.Alpha(0.5)), new(0.82, white.Alpha(0.3)), new(1, white.Alpha(0)));
            c.Fill(bars, light);
            var tip = now.IsTrouble ? alarm.Lighter(0.22) : white;
            c.Fill(newest, ArtPaint.Linear(0, 0, 0, last, new(0, alarm), new(0.5, now.IsTrouble ? alarm : look.High), new(0.92, tip), new(1, tip)));
            c.Fill(newest, light);
            c.Rect(374, last < 0 ? last : last - Math.Min(5, last), 22, Math.Min(5, Math.Abs(last)), tip.Alpha(0.91));
        }
    }

    private static void Number(IArtCanvas c, ArtModel m, PumpDisplayValue value, ArtPalette p, double x, double y)
    {
        var white = AstraFigures.Pulsing(ArtPalette.ForState(value.State, p["numbers"], p["background"]), value.State, m.Motion);
        var isWide = value.Number.Length == 3 && value.Number[0] != '1';
        using (c.Translate(x, y))
        using (c.SkewX(Lean))
        {
            if (!value.HasValue)
            {
                c.Fill(Dash, white.Alpha(0.75));
                AstraFigures.Unit(c, value.Unit, 180, 0, 0.8, white.Alpha(0.5));
                return;
            }

            var cells = AstraFigures.Lay(value.Number, isWide && x < 200 ? 184 : 168, Cell, 8, 7, 34, out var scale);
            AstraFigures.Fill(c, cells, scale, Digits, NarrowOne, Cell, 112, ArtPaint.Linear(0, 0, 0, 112, new(0, white), new(0.59, white), new(1, white.Alpha(0.94))));
            AstraFigures.Unit(c, value.Unit, AstraFigures.End(cells, scale) + 12, 0, 0.8, white);
        }
    }

    /// <summary>The chip's name with its load, or with the words for a passed limit in the load's place.</summary>
    private static void Label(IArtCanvas c, ArtModel m, PumpDisplayValue value, ArtReading? load, Rgba colour, ArtPalette p, double x, double y, bool isRight)
    {
        var (ground, white) = (p["background"], p["numbers"]);
        var own = ArtPalette.ForState(value.State, value.HasValue ? colour : colour.Alpha(0.6), ground);
        var anchor = isRight ? ArtAnchor.End : ArtAnchor.Start;
        var words = m.Alert is { } alert && alert.State == value.State ? alert.Text : null;
        var isForeign = isRight && m.Alert is not null && m.Cpu?.IsTrouble != true && m.Gpu?.IsTrouble != true;
        if (isForeign)
        {
            words = m.Alert!.Text;
        }

        // Without a second line the name stands in the middle of its place.
        var hasLine = words is not null || (load is not null && value.HasValue);
        var nameY = words is not null ? -48 : hasLine ? -39 : -22;
        using (c.Translate(x, y))
        using (c.SkewX(Lean))
        {
            var name = new ArtText(ArtFont.InterBlack, 57, own) { Anchor = anchor, Spacing = -2.1, MaxWidth = value.IsTrouble ? 122 : 165 };
            var text = value.Name.ToUpperInvariant();
            var isMarked = value.IsTrouble;
            var width = c.Text(text, isRight ? 0 : isMarked ? 44 : -2, nameY, name);
            if (isMarked)
            {
                c.Mark(value.State, isRight ? -width - 44 : -2, nameY - 39, 38, own);
            }

            if (words is not null)
            {
                var state = isForeign ? m.Alert!.State : value.State;
                var tone = ArtPalette.ForState(state, white, ground);
                var (first, second) = AstraFigures.InTwo(words);
                var style = new ArtText(ArtFont.InterExtraBold, 23, tone) { Anchor = anchor, MaxWidth = 158 };
                var lineOne = c.Text(first, 0, -18, style);
                var lineTwo = c.Text(second, 0, 8, style);
                if (isForeign)
                {
                    c.Mark(state, -Math.Max(lineOne, lineTwo) - 38, -24, 30, tone);
                }
            }
            else if (hasLine)
            {
                c.Runs(0, 0, anchor, isRight ? 186 : 163,
                    new(load!.Text, new(ArtFont.InterExtraBold, 31, white) { EqualDigits = true }),
                    new("LOAD", new(ArtFont.InterBold, 27, white.Alpha(0.94)) { Spacing = 0.65 }, Dx: 11));
            }
        }
    }

    private static void Message(IArtCanvas c, ArtModel m, ArtPalette p, double middle)
    {
        if (m.Notice.Length == 0)
        {
            return;
        }

        var (first, second) = AstraFigures.InTwo(m.Notice);
        var style = new ArtText(ArtFont.InterExtraBold, 31, p["numbers"]) { Anchor = ArtAnchor.Middle, MaxWidth = 400 };
        using (c.Translate(240, middle))
        using (c.SkewX(Lean))
        {
            c.Text(first, 0, -7, style);
            c.Text(second, 0, 29, style);
        }
    }
}
