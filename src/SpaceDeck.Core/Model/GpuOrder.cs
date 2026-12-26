namespace SpaceDeck.Core.Model;

/// <summary>What the order of the graphics cards goes by, of one sensor.</summary>
public readonly record struct GpuSensor(string HardwareId, string HardwareName, SensorKind Kind);

/// <summary>Which graphics card is the main one: the one order for dashboards, sections, the tray, History and cooler displays.</summary>
public static class GpuOrder
{
    /// <summary>
    /// The graphics cards, each with its sensors, the main one first: with a temperature before without, a card before graphics in
    /// the processor (AMD's have a temperature too, and can report as much as a card), then by how much they report.
    /// </summary>
    /// <param name="sensors">Sensors of graphics cards only.</param>
    public static List<List<T>> MainFirst<T>(IEnumerable<T> sensors, Func<T, GpuSensor> of)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(of);
        return
        [
            .. sensors.GroupBy(s => of(s).HardwareId, StringComparer.Ordinal)
                .OrderByDescending(g => g.Any(s => of(s).Kind == SensorKind.Temperature))
                .ThenBy(g => GpuNames.IsIntegrated(of(g.First()).HardwareName))
                .ThenByDescending(g => g.Count())
                .Select(g => g.ToList()),
        ];
    }
}
