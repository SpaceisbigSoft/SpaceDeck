using System.Globalization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Dashboards;

/// <summary>Numbers in the rows of the new look's sections and on its cooler screen.</summary>
public static class SectionText
{
    /// <summary>What stands for a number when all readings have stopped.</summary>
    public const string Dash = "–";

    /// <summary>These read better without decimals in a row: "5,400 MHz", "62 °C", "95 W".</summary>
    public static int? DecimalsOf(SensorKind kind) =>
        kind is SensorKind.Temperature or SensorKind.Clock or SensorKind.Load or SensorKind.Power or SensorKind.Fan or SensorKind.Control or SensorKind.Level ? 0 : null;

    /// <summary>A reading as a row writes it.</summary>
    /// <param name="total">A graphics card's memory: "5.1 of 8 GB".</param>
    /// <param name="decimals">Null = as usual for the kind.</param>
    public static string Of(SensorKind kind, float? value, double? total, int? decimals, TemperatureUnit unit, IFormatProvider? culture = null)
    {
        if (value is not { } v || !float.IsFinite(v))
        {
            return Dash;
        }

        return kind is SensorKind.Data or SensorKind.SmallData && decimals is null
            ? ReadingText.Memory(kind, v, total, culture)
            : UnitFormatter.Format(kind, v, decimals ?? DecimalsOf(kind), unit, culture);
    }

    /// <summary>
    /// A text as wide as this kind of reading usually gets ("8,888 RPM", "888 °C"): it holds the column, so a fan passing
    /// 1,000 RPM moves nothing.
    /// </summary>
    /// <param name="highest">The highest reading so far.</param>
    public static string Widest(SensorKind kind, float? highest, double? total, TemperatureUnit unit, IFormatProvider? culture = null)
    {
        if (kind == SensorKind.Throughput)
        {
            return "888" + NumberFormatInfo.GetInstance(culture ?? CultureInfo.CurrentCulture).NumberDecimalSeparator + "8 MB/s";
        }

        if (kind == SensorKind.TimeSpan)
        {
            return UnitFormatter.WidestDuration;
        }

        double usual = kind switch
        {
            SensorKind.Temperature or SensorKind.Load or SensorKind.Control or SensorKind.Level => 100,
            SensorKind.Clock or SensorKind.Fan => 8888,
            SensorKind.Power => 888,
            SensorKind.Data or SensorKind.SmallData => total ?? 0,
            _ => 0,
        };
        var seen = highest is { } h && float.IsFinite(h) ? Math.Abs(h) : 0;
        var text = Of(kind, (float)Math.Max(usual, seen), total, null, unit, culture);
        return string.Concat(text.Select(c => char.IsAsciiDigit(c) ? '8' : c)); // tabular digits are all equally wide
    }

    /// <summary>A clock where every pixel counts (the narrow sidebar): "5.4 GHz".</summary>
    public static string ShortClock(float? megahertz, IFormatProvider? culture = null) =>
        megahertz is { } v && float.IsFinite(v) ? string.Create(culture ?? CultureInfo.CurrentCulture, $"{v / 1000:0.0} GHz") : Dash;
}
