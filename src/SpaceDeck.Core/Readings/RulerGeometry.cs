namespace SpaceDeck.Core.Readings;

/// <summary>A stretch of a ruler's bar, in whole device pixels from the left edge.</summary>
public readonly record struct RulerPiece(int From, int To);

/// <summary>
/// Where the parts of a ruler go, in whole device pixels: the bar and a mark for each limit. Past a limit its mark
/// is cut out of the bar (not painted over it: the ground may be a picture), and some bar always shows beyond it.
/// </summary>
/// <param name="Mark">The mark's left edge; null without a mark.</param>
/// <param name="IsPast">The reading reached the limit: draw only the mark's ends above and below the bar.</param>
public sealed record RulerGeometry(IReadOnlyList<RulerPiece> Bar, int? Mark, bool IsPast)
{
    /// <summary>The second limit's mark, right of the first; null without one, or without room between the two.</summary>
    public int? SecondMark { get; private init; }

    /// <summary>The reading reached the second limit too.</summary>
    public bool IsPastSecond { get; private init; }

    /// <param name="width">The scale's width.</param>
    /// <param name="markWidth">The mark's width.</param>
    /// <param name="beyond">The least length of bar shown beyond the mark once the limit is reached.</param>
    /// <param name="position">The reading on the scale (0–1); NaN without a reading.</param>
    /// <param name="mark">The limit on the scale (0–1); NaN without one.</param>
    /// <param name="second">The critical limit on the scale (0–1), when there is one above the first; else NaN.</param>
    public static RulerGeometry Of(int width, int markWidth, int beyond, double position, double mark, double second = double.NaN)
    {
        // The first limit may lie outside the tile's own scale: then the second is the only one to show.
        if (!double.IsFinite(mark) || second < mark)
        {
            (mark, second) = (second, mark);
        }

        int? markAt = double.IsFinite(mark) && width > markWidth
            ? Math.Clamp((int)Math.Round((mark * width) - (markWidth / 2.0)), 0, width - markWidth)
            : null;
        int? secondAt = double.IsFinite(second) && markAt is { } left && Math.Clamp((int)Math.Round((second * width) - (markWidth / 2.0)), 0, width - markWidth) is var right
            && right > left + markWidth ? right : null;
        if (width <= 0 || !double.IsFinite(position) || position <= 0)
        {
            return new([], markAt, IsPast: false) { SecondMark = secondAt };
        }

        // At least a pixel, so a slow fan doesn't look stopped.
        var end = Math.Clamp((int)Math.Round(position * width), 1, width);
        var isPast = markAt is not null && position >= mark;
        if (markAt is { } at)
        {
            end = isPast ? Math.Min(width, Math.Max(end, at + markWidth + beyond)) : Math.Min(end, at);
        }

        var isPastSecond = isPast && secondAt is not null && position >= second;
        if (isPast && secondAt is { } next)
        {
            end = isPastSecond ? Math.Min(width, Math.Max(end, next + markWidth + beyond)) : Math.Min(end, next);
        }

        // A mark at the very start of the scale leaves nothing before it, one at the very end nothing after it.
        RulerPiece[] pieces = isPastSecond ? [new(0, markAt!.Value), new(markAt.Value + markWidth, secondAt!.Value), new(secondAt.Value + markWidth, end)]
            : isPast ? [new(0, markAt!.Value), new(markAt.Value + markWidth, end)] : [new(0, end)];
        return new([.. pieces.Where(p => p.To > p.From)], markAt, isPast) { SecondMark = secondAt, IsPastSecond = isPastSecond };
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
