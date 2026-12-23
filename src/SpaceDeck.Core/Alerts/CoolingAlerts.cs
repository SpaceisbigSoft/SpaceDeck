using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Alerts;

/// <summary>Which alerts switch to the alert fan profile.</summary>
public static class CoolingAlerts
{
    /// <summary>
    /// Heat, fans and the pump (its speed or flow): more cooling can help those. A flat CMOS battery, an off voltage or
    /// no readings at all can't be fixed by louder fans.
    /// </summary>
    public static bool DrivesFans(SensorKind kind) =>
        kind is SensorKind.Temperature or SensorKind.TemperatureDifference or SensorKind.Fan or SensorKind.Flow;
}
