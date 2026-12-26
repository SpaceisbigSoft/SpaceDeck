namespace SpaceDeck.Core.History;

/// <summary>Where a line is drawn, column by column: a quick answer to "how much of it would a text here cover", however many points it has.</summary>
public sealed class RangeInk
{
    private readonly RangeBox _plot;

    /// <summary>The line's highest and lowest place in each column of one unit; NaN = not there.</summary>
    private readonly double[] _tops;
    private readonly double[] _bottoms;

    private RangeInk(RangeBox plot)
    {
        _plot = plot;
        _tops = new double[Math.Max(1, (int)Math.Ceiling(plot.Width))];
        _bottoms = new double[_tops.Length];
        Array.Fill(_tops, double.NaN);
        Array.Fill(_bottoms, double.NaN);
    }

    public static RangeInk Of(RangeLineData line, RangeBox plot, long fromUnixMs, long toUnixMs, RangeScale scale)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(scale);
        var ink = new RangeInk(plot);
        var points = line.Line.Points;
        var (first, last) = line.Around(fromUnixMs, toUnixMs);
        foreach (var (start, end) in line.Runs)
        {
            var from = Math.Max(start, first);
            for (var i = from; i < end && i <= last; i++)
            {
                var (x, y) = At(points[i]);
                var (nextX, nextY) = i + 1 < end && i < last ? At(points[i + 1]) : (x, y);
                if (nextX > x || i == from) // the last one is already the end of the piece before it
                {
                    ink.Add(x, y, nextX, nextY);
                }
            }
        }

        return ink;

        (double X, double Y) At(HistoryPoint point) => (
            plot.Left + ((point.AtUnixMs - fromUnixMs) / (double)(toUnixMs - fromUnixMs) * plot.Width),
            plot.Bottom - (scale.PositionOf(point.Average) * plot.Height));
    }

    /// <summary>How much of the line lies in a box, in units: a flat piece counts by its length, a steep one by its height.</summary>
    public double In(RangeBox box)
    {
        var covered = 0.0;
        var last = Math.Min(_tops.Length - 1, (int)Math.Ceiling(box.Right - _plot.Left) - 1);
        for (var i = Math.Max(0, (int)Math.Floor(box.Left - _plot.Left)); i <= last; i++)
        {
            // A line is a bit thicker than its middle. NaN is never true.
            if (_tops[i] - 1 < box.Bottom && _bottoms[i] + 1 > box.Top)
            {
                covered += Math.Max(1, Math.Min(box.Bottom, _bottoms[i]) - Math.Max(box.Top, _tops[i]));
            }
        }

        return covered;
    }

    private void Add(double x, double y, double nextX, double nextY)
    {
        var last = Math.Min(_tops.Length - 1, (int)Math.Floor(nextX - _plot.Left));
        for (var i = Math.Max(0, (int)Math.Floor(x - _plot.Left)); i <= last; i++)
        {
            double YAt(double at) => nextX <= x ? y : y + ((nextY - y) * Math.Clamp((at - x) / (nextX - x), 0, 1));
            var (a, b) = (YAt(_plot.Left + i), YAt(_plot.Left + i + 1));
            _tops[i] = Math.Min(double.IsNaN(_tops[i]) ? a : _tops[i], Math.Min(a, b));
            _bottoms[i] = Math.Max(double.IsNaN(_bottoms[i]) ? a : _bottoms[i], Math.Max(a, b));
        }
    }
}

/// <summary>Where a text goes.</summary>
/// <param name="Index">Which of the possible places that is.</param>
/// <param name="Leader">From what it belongs to, to the text: a thin line there, when it stands too far away to be understood without. Null = near enough.</param>
public readonly record struct RangePlace(RangeBox Box, int Index, RangeLeader? Leader = null);

public readonly record struct RangeLeader(double FromX, double FromY, double ToX, double ToY);

/// <summary>
/// Finds places for a chart's texts. A limit's words always stand at the same place (<see cref="PlaceLimits"/>). Those of the
/// highest points give way, one after the other: never on another text, on free ground before a sensor's line, and as near as
/// that allows to their point.
/// </summary>
/// <param name="lines">The sensors' lines, which a text must not hide.</param>
/// <param name="limits">Heights of the dashed lines at the limits.</param>
/// <param name="marks">Where a crash or an alert has its upright line.</param>
/// <param name="taken">What must stay free as well: the words that are there already, the dots.</param>
public sealed class RangeTextPlacer(
    RangeBox plot, IReadOnlyList<RangeInk> lines, IReadOnlyList<double> limits, IReadOnlyList<double> marks, IEnumerable<RangeBox> taken)
{
    /// <summary>So many units of a line may go under the thin edge of a text's letters.</summary>
    public const double FewUnits = 6;

    /// <summary>Between a point and its text.</summary>
    private const double Gap = 6;

    /// <summary>Between a limit's line and its words: the letters leave some room of their own.</summary>
    private const double LimitGap = 0.5;

    // What a place costs. Thirty units further away weigh as much as one of a reading.
    private const double PerUnitOfReading = 3;
    private const double PerUnitOfOther = 0.25;
    private const double PerUnitAway = 0.1;

    /// <summary>A text moves only for a place that is so much better, so that it doesn't jump to and fro while readings come in.</summary>
    private const double WorthAMove = 6;

    // Half a text's height is one step. A text at the other end of the chart would be taken for another point's.
    private const int Steps = 11;

    private readonly List<RangeBox> _taken = [.. taken];

    /// <summary>
    /// Where the words of the limits stand: at the plot's right edge, right under their line. It depends on nothing but the
    /// lines' heights: not on readings, marks or other texts. Words that would run into those of the line above stand right
    /// under these; words without room under their line stand above it.
    /// </summary>
    /// <param name="limits">The line's height and the words' width, the highest line first.</param>
    /// <returns>One per limit; null = the plot is too small for it.</returns>
    public static RangeBox?[] PlaceLimits(RangeBox plot, IReadOnlyList<(double Y, double Width)> limits, double height)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var boxes = new RangeBox?[limits.Count];
        var shown = Enumerable.Range(0, limits.Count).Where(i => limits[i].Width <= plot.Width).Take((int)(plot.Height / height)).ToArray();
        var tops = new double[shown.Length];
        for (var i = 0; i < tops.Length; i++)
        {
            tops[i] = Math.Max(limits[shown[i]].Y + LimitGap, i > 0 ? tops[i - 1] + height : plot.Top);
        }

        var bottom = plot.Bottom;
        for (var i = tops.Length - 1; i >= 0; i--)
        {
            if (tops[i] + height > bottom)
            {
                tops[i] = Math.Min(limits[shown[i]].Y - LimitGap, bottom) - height;
            }

            bottom = tops[i];
        }

        var top = plot.Top;
        for (var i = 0; i < tops.Length; i++)
        {
            top = Math.Max(top, tops[i]); // many limits in a low plot
            boxes[shown[i]] = new RangeBox(plot.Right - limits[shown[i]].Width, top, limits[shown[i]].Width, height);
            top += height;
        }

        return boxes;
    }

    /// <summary>A place for the text at a line's highest point. Null = none is free: the dot alone then says where it was.</summary>
    /// <param name="kept">The place the text has now, or −1.</param>
    public RangePlace? PlacePeak(double x, double y, double width, double height, int kept = -1)
    {
        var lefts = new[] { Math.Clamp(x - (width / 2), plot.Left, Math.Max(plot.Left, plot.Right - width)), x + Gap + 2, x - Gap - 2 - width };
        (RangePlace? Place, double Cost) best = (null, double.MaxValue);
        for (var i = 0; i < 4 + (Steps * 6); i++)
        {
            // Above, right, left, below; then the same in steps further up and down.
            var (column, up, down) = i switch
            {
                0 => (0, 0, -1),
                1 or 2 => (i, -1, -1),
                3 => (0, -1, 0),
                _ => ((i - 4) % 3, (i - 4) % 6 < 3 ? (i - 4) / 6 : -1, (i - 4) % 6 < 3 ? -1 : (i - 4) / 6),
            };
            var top = up >= 0 ? y - Gap - height - (up * height / 2)
                : down >= 0 ? y + Gap + (down * height / 2)
                : Math.Clamp(y - (height / 2), plot.Top, Math.Max(plot.Top, plot.Bottom - height));
            var box = new RangeBox(lefts[column], top, width, height);
            var (toX, toY) = (Math.Clamp(x, box.Left, box.Right), Math.Clamp(y, box.Top, box.Bottom));
            var away = Math.Sqrt(((toX - x) * (toX - x)) + ((toY - y) * (toY - y)));
            var share = away <= 2 * Gap ? 0 : (Gap - 1) / away; // from the edge of the dot
            RangeLeader? leader = away <= 2 * Gap ? null : new RangeLeader(x + ((toX - x) * share), y + ((toY - y) * share), toX, toY);
            var cost = (away * PerUnitAway) - (i == kept ? WorthAMove : 0);
            if (cost >= best.Cost || !plot.Contains(box) || _taken.Exists(box.Overlaps) || (leader is { } way && Along(way).Any(b => _taken.Exists(b.Overlaps))))
            {
                continue;
            }

            var readings = lines.Sum(l => l.In(box));
            cost += (readings * PerUnitOfReading)
                + (limits.Count(l => l > box.Top && l < box.Bottom) * box.Width * PerUnitOfOther)
                + (marks.Count(m => m > box.Left && m < box.Right) * box.Height * PerUnitOfOther);
            if (readings <= FewUnits && cost < best.Cost)
            {
                best = (new RangePlace(box, i, leader), cost);
            }
        }

        if (best.Place is { } place)
        {
            _taken.Add(place.Box);
            _taken.AddRange(place.Leader is { } leader ? Along(leader) : []);
        }

        return best.Place;
    }

    /// <summary>Small boxes along a line, to see what it would run through.</summary>
    private static IEnumerable<RangeBox> Along(RangeLeader leader)
    {
        var (x, y) = (leader.ToX - leader.FromX, leader.ToY - leader.FromY);
        var steps = (int)Math.Ceiling(Math.Max(Math.Abs(x), Math.Abs(y)) / 4);
        for (var i = 0; i < steps; i++)
        {
            yield return new RangeBox(leader.FromX + (x * i / steps) - 1, leader.FromY + (y * i / steps) - 1, 2, 2);
        }
    }
}
