using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// Built-in limits so alerts are useful before anything is configured. Users can override or disable any of them
/// on the Alerts page. Deliberately conservative: only sensors where crossing the line really means something.
/// </summary>
public static class DefaultAlertRules
{
    /// <summary>
    /// Set when the hardware includes a battery (<see cref="TemperatureLimits.For"/>).
    /// </summary>
    public static bool IsLaptop { get; set; }

    /// <summary>The default rule for a sensor, or null if it has none.</summary>
    public static AlertRule? For(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        if (sensor.IsAdvanced)
        {
            return null;
        }

        return sensor.Kind switch
        {
            SensorKind.Temperature => Temperature(sensor),
            SensorKind.Voltage when sensor.Nominal is { } nominal => Voltage(sensor.Id, nominal),
            SensorKind.Fan when IsCritical(sensor.OriginalName) => new AlertRule { SensorId = sensor.Id, CriticalBelow = 200 },
            _ => null,
        };
    }

    private static AlertRule? Temperature(SensorItem sensor) =>
        TemperatureLimits.For(sensor.HardwareKind, sensor.GroupName, sensor.OriginalName, sensor.Id, IsLaptop, sensor.StickLimits) is { } limits
            ? new AlertRule { SensorId = sensor.Id, WarningAbove = limits.Warning, CriticalAbove = limits.Critical }
            : null;

    private static AlertRule? Voltage(string id, double nominal)
    {
        if (VoltageRails.IsBattery(nominal))
        {
            return new AlertRule { SensorId = id, WarningBelow = VoltageRails.BatteryWarningVolts, CriticalBelow = VoltageRails.BatteryCriticalVolts };
        }

        if (nominal <= 0)
        {
            return null; // -12 V is rarely monitored and has looser limits; leave it to the user.
        }

        // Same bands as the tolerance bars: warning outside ±5 %, critical outside ±8 %.
        return new AlertRule
        {
            SensorId = id,
            WarningBelow = Math.Round(nominal * (1 - VoltageRails.AtxTolerance), 3),
            WarningAbove = Math.Round(nominal * (1 + VoltageRails.AtxTolerance), 3),
            CriticalBelow = Math.Round(nominal * (1 - VoltageRails.CriticalTolerance), 3),
            CriticalAbove = Math.Round(nominal * (1 + VoltageRails.CriticalTolerance), 3),
        };
    }

    /// <summary>The pump and CPU fan stopping is an emergency; case fans at 0 RPM are often intentional.</summary>
    private static bool IsCritical(string name) =>
        name.Contains("Pump", StringComparison.OrdinalIgnoreCase) || Is(name, "CPU Fan");

    private static bool Is(string name, string expected) => name.Equals(expected, StringComparison.OrdinalIgnoreCase);
}
