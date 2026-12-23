namespace SpaceDeck.Core.Readings;

/// <summary>Where everything on a Quiet Ruler bar goes, in whole device pixels from the left edge of its frame; null = not drawn.</summary>
/// <param name="Fill">Where the lit part ends; 0 = nothing lit.</param>
public readonly record struct QuietMarks(int Fill, int? Low, int? Peak, int? Warning, int? Critical);

/// <summary>Where the texts under a Quiet Ruler bar start; null = no room, so it isn't drawn.</summary>
/// <param name="ShortWarning">Used when <paramref name="Warning"/> has no room ("85" for "warns 85").</param>
public readonly record struct QuietTexts(double? Warning, double? ShortWarning, double? Critical, double? Middle, double? ShortMiddle);

/// <summary>The widths of those texts; 0 = there is none.</summary>
public readonly record struct QuietTextWidths(double Minimum, double Maximum, double Warning, double ShortWarning, double Critical, double Middle, double ShortMiddle);

/// <summary>The Quiet Ruler style's measuring, kept free of WPF.</summary>
public static class QuietRuler
{
    /// <summary>Between two texts of a scale: "95" and "100" must not read as one.</summary>
    public const double TextGap = 8;

    /// <param name="width">The whole bar with its frame.</param>
    /// <param name="tick">A mark's width.</param>
    /// <param name="beyond">The least length lit beyond a limit that is reached.</param>
    public static QuietMarks Marks(int width, int tick, int beyond, double position, double low, double peak, double warning, double critical)
    {
        int? At(double share) => double.IsFinite(share) && width > tick
            ? Math.Clamp((int)Math.Round((Math.Clamp(share, 0, 1) * width) - (tick / 2.0)), 0, width - tick)
            : null;

        var (warnAt, criticalAt) = (At(warning), At(critical));
        var fill = width > 0 && double.IsFinite(position) && position > 0 ? Math.Clamp((int)Math.Round(position * width), 1, width) : 0;
        if (fill > 0)
        {
            // Rounding must not make a reading look past a limit it hasn't reached, or the other way round.
            foreach (var (mark, share) in new[] { (warnAt, warning), (criticalAt, critical) })
            {
                if (mark is { } at)
                {
                    fill = position >= share ? Math.Min(width, Math.Max(fill, at + tick + beyond)) : Math.Min(fill, at);
                }
            }
        }

        return new(fill, At(low), At(peak), warnAt, criticalAt);
    }

    /// <summary>
    /// The limits' texts end under their own marks, moved only as far as they must to keep clear of each other and of the
    /// scale's ends. What has no room goes in this order: the warning's word, the critical limit, the warning.
    /// </summary>
    public static QuietTexts Texts(double width, QuietTextWidths texts, double warning, double critical)
    {
        var left = texts.Minimum > 0 ? texts.Minimum + TextGap : 0;
        var right = texts.Maximum > 0 ? width - texts.Maximum - TextGap : width;

        double? Place(double textWidth, double mark, double end)
        {
            if (textWidth <= 0 || !double.IsFinite(mark) || end - left < textWidth)
            {
                return null;
            }

            return Math.Max(left, Math.Min(end, Math.Clamp(mark, 0, 1) * width) - textWidth);
        }

        var hasWarning = texts.Warning > 0 && double.IsFinite(warning);
        var second = Place(texts.Critical, critical, right);
        double? full = null, brief = null;
        void PlaceWarning()
        {
            var end = second is { } at ? at - TextGap : right;
            full = Place(texts.Warning, warning, end);
            brief = full is null ? Place(texts.ShortWarning, warning, end) : null;
        }

        PlaceWarning();
        if (hasWarning && full is null && brief is null && second is not null)
        {
            second = null;
            PlaceWarning();
        }

        var free = (full ?? brief ?? second) is { } first ? first - TextGap : right;
        double? Centre(double textWidth) => textWidth > 0 && free - left >= textWidth ? left + ((free - left - textWidth) / 2) : null;
        var middle = Centre(texts.Middle);
        return new(full, brief, second, middle, middle is null ? Centre(texts.ShortMiddle) : null);
    }

    /// <summary>The columns a table of cores may have in a group this many grid columns wide.</summary>
    public static int CoreColumns(int colSpan) => Math.Clamp(colSpan / 2, 1, colSpan >= 12 ? 6 : 3);

    /// <summary>How many rows a table of cores needs when every kind starts a column of its own.</summary>
    /// <param name="groups">The number of cores of each kind.</param>
    /// <param name="columns">The most columns there may be (at least one per kind).</param>
    public static int CoreRows(IReadOnlyList<int> groups, int columns)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var kinds = groups.Count(g => g > 0);
        if (kinds == 0)
        {
            return 0;
        }

        columns = Math.Max(columns, kinds);
        var rows = 1;
        while (groups.Sum(g => (g + rows - 1) / rows) > columns)
        {
            rows++;
        }

        return rows;
    }
}

/// <summary>
/// Since when a reading is past its limit, from the readings kept so far. A short dip back within the limit doesn't start
/// the time again, as in the list of warnings (<see cref="Status.LimitWatch.Quiet"/>).
/// </summary>
public sealed class QuietSince(double limit, long quietMs)
{
    private long? _since;
    private long? _backAt;
    private bool _any;

    /// <summary>Unix time in ms; null when it isn't past the limit, or was so before the first reading kept.</summary>
    public long? Since { get; private set; }

    /// <summary>Call for each reading, oldest first.</summary>
    public void Add(long time, float value)
    {
        if (!float.IsFinite(value))
        {
            return;
        }

        if (value < limit)
        {
            _backAt ??= time;
        }
        else
        {
            if (_since is null && !_any)
            {
                _since = long.MinValue; // past it from the first one kept: the real time isn't known
            }
            else if (_since is null || (_backAt is { } back && time - back > quietMs))
            {
                _since = time;
            }

            _backAt = null;
        }

        _any = true;
        Since = _backAt is null && _since is { } at and not long.MinValue ? at : null;
    }
}
