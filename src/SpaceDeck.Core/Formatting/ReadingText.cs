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

    /// <summary>
    /// The same for a dashboard tile: also whole watts ("95 W") and rails with two decimals ("12.10 V"), and the tile's own
    /// decimals when it sets them.
    /// </summary>
    /// <param name="isRail">The voltage has a nominal value (a Vcore keeps its third decimal).</param>
    public static string Tile(SensorKind kind, float? value, int? decimals = null, bool isRail = false, TemperatureUnit temperatureUnit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        decimals ??= kind switch
        {
            SensorKind.Power => value is { } watts && Math.Abs(watts) < 9.95f ? 1 : 0,
            SensorKind.Voltage when isRail => 2,
            _ => null,
        };
        return decimals is { } d ? UnitFormatter.Format(kind, value, d, temperatureUnit, culture) : Value(kind, value, temperatureUnit, culture);
    }

    /// <summary>
    /// A text as wide as <see cref="Tile"/> gets for this reading ("8,888 RPM", "888 °C", "88.88 V"): a big number keeps room
    /// for it. It goes by the number of digits, so a new peak only changes it when it is longer than such a reading usually gets.
    /// </summary>
    /// <param name="scaleStart">The ends of its scale; null or NaN without one.</param>
    /// <param name="lowest">The lowest and highest reading so far.</param>
    public static string WidestTile(SensorKind kind, double? scaleStart, double? scaleEnd, float? lowest, float? highest, int? decimals = null, bool isRail = false,
        TemperatureUnit temperatureUnit = TemperatureUnit.Celsius, IFormatProvider? culture = null)
    {
        if (kind == SensorKind.Throughput)
        {
            // Up to 1,023.9 KB/s, then it is 1.0 MB/s.
            return "8888" + NumberFormatInfo.GetInstance(culture ?? CultureInfo.CurrentCulture).NumberDecimalSeparator + "8 MB/s";
        }

        if (kind == SensorKind.TimeSpan)
        {
            return UnitFormatter.WidestDuration;
        }

        var usual = kind switch
        {
            SensorKind.Fan or SensorKind.Clock => 1000,
            SensorKind.Temperature or SensorKind.TemperatureDifference or SensorKind.Load or SensorKind.Control or SensorKind.Level
                or SensorKind.Humidity or SensorKind.Power or SensorKind.Flow => 100,
            SensorKind.Current or SensorKind.Noise => 10,
            _ => 0f,
        };
        static float Finite(double? value) => value is { } v && double.IsFinite(v) ? (float)v : 0;
        string Text(float value) => Tile(kind, value, decimals, isRail, temperatureUnit, culture);
        var high = Text(Math.Max(usual, Math.Max(Finite(scaleEnd), Finite(highest))));
        var least = Math.Min(Finite(scaleStart), Finite(lowest));
        var low = Text(least); // a rail's "-12.10 V"

        // Watts below ten have a decimal: "-9.5 W" is wider than both "-10 W" and "888 W".
        var small = kind == SensorKind.Power && least < 0 ? Text(Math.Max(least, -9.9f)) : low;
        return string.Concat(new[] { high, low, small }.MaxBy(WidthOf)!.Select(c => char.IsAsciiDigit(c) ? '8' : c)); // tabular digits are all equally wide

        // Roughly, in tenths of a digit; the unit is the same in all of them.
        static int WidthOf(string text) => text.Sum(c => char.IsAsciiDigit(c) ? 10 : c is '-' or '\u2212' ? 8 : 4);
    }

    /// <summary>
    /// "95 of 172 W": watts beside the highest held. A short peak goes above that one, and then it is the end itself ("174 of
    /// 174 W"), so the words stay the same.
    /// </summary>
    public static string Power(float watts, double most, IFormatProvider? culture = null)
    {
        var number = Tile(SensorKind.Power, watts, culture: culture);
        return $"{number[..^2]} of {Tile(SensorKind.Power, Math.Max(watts, (float)most), culture: culture)}";
    }

    /// <summary>"6.8 of 8 GB" (or "600 of 900 MB" below 1 GB); without a known total just "6.8 GB".</summary>
    /// <param name="kind">Both values' kind: <see cref="SensorKind.SmallData"/> counts in MB, <see cref="SensorKind.Data"/> in GB.</param>
    public static string Memory(SensorKind kind, double? used, double? total, IFormatProvider? culture = null)
    {
        if (used is not { } u || !double.IsFinite(u))
        {
            return UnitFormatter.Missing;
        }

        culture = UnitFormatter.Grouped(culture);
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
