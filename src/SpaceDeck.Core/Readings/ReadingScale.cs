using System.Collections.Concurrent;
using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Readings;

/// <summary>The limits beside a bar, for the room there is.</summary>
/// <param name="Full">"warns at 85, critical from 95".</param>
/// <param name="Narrow">"limits 85 and 95", "below 800 and 600", "below 10, above 85".</param>
/// <param name="Shortest">"85 and 95".</param>
/// <param name="Single">Only the first: "warns at 85".</param>
public sealed record LimitWords(string Full, string Narrow, string Shortest, string Single);

/// <summary>
/// The scale under a reading in the new look: its ends, the texts printed there, the one mark for the limit, and the
/// limit in words. Positions are in the sensor's base unit (°C), texts in the unit the app shows.
/// </summary>
public sealed record ReadingScale
{
    /// <summary>False when there is nothing to draw: the CMOS battery, or no known maximum yet.</summary>
    public bool HasScale { get; private init; }

    public double Minimum { get; private init; }

    public double Maximum { get; private init; }

    /// <summary>The scale runs from the lowest to the highest reading seen, not from 0 (<see cref="ReadingFacts.Minimum"/>).</summary>
    public bool IsSeenRange { get; private init; }

    /// <summary>"0", "32" (°F), "−8 %", "0.712" (a Vcore).</summary>
    public string MinimumText { get; private init; } = "";

    /// <summary>"100", "212" (°F), "3,620", "+8 %".</summary>
    public string MaximumText { get; private init; } = "";

    /// <summary>"0" at the middle of a voltage scale (its nominal value); null for other scales.</summary>
    public string? MiddleText { get; private init; }

    /// <summary>The value halfway up, for a graph's middle line: "50", "122" (°F), "0" on a voltage scale.</summary>
    public string HalfText { get; private init; } = "";

    /// <summary>
    /// Where the mark stands (0–1): the warning limit, or the critical one when there is no warning. It doesn't depend on
    /// the reading, so it never moves with the state. Null without an upper limit, on voltages, or past the scale.
    /// </summary>
    public double? Mark { get; private init; }

    /// <summary>The critical limit's place on the scale, 0–1, when it is above the first one; null without one.</summary>
    public double? CriticalMark { get; private init; }

    /// <summary>"warns at 85", "critical from 95", "no limit set" (temperatures only), or empty.</summary>
    public string LimitText { get; private init; } = "";

    /// <summary>The same with both limits, for a critical reading: "warns at 85, critical from 95".</summary>
    public string FullLimitText { get; private init; } = "";

    /// <summary>
    /// The limits in the sensor table, the same whatever the state: "warns at 85, critical from 95". Of more than two numbers
    /// only the warning's ("warns below 11.4 or above 12.6"): there is no room for four.
    /// </summary>
    public string BothLimitsText { get; private init; } = "";

    /// <summary>The marks on a bar: one for each number in <see cref="Words"/>.</summary>
    public RulerMarks Marks { get; private init; }

    /// <summary>The place of the limit in <see cref="LimitWords.Single"/>, 0–1; an end of the scale when it lies beyond it, null without a limit.</summary>
    public double? SingleMark { get; private init; }

    /// <summary>The limits beside a bar. On a tile's own scale only those it reaches.</summary>
    public LimitWords Words { get; private init; } = new("", "", "", "");

    /// <summary>Limits with numbers are set and named by <see cref="Words"/>, whether a learned scale reaches them yet or not.</summary>
    public bool HasLimitWords { get; private init; }

    /// <summary>The line in a graph and the mark on a gauge, 0–1: the first limit on the scale, an upper one before a low one.</summary>
    public double? LineMark { get; private init; }

    /// <summary>The limit at <see cref="LineMark"/>, "warns at 85"; empty without one.</summary>
    public string LineText { get; private init; } = "";

    /// <summary>The words that belong to a state: both limits once it is critical.</summary>
    public string LimitTextFor(BarState state) => state == BarState.Critical ? FullLimitText : LimitText;

    /// <summary>Only the critical limit: "critical from 95"; empty without one of its own words.</summary>
    private string CriticalText { get; init; } = "";

    /// <summary>One limit where both don't fit: the critical one once it is critical.</summary>
    public string ShortLimitTextFor(BarState state) => state == BarState.Critical && CriticalText.Length > 0 ? CriticalText : LimitText;

    private SensorKind Kind { get; init; }

    private TemperatureUnit Unit { get; init; }

    /// <summary>A reading's position on the scale (0–1); null without a reading or a scale.</summary>
    public double? PositionOf(double? value) =>
        HasScale && value is { } v && double.IsFinite(v) ? Math.Clamp((v - Minimum) / (Maximum - Minimum), 0, 1) : null;

    public static ReadingScale Of(ReadingFacts reading, TemperatureUnit unit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        ArgumentNullException.ThrowIfNull(reading);
        culture ??= CultureInfo.CurrentCulture;
        var limits = ReadingRules.LimitsOf(reading);
        var rule = limits?.Rule;
        var key = new Key(reading.Kind, reading.Nominal, reading.Minimum, reading.Maximum, reading.TileMinimum, reading.TileMaximum, limits?.Source,
            rule?.WarningAbove, rule?.CriticalAbove, rule?.WarningBelow, rule?.CriticalBelow, unit, NumberFormatInfo.GetInstance(culture));
        if (Written.TryGetValue(key, out var known))
        {
            return known;
        }

        if (Written.Count >= MostWritten)
        {
            Written.Clear();
        }

        return Written.GetOrAdd(key, Make(reading, limits, unit, culture)); // not written over: another thread may have just made it
    }

    /// <summary>Everything a scale is made from. The number format by itself: two cultures of one name can write numbers differently.</summary>
    private readonly record struct Key(SensorKind Kind, double? Nominal, double? Minimum, double? Maximum, double? TileMinimum, double? TileMaximum, LimitSource? Source,
        double? WarningAbove, double? CriticalAbove, double? WarningBelow, double? CriticalBelow, TemperatureUnit Unit, NumberFormatInfo Numbers);

    /// <summary>Asked for with every reading of every sensor, and nearly always the same: written once. Emptied when full, as learned maxima leave old ones behind.</summary>
    private static readonly ConcurrentDictionary<Key, ReadingScale> Written = new();

    private const int MostWritten = 1000;

    private static ReadingScale Make(ReadingFacts reading, ReadingLimits? limits, TemperatureUnit unit, IFormatProvider culture)
    {
        var (shortText, fullText, criticalText, named, write) = WordsOf(reading, limits, unit, culture);
        var words = named.Count > 0 ? write(named) : new(shortText, shortText, shortText, shortText);
        var scale = new ReadingScale
        {
            LimitText = shortText,
            FullLimitText = fullText,
            CriticalText = criticalText,
            BothLimitsText = words.Full,
            Words = words,
            HasLimitWords = named.Count > 0,
            Kind = reading.Kind,
            Unit = unit,
        };

        var ownScale = reading.TileMinimum is not null || reading.TileMaximum is not null;
        if (!ownScale && reading.Nominal is { } nominal)
        {
            // The battery only has a minimum: a percentage of 3 V says nothing about it.
            if (VoltageRails.IsBattery(nominal) || nominal == 0)
            {
                return scale;
            }

            var tolerance = VoltageRails.TolerancesOf(nominal).Critical;
            var reach = Math.Abs(nominal) * tolerance;
            var percent = (tolerance * 100).ToString("0", culture);
            return scale with
            {
                HasScale = true,
                Minimum = nominal - reach,
                Maximum = nominal + reach,
                MinimumText = $"−{percent} %",
                MiddleText = "0",
                HalfText = "0",
                MaximumText = $"+{percent} %",
            };
        }

        var isSeenRange = !ownScale && reading.Minimum is not null;
        var minimum = reading.TileMinimum ?? (isSeenRange ? reading.Minimum!.Value : 0);
        var maximum = reading.TileMaximum is { } own && own > minimum ? own : ReadingRules.MaximumOf(reading);
        if (maximum is not { } max || max <= minimum)
        {
            return scale;
        }

        double? mark = limits is { Rule: var rule } && (rule.WarningAbove ?? rule.CriticalAbove) is { } limit ? (limit - minimum) / (max - minimum) : null;
        double? critical = limits is { Rule: { WarningAbove: not null, CriticalAbove: { } second } } ? (second - minimum) / (max - minimum) : null;
        double Share(NamedLimit limit) => (limit.Value - minimum) / (max - minimum);
        bool IsOnScale(NamedLimit limit) => Share(limit) is >= 0 and <= 1;
        var drawn = named.Where(IsOnScale).ToList();
        var barWords = !ownScale || drawn.Count == named.Count ? words : write(drawn);

        // Not for "if it stops", which names no number.
        var line = named.Count == 0 ? [] : LimitsIn(limits!.Rule).OrderBy(l => l.IsLow).Where(IsOnScale).Take(1).ToList();
        return scale with
        {
            HasScale = true,
            Marks = RulerMarks.Of(drawn.Select(l => new RulerMark(Share(l), l.IsLow))),
            SingleMark = (ownScale ? drawn : named) is [var single, ..] ? Math.Clamp(Share(single), 0, 1) : null,

            // Not for a learned end: it grows when a reading passes its limit, and the words would come and go with the state.
            Words = barWords,
            HasLimitWords = barWords.Full.Length > 0 && named.Count > 0,
            LineMark = line.Count > 0 ? Share(line[0]) : null,
            LineText = line.Count > 0 ? write(line).Full : "",
            CriticalMark = critical is >= 0 and <= 1 ? critical : null,
            IsSeenRange = isSeenRange,
            Minimum = minimum,
            Maximum = max,
            MinimumText = isSeenRange ? Volts(minimum, culture) : End(reading.Kind, minimum, unit, culture),
            MaximumText = isSeenRange ? Volts(max, culture) : End(reading.Kind, max, unit, culture),
            HalfText = isSeenRange ? Volts((minimum + max) / 2, culture) : End(reading.Kind, (minimum + max) / 2, unit, culture),
            Mark = mark is >= 0 and <= 1 ? mark : null,
        };
    }

    /// <summary>
    /// One scale for several readings in a graph: the one that reaches highest, from the lowest start of them all, so no line is
    /// cut off. Rails of different voltages share no percentages: theirs is in volts. Null while one of them has no scale.
    /// </summary>
    public static ReadingScale? Together(IReadOnlyList<ReadingScale> scales, IFormatProvider? culture = null)
    {
        ArgumentNullException.ThrowIfNull(scales);
        if (scales.Count == 0 || scales.Any(s => !s.HasScale))
        {
            return null;
        }

        culture ??= CultureInfo.CurrentCulture;
        var top = scales.MaxBy(s => s.Maximum)!;
        var lowest = scales.Min(s => s.Minimum);
        if (lowest >= top.Minimum)
        {
            return top;
        }

        string Text(double value) => top.IsSeenRange || top.MiddleText is not null ? Volts(value, culture) : End(top.Kind, value, top.Unit, culture);
        double? Moved(double? mark) => mark is not { } m ? null : (top.Minimum + (m * (top.Maximum - top.Minimum)) - lowest) / (top.Maximum - lowest);
        return top with
        {
            Minimum = lowest,
            MinimumText = Text(lowest),
            MiddleText = null,
            HalfText = Text((lowest + top.Maximum) / 2),
            MaximumText = Text(top.Maximum),
            Mark = Moved(top.Mark),
            CriticalMark = Moved(top.CriticalMark),
            LineMark = Moved(top.LineMark),
            SingleMark = Moved(top.SingleMark),
            Marks = RulerMarks.Of(top.Marks.All.Select(m => m with { At = Moved(m.At)!.Value })),
        };
    }

    private static string Volts(double value, IFormatProvider culture) => value.ToString("0.00#", culture);

    private readonly record struct NamedLimit(double Value, bool IsLow, bool IsCritical);

    /// <summary>The numbers a bar and the table name: both limits, or only the warning where that would be more than two.</summary>
    private static List<NamedLimit> NamedOf(AlertRule rule)
    {
        var all = LimitsIn(rule);
        var warns = all.Where(l => !l.IsCritical).ToList();
        return all.Count > 2 && warns.Count > 0 ? warns : all;
    }

    /// <summary>All of a rule's limits: the warning's before the critical ones, of each the low one first.</summary>
    private static List<NamedLimit> LimitsIn(AlertRule rule)
    {
        var limits = new List<NamedLimit>();
        Add(rule.WarningBelow, true, false);
        Add(rule.WarningAbove, false, false);
        Add(rule.CriticalBelow, true, true);
        Add(rule.CriticalAbove, false, true);
        return limits;

        void Add(double? value, bool isLow, bool isCritical)
        {
            if (value is { } v)
            {
                limits.Add(new(v, isLow, isCritical));
            }
        }
    }

    /// <summary>The words for up to two limits, from the longest to the shortest.</summary>
    private static LimitWords Write(IReadOnlyList<NamedLimit> limits, Func<double, string> number)
    {
        double? At(bool isCritical, bool isLow) => limits.Where(l => l.IsCritical == isCritical && l.IsLow == isLow).Select(l => (double?)l.Value).FirstOrDefault();
        string All(params string?[] parts) => string.Join(", ", parts.OfType<string>());
        var text = All(Phrase("warns", "at", At(false, true), At(false, false), number), Phrase("critical", "from", At(true, true), At(true, false), number));
        if (limits.Count < 2)
        {
            return new(text, text, text, text);
        }

        // "80 and 90 %": the sign once. Two on different sides stand as on the scale, the low one first.
        var (first, second) = limits[1].IsLow && !limits[0].IsLow ? (limits[1], limits[0]) : (limits[0], limits[1]);
        var (one, other) = (number(first.Value), number(second.Value));
        var pair = $"{(one.EndsWith(" %", StringComparison.Ordinal) ? one[..^2] : one)} and {other}";
        return new(text, first.IsLow != second.IsLow ? $"below {one}, above {other}" : first.IsLow ? "below " + pair : "limits " + pair, pair,
            Write([limits[0]], number).Full);
    }

    private static (string Short, string Full, string Critical, List<NamedLimit> Named, Func<IReadOnlyList<NamedLimit>, LimitWords> Write) WordsOf(ReadingFacts reading, ReadingLimits? limits, TemperatureUnit unit, IFormatProvider culture)
    {
        if (limits is null)
        {
            var none = reading.Kind == SensorKind.Temperature ? "no limit set" : "";
            return (none, none, "", [], _ => new("", "", "", ""));
        }

        var rule = limits.Rule;
        if (reading.Kind == SensorKind.Fan && rule is { WarningAbove: null, CriticalAbove: null, WarningBelow: null, CriticalBelow: <= StoppedRpm and var stopped })
        {
            // The number once it is critical: a fan at 150 RPM still turns.
            return ("if it stops", stopped < 1 ? "if it stops" : $"if it stops ({Limit(reading.Kind, stopped, unit, culture)} or less)", "", [], _ => new("", "", "", ""));
        }

        // Memory in GB or MB with the section's thresholds: those are percentages of the total.
        var ofTotal = limits.Source == LimitSource.Section && reading.Kind is SensorKind.Data or SensorKind.SmallData ? ReadingRules.MaximumOf(reading) : null;
        string Number(double limit) => ofTotal is { } total
            ? (limit / total * 100).ToString("0", culture) + " %"
            : Limit(reading.Kind, limit, unit, culture);

        var warns = Phrase("warns", "at", rule.WarningBelow, rule.WarningAbove, Number);
        var critical = Phrase("critical", "from", rule.CriticalBelow, rule.CriticalAbove, Number);
        var (full, last) = warns is null ? (critical ?? "", critical ?? "") : critical is null ? (warns, "") : ($"{warns}, {critical}", critical);
        return (warns ?? full, full, last, NamedOf(rule), named => Write(named, Number));
    }

    /// <summary>Limits up to this speed only catch a fan that has stopped (the default for pumps and CPU fans is 200).</summary>
    private const double StoppedRpm = 200;

    private static string? Phrase(string verb, string above, double? low, double? high, Func<double, string> number) => (low, high) switch
    {
        ({ } l, { } h) => $"{verb} below {number(l)} or above {number(h)}",
        ({ } l, null) => $"{verb} below {number(l)}",
        (null, { } h) => $"{verb} {above} {number(h)}",
        _ => null,
    };

    private static double Shown(SensorKind kind, double value, TemperatureUnit unit) =>
        unit != TemperatureUnit.Fahrenheit ? value
        : kind == SensorKind.Temperature ? (value * 9 / 5) + 32
        : kind == SensorKind.TemperatureDifference ? value * 9 / 5
        : value;

    private static string Limit(SensorKind kind, double value, TemperatureUnit unit, IFormatProvider culture) => kind is SensorKind.Throughput or SensorKind.TimeSpan
        ? UnitFormatter.Format(kind, (float)value, unit, culture)
        : Shown(kind, value, unit).ToString(kind == SensorKind.Voltage ? "0.###" : "#,0.#", culture);

    private static string End(SensorKind kind, double value, TemperatureUnit unit, IFormatProvider culture)
    {
        if (kind is SensorKind.Throughput or SensorKind.TimeSpan && value != 0)
        {
            return UnitFormatter.Format(kind, (float)value, unit, culture);
        }

        var shown = Shown(kind, value, unit);
        return shown.ToString(Math.Abs(shown) >= 10 && kind != SensorKind.Temperature ? "N0" : "0.##", culture);
    }
}
