using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// Tells the readings of a motherboard's two sensor chips apart in a list. LibreHardwareMonitor numbers what it has no names for
/// on each chip, so such a board (Gigabyte's X670E AORUS MASTER) has a "Fan #1" twice.
/// </summary>
internal static class BoardChips
{
    /// <summary>"IT8689E" for a sensor that shares its shown name with one on another chip in the list, else null.</summary>
    public static string? Of(SensorItem sensor, IReadOnlyList<SensorItem> list)
    {
        if (sensor.HardwareKind != HardwareKind.SuperIo
            || !list.Any(s => s.HardwareKind == HardwareKind.SuperIo && s.HardwareId != sensor.HardwareId && s.Kind == sensor.Kind && s.ListName == sensor.ListName))
        {
            return null;
        }

        return sensor.GroupName[(sensor.GroupName.LastIndexOf(' ') + 1)..]; // "Gigabyte X670E AORUS MASTER · ITE IT8689E"
    }

    public static string Named(string name, string? chip) => chip is null ? name : $"{name} · {chip}";
}
