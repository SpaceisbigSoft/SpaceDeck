using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Alerts;

/// <summary>
/// The built-in warning and critical limits for temperatures, in °C. Deliberately few: only sensors where crossing the line
/// really means something. What the user sets for a sensor always goes before them.
/// </summary>
public static class TemperatureLimits
{
    /// <summary>
    /// A liquid cooler's coolant (owner, 2026-12-24). A general value: the makers' own maximum is mostly near 60 °C, and a loop
    /// that is well stays below 45 °C.
    /// </summary>
    public const double CoolantWarning = 45;
    public const double CoolantCritical = 50;

    /// <summary>The default limits for a temperature, or null if it has none.</summary>
    /// <param name="hardwareName">The hardware's own name; a processor's says which one it is.</param>
    /// <param name="sensorId">The sensor's id; a drive's says whether it has disks.</param>
    /// <param name="hasBattery">The PC has a battery. Laptop processors routinely run at 95–100 °C under load, by design.</param>
    /// <param name="stick">A memory stick's own limits, once read.</param>
    public static (double Warning, double Critical)? For(
        HardwareKind hardware, string hardwareName, string name, string sensorId, bool hasBattery = false, (double Warning, double Critical)? stick = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(sensorId);
        return hardware switch
        {
            // i9-14900K and most modern desktop CPUs throttle at 100 °C; laptop chips sit near it by design. A battery alone
            // makes no laptop: a UPS on USB can count as one.
            HardwareKind.Cpu when Is(name, "CPU Package") || Is(name, "Core Max") =>
                hasBattery && !ProcessorLimits.IsDesktopIntel(hardwareName) ? (97, 100) : (85, 95),
            HardwareKind.Cpu when Is(name, "Core (Tctl/Tdie)") || Is(name, "Core (Tdie)") || Is(name, "CCDs Max (Tdie)") =>
                ProcessorLimits.Ryzen(hardwareName),
            // Not "Core (Tctl)": it stands above the real "Core (Tdie)" beside it by up to 27 °C.
            // In the processor, which runs at 95 °C and more on purpose.
            HardwareKind.Gpu when Is(name, "GPU Core") && GpuNames.IsAmdIntegrated(hardwareName) => (100, 105),
            HardwareKind.Gpu when Is(name, "GPU Core") => (80, 88),
            // Radeon cards reach 90 to 102 °C there in normal games; they slow down at 110 °C and, by the memory's maker, from 105 °C.
            HardwareKind.Gpu when Is(name, "GPU Hot Spot") && IsRadeon(sensorId) => (105, 109),
            HardwareKind.Gpu when Is(name, "GPU Hot Spot") => (95, 105),
            // AMD's memory junction. Vega and Radeon VII have another kind of memory, whose limit isn't known here: as before.
            HardwareKind.Gpu when Is(name, "GPU Memory") && IsRadeon(sensorId) && !hardwareName.Contains("Vega", StringComparison.OrdinalIgnoreCase)
                && !hardwareName.Contains("VII", StringComparison.OrdinalIgnoreCase) => (100, 105),
            HardwareKind.Gpu when Is(name, "GPU Memory") => (95, 105),
            HardwareKind.Gpu when Is(name, "GPU Memory Junction") => (95, 105),
            // Hard disks: WD gives 60 °C as the highest for all WD Blue 3.5-inch models (product brief, read 2026-12-24), and the
            // warning comes 5 °C before it. NVMe drives throttle around 70–80 °C.
            HardwareKind.Storage when Is(name, "Temperature") || Is(name, "Composite Temperature") =>
                sensorId.Contains(":/hdd/", StringComparison.OrdinalIgnoreCase) ? (55, 60) : (60, 70),
            // The sensor's own limits, once read; a stick with only its limits as temperatures has no reading.
            HardwareKind.Memory when TemperatureNames.IsRealTemperature(name) => stick ?? (MemoryStickLimits.Warning, MemoryStickLimits.Critical),
            HardwareKind.SuperIo when Is(name, "VRM MOS") => (90, 105),
            // Also a loop's sensor on a header of the motherboard. Not a graphics card's own "GPU Liquid": it runs hotter.
            HardwareKind.Cooler or HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController when CoolingParts.IsCoolant(name) =>
                (CoolantWarning, CoolantCritical),
            _ => null,
        };
    }

    /// <summary>
    /// From where a temperature without a limit of its own is coloured, in the classic look and on the phone page. Parts of an AMD
    /// processor, its graphics too, go by the processor's limits: many run at 95 °C on purpose. Null = never coloured.
    /// </summary>
    public static (double Warning, double Critical)? ColoursFor(HardwareKind hardware, string hardwareName, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return hardware == HardwareKind.Gpu && GpuNames.IsAmdIntegrated(hardwareName) ? (100, 105)
            : hardware != HardwareKind.Cpu ? (80, 90)
            : CpuTemperatures.RealNameFor(name) is not null ? null // not how hot it is: the real one beside it has the colour
            : name.StartsWith("CCD", StringComparison.OrdinalIgnoreCase) || name.StartsWith("L3 (CCD", StringComparison.OrdinalIgnoreCase)
                ? ProcessorLimits.Ryzen(hardwareName)
            : (80, 90);
    }

    private static bool Is(string name, string expected) => name.Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsRadeon(string sensorId) => sensorId.Contains(":/gpu-amd/", StringComparison.OrdinalIgnoreCase);
}
