using System.Globalization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Formatting;

public enum TemperatureUnit
{
    Celsius,
    Fahrenheit,
}

/// <summary>Turns raw sensor values into display strings with sensible precision per kind.</summary>
public static class UnitFormatter
{
    public const string Missing = "—";

    public static float CelsiusToFahrenheit(float celsius) => (celsius * 9f / 5f) + 32f;

    /// <summary>Formats a value with its unit, e.g. <c>1.212 V</c>, <c>45.0 °C</c>, <c>1,250 RPM</c>.</summary>
    public static string Format(SensorKind kind, float? value, TemperatureUnit temperatureUnit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        if (value is not { } v || float.IsNaN(v) || float.IsInfinity(v))
        {
            return Missing;
        }

        culture = Grouped(culture);

        return kind switch
        {
            SensorKind.Temperature when temperatureUnit == TemperatureUnit.Fahrenheit
                => string.Create(culture, $"{CelsiusToFahrenheit(v):F1} °F"),
            SensorKind.Temperature => string.Create(culture, $"{v:F1} °C"),
            SensorKind.TemperatureDifference when temperatureUnit == TemperatureUnit.Fahrenheit
                => string.Create(culture, $"{v * 9f / 5f:F1} °F"),
            SensorKind.TemperatureDifference => string.Create(culture, $"{v:F1} °C"),
            SensorKind.Voltage => string.Create(culture, $"{v:F3} V"),
            SensorKind.Current => string.Create(culture, $"{v:F2} A"),
            SensorKind.Power => string.Create(culture, $"{v:F1} W"),
            SensorKind.Clock => string.Create(culture, $"{v:N0} MHz"),
            SensorKind.Frequency => string.Create(culture, $"{v:N0} Hz"),
            SensorKind.Fan => string.Create(culture, $"{v:N0} RPM"),
            SensorKind.Flow => string.Create(culture, $"{v:F1} L/h"),
            SensorKind.Load or SensorKind.Control or SensorKind.Level or SensorKind.Humidity
                => string.Create(culture, $"{v:F1} %"),
            SensorKind.Data => string.Create(culture, $"{v:F1} GB"),
            SensorKind.SmallData => string.Create(culture, $"{v:N0} MB"),
            SensorKind.Throughput => Rate(v, RateUnitOf(v, null), culture),
            SensorKind.TimeSpan => Duration(v, culture),
            SensorKind.Energy => string.Create(culture, $"{v:N0} mWh"),
            SensorKind.Noise => string.Create(culture, $"{v:F1} dBA"),
            SensorKind.Timing => string.Create(culture, $"{v:G4}"),
            _ => string.Create(culture, $"{v:G4}"),
        };
    }

    /// <summary>
    /// Like <see cref="Format"/> but with a fixed number of decimals (a dashboard tile setting). Throughput keeps its
    /// automatic B/s…GB/s scaling, and a time its hours and minutes. Null <paramref name="decimals"/> means the default precision.
    /// </summary>
    public static string Format(SensorKind kind, float? value, int? decimals, TemperatureUnit temperatureUnit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        var text = Format(kind, value, temperatureUnit, culture);
        if (decimals is not { } d || text == Missing || kind is SensorKind.Throughput or SensorKind.TimeSpan || value is not { } v)
        {
            return text;
        }

        culture = Grouped(culture);
        var shown = temperatureUnit != TemperatureUnit.Fahrenheit ? v
            : kind == SensorKind.Temperature ? CelsiusToFahrenheit(v)
            : kind == SensorKind.TemperatureDifference ? v * 9f / 5f
            : v;
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        var unit = space < 0 ? "" : text[space..];
        return shown.ToString("N" + Math.Clamp(d, 0, 4).ToString(CultureInfo.InvariantCulture), culture) + unit;
    }

    /// <summary>As wide as <see cref="Duration"/> usually gets.</summary>
    public const string WidestDuration = "88\u00A0h\u00A088 min";

    /// <summary>
    /// Seconds as people say them: "45 s", "33 min", "1 h 54 min", "3 d 4 h". What has begun but isn't over doesn't count, as on a
    /// clock. Only the last space is a plain one: the text before it is the number, the text after it the unit.
    /// </summary>
    public static string Duration(float seconds, IFormatProvider? culture = null)
    {
        culture = Grouped(culture);
        var all = (long)Math.Round(Math.Abs((double)seconds));
        var sign = seconds < 0 && all > 0 ? "-" : "";
        var (days, hours, minutes) = (all / 86_400, all / 3_600 % 24, all / 60 % 60);
        return all < 60 ? string.Create(culture, $"{sign}{all} s")
            : all < 3_600 ? string.Create(culture, $"{sign}{minutes} min")
            : days == 0 ? string.Create(culture, $"{sign}{hours}\u00A0h\u00A0{minutes} min")
            : string.Create(culture, $"{sign}{days:N0}\u00A0d\u00A0{hours} h");
    }

    /// <summary>"°C", "RPM": the unit <see cref="Format(SensorKind, float?, TemperatureUnit, IFormatProvider?)"/> writes; empty for a kind without one. A speed's changes with its size, so it has none here.</summary>
    public static string UnitOf(SensorKind kind, TemperatureUnit temperatureUnit = TemperatureUnit.Celsius)
    {
        var text = kind == SensorKind.Throughput ? "" : Format(kind, 0f, temperatureUnit, CultureInfo.InvariantCulture);
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? "" : text[(space + 1)..];
    }

    /// <summary>
    /// The culture for numbers, whose thousands never have a plain space between them (Windows lets the user type one): the
    /// first plain space in a text is where the unit begins, and a line may break there.
    /// </summary>
    internal static IFormatProvider Grouped(IFormatProvider? culture)
    {
        culture ??= CultureInfo.CurrentCulture;
        var numbers = NumberFormatInfo.GetInstance(culture);
        if (numbers.NumberGroupSeparator != " ")
        {
            return culture;
        }

        numbers = (NumberFormatInfo)numbers.Clone();
        numbers.NumberGroupSeparator = "\u00A0";
        return numbers;
    }

    private static readonly string[] RateUnits = ["B/s", "KB/s", "MB/s", "GB/s"];

    /// <summary>Below this share of its unit a rate goes back to the smaller one.</summary>
    private const double KeepsRateUnitFrom = 0.75;

    /// <summary>
    /// The unit for a live transfer rate that is shown in <paramref name="shown"/> now (null = not yet): up at 1,024, down only
    /// clearly below, so a rate around 1 MB/s doesn't change its unit, and with it the width of its text, every second.
    /// </summary>
    /// <returns>0 = B/s to 3 = GB/s, for <see cref="Rate"/>.</returns>
    public static int RateUnitOf(float bytesPerSecond, int? shown)
    {
        var value = Math.Abs((double)bytesPerSecond);
        var unit = 0;
        while (unit < RateUnits.Length - 1 && value >= Math.Pow(1024, unit + 1))
        {
            unit++;
        }

        return shown is { } kept && kept == unit + 1 && value >= KeepsRateUnitFrom * Math.Pow(1024, kept) ? kept : unit;
    }

    /// <summary>A transfer rate in the unit of <see cref="RateUnitOf"/>: "0.9 MB/s".</summary>
    public static string Rate(float bytesPerSecond, int unit, IFormatProvider? culture = null)
    {
        unit = Math.Clamp(unit, 0, RateUnits.Length - 1);
        var value = bytesPerSecond / Math.Pow(1024, unit);
        return unit == 0
            ? string.Create(Grouped(culture), $"{value:N0} {RateUnits[unit]}")
            : string.Create(Grouped(culture), $"{value:F1} {RateUnits[unit]}");
    }
}
