namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>A hot place in a <see cref="HeatField"/>: its temperature and how far the warmth reaches.</summary>
internal readonly record struct HeatPeak(double X, double Y, double Heat, double Reach);

/// <summary>A line of equal temperature.</summary>
internal readonly record struct HeatLine(ArtPath Path, bool IsClosed, ArtPoint Centre);

/// <summary>A map of the warmth around one or two peaks on the 480 × 480 square, and its lines of equal temperature.</summary>
internal sealed class HeatField
{
    private const int Step = 16;
    private const int Side = 35; // points per row, from two cells outside the square to two on the other side
    private const double Origin = -32;

    private readonly double _ambient;
    private readonly (double X, double Y) _drift;
    private readonly HeatPeak[] _peaks;
    private double[]? _made;

    /// <param name="ambient">The temperature far away.</param>
    /// <param name="seconds">Lets the outer lines wander a little; the peaks stay.</param>
    public HeatField(double ambient, double seconds, params HeatPeak[] peaks)
    {
        _ambient = ambient;
        _drift = (6 * Math.Sin(seconds * 0.62), 6 * Math.Sin(seconds * 0.47));

        // The peaks where the wave below has carried them, so that they show at their own places.
        _peaks = [.. peaks.Select(q => Waved(q.X, q.Y) is var w ? q with { X = w.X, Y = w.Y } : q)];
    }

    private double[] Grid => _made ??= [.. Enumerable.Range(0, Side * Side).Select(i => At(Origin + (i % Side * Step), Origin + (i / Side * Step)))];

    public double At(double x, double y)
    {
        var (u, v) = Waved(x, y);
        var sum = 0d;
        foreach (var peak in _peaks)
        {
            var (dx, dy) = ((u - peak.X) / 1.12, v - peak.Y);
            var q = ((dx * dx) + (dy * dy)) / (peak.Reach * peak.Reach);
            var part = Math.Max(0, peak.Heat - _ambient) / (1 + (q * Math.Sqrt(q)));
            var square = part * part;
            sum += square * square * square * square;
        }

        return _ambient + Math.Sqrt(Math.Sqrt(Math.Sqrt(sum))); // nearly the warmer one, with a soft saddle between them
    }

    /// <summary>The lines at this temperature, those that leave the map first.</summary>
    public IReadOnlyList<HeatLine> Lines(double level)
    {
        var grid = Grid;

        // Each cell joins the two sides the line crosses (a saddle all four); side 2n goes right from point n, 2n + 1 down.
        var joins = new Dictionary<int, (int A, int B)>();
        void Join(int a, int b)
        {
            joins[a] = joins.TryGetValue(a, out var j) ? (j.A, b) : (b, -1);
            joins[b] = joins.TryGetValue(b, out var k) ? (k.A, a) : (a, -1);
        }

        for (var row = 0; row < Side - 1; row++)
        {
            for (var column = 0; column < Side - 1; column++)
            {
                var n = (row * Side) + column;
                var (a, b, c, d) = (grid[n] > level, grid[n + 1] > level, grid[n + Side] > level, grid[n + Side + 1] > level);
                if (a == b && b == c && c == d)
                {
                    continue;
                }

                var (top, left, bottom, right) = (2 * n, (2 * n) + 1, 2 * (n + Side), (2 * (n + 1)) + 1);
                if (a == d && b == c)
                {
                    Join(top, a ? right : left);
                    Join(bottom, a ? left : right);
                    continue;
                }

                var first = a != b ? top : b != d ? right : bottom;
                var last = a != c ? left : c != d ? bottom : right;
                Join(first, last);
            }
        }

        var lines = new List<HeatLine>();
        foreach (var start in joins.Where(j => j.Value.B < 0).Select(j => j.Key).Concat(joins.Keys).ToArray())
        {
            if (!joins.TryGetValue(start, out var ends))
            {
                continue;
            }

            var points = new List<ArtPoint>();
            var (isClosed, before, at) = (ends.B >= 0, -1, start);
            while (joins.Remove(at, out var next))
            {
                var point = Exact(at, level);
                if (points.Count == 0 || Distance(points[^1], point) > 6)
                {
                    points.Add(point);
                }

                (before, at) = (at, next.A != before ? next.A : next.B);
            }

            if (isClosed && points.Count > 1 && Distance(points[^1], points[0]) <= 6)
            {
                points.RemoveAt(points.Count - 1);
            }

            if (points.Count > 3)
            {
                lines.Add(new(Smooth(points, isClosed), isClosed, new(points.Average(q => q.X), points.Average(q => q.Y))));
            }
        }

        return lines;
    }

    /// <summary>A slow wave in the map, so that the rings aren't exact ellipses.</summary>
    private (double X, double Y) Waved(double x, double y) =>
        (x + (9 * Math.Sin((y + 60) / 62)) + (_drift.X * Math.Sin((y + 20) / 71)),
            y + (7 * Math.Sin((x - 30) / 55)) + (_drift.Y * Math.Cos(x / 83)));

    /// <summary>The place on the line nearest to where it crosses this side of a cell.</summary>
    private ArtPoint Exact(int side, double level)
    {
        var n = side / 2;
        var other = side % 2 == 0 ? n + 1 : n + Side;
        var share = (level - Grid[n]) / (Grid[other] - Grid[n]);
        var x = Origin + (((n % Side) + (side % 2 == 0 ? share : 0)) * Step);
        var y = Origin + ((Math.Floor(n / (double)Side) + (side % 2 == 0 ? 0 : share)) * Step);
        var here = At(x, y);
        var (gx, gy) = ((At(x + 0.5, y) - here) * 2, (At(x, y + 0.5) - here) * 2);
        var steep = (gx * gx) + (gy * gy);
        if (steep < 1e-6)
        {
            return new(x, y);
        }

        var far = (level - here) / steep;
        var length = Math.Abs(far) * Math.Sqrt(steep);
        far *= length > 6 ? 6 / length : 1;
        return new(x + (far * gx), y + (far * gy));
    }

    /// <summary>A curve through all points, its direction at each the one between its neighbours.</summary>
    private static ArtPath Smooth(List<ArtPoint> points, bool isClosed)
    {
        var count = points.Count;
        ArtPoint Point(int i) => isClosed ? points[(i + count) % count] : points[Math.Clamp(i, 0, count - 1)];
        var path = new ArtPath().MoveTo(points[0].X, points[0].Y);
        for (var i = 0; i < (isClosed ? count : count - 1); i++)
        {
            var (before, a, b, after) = (Point(i - 1), Point(i), Point(i + 1), Point(i + 2));
            path.CubicTo(a.X + ((b.X - before.X) / 6), a.Y + ((b.Y - before.Y) / 6), b.X - ((after.X - a.X) / 6), b.Y - ((after.Y - a.Y) / 6), b.X, b.Y);
        }

        return isClosed ? path.Close() : path;
    }

    private static double Distance(ArtPoint a, ArtPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
