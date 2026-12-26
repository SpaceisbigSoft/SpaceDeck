using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Readings;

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
    /// The limits beside a bar and in the sensor table, the same whatever the state: "warns at 85, critical from 95". Where a
    /// limit has two sides only the first ("warns below 11.4 or above 12.6"): there is no room for four numbers.
    /// </summary>
    public string BothLimitsText { get; private init; } = "";

    /// <summary>The same for a narrow place: "limits 85 and 95", "limits below 800 and 600".</summary>
    public string NarrowLimitsText { get; private init; } = "";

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
        var (shortText, fullText, criticalText, narrowText) = Words(reading, limits, unit, culture);
        var scale = new ReadingScale
        {
            LimitText = shortText,
            FullLimitText = fullText,
            CriticalText = criticalText,
            BothLimitsText = narrowText is null ? shortText : fullText,
            NarrowLimitsText = narrowText ?? shortText,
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
        return scale with
        {
            HasScale = true,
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
        };
    }

    private static string Volts(double value, IFormatProvider culture) => value.ToString("0.00#", culture);

    /// <summary>Narrow is null unless there are two limits on the same side.</summary>
    private static (string Short, string Full, string Critical, string? Narrow) Words(ReadingFacts reading, ReadingLimits? limits, TemperatureUnit unit, IFormatProvider culture)
    {
        if (limits is null)
        {
            var none = reading.Kind == SensorKind.Temperature ? "no limit set" : "";
            return (none, none, "", null);
        }

        var rule = limits.Rule;
        if (reading.Kind == SensorKind.Fan && rule is { WarningAbove: null, CriticalAbove: null, WarningBelow: null, CriticalBelow: <= StoppedRpm and var stopped })
        {
            // The number once it is critical: a fan at 150 RPM still turns.
            return ("if it stops", stopped < 1 ? "if it stops" : $"if it stops ({Limit(reading.Kind, stopped, unit, culture)} or less)", "", null);
        }

        // Memory in GB or MB with the section's thresholds: those are percentages of the total.
        var ofTotal = limits.Source == LimitSource.Section && reading.Kind is SensorKind.Data or SensorKind.SmallData ? ReadingRules.MaximumOf(reading) : null;
        string Number(double limit) => ofTotal is { } total
            ? (limit / total * 100).ToString("0", culture) + " %"
            : Limit(reading.Kind, limit, unit, culture);

        var warns = Phrase("warns", "at", rule.WarningBelow, rule.WarningAbove, Number);
        var critical = Phrase("critical", "from", rule.CriticalBelow, rule.CriticalAbove, Number);
        var narrow = rule switch
        {
            { WarningAbove: { } first, CriticalAbove: { } second, WarningBelow: null, CriticalBelow: null } => Pair("", first, second),
            { WarningBelow: { } first, CriticalBelow: { } second, WarningAbove: null, CriticalAbove: null } => Pair("below ", first, second),
            _ => null,
        };
        return warns is null ? (critical ?? "", critical ?? "", critical ?? "", null)
            : critical is null ? (warns, warns, "", null)
            : (warns, $"{warns}, {critical}", critical, narrow);

        // "limits 80 and 90 %": the sign once.
        string Pair(string side, double first, double second) =>
            $"limits {side}{(ofTotal is null ? Number(first) : Number(first).Replace(" %", "", StringComparison.Ordinal))} and {Number(second)}";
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

    private static string Limit(SensorKind kind, double value, TemperatureUnit unit, IFormatProvider culture) => kind == SensorKind.Throughput
        ? UnitFormatter.Format(kind, (float)value, unit, culture)
        : Shown(kind, value, unit).ToString(kind == SensorKind.Voltage ? "0.###" : "#,0.#", culture);

    private static string End(SensorKind kind, double value, TemperatureUnit unit, IFormatProvider culture)
    {
        if (kind == SensorKind.Throughput && value != 0)
        {
            return UnitFormatter.Format(kind, (float)value, unit, culture);
        }

        var shown = Shown(kind, value, unit);
        return shown.ToString(Math.Abs(shown) >= 10 && kind != SensorKind.Temperature ? "N0" : "0.##", culture);
    }
}
