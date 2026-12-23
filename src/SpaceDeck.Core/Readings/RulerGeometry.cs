namespace SpaceDeck.Core.Readings;

/// <summary>A stretch of a ruler's bar in one colour, in whole device pixels from the left edge.</summary>
public readonly record struct RulerPiece(int From, int To, BarState State);

/// <summary>
/// Where the parts of a ruler go, in whole device pixels: the bar and the one mark for the limit. Past the limit the mark
/// is cut out of the bar (not painted over it: the ground may be a picture), and some bar always shows beyond it.
/// </summary>
/// <param name="Mark">The mark's left edge; null without a mark.</param>
/// <param name="IsPast">The reading reached the limit: draw only the mark's ends above and below the bar.</param>
public sealed record RulerGeometry(IReadOnlyList<RulerPiece> Bar, int? Mark, bool IsPast)
{
    /// <param name="width">The scale's width.</param>
    /// <param name="markWidth">The mark's width.</param>
    /// <param name="beyond">The least length of bar shown beyond the mark once the limit is reached.</param>
    /// <param name="position">The reading on the scale (0–1); NaN without a reading.</param>
    /// <param name="mark">The limit on the scale (0–1); NaN without one.</param>
    /// <param name="warnFrom">With <see cref="BarDecision.TopOnly"/>: the share of the scale from which the warning colour starts.</param>
    /// <param name="criticalFrom">Likewise for the critical colour, and for full load.</param>
    public static RulerGeometry Of(int width, int markWidth, int beyond, double position, double mark, BarDecision decision, double warnFrom = 0.8, double criticalFrom = 0.9)
    {
        int? markAt = double.IsFinite(mark) && width > markWidth
            ? Math.Clamp((int)Math.Round((mark * width) - (markWidth / 2.0)), 0, width - markWidth)
            : null;
        if (width <= 0 || !double.IsFinite(position) || position <= 0)
        {
            return new([], markAt, IsPast: false);
        }

        // At least a pixel, so a slow fan doesn't look stopped.
        var end = Math.Clamp((int)Math.Round(position * width), 1, width);
        var isPast = markAt is not null && position >= mark;
        if (markAt is { } at)
        {
            end = isPast ? Math.Min(width, Math.Max(end, at + markWidth + beyond)) : Math.Min(end, at);
        }

        var pieces = new List<RulerPiece>(4);
        void Add(int from, int to, BarState state)
        {
            to = Math.Min(to, end);
            if (isPast && markAt is { } cut && from < cut + markWidth && to > cut)
            {
                AddPart(from, cut, state);
                from = cut + markWidth;
            }

            AddPart(from, to, state);
        }

        void AddPart(int from, int to, BarState state)
        {
            if (to > from)
            {
                pieces.Add(new(from, to, state));
            }
        }

        if (!decision.TopOnly || decision.State == BarState.Normal)
        {
            Add(0, end, decision.State);
            return new(pieces, markAt, isPast);
        }

        var critical = (int)Math.Round(Math.Clamp(criticalFrom, 0, 1) * width);
        var warning = decision.State == BarState.FullLoad ? critical : Math.Min(critical, (int)Math.Round(Math.Clamp(warnFrom, 0, 1) * width));
        Add(0, warning, BarState.Normal);
        if (decision.State == BarState.Critical)
        {
            Add(warning, critical, BarState.Warning);
            Add(critical, end, BarState.Critical);
        }
        else
        {
            Add(warning, end, decision.State);
        }

        return new(pieces, markAt, isPast);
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
