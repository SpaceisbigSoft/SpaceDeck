namespace SpaceDeck.Core.Alerts;

/// <summary>
/// The default temperature limits of a memory stick: the ones it reports itself (as sensors: "Thermal Sensor High Limit",
/// "Thermal Sensor Critical High Limit"; DDR4: "… Critical Limit"), else 55 and 85 °C, what DDR5 sticks usually report.
/// </summary>
public static class MemoryStickLimits
{
    public const double Warning = 55;
    public const double Critical = 85;

    /// <summary>Sticks whose maker left the limits out report 0 or a register's end: not a limit.</summary>
    private const double LowestPlausible = 40;
    private const double HighestPlausible = 110;

    /// <summary>The limits from the sensors of one stick (its other sensors are ignored).</summary>
    public static (double Warning, double Critical) From(IEnumerable<(string Name, float? Value)> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        double? warning = null, critical = null;
        foreach (var (name, value) in sensors)
        {
            if (value is not { } v || !(v >= LowestPlausible && v <= HighestPlausible))
            {
                continue;
            }

            if (name.Equals("Thermal Sensor High Limit", StringComparison.OrdinalIgnoreCase))
            {
                warning = v;
            }
            else if (name.Equals("Thermal Sensor Critical High Limit", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Thermal Sensor Critical Limit", StringComparison.OrdinalIgnoreCase))
            {
                critical = v;
            }
        }

        var result = (Warning: warning ?? Warning, Critical: critical ?? Critical);
        return result.Warning < result.Critical ? result : (Warning, Critical);
    }
}
