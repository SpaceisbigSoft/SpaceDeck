using System.Globalization;

namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Turns a reading's share of its scale into degrees; the scale is the user's own where one is set for the sensor.</summary>
internal sealed class TemperatureScale
{
    private readonly double _minimum;
    private readonly double _maximum;

    public TemperatureScale(PumpDisplayValue value)
    {
        IsFahrenheit = value.Unit.Contains('F', StringComparison.Ordinal);
        _minimum = Parse(value.MinimumText) ?? (IsFahrenheit ? 32 : 0);
        _maximum = Parse(value.MaximumText) ?? (IsFahrenheit ? 212 : 100);
    }

    public bool IsFahrenheit { get; }

    /// <summary>In the unit the user sees.</summary>
    public double Shown(double share) => _minimum + ((_maximum - _minimum) * share);

    public double Celsius(double share) => ToCelsius(Shown(share), IsFahrenheit);

    public static double ToCelsius(double shown, bool isFahrenheit) => isFahrenheit ? (shown - 32) * 5 / 9 : shown;

    private static double? Parse(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number)
        || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ? number : null;
}
