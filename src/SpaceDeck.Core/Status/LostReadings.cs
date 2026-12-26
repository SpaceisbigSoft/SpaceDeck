using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Status;

/// <summary>Whether a row whose reading stopped has a mark: the same rule by which <see cref="StatusPicker"/> warns.</summary>
public static class LostReadings
{
    /// <summary>
    /// What is always there while the PC runs. Not a cooler of the plugin while FanControl is closed, nor what may be asleep or
    /// away, unless its reader says that something is wrong: those rows say "No reading", and the status line informs.
    /// </summary>
    public static bool IsProblem(HardwareKind hardware, string hardwareId, IReadOnlyList<SourceStatusEntry> sources)
    {
        ArgumentNullException.ThrowIfNull(hardwareId);
        ArgumentNullException.ThrowIfNull(sources);
        bool Says(string source, SourceStatus status) => sources.Any(s => s.Source == source && s.Status == status);
        return hardware switch
        {
            HardwareKind.Cpu or HardwareKind.Motherboard or HardwareKind.SuperIo or HardwareKind.EmbeddedController or HardwareKind.Memory or HardwareKind.Psu => true,
            HardwareKind.Cooler => !hardwareId.StartsWith("lianli:", StringComparison.Ordinal) || !Says("lianli", SourceStatus.DeviceNotFound),
            HardwareKind.Gpu => Says("gpu", SourceStatus.Error) || Says("lhm", SourceStatus.Error),
            _ => false,
        };
    }
}
