using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Formatting;

/// <summary>One sentence for the sensor names people ask about: what "CPU" beside "CPU Package" is, or "PCH".</summary>
public static class SensorHints
{
    /// <summary>Null for a name that says it itself, or that isn't known.</summary>
    /// <param name="name">The name the hardware gives, not one the user typed.</param>
    public static string? For(string? name, SensorKind kind, HardwareKind hardware)
    {
        if (kind == SensorKind.Control)
        {
            return "How hard the fan or pump is driven, in percent. Its speed in RPM is a separate reading.";
        }

        if (kind == SensorKind.Voltage)
        {
            return name?.ToUpperInvariant() switch
            {
                "VSB" or "3VSB" or "+3V STANDBY" or "AVSB" => "A supply that stays on while the PC is off.",
                _ => null,
            };
        }

        if (kind != SensorKind.Temperature)
        {
            return null;
        }

        return (hardware, name?.ToUpperInvariant()) switch
        {
            (HardwareKind.Cpu, "CPU PACKAGE") => "The processor’s own temperature for the whole chip. This is the one to watch.",
            (HardwareKind.Cpu, "CORE (TCTL/TDIE)" or "CORE (TDIE)") => "The processor’s own temperature for the whole chip. This is the one to watch.",
            (HardwareKind.Cpu, "CORE (TCTL)") => "The value fans go by. On this processor it is higher than the real temperature, Core (Tdie).",
            (HardwareKind.Cpu, "PACKAGE") => "From the processor’s power controller, with a wrong value now and then. Core (Tctl/Tdie) is the one to watch.",
            (HardwareKind.Cpu, "CCDS MAX (TDIE)") => "The hottest of the processor’s chips with cores (CCDs) at the moment.",
            (HardwareKind.Cpu, "CCDS AVERAGE (TDIE)") => "The average of the processor’s chips with cores (CCDs).",
            (HardwareKind.Cpu, { } ccd) when ccd.StartsWith("CCD", StringComparison.Ordinal) => "One of the processor’s chips with cores (CCD).",
            (HardwareKind.Cpu, "CORE MAX" or "CPU CORE MAX") => "The hottest of the processor’s cores at the moment.",
            (HardwareKind.Cpu, "CORE AVERAGE" or "CPU CORE AVERAGE") => "The average of all the processor’s cores.",
            (HardwareKind.Gpu, "GPU CORE") => "The graphics chip’s main temperature.",
            (HardwareKind.Gpu, "GPU HOT SPOT") => "The hottest point of the graphics chip. It is normally warmer than GPU Core and has limits of its own.",
            (HardwareKind.Gpu, "GPU MEMORY JUNCTION") => "The hottest point of the graphics card’s memory.",
            (HardwareKind.Storage, "COMPOSITE TEMPERATURE") => "The drive’s overall temperature, as the drive itself reports it.",
            (_, "CPU" or "CPU SOCKET") when hardware != HardwareKind.Cpu =>
                "Measured by the motherboard near the processor. It follows slowly; the processor’s own reading is listed under the processor.",
            (_, "VRM MOS" or "MOS" or "VRM") => "The voltage converters beside the processor.",
            (_, "PCH" or "CHIPSET") => "The motherboard’s chipset.",
            _ => null,
        };
    }
}
