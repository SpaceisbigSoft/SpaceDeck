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
/// <param name="CoversReadings">No place was free: more than a few pixels of a sensor's line run through it.</param>
public readonly record struct RangePlace(RangeBox Box, int Index, RangeLeader? Leader = null, bool CoversReadings = false);

public readonly record struct RangeLeader(double FromX, double FromY, double ToX, double ToY);

/// <summary>
/// Finds places for a chart's texts, one after the other: never on another text, on free ground before a sensor's line, and
/// as near as that allows to the point or limit they belong to.
/// </summary>
/// <param name="headLine">Room above the plot for a limit's words, when the plot is full; null = none.</param>
/// <param name="lines">The sensors' lines, which a text must not hide.</param>
/// <param name="limits">Heights of the dashed lines at the limits.</param>
/// <param name="marks">Where a crash or an alert has its upright line.</param>
/// <param name="taken">What must stay free as well: the symbols and words that are there already, the dots.</param>
public sealed class RangeTextPlacer(
    RangeBox plot, RangeBox? headLine, IReadOnlyList<RangeInk> lines, IReadOnlyList<double> limits, IReadOnlyList<double> marks, IEnumerable<RangeBox> taken)
{
    /// <summary>So many units of a line may go under the thin edge of a text's letters.</summary>
    public const double FewUnits = 6;

    /// <summary>Between a point and its text.</summary>
    private const double Gap = 6;

    // What a place costs. Thirty units further away weigh as much as one of a reading.
    private const double PerUnitOfReading = 3;
    private const double PerUnitOfOther = 0.25;
    private const double PerUnitAway = 0.1;

    /// <summary>A text moves only for a place that is so much better, so that it doesn't jump to and fro while readings come in.</summary>
    private const double WorthAMove = 6;

    /// <summary>What the room above the plot costs: as much as a place 60 units from the limit.</summary>
    private const double AboveThePlot = 12;

    // Half a text's height is one step. A peak's text at the other end of the chart would be taken for another point's;
    // a limit's names its value, so it may stand anywhere.
    private const int PeakSteps = 11;
    private const int LimitSteps = 24;

    /// <summary>Where along its line a limit's words may stand, from the left (0) to the right end (1), the best first.</summary>
    private static readonly double[] Shares = [1, 0, 0.5, 0.25, 0.75, 0.125, 0.875, 0.375, 0.625];

    private readonly List<RangeBox> _taken = [.. taken];

    /// <summary>A place for the text at a line's highest point. Null = none is free: the dot alone then says where it was.</summary>
    /// <param name="kept">The place the text has now, or −1.</param>
    public RangePlace? PlacePeak(double x, double y, double width, double height, int kept = -1)
    {
        var lefts = new[] { Math.Clamp(x - (width / 2), plot.Left, Math.Max(plot.Left, plot.Right - width)), x + Gap + 2, x - Gap - 2 - width };
        return Take(4 + (PeakSteps * 6), index =>
        {
            // Above, right, left, below; then the same in steps further up and down.
            var (column, up, down) = index switch
            {
                0 => (0, 0, -1),
                1 or 2 => (index, -1, -1),
                3 => (0, -1, 0),
                _ => ((index - 4) % 3, (index - 4) % 6 < 3 ? (index - 4) / 6 : -1, (index - 4) % 6 < 3 ? -1 : (index - 4) / 6),
            };
            var top = up >= 0 ? y - Gap - height - (up * height / 2)
                : down >= 0 ? y + Gap + (down * height / 2)
                : Math.Clamp(y - (height / 2), plot.Top, Math.Max(plot.Top, plot.Bottom - height));
            var box = new RangeBox(lefts[column], top, width, height);
            var (toX, toY) = (Math.Clamp(x, box.Left, box.Right), Math.Clamp(y, box.Top, box.Bottom));
            var away = Math.Sqrt(((toX - x) * (toX - x)) + ((toY - y) * (toY - y)));
            var share = away <= 2 * Gap ? 0 : (Gap - 1) / away; // from the edge of the dot
            RangeLeader? leader = away <= 2 * Gap ? null : new RangeLeader(x + ((toX - x) * share), y + ((toY - y) * share), toX, toY);
            return (box, away * PerUnitAway, leader);
        }, kept, isNeeded: false);
    }

    /// <summary>
    /// A place for the words of a limit, the highest one first (they mostly stand above their line): at its line, else further up or down, else above the plot. When everything is full,
    /// the place with the least below it. Null = other texts leave no room.
    /// </summary>
    public RangePlace? PlaceLimit(double y, double width, double height, int kept = -1)
    {
        return Take(Shares.Length * ((2 * LimitSteps) + 1), index =>
        {
            var column = index % Shares.Length;
            var left = plot.Left + 4 + ((plot.Width - width - 4) * Shares[column]);
            var (row, side) = (index / Shares.Length / 2, column * 0.2);
            if (row == LimitSteps)
            {
                return headLine is not { } head || height > head.Height ? default
                    : (new RangeBox(left, head.Top + ((head.Height - height) / 2), width, height), AboveThePlot + side, null);
            }

            var isAbove = index / Shares.Length % 2 == 0;
            var box = new RangeBox(left, isAbove ? y - height - 1 - (row * height / 2) : y + 2 + (row * height / 2), width, height);
            var from = isAbove ? box.Bottom : box.Top;
            var away = Math.Abs(y - from);

            // Right at another limit's line it would seem to be about that one.
            var other = limits.Any(l => Math.Abs(l - y) > 1 && l > box.Top - 6 && l < box.Bottom + 6) ? 2 : 0;
            return (box, (away * 2 * PerUnitAway) + side + other, away <= 4 ? null : new RangeLeader(left + 8, y, left + 8, from));
        }, kept, isNeeded: true);
    }

    /// <param name="placeAt">A place, what its distance costs, and the line that leads to it.</param>
    private RangePlace? Take(int count, Func<int, (RangeBox Box, double Cost, RangeLeader? Leader)> placeAt, int kept, bool isNeeded)
    {
        // A free place always wins over one on a line, whatever it costs.
        (RangePlace? Place, double Cost) free = (null, double.MaxValue);
        (RangePlace? Place, double Cost) covering = (null, double.MaxValue);
        for (var i = 0; i < count; i++)
        {
            var (box, cost, leader) = placeAt(i);
            if (i == kept)
            {
                cost -= WorthAMove;
            }

            if (cost >= free.Cost
                || box.Width <= 0
                || !(plot.Contains(box) || (headLine is { } head && head.Contains(box)))
                || _taken.Exists(box.Overlaps)
                || (leader is { } way && Along(way).Any(b => _taken.Exists(b.Overlaps))))
            {
                continue;
            }

            var readings = 0.0;
            foreach (var line in lines)
            {
                readings += line.In(box);
            }

            var covers = readings > FewUnits;
            cost += (readings * PerUnitOfReading)
                + (limits.Count(l => l > box.Top && l < box.Bottom) * box.Width * PerUnitOfOther)
                + (marks.Count(m => plot.Contains(box) && m > box.Left && m < box.Right) * box.Height * PerUnitOfOther);

            if (cost < (covers ? covering.Cost : free.Cost))
            {
                (covers ? ref covering : ref free) = (new RangePlace(box, i, leader, covers), cost);
            }
        }

        var best = free.Place ?? (isNeeded ? covering.Place : null);
        if (best is { } place)
        {
            _taken.Add(place.Box);
            _taken.AddRange(place.Leader is { } leader ? Along(leader) : []);
        }

        return best;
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
