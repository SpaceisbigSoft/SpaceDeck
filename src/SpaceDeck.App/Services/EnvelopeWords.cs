using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// The texts under a Headroom track. They change only with the scale, a limit or the unit, never with the reading.
/// </summary>
/// <param name="End">"100°C", "3,001 RPM".</param>
/// <param name="LongEnd">The same with what it is, where there is room: "204 W highest seen".</param>
/// <param name="Warning">The first limit: "warn 85°"; "critical 95°" when only that one is set.</param>
/// <param name="Critical">The second one, the number alone.</param>
/// <param name="IsCriticalOnly">The first limit is the critical one.</param>
public sealed record EnvelopeWords(string Start, string Middle, string End, string LongEnd, string Warning, string Critical, bool IsCriticalOnly)
{
    private static readonly string[] BeforeNumber = [" at ", " from ", " above "];

    public static EnvelopeWords None { get; } = new("", "", "", "", "", "", false);

    public static EnvelopeWords Of(ReadingBar reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (!double.IsFinite(reading.Maximum))
        {
            return None;
        }

        var kind = reading.Sensor.Kind;
        var isTemperature = kind == SensorKind.Temperature;
        var isPercent = kind is SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity;
        var isMemory = kind is SensorKind.Data or SensorKind.SmallData;
        var sample = reading.Format(0);
        var space = sample.IndexOf(' ', StringComparison.Ordinal);
        var unit = reading.IsDeviation || kind == SensorKind.Throughput || space < 0 ? "" : isTemperature ? sample[(space + 1)..] : sample[space..];

        string On(double value, string text) => text.Length == 0 ? ""
            : isMemory ? reading.Format((float)value)
            : isPercent && unit.Length == 0 ? text + " %"
            : text + unit;

        var end = On(reading.Maximum, reading.MaximumText);
        var limit = double.IsFinite(reading.Mark) ? reading.ShortLimitText : "";
        var isCritical = limit.StartsWith("critical", StringComparison.Ordinal);
        var from = BeforeNumber.Max(w => limit.LastIndexOf(w, StringComparison.Ordinal) is >= 0 and var at ? at + w.Length : -1);
        var degree = isTemperature ? "°" : "";
        var warning = from < 0 ? "" : $"{(isCritical ? "critical" : "warn")} {limit[from..]}{degree}";
        var middle = !double.IsFinite(reading.Mark) && isTemperature && reading.ShortLimitText == "no limit set" ? "No limit set"
            : reading.IsDeviation ? reading.MiddleText
            : On((reading.Minimum + reading.Maximum) / 2, reading.HalfText);
        return new(
            isMemory ? reading.MinimumText : On(reading.Minimum, reading.MinimumText),
            middle,
            end,
            Source(reading) is { } source ? $"{end} {source}" : end,
            warning,
            CriticalNumber(reading, isTemperature, isPercent || isMemory),
            isCritical);
    }

    private static string CriticalNumber(ReadingBar reading, bool isTemperature, bool isShare)
    {
        if (!double.IsFinite(reading.CriticalMark))
        {
            return "";
        }

        if (isShare)
        {
            return string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{reading.CriticalMark * 100:0.#} %");
        }

        var text = reading.Format((float)(reading.Minimum + (reading.CriticalMark * (reading.Maximum - reading.Minimum))));
        return isTemperature && text.IndexOf(' ', StringComparison.Ordinal) is > 0 and var at ? text[..at] + "°" : text;
    }

    /// <summary>What a scale's end is, unless the tile has a scale of its own or the end speaks for itself.</summary>
    private static string? Source(ReadingBar reading)
    {
        var sensor = reading.Sensor;
        bool Is(float? learned) => learned is { } max && Math.Abs(max - reading.Maximum) <= Math.Abs(max) * 0.001;
        switch (sensor.Kind)
        {
            case SensorKind.Fan:
                var (rpm, source) = FanScale.MaxFor(sensor);
                return !Is(rpm) ? null : source == FanMaxSource.HighestSeen ? "highest seen" : "full speed";
            case SensorKind.Power:
                return Is(PowerScale.MaxFor(sensor)) ? "highest seen" : null;
            case SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity or SensorKind.Data or SensorKind.SmallData:
                return null;
            default:
                return !reading.IsDeviation && Is(BarPeakScale.MaxFor(sensor)) ? "highest seen" : null;
        }
    }
}
