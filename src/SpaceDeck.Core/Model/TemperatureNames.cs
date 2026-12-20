namespace SpaceDeck.Core.Model;

/// <summary>Tells temperatures that were measured from fixed limits and headroom that are only reported as temperatures.</summary>
public static class TemperatureNames
{
    private static readonly string[] NotMeasured =
    [
        "Limit", // "Thermal Sensor Critical High Limit" (DDR5 modules), "GPU Temperature Limit"
        "TjMax", // "Distance to TjMax": headroom, highest when the CPU is coolest
        "Resolution", // "Temperature Sensor Resolution"
        "Threshold",
        "Critical", // "Critical Temperature" (NVMe)
        "Warning",
    ];

    /// <summary>
    /// True when a temperature sensor with this name (the hardware's own, not the user's rename) is a real reading that
    /// can be a peak. "Core Max" and "CCDs Max (Tdie)" are.
    /// </summary>
    public static bool IsRealTemperature(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return !NotMeasured.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
