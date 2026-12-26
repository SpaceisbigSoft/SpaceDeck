using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Status;

/// <summary>Whether a row whose reading stopped has a mark: the same rule by which <see cref="StatusPicker"/> warns.</summary>
public static class LostReadings
{
    /// <summary>
    /// What is always there while the PC runs. Not a cooler of the plugin while FanControl is closed, nor what may be asleep or
    /// away, unless its reader says that something is wrong: those rows say "No reading", and the status line informs. Nor what the
    /// user switched off.
    /// </summary>
    /// <param name="collector">Says what is switched off; null when that isn't known.</param>
    public static bool IsProblem(
        HardwareKind hardware, string hardwareId, SensorKind kind, IReadOnlyList<SourceStatusEntry> sources, CollectorStatusMessage? collector)
    {
        ArgumentNullException.ThrowIfNull(hardwareId);
        ArgumentNullException.ThrowIfNull(sources);
        if (SwitchedOffGroups.For(collector, hardware, kind) is not null)
        {
            return false;
        }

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
