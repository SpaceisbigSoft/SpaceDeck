using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.History;

/// <summary>A value on a chart's scale (in the sensor's base unit) and what is printed beside it.</summary>
public readonly record struct RangeScaleTick(double Value, string Text);

/// <summary>A chart's vertical scale. Values are in the sensor's base unit (°C), texts in the unit the app shows.</summary>
public sealed record RangeScale(double Low, double High, IReadOnlyList<RangeScaleTick> Ticks)
{
    /// <summary>The unit a transfer rate's scale is written in (<see cref="UnitFormatter.RateUnitOf"/>); null for other kinds.</summary>
    public int? RateUnit { get; init; }

    /// <summary>0 at the bottom, 1 at the top; values outside stay at the edge.</summary>
    public double PositionOf(double value) => Math.Clamp((value - Low) / (High - Low), 0, 1);
}

/// <summary>A time printed below a chart.</summary>
/// <param name="StartsPeriod">A day, week or month begins here: the text belongs to what follows, so it stands to the right of the line.</param>
public readonly record struct RangeTimeTick(long AtUnixMs, string Text, bool StartsPeriod);

/// <summary>A rectangle in the chart's own units.</summary>
public readonly record struct RangeBox(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;

    public bool Overlaps(RangeBox other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

    public bool Contains(RangeBox other) => other.Left >= Left && other.Right <= Right && other.Top >= Top && other.Bottom <= Bottom;
}

/// <summary>Marks that stand too close together for a symbol each. <paramref name="Kind"/> is the most serious one.</summary>
public sealed record RangeMarkGroup(long AtUnixMs, HistoryMarkKind Kind, IReadOnlyList<HistoryMark> Marks);

/// <summary>The scale, the times and the places of texts on a history chart: everything that can be worked out without drawing.</summary>
public static class RangeChartGeometry
{
    private const double FixedStep = 25;

    /// <summary>A reading so little outside a fixed scale is drawn at its edge, less than a line's width away: 100.1 °C doesn't squeeze the whole chart.</summary>
    private const double FixedSlack = 1;

    /// <summary>The same for a zoomed scale, where a small movement of the readings is a large one on the chart.</summary>
    private const double SteadyZoomShare = 0.15;

    /// <summary>A longer scale stays until the readings are this share of it below its next smaller end.</summary>
    private const double SteadyShare = 0.05;

    private const long Second = 1000;
    private const long Minute = 60 * Second;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;

    private enum Period
    {
        Seconds,
        Days,
        Months,
    }

    /// <summary>Steps between two printed times; each is a round one on the clock or in the calendar.</summary>
    private static readonly (Period Period, int Count, long Ms)[] TimeSteps =
    [
        (Period.Seconds, 5, 5 * Second), (Period.Seconds, 10, 10 * Second), (Period.Seconds, 15, 15 * Second), (Period.Seconds, 30, 30 * Second),
        (Period.Seconds, 60, Minute), (Period.Seconds, 120, 2 * Minute), (Period.Seconds, 300, 5 * Minute), (Period.Seconds, 600, 10 * Minute),
        (Period.Seconds, 900, 15 * Minute), (Period.Seconds, 1800, 30 * Minute), (Period.Seconds, 3600, Hour), (Period.Seconds, 7200, 2 * Hour),
        (Period.Seconds, 14_400, 4 * Hour), (Period.Seconds, 21_600, 6 * Hour), (Period.Seconds, 43_200, 12 * Hour),
        (Period.Days, 1, Day), (Period.Days, 2, 2 * Day), (Period.Days, 7, 7 * Day), (Period.Days, 14, 14 * Day),
        (Period.Months, 1, 30 * Day), (Period.Months, 2, 61 * Day), (Period.Months, 3, 91 * Day), (Period.Months, 6, 182 * Day), (Period.Months, 12, 365 * Day),
    ];

    /// <summary>
    /// The scale for readings from <paramref name="lowest"/> to <paramref name="highest"/> (NaN = none): temperatures 0–100 °C and
    /// percentages 0–100, longer only when a reading is outside; everything else from 0 to a round number above the highest.
    /// </summary>
    /// <param name="zooms">Fit the scale to the readings instead, for those that move within a narrow range (coolant).</param>
    /// <param name="maxTicks">How many texts have room.</param>
    /// <param name="limit">The highest limit, which has its place on the scale too, unless it zooms; NaN = none.</param>
    public static RangeScale Scale(
        SensorKind kind, double lowest, double highest, bool zooms = false, int maxTicks = 5, TemperatureUnit unit = TemperatureUnit.Celsius, IFormatProvider? culture = null,
        double limit = double.NaN)
    {
        culture ??= CultureInfo.CurrentCulture;
        maxTicks = Math.Max(2, maxTicks);
        var hasReadings = double.IsFinite(lowest) && double.IsFinite(highest) && highest >= lowest;
        if (!hasReadings)
        {
            (lowest, highest) = (0, 0);
        }

        var top = hasReadings && !zooms && double.IsFinite(limit) ? Math.Max(highest, limit) : highest;
        var isFixed = kind is SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity;
        if (isFixed && !(zooms && hasReadings) && lowest >= -100 && top <= 200)
        {
            // Quarters of the base unit: 0, 25, 50 … °C is 32, 77, 122 … °F, the ends every other scale of the app has.
            var low = Math.Floor(Math.Min(0, lowest + FixedSlack) / FixedStep) * FixedStep;
            var high = Math.Ceiling(Math.Max(100, top > highest ? top : highest - FixedSlack) / FixedStep) * FixedStep;
            var step = FixedStep;
            while ((high - low) / step > maxTicks && step < 100) // one more has room: 125 is better than 150
            {
                step *= 2;
            }

            low = Math.Floor(low / step) * step;
            high = Math.Ceiling(high / step) * step;
            return Ticks(low, high, step, ShownUnit.Of(kind, unit, high), culture);
        }

        highest = top;
        var shown = ShownUnit.Of(kind, unit, Math.Max(Math.Abs(lowest), Math.Abs(highest)), nextUnitFrom: 1000);
        var from = shown.ToShown(lowest);
        var to = shown.ToShown(highest);
        if (zooms && hasReadings)
        {
            var middle = (from + to) / 2;
            var least = LeastSpan(kind, unit, middle);
            if (to - from < least)
            {
                var floor = lowest >= 0 ? Math.Min(from, shown.ToShown(0)) : double.NegativeInfinity;
                from = Math.Max(floor, middle - (least / 2));
                to = from + least;
            }
        }
        else
        {
            from = Math.Min(shown.ToShown(0), from);
            to = Math.Max(shown.ToShown(0), to);
            if (to <= from)
            {
                to = from + 1;
            }
        }

        var niceStep = NiceStep((to - from) / (maxTicks - 1));
        var start = Math.Floor((from / niceStep) + 1e-9) * niceStep;
        var end = Math.Ceiling((to / niceStep) - 1e-9) * niceStep;
        if ((end - start) / niceStep > maxTicks - 0.5)
        {
            // Rounding both ends outwards made one too many.
            niceStep = NiceStep(niceStep * 1.01);
            start = Math.Floor((from / niceStep) + 1e-9) * niceStep;
            end = Math.Ceiling((to / niceStep) - 1e-9) * niceStep;
        }

        return Ticks(shown.ToBase(start), shown.ToBase(end), niceStep / shown.Factor, shown, culture);
    }

    /// <summary>
    /// The scale for new readings of the same chart. It grows at once, but gets shorter only when the readings are clearly
    /// inside the shorter one: a peak that comes, goes and wavers around a round number would make the whole chart jump to and fro.
    /// </summary>
    /// <param name="before">The scale until now, for the same kind, unit, zoom and number of ticks; null = none.</param>
    public static RangeScale SteadyScale(
        RangeScale? before, SensorKind kind, double lowest, double highest, bool zooms = false, int maxTicks = 5, TemperatureUnit unit = TemperatureUnit.Celsius,
        IFormatProvider? culture = null, double limit = double.NaN)
    {
        var scale = Scale(kind, lowest, highest, zooms, maxTicks, unit, culture, limit);
        if (before is null)
        {
            return scale;
        }

        if (!double.IsFinite(lowest) || !double.IsFinite(highest))
        {
            return before; // nothing is drawn: no reason to change
        }

        if (zooms && kind != SensorKind.Throughput)
        {
            return SteadyZoom(before, kind, lowest, highest, maxTicks, unit, culture ?? CultureInfo.CurrentCulture);
        }

        var top = !zooms && double.IsFinite(limit) ? Math.Max(highest, limit) : highest;
        if ((lowest < before.Low && scale.Low < before.Low) || (top > before.High && scale.High > before.High))
        {
            return scale;
        }

        // Would they still need the old one if they were a little further apart?
        var room = SteadyShare * (before.High - before.Low);
        var wider = Scale(
            kind, scale.Low > before.Low ? lowest - room : lowest, scale.High < before.High ? highest + room : highest, zooms, maxTicks, unit, culture, limit);
        return wider.Low <= before.Low && wider.High >= before.High ? before : scale;
    }

    /// <summary>
    /// A new zoomed scale has <see cref="SteadyShare"/> of its length free on each side, so readings that waver by less than that
    /// never leave it. It gives way to a shorter one only when that would do for readings <see cref="SteadyZoomShare"/> further apart
    /// as well: then it can't be the wavering that made it so long. Both together: after it grew once, wavering readings don't move it again.
    /// </summary>
    private static RangeScale SteadyZoom(RangeScale before, SensorKind kind, double lowest, double highest, int maxTicks, TemperatureUnit unit, IFormatProvider culture)
    {
        var shown = ShownUnit.Of(kind, unit, Math.Max(Math.Abs(lowest), Math.Abs(highest)));
        var (from, to) = (shown.ToShown(lowest), shown.ToShown(highest));
        var least = LeastSpan(kind, unit, (from + to) / 2);
        if (to - from < least)
        {
            (from, to) = (((from + to) / 2) - (least / 2), ((from + to) / 2) + (least / 2));
        }

        // Volts don't go below 0; but where they did, 0 is no end that holds.
        var floor = lowest >= 0 && before.Low >= 0 && kind is not (SensorKind.Temperature or SensorKind.TemperatureDifference) ? 0 : double.NegativeInfinity;
        if (lowest >= before.Low && highest <= before.High)
        {
            var (low, high) = (shown.ToShown(before.Low), shown.ToShown(before.High));
            var step = (high - low) / Math.Max(1, before.Ticks.Count - 1);
            var room = SteadyZoomShare * (high - low);
            var wider = Fit(from - room, to + room, floor, maxTicks);
            var little = step * 1e-6;
            if (wider.Step >= step - little)
            {
                // Not closer, but perhaps without the steps at an end that nothing needs any more; from there it may be closer after all.
                var (cutLow, cutHigh) = (Math.Max(low, wider.Low), Math.Min(high, wider.High));
                return wider.Step > step + little || cutHigh - cutLow > high - low - little ? before
                    : SteadyZoom(Ticks(shown.ToBase(cutLow), shown.ToBase(cutHigh), step / shown.Factor, shown, culture), kind, lowest, highest, maxTicks, unit, culture);
            }
        }

        var fit = Fit(from, to, floor, maxTicks);
        return Ticks(shown.ToBase(fit.Low), shown.ToBase(fit.High), fit.Step / shown.Factor, shown, culture);
    }

    /// <summary>
    /// The smallest round step that is enough for the readings and their room. Readings further apart never get a smaller one, nor
    /// with the same step a shorter scale.
    /// </summary>
    private static (double Low, double High, double Step) Fit(double from, double to, double floor, int maxTicks)
    {
        var most = Math.Max(2, maxTicks - 1); // one step can't hold readings on both sides of 0
        for (var step = NiceStep((to - from) / most); ; step = NiceStep(step * 1.01))
        {
            var (low, high) = (Down(Math.Max(floor, from)), Up(to));
            while (high - low <= most)
            {
                var room = SteadyShare * (high - low) * step;
                var (lower, higher) = (Down(Math.Max(floor, from - room)), Up(to + room));
                if (lower >= low && higher <= high)
                {
                    return (low * step, high * step, step);
                }

                (low, high) = (Math.Min(low, lower), Math.Max(high, higher));
            }

            double Down(double value) => Math.Floor((value / step) + 1e-9);
            double Up(double value) => Math.Ceiling((value / step) - 1e-9);
        }
    }

    /// <summary>A zoomed scale isn't shorter than this, in the shown unit: not so close that a flicker of a tenth looks like a storm.</summary>
    private static double LeastSpan(SensorKind kind, TemperatureUnit unit, double middle) =>
        kind is SensorKind.Temperature or SensorKind.TemperatureDifference
            ? Math.Max(unit == TemperatureUnit.Fahrenheit ? 9 : 5, Math.Abs(middle) * 1e-6)
            : Math.Max(Math.Abs(middle) * 0.05, 1e-6);

    /// <summary>A reading as it stands on the chart: "88 °C", "142 W", "1.212 V".</summary>
    /// <param name="isFine">With a decimal for temperatures: a zoomed scale shows tenths.</param>
    /// <param name="rateUnit">The scale's (<see cref="RangeScale.RateUnit"/>): a rate near it is written in it, not as 1,010 KB/s beside an axis in MB/s.</param>
    public static string ValueText(
        SensorKind kind, double value, TemperatureUnit unit = TemperatureUnit.Celsius, bool isFine = false, IFormatProvider? culture = null, int? rateUnit = null)
    {
        if (kind == SensorKind.Throughput && double.IsFinite(value))
        {
            return UnitFormatter.Rate((float)value, UnitFormatter.RateUnitOf((float)value, rateUnit), culture);
        }

        int? decimals = kind switch
        {
            SensorKind.Temperature => isFine ? 1 : 0,
            SensorKind.TemperatureDifference => 1,
            SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity => 0,
            SensorKind.Power => Math.Abs(value) >= 10 ? 0 : 1,
            _ => null,
        };
        return UnitFormatter.Format(kind, (float)value, decimals, unit, culture);
    }

    /// <summary>"Warns at 85 °C", "Critical from 95 °C", "Warns at or below 500 RPM".</summary>
    public static string LimitText(SensorKind kind, double value, bool isCritical, TemperatureUnit unit = TemperatureUnit.Celsius, IFormatProvider? culture = null, bool isBelow = false)
    {
        return $"{(isBelow ? isCritical ? "Critical at or below" : "Warns at or below" : isCritical ? "Critical from" : "Warns at")} {LimitValueText(kind, value, unit, culture)}";
    }

    /// <summary>The limit alone, "85 °C" or "≤ 500 RPM": beside its sign, where there is no room for the words.</summary>
    public static string ShortLimitText(SensorKind kind, double value, TemperatureUnit unit = TemperatureUnit.Celsius, IFormatProvider? culture = null, bool isBelow = false) =>
        (isBelow ? "≤ " : "") + LimitValueText(kind, value, unit, culture);

    private static string LimitValueText(SensorKind kind, double value, TemperatureUnit unit, IFormatProvider? culture)
    {
        var shown = ShownUnit.Of(kind, unit, Math.Abs(value));
        return shown.WithUnit(shown.ToShown(value).ToString("#,0.###", culture ?? CultureInfo.CurrentCulture));
    }

    /// <summary>The times to print below a chart, on round times of the clock and the calendar, at most about <paramref name="maxTicks"/>.</summary>
    public static IReadOnlyList<RangeTimeTick> TimeTicks(long fromUnixMs, long toUnixMs, int maxTicks, RangeClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var span = toUnixMs - fromUnixMs;
        if (span <= 0)
        {
            return [];
        }

        var step = TimeSteps[^1];
        foreach (var candidate in TimeSteps)
        {
            if (span / candidate.Ms <= Math.Max(1, maxTicks) - 1)
            {
                step = candidate;
                break;
            }
        }

        // More than ten years: every fifth January and so on would do; the store keeps one year, so just don't run away.
        var yearsPerTick = step.Period == Period.Months && step.Count == 12 ? Math.Max(1, (int)(span / (365 * Day) / Math.Max(1, maxTicks - 1))) : 1;

        var ticks = new List<RangeTimeTick>();
        var first = clock.Local(fromUnixMs);
        var last = clock.Local(toUnixMs);
        var isDays = clock.ShowsDays(fromUnixMs, toUnixMs);
        void Add(DateTime local, string text, bool startsPeriod, bool isDayStart)
        {
            foreach (var at in clock.Instants(local, isDayStart))
            {
                if (at >= fromUnixMs && at <= toUnixMs)
                {
                    ticks.Add(new RangeTimeTick(at, text, startsPeriod));
                }
            }
        }

        switch (step.Period)
        {
            case Period.Months:
                for (var month = new DateTime(first.Year, 1, 1); month <= last; month = month.AddMonths(step.Count))
                {
                    if (yearsPerTick == 1 || month.Year % yearsPerTick == 0)
                    {
                        Add(month, clock.Month(month, isAlone: step.Count == 12), true, true);
                    }
                }

                break;
            case Period.Days:
                for (var day = first.Date; day <= last; day = day.AddDays(1))
                {
                    var days = (int)(day - DateTime.UnixEpoch).TotalDays;
                    var intoWeek = ((int)day.DayOfWeek - (int)clock.Culture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
                    if (step.Count switch { 1 => true, 2 => days % 2 == 0, 7 => intoWeek == 0, _ => intoWeek == 0 && (days / 7) % 2 == 0 })
                    {
                        Add(day, clock.Day(day, span), true, true);
                    }
                }

                break;
            default:
                for (var day = first.Date; day <= last; day = day.AddDays(1))
                {
                    for (var s = 0; s < 86_400; s += step.Count)
                    {
                        // Clock times, not a fixed distance: after the clocks change it is still 4 AM, 8 AM, noon.
                        var local = day.AddSeconds(s);
                        if (local < first.AddHours(-2) || local > last.AddHours(2))
                        {
                            continue;
                        }

                        var isMidnight = s == 0;
                        var text = isMidnight && isDays ? clock.Day(day, span)
                            : isMidnight ? "Midnight"
                            : s == 43_200 ? "Noon"
                            : step.Count >= 3600 ? clock.Hour(local)
                            : clock.Time(local, seconds: s % 60 != 0);
                        Add(local, text, isMidnight && isDays, isMidnight);
                    }
                }

                break;
        }

        // In the repeated hour in autumn 1:00, 1:30, 1:00, 1:30 come out of order.
        ticks.Sort((a, b) => a.AtUnixMs.CompareTo(b.AtUnixMs));
        return ticks;
    }

    /// <summary>When a point was, no more exact than it is known: "11:32 PM", with the day in a range of several days.</summary>
    /// <param name="pointMs">The time one point stands for; from an hour on only the hour is given, from a day on only the date.</param>
    public static string TimeText(long atUnixMs, long fromUnixMs, long toUnixMs, long pointMs, RangeClock clock, bool withSeconds = false)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var local = clock.Local(atUnixMs);
        var span = toUnixMs - fromUnixMs;
        if (pointMs >= 20 * Hour)
        {
            return clock.Date(local);
        }

        var time = pointMs >= Hour ? clock.Hour(local) : clock.Time(local, withSeconds && pointMs < Minute && span <= 2 * Hour, isAlone: true);
        return !clock.ShowsDays(fromUnixMs, toUnixMs) ? time
            : span <= RangeClock.NamedDaysMs ? $"{clock.Day(local, span)} {time}"
            : $"{clock.Date(local)}, {time}";
    }

    /// <summary>
    /// When the highest or lowest point was, in the words of the table below the charts: "Dec 23, 7:55 PM", and
    /// "Dec 11, about 8:30 PM" where only the hour is stored.
    /// </summary>
    /// <param name="isExact">False = a point of the drawn line, no more exact than <paramref name="pointMs"/>.</param>
    public static string PeakTimeText(HistoryPoint point, bool isExact, long fromUnixMs, long toUnixMs, long pointMs, RangeClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var isAbout = HourRollup.IsOfAnHour(point);
        if (!isExact && !isAbout)
        {
            return TimeText(point.AtUnixMs, fromUnixMs, toUnixMs, pointMs, clock);
        }

        var local = clock.Local(point.AtUnixMs);
        var time = $"{(isAbout ? "about " : "")}{clock.Time(local, isAlone: true)}";
        var span = toUnixMs - fromUnixMs;
        return !clock.ShowsDays(fromUnixMs, toUnixMs) ? time
            : span <= RangeClock.NamedDaysMs ? $"{clock.Day(local, span)} {time}"
            : $"{clock.Date(local)}, {time}";
    }

    /// <summary>What stands in a gap: the whole sentence, and a short one for a narrower gap.</summary>
    public static (string Full, string Short) GapText(RangeGap gap, long fromUnixMs, long toUnixMs, long pointMs, RangeClock clock)
    {
        const string Short = "No reading";
        if (gap.FromUnixMs <= fromUnixMs && gap.ToUnixMs >= toUnixMs)
        {
            return ("No reading in this time", Short);
        }

        // The end lies half a point before the next reading: 2:59:30 is three o'clock.
        string At(long ms) => TimeText((ms + (Minute / 2)) / Minute * Minute, fromUnixMs, toUnixMs, pointMs, clock);
        return (gap.ToUnixMs >= toUnixMs ? $"No reading since {At(gap.FromUnixMs)}" : $"No reading until {At(gap.ToUnixMs)}", Short);
    }

    /// <summary>The times in which none of the lines has a reading.</summary>
    public static IReadOnlyList<RangeGap> CommonGaps(IEnumerable<IReadOnlyList<RangeGap>> gapsPerLine)
    {
        ArgumentNullException.ThrowIfNull(gapsPerLine);
        List<RangeGap>? common = null;
        foreach (var gaps in gapsPerLine)
        {
            if (common is null)
            {
                common = [.. gaps];
                continue;
            }

            var both = new List<RangeGap>();
            for (int a = 0, b = 0; a < common.Count && b < gaps.Count;)
            {
                var from = Math.Max(common[a].FromUnixMs, gaps[b].FromUnixMs);
                var to = Math.Min(common[a].ToUnixMs, gaps[b].ToUnixMs);
                if (to > from)
                {
                    both.Add(new RangeGap(from, to));
                }

                if (common[a].ToUnixMs < gaps[b].ToUnixMs)
                {
                    a++;
                }
                else
                {
                    b++;
                }
            }

            common = both;
        }

        return common ?? [];
    }

    /// <summary>The marks of the range, oldest first; those nearer than <paramref name="leastMs"/> to the start of a group belong to it.</summary>
    public static IReadOnlyList<RangeMarkGroup> GroupMarks(IEnumerable<HistoryMark> marks, long fromUnixMs, long toUnixMs, long leastMs)
    {
        ArgumentNullException.ThrowIfNull(marks);
        var groups = new List<RangeMarkGroup>();
        var current = new List<HistoryMark>();
        long start = 0;
        void Close()
        {
            if (current.Count > 0)
            {
                groups.Add(new RangeMarkGroup(start, current.MaxBy(m => Seriousness(m.Kind))!.Kind, [.. current]));
                current.Clear();
            }
        }

        foreach (var mark in marks.Where(m => m.FromUnixMs <= toUnixMs && (m.ToUnixMs ?? m.FromUnixMs) >= fromUnixMs).OrderBy(m => m.FromUnixMs))
        {
            var at = Math.Max(fromUnixMs, mark.FromUnixMs);
            if (current.Count == 0 || at - start >= leastMs)
            {
                Close();
                start = at;
            }

            current.Add(mark);
        }

        Close();
        return groups;
    }

    /// <summary>The words of a mark's tooltip, one line per mark with its time; a long list ends with "and 4 more".</summary>
    public static string MarkText(RangeMarkGroup group, long fromUnixMs, long toUnixMs, RangeClock clock)
    {
        ArgumentNullException.ThrowIfNull(group);
        const int Most = 6;
        string At(long ms) => TimeText(ms, fromUnixMs, toUnixMs, 0, clock);
        var lines = group.Marks.Take(group.Marks.Count > Most ? Most - 1 : Most).Select(m =>
        {
            var from = At(m.FromUnixMs);
            var to = m.ToUnixMs is { } end ? At(end) : from;
            return $"{(to == from ? from : $"{from} to {to}")}: {m.Text}";
        }).ToList();
        if (group.Marks.Count > Most)
        {
            lines.Add($"and {(group.Marks.Count - lines.Count).ToString(clock?.Culture)} more");
        }

        return string.Join("\n", lines);
    }

    private static int Seriousness(HistoryMarkKind kind) => kind switch
    {
        HistoryMarkKind.Crash => 3,
        HistoryMarkKind.Critical => 2,
        HistoryMarkKind.Warning => 1,
        _ => 0,
    };

    /// <param name="step">In base units.</param>
    private static RangeScale Ticks(double low, double high, double step, ShownUnit shown, IFormatProvider culture)
    {
        var count = Math.Clamp((int)Math.Round((high - low) / step), 1, 64);
        var shownStep = step * shown.Factor;
        var decimals = 0;
        while (decimals < 6 && Math.Abs(Math.Round(shownStep, decimals) - shownStep) > shownStep * 1e-6)
        {
            decimals++;
        }

        var ticks = new RangeScaleTick[count + 1];
        for (var i = 0; i <= count; i++)
        {
            var value = low + ((high - low) * i / count);
            var number = Math.Round(shown.ToShown(value), decimals) + 0.0; // + 0: never "-0"
            var text = number.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), culture);
            ticks[i] = new RangeScaleTick(value, i == count ? shown.WithUnit(text) : text); // the unit once, at the top
        }

        return new RangeScale(low, high, ticks) { RateUnit = shown.RateUnit };
    }

    /// <summary>1, 2, 2.5 or 5 × 10^n, the smallest that is at least <paramref name="step"/>.</summary>
    private static double NiceStep(double step)
    {
        if (!double.IsFinite(step) || step <= 0)
        {
            return 1;
        }

        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(step)));
        foreach (var factor in (ReadOnlySpan<double>)[1, 2, 2.5, 5])
        {
            if (factor * magnitude >= step * (1 - 1e-9))
            {
                return factor * magnitude;
            }
        }

        return 10 * magnitude;
    }

    /// <summary>How the app shows values of a kind: shown = base × Factor + Offset.</summary>
    private readonly record struct ShownUnit(double Factor, double Offset, string Unit, int? RateUnit = null)
    {
        /// <param name="largest">The largest value on the scale: it decides between KB/s and MB/s.</param>
        /// <param name="nextUnitFrom">
        /// 1000 for a scale: up to 1,023 KB/s it would end at 1,500 KB/s, and at 1,024 already at 1 MB/s, so the line would jump.
        /// </param>
        public static ShownUnit Of(SensorKind kind, TemperatureUnit unit, double largest, double nextUnitFrom = 1024)
        {
            if (kind == SensorKind.Throughput)
            {
                string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
                var power = 0;
                while (largest >= nextUnitFrom && power < units.Length - 1)
                {
                    largest /= 1024;
                    power++;
                }

                return new ShownUnit(1 / Math.Pow(1024, power), 0, units[power], power);
            }

            var text = UnitFormatter.Format(kind, 1, unit, CultureInfo.InvariantCulture);
            var space = text.IndexOf(' ', StringComparison.Ordinal);
            var isFahrenheit = unit == TemperatureUnit.Fahrenheit && (kind is SensorKind.Temperature or SensorKind.TemperatureDifference);
            return new ShownUnit(isFahrenheit ? 1.8 : 1, isFahrenheit && kind == SensorKind.Temperature ? 32 : 0, space < 0 ? "" : text[(space + 1)..]);
        }

        public double ToShown(double value) => (value * Factor) + Offset;

        public double ToBase(double shown) => (shown - Offset) / Factor;

        public string WithUnit(string number) => Unit.Length == 0 ? number : $"{number} {Unit}";
    }
}
