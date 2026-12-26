using System.Globalization;

namespace SpaceDeck.Core.Alerts;

/// <summary>A limit as the user reads and types it. Limits are kept in the sensor's own unit, temperatures in °C.</summary>
public static class LimitText
{
    /// <param name="isFahrenheit">The limit is a temperature, and temperatures are shown in °F.</param>
    public static string Show(double? value, bool isFahrenheit, IFormatProvider culture) =>
        value is { } v ? (isFahrenheit ? (v * 9 / 5) + 32 : v).ToString("0.###", culture) : "";

    /// <summary>Reads a typed limit; blank is none. False when it isn't a number a limit can be.</summary>
    /// <param name="saved">
    /// The limit the box was filled with. A text that still shows it gives it back as it was: the text is rounded, and one limit
    /// that is changed must not change the others.
    /// </param>
    public static bool TryRead(string text, double? saved, bool isFahrenheit, IFormatProvider culture, out double? value)
    {
        ArgumentNullException.ThrowIfNull(text);
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (saved is { } kept && double.IsFinite(kept) && text.Trim() == Show(kept, isFahrenheit, culture))
        {
            value = kept;
            return true;
        }

        if (!double.TryParse(text.Trim(), NumberStyles.Float, culture, out var parsed))
        {
            return false;
        }

        var limit = isFahrenheit ? (parsed - 32) * 5 / 9 : parsed;
        if (!double.IsFinite(limit)) // also a number so large that only the conversion makes it infinite
        {
            return false;
        }

        value = limit;
        return true;
    }
}
