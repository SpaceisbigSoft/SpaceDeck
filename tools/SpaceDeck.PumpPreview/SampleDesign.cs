using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.PumpPreview;

/// <summary>Not in the program: shows how a design is written, and tries every part of the canvas ("sample" in the preview tool).</summary>
public sealed class SampleDesign : IArtDesign
{
    private static readonly ArtPath Grid = ArtPath.Dots(new(0, 0, 480, 480), 24, 0.9);
    private static readonly ArtPath TopArc = ArtPath.Arc(240, 240, 214, 200, 340);

    public string Id => "sample";

    public string Name => "Sample";

    public string Group => "Opus";

    public int Order => 0;

    public IReadOnlyList<ArtColour> Colours { get; } =
    [
        new("background", "Background", "#0B1220"),
        new("cpu", "CPU", "#22D3EE"),
        new("gpu", "GPU", "#FB923C"),
        new("numbers", "Numbers", "#FFFFFF"),
    ];

    public ArtPaint Background(ArtPalette p) => ArtPaint.Radial(240, 200, 340,
        new(0, p.Follow("#16233B", "background")), new(1, p["background"]));

    public void Draw(IArtCanvas c, ArtModel m, ArtPalette p)
    {
        var ground = p["background"];
        var muted = p.Readable(p.Follow("#93A4BD", "numbers"), ground);
        c.Fill(Grid, p.Follow("#3B4D63", "background").Alpha(0.45));

        // The main reading: an arc that fills, in amber or red past a limit.
        var main = m.Main;
        var colour = ArtPalette.ForState(main.State, p["cpu"], ground);
        var tip = main.IsTrouble ? colour.Lighter(0.1) : p.Follow("#A5F3FC", "cpu");
        c.Arc(240, 240, 180, 150, 390, p.Follow("#16303D", "cpu"), ArtStroke.Round(22));
        if (main.HasValue)
        {
            var filled = ArtPath.Arc(240, 240, 180, 150, 150 + (240 * main.Fraction));
            var paint = ArtPaint.Linear(60, 0, 420, 0, new(0, colour), new(1, tip));
            var breath = m.Motion.Wave(5) + (1.5 * m.Motion.Pulse(main.State)); // 0 in a still picture
            c.Glow(filled, colour, 22, 26 + (6 * breath), Math.Min(0.8, 0.45 + (0.12 * breath)));
            c.Stroke(filled, paint, ArtStroke.Round(22));

            // A light that runs along the filled part, faster with the load, and fades at both ends.
            var run = m.Motion.CpuFlow % 1;
            var light = filled.Part(run - 0.05, run + 0.05);
            c.Stroke(light, Rgba.White.Alpha(0.5 * Math.Sin(Math.PI * run)), ArtStroke.Round(8));
        }

        c.Text(main.Name, 240, 160, new(ArtFont.InterSemiBold, 24, muted) { Anchor = ArtAnchor.Middle, Spacing = 3 });
        c.Runs(240, 268, ArtAnchor.Middle, 270,
            new(main.Number, new(ArtFont.InterBold, 132, p["numbers"]) { Spacing = -5 }),
            new(main.Unit, new(ArtFont.InterMedium, 40, colour), Dx: 8, Dy: -52));
        c.Mark(main.State, 224, 100, 32, colour);

        // One line for trouble or the clock.
        var line = m.Notice.Length > 0 ? m.Notice : m.Alert?.Text ?? $"{m.FullTime} · {m.Date}";
        c.Text(line, 240, 312, new(ArtFont.InterMedium, 22, m.Alert is { } a ? ArtPalette.ForState(a.State, muted, ground) : muted) { Anchor = ArtAnchor.Middle, MaxWidth = 280 });
        c.TextOnPath("SPACEDECK", TopArc, new(ArtFont.MonoBold, 14, muted) { Anchor = ArtAnchor.Middle, Spacing = 4 });

        // The graphics card with its history, when there is one.
        if (m.Gpu is { } gpu)
        {
            var own = ArtPalette.ForState(gpu.State, p["gpu"], ground);
            c.Runs(28, 440, ArtAnchor.Start, 190,
                new("GPU", new(ArtFont.FiraExtraBoldItalic, 26, own)),
                new(gpu.Number + (gpu.HasValue ? "°" : ""), new(ArtFont.InterLight, 60, p["numbers"]), Dx: 10));
            var past = m.Trace(m.GpuHistory, 18);
            for (var i = 0; i < past.Count; i++)
            {
                c.Rect(300 + (i * 9), 446 - (60 * past[i].Share), 6, 60 * past[i].Share,
                    ArtPaint.LinearInBox(0, 0, 0, 1, new(0, own), new(1, own.Alpha(0.3))), radius: 2);
            }
        }
    }
}
