using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Controls;

/// <summary>
/// "Colour ring": everything this design looks like is in this file. An open ring with its warning and critical zones, a
/// strip for trouble whose place stays empty otherwise, and a bar for each other reading.
/// </summary>
internal sealed class ColourRingDrawing : IPumpDisplayDrawing
{
    private static readonly Brush Ground = PumpDisplayPen.Colour(0x0B, 0x12, 0x20);
    private static readonly Brush Track = PumpDisplayPen.Colour(0x1E, 0x2E, 0x47);
    private static readonly Brush Rule = PumpDisplayPen.Colour(0x28, 0x39, 0x54);
    private static readonly Brush MainFill = PumpDisplayPen.Colour(0x3B, 0x9E, 0xFF);
    private static readonly Brush OtherFill = PumpDisplayPen.Colour(0x1D, 0xC7, 0xC0);
    private static readonly Brush Ink = PumpDisplayPen.Colour(0xFF, 0xFF, 0xFF);
    private static readonly Brush Label = PumpDisplayPen.Colour(0xC8, 0xD6, 0xE8);
    private static readonly Brush Muted = PumpDisplayPen.Colour(0x9B, 0xB0, 0xCA);
    private static readonly Brush Warning = PumpDisplayPen.Colour(0xF5, 0xA6, 0x23);
    private static readonly Brush WarningZone = PumpDisplayPen.Colour(0x69, 0x45, 0x10);
    private static readonly Brush WarningStrip = PumpDisplayPen.Colour(0x2B, 0x1F, 0x09);
    private static readonly Brush Critical = PumpDisplayPen.Colour(0xEF, 0x44, 0x44);
    private static readonly Brush CriticalZone = PumpDisplayPen.Colour(0x6E, 0x1D, 0x24);
    private static readonly Brush CriticalStrip = PumpDisplayPen.Colour(0x3A, 0x10, 0x16);
    private static readonly Brush NoticeStrip = PumpDisplayPen.Colour(0x18, 0x23, 0x36);

    private const double Left = 16;
    private const double Right = 464;
    private const double Width = Right - Left;

    /// <summary>Between two texts on one line.</summary>
    private const double Gap = 12;

    public Brush Background => Ground;

    public void Draw(PumpDisplayPen pen, PumpDisplayModel model)
    {
        DrawRing(pen, model.Main);
        pen.Text(model.Main.Name, Left, 46, 30, FontWeights.SemiBold, Label);
        if (model.Alert is { } alert)
        {
            pen.Mark(alert.State, Fill(alert.State, Warning), 416, 16, 48);
            DrawStrip(pen, alert.Text, alert.State == PumpDisplayState.Critical ? CriticalStrip : WarningStrip, Fill(alert.State, Warning));
        }
        else if (model.Notice.Length > 0)
        {
            DrawStrip(pen, model.Notice, NoticeStrip, Muted);
        }

        pen.Box(Rule, Left, 274, Width, 3);
        for (var i = 0; i < model.Others.Count; i++)
        {
            DrawRow(pen, model.Others[i], 309 + (65 * i) + (32.5 * (3 - model.Others.Count))); // fewer rows stand in the middle
        }
    }

    private static void DrawRing(PumpDisplayPen pen, PumpDisplayValue main)
    {
        var centre = new Point(240, 177);
        const double radius = 147;
        const double thickness = 26;
        static double Angle(double share) => 165 + (210 * share);

        pen.Arc(centre, radius, Angle(0), Angle(1), Track, thickness);
        foreach (var (from, to, zone, edge) in Zones(main))
        {
            pen.Arc(centre, radius, Angle(from), Angle(to), zone, thickness);
            pen.Arc(centre, 157, Angle(from), Angle(to), edge, 6);
            pen.Tick(centre, Angle(from), 134, 160.5, Ground, 3);
        }

        pen.Arc(centre, radius, Angle(0), Angle(main.Fraction), Fill(main.State, MainFill), thickness);
        foreach (var (from, _, _, _) in Zones(main))
        {
            pen.Tick(centre, Angle(from), 153, 161, Ground, 3); // a passed limit stays readable
        }

        pen.Text(main.Number, 240, 184, 122, FontWeights.Bold, Ink, TextAlignment.Center, room: 212);
        pen.Text(main.Unit, 240, 218, 28, FontWeights.SemiBold, Muted, TextAlignment.Center);
        pen.Text(main.MinimumText, 74, 217, 26, FontWeights.SemiBold, Muted, TextAlignment.Right, room: 58);
        pen.Text(main.MaximumText, 406, 217, 26, FontWeights.SemiBold, Muted, room: 58);
    }

    private static void DrawStrip(PumpDisplayPen pen, string text, Brush background, Brush edge)
    {
        pen.Box(background, Left, 230, Width, 38);
        pen.Box(edge, Left, 230, 6, 38);
        pen.Text(text, 240, 257, 26, FontWeights.SemiBold, Ink, TextAlignment.Center, room: 424);
    }

    /// <param name="baseline">Of its texts; the bar is 11 below.</param>
    private static void DrawRow(PumpDisplayPen pen, PumpDisplayValue row, double baseline)
    {
        var name = pen.Text(row.Name.ToUpperInvariant(), Left, baseline, 28, FontWeights.SemiBold, Label);
        pen.Mark(row.State, Fill(row.State, OtherFill), Left + name + 8, baseline - 22, 24);

        // The value stands left of its "/ 3,620 RPM", however wide that is.
        var end = row.HasScale ? $"/ {row.MaximumText} {row.Unit}" : row.Unit;
        var valueRight = Right - pen.Text(end, Right, baseline, 26, FontWeights.SemiBold, Muted, TextAlignment.Right) - Gap;
        pen.Text(row.Number, valueRight, baseline, 40, FontWeights.Bold, Ink, TextAlignment.Right, room: valueRight - (Left + name + 32 + Gap));
        if (!row.HasScale)
        {
            return;
        }

        var top = baseline + 11;
        pen.Box(Track, Left, top, Width, 14);
        foreach (var (from, to, zone, edge) in Zones(row))
        {
            pen.Box(zone, Left + (Width * from), top, Width * (to - from), 14);
            pen.Box(edge, Left + (Width * from), top, Width * (to - from), 5);
            pen.Box(Ground, Left + (Width * from) - 1.5, top, 3, 14);
        }

        pen.Box(Fill(row.State, OtherFill), Left, top, Width * row.Fraction, 14);
        foreach (var (from, _, _, _) in Zones(row))
        {
            pen.Box(Ground, Left + (Width * from) - 1.5, top, 3, 5);
        }
    }

    /// <summary>From the warning limit to the critical one, and from there to the end; either may be missing.</summary>
    private static IEnumerable<(double From, double To, Brush Zone, Brush Edge)> Zones(PumpDisplayValue value)
    {
        if (value.Warning is { } warning)
        {
            yield return (warning, value.Critical ?? 1, WarningZone, Warning);
        }

        if (value.Critical is { } critical)
        {
            yield return (critical, 1, CriticalZone, Critical);
        }
    }

    private static Brush Fill(PumpDisplayState state, Brush normal) =>
        state switch { PumpDisplayState.Critical => Critical, PumpDisplayState.Warning => Warning, _ => normal };
}
