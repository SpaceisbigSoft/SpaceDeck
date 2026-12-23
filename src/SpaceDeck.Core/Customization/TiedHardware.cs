using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Customization;

/// <summary>
/// Finds the device a section was set to. Hardware ids count from 0 per maker ("lhm:/gpu-nvidia/0"), so when a card is
/// taken out another one can get its id: the remembered name decides whether it is still the same device.
/// </summary>
public static class TiedHardware
{
    /// <summary>The id to show now, or null when that device is gone (never another one's id).</summary>
    /// <param name="name">The device's name when it was chosen or first seen; null when unknown (then the id alone counts).</param>
    /// <param name="present">Every device there is now.</param>
    public static string? Resolve(string id, string? name, IEnumerable<(string Id, string Name)> present)
    {
        ArgumentNullException.ThrowIfNull(present);
        var all = present.ToList();
        if (all.All(p => p.Id != id))
        {
            return null;
        }

        if (all.Any(p => p.Id == id && IsSame(name, p.Name)))
        {
            return id;
        }

        // The ids changed places (two cards found in another order): follow the name, unless two share it.
        return all.Where(p => IsRealName(p.Name) && IsSame(name, p.Name)).Select(p => p.Id).Distinct().ToList() is [var moved] ? moved : null;
    }

    /// <summary>Same device name; a name without a model (a driver that isn't ready says only "NVIDIA") proves nothing, so it matches.</summary>
    public static bool IsSame(string? remembered, string? now) =>
        !IsRealName(remembered) || !IsRealName(now)
        || string.Equals(DisplayNames.Short(remembered!), DisplayNames.Short(now!), StringComparison.OrdinalIgnoreCase);

    /// <summary>The name says which model it is.</summary>
    public static bool IsRealName(string? name) => name is not null && name.Any(char.IsAsciiDigit);

    /// <summary>A device's name from the sensors seen before (<see cref="SensorCustomizations.Known"/>), or null.</summary>
    public static string? NameFromSensors(IReadOnlyDictionary<string, KnownSensor> known, string hardwareId)
    {
        ArgumentNullException.ThrowIfNull(known);
        var prefix = hardwareId + "/";
        foreach (var (id, sensor) in known)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal) && IsRealName(sensor.Hardware))
            {
                return sensor.Hardware;
            }
        }

        return null;
    }
}
