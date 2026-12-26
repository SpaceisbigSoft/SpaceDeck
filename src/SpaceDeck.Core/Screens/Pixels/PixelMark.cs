using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// The sign on a growing display while something is wrong: the app's triangle or octagon, or a "?" while all readings or
/// the cooler's own are missing. The pictures change with an alarm too, but nobody can know that lightning over a volcano means one.
/// </summary>
internal static class PixelMark
{
    /// <summary>Of 480, and the free room below it.</summary>
    private const double Size = 76, Below = 20;

    /// <summary>The dark rim that holds it off a bright picture, in 24ths of the size as all shapes here.</summary>
    private const double Rim = 1.6;

    private static readonly (double X, double Y)[] Triangle = [(12, 3), (22, 21), (2, 21)];
    private static readonly (double X, double Y)[] Octagon = [(7.5, 1.5), (16.5, 1.5), (22.5, 7.5), (22.5, 16.5), (16.5, 22.5), (7.5, 22.5), (1.5, 16.5), (1.5, 7.5)];
    private static readonly (double X, double Y)[][] Exclamation = [[(12, 9.5), (12, 14.2)], [(12, 17.9), (12, 18)]];
    private static readonly (double X, double Y)[][] CriticalExclamation = [[(12, 6.5), (12, 13)], [(12, 17.2), (12, 17.3)]]; // in the octagon's middle
    private static readonly (double X, double Y)[][] Question =
    [
        [(8.7, 9.3), (9.1, 7.6), (10.3, 6.5), (12, 6.1), (13.8, 6.5), (15, 7.7), (15.2, 9.3), (14.4, 10.8), (12.7, 12), (12, 13.2), (12, 14.2)],
        [(12, 17.8), (12, 17.9)],
    ];

    /// <summary>Nothing for <see cref="PumpDisplayState.Normal"/>.</summary>
    /// <param name="bgra">An upright picture, the top row first.</param>
    public static void Draw(byte[] bgra, int width, int height, PumpDisplayState state)
    {
        if (state == PumpDisplayState.Normal)
        {
            return;
        }

        var unit = Math.Min(width, height) / PumpDisplayModel.Units;
        var scale = Size * unit / 24; // pixels to a 24th
        var (left, top) = ((width / 2d) - (12 * scale), height - (Below * unit) - (24 * scale));
        Rgba plate = state switch { PumpDisplayState.Warning => ArtPalette.Warning(Rgba.Black), PumpDisplayState.Critical => ArtPalette.Critical(Rgba.Black), _ => "#D5DAE1" };
        Rgba dark = "#140F08";
        var lines = state switch { PumpDisplayState.Warning => Exclamation, PumpDisplayState.Critical => CriticalExclamation, _ => Question };
        for (var y = Math.Max(0, (int)(top - (3 * scale))); y < height; y++)
        {
            for (var x = Math.Max(0, (int)(left - (3 * scale))); x < Math.Min(width, left + (27 * scale)); x++)
            {
                var (px, py) = ((x + 0.5 - left) / scale, (y + 0.5 - top) / scale);
                var edge = state switch
                {
                    PumpDisplayState.Warning => Outside(Triangle, px, py) - 1, // rounded, as the app draws it
                    PumpDisplayState.Critical => Outside(Octagon, px, py),
                    _ => Math.Sqrt(((px - 12) * (px - 12)) + ((py - 12) * (py - 12))) - 10.5,
                };
                var rim = Cover(edge - Rim);
                if (rim <= 0)
                {
                    continue;
                }

                var at = ((y * width) + x) * 4;
                Mix(at, dark, 0.8 * rim);
                Mix(at, plate, Cover(edge));
                Mix(at, dark, Cover(lines.Min(l => Away(l, px, py)) - 1.3));
            }
        }

        double Cover(double away) => Math.Clamp(0.5 - (away * scale), 0, 1);

        void Mix(int at, Rgba colour, double share)
        {
            bgra[at] = (byte)Math.Round(bgra[at] + (((colour.B * 255) - bgra[at]) * share));
            bgra[at + 1] = (byte)Math.Round(bgra[at + 1] + (((colour.G * 255) - bgra[at + 1]) * share));
            bgra[at + 2] = (byte)Math.Round(bgra[at + 2] + (((colour.R * 255) - bgra[at + 2]) * share));
        }
    }

    /// <summary>How far a point is outside a convex shape whose corners go round clockwise; below 0 inside.</summary>
    private static double Outside((double X, double Y)[] corners, double x, double y)
    {
        var most = double.MinValue;
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            most = Math.Max(most, (((x - a.X) * dy) - ((y - a.Y) * dx)) / Math.Sqrt((dx * dx) + (dy * dy)));
        }

        return most;
    }

    private static double Away((double X, double Y)[] line, double x, double y)
    {
        var least = double.MaxValue;
        for (var i = 1; i < line.Length; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var t = Math.Clamp((((x - a.X) * dx) + ((y - a.Y) * dy)) / ((dx * dx) + (dy * dy)), 0, 1);
            var (ex, ey) = (x - a.X - (t * dx), y - a.Y - (t * dy));
            least = Math.Min(least, Math.Sqrt((ex * ex) + (ey * ey)));
        }

        return least;
    }
}
