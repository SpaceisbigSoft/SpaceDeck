using System.Globalization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Formatting;

/// <summary>Numbers as the new look writes them. The classic look keeps <see cref="UnitFormatter"/> and its decimals.</summary>
public static class ReadingText
{
    /// <summary>Whole temperatures and percentages ("46 °C", "93 %"); every other kind as <see cref="UnitFormatter"/> writes it.</summary>
    public static string Value(SensorKind kind, float? value, TemperatureUnit temperatureUnit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        if (kind is not (SensorKind.Temperature or SensorKind.TemperatureDifference or SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity))
        {
            return UnitFormatter.Format(kind, value, temperatureUnit, culture);
        }

        var text = UnitFormatter.Format(kind, value, 0, temperatureUnit, culture);
        return text.StartsWith("-0 ", StringComparison.Ordinal) ? text[1..] : text;
    }

    /// <summary>"6.8 of 8 GB" (or "600 of 900 MB" below 1 GB); without a known total just "6.8 GB".</summary>
    /// <param name="kind">Both values' kind: <see cref="SensorKind.SmallData"/> counts in MB, <see cref="SensorKind.Data"/> in GB.</param>
    public static string Memory(SensorKind kind, double? used, double? total, IFormatProvider? culture = null)
    {
        if (used is not { } u || !double.IsFinite(u))
        {
            return UnitFormatter.Missing;
        }

        culture ??= CultureInfo.CurrentCulture;
        var perGb = kind == SensorKind.SmallData ? 1024.0 : 1;
        var all = total is { } t && double.IsFinite(t) && t > 0 ? t / perGb : (double?)null;
        u /= perGb;
        if ((all ?? u) < 1)
        {
            return all is { } mb
                ? string.Create(culture, $"{u * 1024:N0} of {mb * 1024:N0} MB")
                : string.Create(culture, $"{u * 1024:N0} MB");
        }

        // One decimal for what is used, so the text keeps its width; "8" rather than "8.0" for the size.
        return all is { } gb ? string.Create(culture, $"{u:N1} of {gb:#,0.#} GB") : string.Create(culture, $"{u:N1} GB");
    }
}
