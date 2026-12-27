using System.Globalization;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Screens;

/// <summary>What a ready-made cooler display can show.</summary>
public enum PumpDisplayPart
{
    Cpu,
    Gpu,
    Coolant,
    Pump,
}

/// <summary>How a reading on a ready-made cooler display is; full load isn't trouble, so it is normal there.</summary>
public enum PumpDisplayState
{
    Normal,
    NoReading,
    Warning,
    Critical,
}

/// <summary>One picked sensor as it is now, for <see cref="PumpDisplayModel.Of"/>.</summary>
/// <param name="Facts">Its limits and maximum, as everywhere else.</param>
/// <param name="Value">In the sensor's base unit (°C); null without a reading.</param>
/// <param name="Peak">Its highest reading so far.</param>
/// <param name="Missing">What to say in place of the value ("No reading since 9:14 PM"); empty while there is one.</param>
public sealed record PumpDisplayReading(ReadingFacts Facts, double? Value, double? Peak = null, string Missing = "")
{
    /// <summary>Its bar is full although the number is a little below the maximum: a fan or pump driven at 100 %.</summary>
    public bool IsFull { get; init; }
}

/// <summary>One reading as a ready-made display shows it. Every place on the scale is a share of it, 0–1.</summary>
public sealed record PumpDisplayValue
{
    public PumpDisplayPart Part { get; init; }

    /// <summary>"CPU", "GPU", "Coolant" or "Pump".</summary>
    public string Name { get; init; } = "";

    /// <summary>"°C", "°F" or "RPM".</summary>
    public string Unit { get; init; } = "";

    /// <summary>The number alone: "69", "2,910"; "—" without a reading.</summary>
    public string Number { get; init; } = UnitFormatter.Missing;

    public PumpDisplayState State { get; init; } = PumpDisplayState.NoReading;

    public bool HasValue => State != PumpDisplayState.NoReading;

    /// <summary>A limit is passed.</summary>
    public bool IsTrouble => State is PumpDisplayState.Warning or PumpDisplayState.Critical;

    /// <summary>False when it isn't known yet what a full bar would be (a pump never seen running): no bar then.</summary>
    public bool HasScale { get; init; }

    /// <summary>How full the bar is; 0 without a reading.</summary>
    public double Fraction { get; init; }

    /// <summary>The highest reading so far; null without a reading now.</summary>
    public double? Peak { get; init; }

    /// <summary>The same in words: "74°", "3,056"; empty without one.</summary>
    public string PeakText { get; init; } = "";

    /// <summary>The upper limits; null without one, or past the end of the scale.</summary>
    public double? Warning { get; init; }

    public double? Critical { get; init; }

    /// <summary>The ends of the scale: "0" and "100" (°F: "32" and "212").</summary>
    public string MinimumText { get; init; } = "";

    public string MaximumText { get; init; } = "";
}

/// <summary>The one passed limit that matters most now, in words; without one, that the cooler's own reading is missing.</summary>
/// <param name="Text">"Warns at 85 °C" for the main reading, "GPU warns at 80 °C" for another, "Critical: from 95 °C"; "No coolant reading".</param>
/// <param name="State">Never <see cref="PumpDisplayState.Normal"/>.</param>
public sealed record PumpDisplayAlert(string Text, PumpDisplayState State);

/// <summary>
/// What a ready-made cooler display says: one main reading, up to three more, and words for trouble. Pure data, so a
/// design only draws. A sensor this PC doesn't have is left out, and the next one takes the main place.
/// </summary>
public sealed record PumpDisplayModel
{
    /// <summary>Both sides of the square every ready-made display is drawn in.</summary>
    public const double Units = 480;

    /// <summary>The processor, or the first reading there is.</summary>
    public required PumpDisplayValue Main { get; init; }

    /// <summary>Graphics card, coolant and pump, as far as there are any.</summary>
    public IReadOnlyList<PumpDisplayValue> Others { get; init; } = [];

    /// <summary>Why the main number is missing: "No readings since 7:30 PM"; empty while there is one.</summary>
    public string Notice { get; init; } = "";

    /// <summary>The worst passed limit, of equals the main reading's; without one, a lost coolant or pump reading; null when all is well.</summary>
    public PumpDisplayAlert? Alert { get; init; }

    /// <summary>A PC on an ordinary day, for the small pictures in the settings.</summary>
    public static PumpDisplayModel Example { get; } = Of(
        new(new ReadingFacts("cpu", SensorKind.Temperature, HardwareKind.Cpu, "CPU Package") { Rule = new AlertRule { WarningAbove = 85, CriticalAbove = 95 } }, 69, 74),
        new(new ReadingFacts("gpu", SensorKind.Temperature, HardwareKind.Gpu, "GPU Core") { Rule = new AlertRule { WarningAbove = 80, CriticalAbove = 88 } }, 78, 79),
        new(new ReadingFacts("coolant", SensorKind.Temperature, HardwareKind.Cooler, "Coolant"), 28, 31),
        new(new ReadingFacts("pump", SensorKind.Fan, HardwareKind.Cooler, "Pump") { Maximum = 3620 }, 2910, 3056))!;

    /// <param name="cpu">Null = this PC has no such sensor; the same for the others.</param>
    /// <param name="stopped">"No readings since 7:30 PM" when every reading stopped: no number is shown then. Null otherwise.</param>
    /// <returns>Null when there is no sensor at all.</returns>
    public static PumpDisplayModel? Of(
        PumpDisplayReading? cpu, PumpDisplayReading? gpu, PumpDisplayReading? coolant, PumpDisplayReading? pump,
        string? stopped = null, TemperatureUnit unit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var there = new List<(PumpDisplayPart Part, PumpDisplayReading Reading)>();
        foreach (var (part, reading) in new[] { (PumpDisplayPart.Cpu, cpu), (PumpDisplayPart.Gpu, gpu), (PumpDisplayPart.Coolant, coolant), (PumpDisplayPart.Pump, pump) })
        {
            if (reading is not null)
            {
                there.Add((part, stopped is null ? reading : reading with { Value = null, Missing = stopped }));
            }
        }

        if (there.Count == 0)
        {
            return null;
        }

        var values = there.ConvertAll(r => ValueOf(r.Part, r.Reading, unit, culture));
        var worst = Enumerable.Range(0, values.Count).MaxBy(i => values[i].State); // the first of equals
        return new PumpDisplayModel
        {
            Main = values[0],
            Others = values[1..],
            Notice = values[0].HasValue ? "" : there[0].Reading.Missing,
            Alert = AlertOf(there[worst].Reading, values[worst], isMain: worst == 0, unit, culture) ?? (values[0].HasValue ? LostOf(values) : null),
        };
    }

    /// <summary>
    /// The cooler's own readings are the ones many displays don't show: without words such a display would look as if all were well.
    /// </summary>
    private static PumpDisplayAlert? LostOf(List<PumpDisplayValue> values)
    {
        var lost = values.Where(v => !v.HasValue && v.Part is (PumpDisplayPart.Coolant or PumpDisplayPart.Pump)).Select(v => v.Name.ToLowerInvariant()).ToList();
        return lost.Count == 0 ? null : new($"No {string.Join(" or ", lost)} reading", PumpDisplayState.NoReading);
    }

    private static PumpDisplayValue ValueOf(PumpDisplayPart part, PumpDisplayReading reading, TemperatureUnit unit, IFormatProvider culture)
    {
        var facts = reading.Facts;
        var isTemperature = facts.Kind == SensorKind.Temperature;
        var value = reading.Value is { } v && double.IsFinite(v) ? v : (double?)null;
        var peak = value is null || reading.Peak is not { } highest || !double.IsFinite(highest) ? (double?)null : Math.Max(highest, value.Value);
        var scale = ReadingScale.Of(facts, unit, culture);
        var limits = ReadingRules.LimitsOf(facts)?.Rule;
        double? LimitAt(double? limit) => limit > scale.Minimum && limit <= scale.Maximum ? scale.PositionOf(limit) : null;
        string Number(double shown) => SensorWords.WithoutUnit(facts.Kind, ReadingText.Value(facts.Kind, (float)shown, unit, culture));
        return new PumpDisplayValue
        {
            Part = part,
            Name = part switch { PumpDisplayPart.Cpu => "CPU", PumpDisplayPart.Gpu => "GPU", PumpDisplayPart.Coolant => "Coolant", _ => "Pump" },
            Unit = !isTemperature ? "RPM" : unit == TemperatureUnit.Fahrenheit ? "°F" : "°C",
            Number = value is { } now ? Number(now) : UnitFormatter.Missing,
            State = value is null ? PumpDisplayState.NoReading : ReadingRules.Decide(facts, value, isFullLoad: false).State switch
            {
                BarState.Critical => PumpDisplayState.Critical,
                BarState.Warning => PumpDisplayState.Warning,
                _ => PumpDisplayState.Normal,
            },
            HasScale = scale.HasScale,
            Fraction = reading.IsFull && value is not null && scale.HasScale ? 1 : scale.PositionOf(value) ?? 0,
            Peak = scale.PositionOf(peak),
            PeakText = peak is { } top ? Number(top) + (isTemperature ? "°" : "") : "",
            Warning = LimitAt(limits?.WarningAbove),
            Critical = LimitAt(limits?.CriticalAbove),
            MinimumText = scale.MinimumText,
            MaximumText = scale.MaximumText,
        };
    }

    private static PumpDisplayAlert? AlertOf(PumpDisplayReading reading, PumpDisplayValue shown, bool isMain, TemperatureUnit unit, IFormatProvider culture)
    {
        if (!shown.IsTrouble || ReadingRules.LimitsOf(reading.Facts)?.Rule is not { } rule)
        {
            return null;
        }

        var isCritical = shown.State == PumpDisplayState.Critical;
        var (above, below) = isCritical ? (rule.CriticalAbove, rule.CriticalBelow) : (rule.WarningAbove, rule.WarningBelow);

        // The nearer one: the reading may be just back inside it, while its mark still stands.
        var isAbove = above is { } high && (below is not { } low || Math.Abs(reading.Value!.Value - high) <= Math.Abs(reading.Value.Value - low));
        if ((isAbove ? above : below) is not { } limit)
        {
            return null;
        }

        var kind = reading.Facts.Kind;
        var inUnit = kind == SensorKind.Temperature && unit == TemperatureUnit.Fahrenheit ? (limit * 9 / 5) + 32 : limit;
        var decimals = Math.Abs(inUnit - Math.Round(inUnit)) < 0.05 ? 0 : 1; // 88 °C is 190.4 °F

        // As in the status line. A reading exactly at the limit counts, so not "above".
        var words = $"{(isCritical ? "" : "warns ")}{(!isAbove ? "below" : isCritical ? "from" : "at")} {UnitFormatter.Format(kind, (float)limit, decimals, unit, culture)}";
        if (!isMain)
        {
            words = (shown.Part is PumpDisplayPart.Cpu or PumpDisplayPart.Gpu ? shown.Name : shown.Name.ToLowerInvariant()) + " " + words;
        }

        return new(isCritical ? "Critical: " + words : char.ToUpperInvariant(words[0]) + words[1..], shown.State);
    }
}
