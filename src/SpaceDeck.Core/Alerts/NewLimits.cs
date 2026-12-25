using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Alerts;

/// <summary>
/// The default temperature limits that 0.3.0 changed or added, for the one notice after an update from an older version: without a
/// word, a warning at 45 °C where there was none would look like a fault.
/// </summary>
public static class NewLimits
{
    /// <summary>A temperature with the limits it has now.</summary>
    /// <param name="HardwareName">The hardware's own name.</param>
    public sealed record Reading(HardwareKind Hardware, string HardwareName, string Name, (double Warning, double Critical) Limits);

    /// <summary>The default limits of 0.2.3 for a temperature that has some now; null = it had none.</summary>
    public static (double Warning, double Critical)? Before(HardwareKind hardware, string name, bool hasBattery)
    {
        ArgumentNullException.ThrowIfNull(name);
        return hardware switch
        {
            HardwareKind.Cpu when name.StartsWith("Core (T", StringComparison.OrdinalIgnoreCase) || name.StartsWith("CCD", StringComparison.OrdinalIgnoreCase) => (100, 105),
            HardwareKind.Cpu => hasBattery ? (97, 100) : (85, 95),
            HardwareKind.Storage => (60, 70),
            _ => null,
        };
    }

    /// <summary>
    /// "New limits, warning and critical: coolant 45 and 50 °C, hard disks 55 and 60 °C."; null when nothing is new for these.
    /// </summary>
    /// <param name="readings">Every temperature with a default limit in use, without those the user set himself.</param>
    public static string? Text(IEnumerable<Reading> readings, bool hasBattery, TemperatureUnit unit, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(readings);
        var parts = readings
            .Select(r => (Order: OrderOf(r), r.Limits, Before: Before(r.Hardware, r.Name, hasBattery)))
            .Where(r => r.Order >= 0 && r.Before != r.Limits)
            .GroupBy(r => r.Order)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                // Two sticks can report different ones: the lowest stands for them.
                var lowest = g.Select(r => r.Limits).Min();
                var from = g.Any(r => r.Limits != lowest) ? "from " : "";
                return $"{Parts[g.Key]} {from}{Number(lowest.Warning)} and {UnitFormatter.Format(SensorKind.Temperature, (float)lowest.Critical, decimals: 0, unit, culture)}";
            })
            .ToList();
        return parts.Count == 0 ? null : $"New limits, warning and critical: {string.Join(", ", parts)}.";

        string Number(double celsius) => (unit == TemperatureUnit.Fahrenheit ? (celsius * 9 / 5) + 32 : celsius).ToString("0", culture);
    }

    private static readonly string[] Parts = ["coolant", "processor", "memory sticks", "hard disks"];

    /// <summary>Its place in <see cref="Parts"/>; −1 = its limits are what they were.</summary>
    private static int OrderOf(Reading reading) => reading.Hardware switch
    {
        HardwareKind.Cpu => 1,
        HardwareKind.Memory => 2,
        HardwareKind.Storage => 3,
        HardwareKind.Cooler or HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController when CoolingParts.IsCoolant(reading.Name) => 0,
        _ => -1,
    };
}
