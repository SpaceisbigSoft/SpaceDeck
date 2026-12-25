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

    /// <summary>In the order of the switches. Empty without a status; what an older collector doesn't tell isn't called off.</summary>
    public static IReadOnlyList<SwitchedOffGroup> Of(CollectorStatusMessage? status)
    {
        if (status is null)
        {
            return [];
        }

        (bool? On, string Key, string Name)[] groups =
        [
            (status.StorageEnabled, "group-drives", "drives"),
            (status.NetworkEnabled, "group-network", "network adapters"),
            (status.ControllersEnabled, UsbKey, "USB fan and cooler controllers"),
            (status.MemoryTemperaturesEnabled, "group-memory", "memory temperatures"),
            (status.GpuEnabled, "group-graphics", "graphics cards"),
        ];
        return [.. groups.Where(g => g.On == false).Select(g => new SwitchedOffGroup(g.Key, g.Name))];
    }

    /// <summary>"Not read because it is switched off: drives, network adapters."</summary>
    public static string Text(IReadOnlyList<SwitchedOffGroup> off)
    {
        ArgumentNullException.ThrowIfNull(off);
        var text = $"Not read because it is switched off: {string.Join(", ", off.Select(g => g.Name))}.";
        return off.Any(g => g.Key == UsbKey) ? text + " Leave the USB controllers off while FanControl uses them." : text;
    }
}
