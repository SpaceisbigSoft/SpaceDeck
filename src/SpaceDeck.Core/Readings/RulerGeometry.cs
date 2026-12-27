namespace SpaceDeck.Core.Readings;

/// <summary>A stretch of a ruler's bar, in whole device pixels from the left edge.</summary>
public readonly record struct RulerPiece(int From, int To);

/// <summary>A limit on a scale.</summary>
/// <param name="At">Its share of the scale (0–1).</param>
/// <param name="IsLow">It is passed downwards: "warns below 800".</param>
public readonly record struct RulerMark(double At, bool IsLow = false)
{
    public bool IsPassedBy(double position) => IsLow ? position <= At : position >= At;
}

/// <summary>The marks of a ruler, from left to right: at most two.</summary>
public readonly record struct RulerMarks(RulerMark? First, RulerMark? Second)
{
    public IEnumerable<RulerMark> All => new[] { First, Second }.OfType<RulerMark>();

    public static RulerMarks Of(IEnumerable<RulerMark> marks) =>
        marks.Where(m => double.IsFinite(m.At)).OrderBy(m => m.At).ToList() is { Count: > 0 } sorted ? new(sorted[0], sorted.Count > 1 ? sorted[1] : null) : default;
}

/// <summary>Where a mark is drawn, in whole device pixels.</summary>
/// <param name="IsInBar">The bar goes past it: draw only its ends above and below the bar.</param>
public readonly record struct RulerMarkPlace(int Left, bool IsInBar);

/// <summary>
/// Where the parts of a ruler go, in whole device pixels: the bar and a mark for each limit. Where the bar goes past a mark, the
/// mark is cut out of it (not painted over it: the ground may be a picture), and some bar always shows beyond it.
/// </summary>
public sealed record RulerGeometry(IReadOnlyList<RulerPiece> Bar, IReadOnlyList<RulerMarkPlace> Marks)
{
    /// <summary>The first mark's left edge; null without a mark.</summary>
    public int? Mark => Marks.Count > 0 ? Marks[0].Left : null;

    /// <summary>The bar goes past the first mark.</summary>
    public bool IsPast => Marks.Count > 0 && Marks[0].IsInBar;

    /// <param name="mark">The one limit on the scale (0–1); NaN without one.</param>
    public static RulerGeometry Of(int width, int markWidth, int beyond, double position, double mark) =>
        Of(width, markWidth, beyond, position, RulerMarks.Of([new(mark)]));

    /// <param name="width">The scale's width.</param>
    /// <param name="markWidth">The mark's width.</param>
    /// <param name="beyond">The least length of bar shown beyond a mark.</param>
    /// <param name="position">The reading on the scale (0–1); NaN without a reading.</param>
    /// <param name="marks">The limits; of two without room between them only the first is drawn.</param>
    public static RulerGeometry Of(int width, int markWidth, int beyond, double position, RulerMarks marks)
    {
        var hasBar = width > 0 && double.IsFinite(position) && position > 0;
        var places = new List<RulerMarkPlace>();
        foreach (var mark in width > markWidth ? marks.All : [])
        {
            var left = Math.Clamp((int)Math.Round((mark.At * width) - (markWidth / 2.0)), 0, width - markWidth);
            if (places.Count == 0 || left > places[^1].Left + markWidth)
            {
                places.Add(new(left, hasBar && mark.IsPassedBy(position) != mark.IsLow));
            }
        }

        if (!hasBar)
        {
            return new([], places);
        }

        // At least a pixel, so a slow fan doesn't look stopped.
        var end = Math.Clamp((int)Math.Round(position * width), 1, width);
        var from = 0;
        var pieces = new List<RulerPiece>();
        foreach (var place in places)
        {
            if (!place.IsInBar)
            {
                end = Math.Min(end, place.Left);
                break;
            }

            pieces.Add(new(from, place.Left));
            from = place.Left + markWidth;
            end = Math.Min(width, Math.Max(end, from + beyond));
        }

        // A mark at the very start of the scale leaves nothing before it, one at the very end nothing after it.
        pieces.Add(new(from, end));
        return new([.. pieces.Where(p => p.To > p.From)], places);
    }

    /// <summary>
    /// Where the words for the limit start: they end at the mark, but keep clear of the texts at both ends of the scale.
    /// Null when there is no room for them.
    /// </summary>
    /// <param name="mark">The limit on the scale (0–1); NaN: the words stand beside the end value.</param>
    public static double? LimitTextLeft(double width, double mark, double textWidth, double minimumTextWidth, double maximumTextWidth)
    {
        const double Gap = 8;
        const double WideGap = 16; // "warns at 95  100" must not read as one text
        var left = minimumTextWidth > 0 ? minimumTextWidth + Gap : 0;
        var right = maximumTextWidth > 0 ? width - maximumTextWidth - WideGap : width;
        if (right - left < textWidth)
        {
            right = maximumTextWidth > 0 ? width - maximumTextWidth - Gap : width;
            return right - left < textWidth ? null : right - textWidth;
        }

        return Math.Max(left, (double.IsFinite(mark) ? Math.Min(right, (mark * width) - 3) : right) - textWidth);
    }
}
