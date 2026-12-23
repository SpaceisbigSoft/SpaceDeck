namespace SpaceDeck.Core.Readings;

/// <summary>
/// Where the parts of a Headroom track go, in whole device pixels from its left edge: the fill from zero to the reading, and
/// the left edges of the marks for the lowest and highest reading and the two limits. A null mark isn't drawn.
/// </summary>
public readonly record struct EnvelopeGeometry(int Fill, int? Low, int? Peak, int? Warning, int? Critical)
{
    /// <param name="width">The track's width inside its edge.</param>
    /// <param name="markWidth">A mark's width.</param>
    /// <param name="beyond">The least fill shown past the first limit once it is reached, so it can't be missed.</param>
    /// <param name="position">The reading's share of the scale; NaN without one. So with the others.</param>
    public static EnvelopeGeometry Of(int width, int markWidth, int beyond, double position, double low, double peak, double warning, double critical)
    {
        if (width <= markWidth)
        {
            return default;
        }

        int? At(double share) => double.IsFinite(share)
            ? (int)Math.Clamp(Math.Round((share * width) - (markWidth / 2.0)), 0, width - markWidth)
            : null;

        var warningAt = At(warning);
        var fill = 0;
        if (double.IsFinite(position) && position > 0)
        {
            fill = Math.Max(1, (int)Math.Round(Math.Min(position, 1) * width)); // a slow fan doesn't look stopped
            if (warningAt is { } limit)
            {
                fill = position >= warning ? Math.Min(width, Math.Max(fill, limit + markWidth + beyond)) : Math.Min(fill, limit);
            }
        }

        // The low mark is a slit in the fill: outside it, or at the very start, there is nothing to cut.
        var lowAt = At(low) is { } l && l > 0 && l + markWidth <= fill ? l : (int?)null;
        return new(fill, lowAt, At(peak), warningAt, At(critical));
    }
}

/// <summary>The left edges of the texts under a Headroom track; null = left out, as there is no room without touching another.</summary>
public readonly record struct EnvelopeTexts(double? Start, double? Middle, double? End, double? Warning, double? Critical)
{
    private const double Gap = 6;

    /// <summary>
    /// The scale's ends stand at the ends, a limit's text under its own mark. A text that would touch another moves away from
    /// it. What finds no room goes: first the middle, then the second limit, then the scale's end.
    /// </summary>
    /// <param name="start">The texts' widths; 0 = none.</param>
    /// <param name="warningAt">The first limit's share of the scale; NaN without one.</param>
    public static EnvelopeTexts Place(double width, double start, double middle, double end, double warning, double critical, double warningAt, double criticalAt)
    {
        double? endLeft = end > 0 && end <= width ? width - end : null;
        double? startLeft = start > 0 && start <= (endLeft is { } e ? e - Gap : width) ? 0 : null;
        var from = startLeft is null ? 0 : start + Gap;

        double? Under(double share, double text, double to) =>
            text > 0 && double.IsFinite(share) && to - from >= text ? Math.Clamp((share * width) - (text / 2), from, to - text) : null;

        var to = endLeft is { } right ? right - Gap : width;
        var warningLeft = Under(warningAt, warning, to);
        if (warningLeft is null && endLeft is not null && Under(warningAt, warning, width) is { } instead)
        {
            (warningLeft, endLeft, to) = (instead, null, width); // the limit says more than the scale's end
        }

        var criticalLeft = Under(criticalAt, critical, to);
        if (warningLeft is { } w && criticalLeft is { } c && w + warning + Gap > c)
        {
            if (c - Gap - warning >= from)
            {
                warningLeft = c - Gap - warning;
            }
            else
            {
                criticalLeft = null;
            }
        }

        double? middleLeft = (width - middle) / 2;
        bool Touches(double? left, double text) => left is { } l && middleLeft < l + text + Gap && l < middleLeft + middle + Gap;
        if (middle <= 0 || middleLeft < from || middleLeft + middle > to || Touches(warningLeft, warning) || Touches(criticalLeft, critical))
        {
            middleLeft = null;
        }

        return new(startLeft, middleLeft, endLeft, warningLeft, criticalLeft);
    }
}
