using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Status;

/// <summary>A kind of sensor that isn't read because its switch is off.</summary>
/// <param name="Key">Its row under Settings, Troubleshooting (<see cref="Search.SettingsIndex"/>).</param>
/// <param name="Name">In the middle of a sentence.</param>
public sealed record SwitchedOffGroup(string Key, string Name);

/// <summary>What the collector's switches leave out, for the setup checklist and the hardware report.</summary>
public static class SwitchedOffGroups
{
    private const string UsbKey = "group-usb";
    private const string DrivesKey = "group-drives";
    private const string NetworkKey = "group-network";
    private const string MemoryKey = "group-memory";
    private const string GraphicsKey = "group-graphics";

    /// <summary>In the order of the switches. Empty without a status; what an older collector doesn't tell isn't called off.</summary>
    public static IReadOnlyList<SwitchedOffGroup> Of(CollectorStatusMessage? status)
    {
        if (status is null)
        {
            return [];
        }

        (bool? On, string Key, string Name)[] groups =
        [
            (status.StorageEnabled, DrivesKey, "drives"),
            (status.NetworkEnabled, NetworkKey, "network adapters"),
            (status.ControllersEnabled, UsbKey, "USB fan and cooler controllers"),
            (status.MemoryTemperaturesEnabled, MemoryKey, "memory temperatures"),
            (status.GpuEnabled, GraphicsKey, "graphics cards"),
        ];
        return [.. groups.Where(g => g.On == false).Select(g => new SwitchedOffGroup(g.Key, g.Name))];
    }

    /// <summary>
    /// The switch that keeps a sensor from being read, or null. Drives, network adapters and graphics cards leave the sensor list
    /// then; LibreHardwareMonitor still lists a memory module's temperature, without a value.
    /// </summary>
    /// <remarks>Not the USB controllers: a cooler can be read through FanControl's plugin all the same.</remarks>
    /// <param name="kind">Null for a sensor or device that isn't in the list.</param>
    public static SwitchedOffGroup? For(CollectorStatusMessage? status, HardwareKind hardware, SensorKind? kind = null)
    {
        var key = hardware switch
        {
            HardwareKind.Storage => DrivesKey,
            HardwareKind.Network => NetworkKey,
            HardwareKind.Gpu => GraphicsKey,
            HardwareKind.Memory when kind == SensorKind.Temperature => MemoryKey,
            _ => null,
        };
        return key is null ? null : Of(status).FirstOrDefault(g => g.Key == key);
    }

    /// <summary>"Not read because it is switched off: drives, network adapters."</summary>
    public static string Text(IReadOnlyList<SwitchedOffGroup> off)
    {
        ArgumentNullException.ThrowIfNull(off);
        var text = $"Not read because it is switched off: {string.Join(", ", off.Select(g => g.Name))}.";
        return off.Any(g => g.Key == UsbKey) ? text + " Leave the USB controllers off while FanControl uses them." : text;
    }
}
