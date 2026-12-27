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
/// Finds places for a chart's texts. A limit's words stand in the margin beside the plot (<see cref="PlaceLimits"/>). Those of the
/// highest points give way, one after the other: beside their point, never on another text, and on free ground before a
/// sensor's line where there is some.
/// </summary>
/// <param name="lines">The sensors' lines, which a text must not hide.</param>
/// <param name="taken">What must stay free as well: the words that are there already, the dots.</param>
public sealed class RangeTextPlacer(RangeBox plot, IReadOnlyList<RangeInk> lines, IEnumerable<RangeBox> taken)
{
    /// <summary>So many units of a line may go under the thin edge of a text's letters.</summary>
    public const double FewUnits = 6;

    /// <summary>Between a point and its text.</summary>
    private const double Gap = 6;

    /// <summary>So many narrow spikes may run behind a text that has no free place beside its point.</summary>
    private const int Spikes = 2;

    // Half a text's height is one step up and down, six places each: near ones are within two heights.
    private const int NearPlaces = 4 + (4 * 6);
    private const int AllPlaces = 4 + (11 * 6);

    private readonly List<RangeBox> _taken = [.. taken];

    /// <summary>
    /// Where the words of the limits stand: in the margin right of the plot, each level with its line. It depends on nothing
    /// but the lines' heights. Words that would run into each other move apart, all by as little as that takes.
    /// </summary>
    /// <param name="limits">The line's height and the words' width, the highest line first.</param>
    /// <returns>One per limit; null = the margin is too small for it.</returns>
    public static RangeBox?[] PlaceLimits(RangeBox margin, IReadOnlyList<(double Y, double Width)> limits, double height)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var boxes = new RangeBox?[limits.Count];
        var shown = Enumerable.Range(0, limits.Count).Where(i => limits[i].Width <= margin.Width).Take(Math.Max(0, (int)(margin.Height / height))).ToArray();

        // Words that touch are one block, whose middle is in the middle of their lines.
        var blocks = new List<(double Top, int Count)>();
        foreach (var i in shown)
        {
            var block = (Top: limits[i].Y - (height / 2), Count: 1);
            while (blocks.Count > 0 && blocks[^1] is var above && above.Top + (above.Count * height) > block.Top)
            {
                var count = above.Count + block.Count;
                block = (((above.Top * above.Count) + ((block.Top - (above.Count * height)) * block.Count)) / count, count);
                blocks.RemoveAt(blocks.Count - 1);
            }

            blocks.Add(block);
        }

        var at = 0;
        foreach (var (top, count) in blocks)
        {
            for (var row = 0; row < count; row++, at++)
            {
                // Never off the margin's ends, and with room for those before and after.
                var least = margin.Top + (at * height);
                var most = margin.Bottom - ((shown.Length - at) * height);
                boxes[shown[at]] = new RangeBox(margin.Left, Math.Clamp(top + (row * height), least, Math.Max(least, most)), limits[shown[at]].Width, height);
            }
        }

        return boxes;
    }

    /// <summary>
    /// Where a gap's words go: in its middle, or where other words stand there, right under or above these. Null = no room.
    /// </summary>
    /// <param name="left">Where the gap begins, <paramref name="right"/> where it ends.</param>
    public static RangeBox? PlaceGap(RangeBox plot, double left, double right, double width, double height, IReadOnlyList<RangeBox> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        const double Side = 6;
        if (width + (2 * Side) > right - left)
        {
            return null;
        }

        var middle = new RangeBox((left + right - width) / 2, plot.Top + ((plot.Height - height) / 2), width, height);
        foreach (var top in taken.Select(t => t.Bottom).Concat(taken.Select(t => t.Top - height)).OrderBy(t => Math.Abs(t - middle.Top)).Prepend(middle.Top))
        {
            var box = middle with { Top = top };
            if (plot.Contains(box) && !taken.Any(box.Overlaps))
            {
                return box;
            }
        }

        return null;
    }

    /// <summary>
    /// A place for the text at a line's highest point, beside it: above, else right, left or below, else a little further. The
    /// dashed lines of limits and the upright ones of marks don't count. Only where other texts have all of these places it goes
    /// further away. Null = the readings are too dense, or nothing is free: the dot alone then says where it was.
    /// </summary>
    /// <param name="kept">The place the text has now, or −1.</param>
    public RangePlace? PlacePeak(double x, double y, double width, double height, int kept = -1)
    {
        var lefts = new[] { Math.Clamp(x - (width / 2), plot.Left, Math.Max(plot.Left, plot.Right - width)), x + Gap + 2, x - Gap - 2 - width };
        var (best, hasRoom) = Find(0, NearPlaces, Spikes * 2 * height);
        if (!hasRoom)
        {
            (best, _) = Find(NearPlaces, AllPlaces, FewUnits);
        }

        if (best is { } place)
        {
            _taken.Add(place.Box);
            _taken.AddRange(place.Leader is { } leader ? Along(leader) : []);
        }

        return best;

        // The first place that is free of readings, else the one with the fewest, if not more than that.
        (RangePlace? Place, bool HasRoom) Find(int from, int to, double most)
        {
            (RangePlace? Place, double Readings) least = (null, most);
            var isFree = false;
            foreach (var i in Enumerable.Range(from, to - from).OrderByDescending(i => i == kept))
            {
                var place = At(i);
                if (!plot.Contains(place.Box) || _taken.Exists(place.Box.Overlaps) || (place.Leader is { } way && Along(way).Any(b => _taken.Exists(b.Overlaps))))
                {
                    continue;
                }

                isFree = true;
                var readings = lines.Sum(l => l.In(place.Box)) - (i == kept ? height : 0); // it doesn't jump to and fro while readings come in
                if (readings <= FewUnits)
                {
                    return (place, true);
                }

                if (readings < least.Readings)
                {
                    least = (place, readings);
                }
            }

            return (least.Place, isFree);
        }

        RangePlace At(int i)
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
            var share = (Gap - 1) / Math.Max(away, 1); // from the edge of the dot
            return new RangePlace(box, i, away <= 2 * Gap ? null : new RangeLeader(x + ((toX - x) * share), y + ((toY - y) * share), toX, toY));
        }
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
