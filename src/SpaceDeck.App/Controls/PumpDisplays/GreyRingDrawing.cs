using System.Windows;
using System.Windows.Media;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Controls;

/// <summary>
/// "Grey ring": everything this design looks like is in this file. A wide arch with a ruler for the main reading and a
/// straight ruler for each other one: white marks for the peaks, colour only for limits and trouble.
/// </summary>
internal sealed class GreyRingDrawing : IPumpDisplayDrawing
{
    private static readonly Brush Ground = PumpDisplayPen.Colour(0x0C, 0x0F, 0x12);
    private static readonly Brush Track = PumpDisplayPen.Colour(0x39, 0x43, 0x4E);
    private static readonly Brush Normal = PumpDisplayPen.Colour(0xC9, 0xD1, 0xDC);
    private static readonly Brush Ink = PumpDisplayPen.Colour(0xF5, 0xF7, 0xFA);
    private static readonly Brush Muted = PumpDisplayPen.Colour(0xBD, 0xC8, 0xD5);
    private static readonly Brush Scale = PumpDisplayPen.Colour(0xD8, 0xE0, 0xE9);
    private static readonly Brush Warning = PumpDisplayPen.Colour(0xFF, 0xB7, 0x2B);
    private static readonly Brush Critical = PumpDisplayPen.Colour(0xFF, 0x49, 0x49);

    private const double Left = 16;
    private const double Right = 464;

    public Brush Background => Ground;

    public void Draw(PumpDisplayPen pen, PumpDisplayModel model)
    {
        DrawArch(pen, model.Main);
        DrawLineUnderIt(pen, model);
        for (var i = 0; i < model.Others.Count; i++)
        {
            DrawRow(pen, model.Others[i], 272 + (76 * i) + (38 * (3 - model.Others.Count))); // fewer rows stand in the middle
        }
    }

    private static void DrawArch(PumpDisplayPen pen, PumpDisplayValue main)
    {
        var centre = new Point(240, 227);
        const double radius = 196;
        const double thickness = 30;
        static double Angle(double share) => 190 + (160 * share);

        pen.Arc(centre, radius, Angle(0), Angle(1), Track, thickness);
        pen.Arc(centre, radius, Angle(0), Angle(main.Fraction), Fill(main.State), thickness);
        for (var i = 1; i < 20; i++)
        {
            var isTenth = i % 2 == 0;
            pen.Tick(centre, Angle(i / 20.0), i == 10 ? 190 : isTenth ? 194 : 202, 212, Ground, isTenth ? 4 : 3);
        }

        foreach (var (limit, colour) in Limits(main))
        {
            pen.Tick(centre, Angle(limit), 173, 214, Ground, 12);
            pen.Tick(centre, Angle(limit), 173, 214, colour, 7);
        }

        if (main.Peak is { } peak)
        {
            pen.Tick(centre, Angle(peak), 169, 192, Ground, 12);
            pen.Tick(centre, Angle(peak), 169, 192, Ink, 5);
        }

        pen.Mark(main.State, Fill(main.State), Left, 16, 52);
        pen.Text($"{main.Name} {main.Unit}", 240, 94, 34, FontWeights.SemiBold, Muted, TextAlignment.Center, room: 150);
        pen.Text(main.Number, 240, 202, 132, FontWeights.Bold, Ink, TextAlignment.Center, room: 240);
    }

    /// <summary>The ends of the scale, and between them the peak or why there is no reading.</summary>
    private static void DrawLineUnderIt(PumpDisplayPen pen, PumpDisplayModel model)
    {
        const double baseline = 230;
        const double size = 26;
        var main = model.Main;
        var minimum = pen.Text(main.MinimumText, Left, baseline, size, FontWeights.Normal, Scale);
        var maximum = pen.Text(main.MaximumText, Right, baseline, size, FontWeights.Normal, Scale, TextAlignment.Right);
        if (main.PeakText.Length > 0)
        {
            const string word = "Peak ";
            var wordWidth = pen.WidthOf(word, size, FontWeights.Normal);
            var x = 240 - ((wordWidth + pen.WidthOf(main.PeakText, size, FontWeights.SemiBold)) / 2);
            pen.Text(word, x, baseline, size, FontWeights.Normal, Muted);
            pen.Text(main.PeakText, x + wordWidth, baseline, size, FontWeights.SemiBold, Ink);
        }

        if (model.Notice.Length == 0)
        {
            return;
        }

        // Clear of the scale's ends. With a date it is too long for one line: the first half goes up under the dash.
        var room = 2 * (240 - Left - Math.Max(minimum, maximum) - 12);
        var since = model.Notice.IndexOf(" since ", StringComparison.Ordinal);
        var last = model.Notice;
        if (since > 0 && pen.WidthOf(last, size, FontWeights.Normal) > room)
        {
            pen.Text(last[..since], 240, 200, size, FontWeights.Normal, Ink, TextAlignment.Center, room);
            last = last[(since + 1)..];
        }

        pen.Text(last, 240, baseline, size, FontWeights.Normal, Ink, TextAlignment.Center, room);
    }

    /// <param name="baseline">Of the name and value; the ruler's middle is 25 below.</param>
    private static void DrawRow(PumpDisplayPen pen, PumpDisplayValue row, double baseline)
    {
        const double start = 54;
        const double width = 338;
        var middle = baseline + 25;

        var name = pen.Text(row.Name, Left, baseline, 28, FontWeights.Normal, Muted);
        pen.Mark(row.State, Fill(row.State), Left + name + 10, baseline - 22, 24);
        pen.Text(row.Number, 396, baseline, 36, FontWeights.Bold, Ink, TextAlignment.Right, room: 180);
        pen.Text(row.Unit, 406, baseline, 26, FontWeights.Normal, Muted, room: 58);
        if (!row.HasScale)
        {
            return;
        }

        pen.Text(row.MinimumText, Left, middle + 8.5, 24, FontWeights.Normal, Scale, room: 28);
        pen.Text(row.MaximumText, Right, middle + 8.5, 24, FontWeights.Normal, Scale, TextAlignment.Right, room: 62);
        pen.Box(Track, start, middle - 7, width, 14);
        pen.Box(Fill(row.State), start, middle - 7, width * row.Fraction, 14);
        for (var i = 1; i < 10; i++)
        {
            var top = i == 5 ? 0 : 2;
            pen.Box(Ground, start + (width * i / 10) - 1.5, middle + top, 3, 7 - top);
        }

        // Peaks come in from above, limits from below, so two close together stay apart.
        if (row.Peak is { } peak)
        {
            pen.Box(Ground, start + (width * peak) - 6, middle - 14, 12, 13);
            pen.Box(Ink, start + (width * peak) - 2.5, middle - 14, 5, 13);
        }

        foreach (var (limit, _) in Limits(row))
        {
            pen.Box(Ground, start + (width * limit) - 6, middle + 1, 12, 14);
        }

        foreach (var (limit, colour) in Limits(row))
        {
            pen.Box(colour, start + (width * limit) - 3.5, middle + 1, 7, 14);
        }
    }

    private static IEnumerable<(double At, Brush Colour)> Limits(PumpDisplayValue value)
    {
        if (value.Warning is { } warning)
        {
            yield return (warning, Warning);
        }

        if (value.Critical is { } critical)
        {
            yield return (critical, Critical);
        }
    }

    private static Brush Fill(PumpDisplayState state) =>
        state switch { PumpDisplayState.Critical => Critical, PumpDisplayState.Warning => Warning, _ => Normal };
}
