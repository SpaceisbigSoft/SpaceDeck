using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Model;

/// <summary>What the order of the graphics cards goes by, of one sensor.</summary>
/// <param name="Name">The name the hardware reports.</param>
public readonly record struct GpuSensor(string HardwareId, string HardwareName, SensorKind Kind, string Name);

/// <summary>Which graphics card is the main one: the one order for dashboards, sections, the tray, History and cooler displays.</summary>
public static class GpuOrder
{
    /// <summary>
    /// The graphics cards, each with its sensors, the main one first: a card before graphics in the processor, also while it is asleep
    /// or its driver isn't ready and only the other has a temperature; then one with the chip's own temperature, then by how much
    /// they report.
    /// </summary>
    /// <param name="sensors">Sensors of graphics cards only.</param>
    public static List<List<T>> MainFirst<T>(IEnumerable<T> sensors, Func<T, GpuSensor> of)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(of);
        return
        [
            .. sensors.GroupBy(s => of(s).HardwareId, StringComparer.Ordinal)
                .OrderBy(g => GpuNames.IsIntegrated(of(g.First()).HardwareName))
                .ThenByDescending(g => g.Any(s => of(s) is { Kind: SensorKind.Temperature } t && CoolerScreenLayout.IsGpuTemperature(t.Name)))
                .ThenByDescending(g => g.Count())
                .Select(g => g.ToList()),
        ];
    }
}
