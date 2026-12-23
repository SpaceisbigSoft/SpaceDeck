using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>The processor or graphics card a tile was set to.</summary>
/// <param name="Name">Its name when it was chosen or first seen; null when unknown.</param>
public sealed record TileDevice(string Id, string? Name, HardwareKind Kind);

/// <summary>
/// Which processor or graphics card a section or single-sensor tile belongs to, and whether that one is still there
/// (<see cref="TiedHardware"/>): another card can get the same ids. Tiles with several sensors go by sensor id alone.
/// </summary>
public static class TileDevices
{
    public static bool IsSingleSensor(WidgetType type) => !TileSpec.NeedsNoSensor(type) && !TileSpec.IsMultiSensor(type);

    /// <summary>The device a tile was set to; null for one that isn't about a processor or graphics card.</summary>
    public static TileDevice? Of(TileSpec spec, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        string? id = null;
        HardwareKind? kind = null;
        if (spec.Type == WidgetType.Section)
        {
            (id, kind) = (spec.Hardware, Sections.DeviceKind(spec.Section));
        }
        else if (IsSingleSensor(spec.Type) && spec.Sensors.Count > 0)
        {
            (id, kind) = store.SensorsById.TryGetValue(spec.Sensors[0], out var sensor)
                ? (sensor.HardwareId, sensor.HardwareKind)
                : (store.Customizations.FirstHardwareIdOf(spec.Sensors[0]), ReadingState.KindOfId(spec.Sensors[0]));
        }

        return id is not null && kind is HardwareKind.Cpu or HardwareKind.Gpu
            ? new TileDevice(id, spec.HardwareName ?? store.Customizations.FirstHardware(id), kind.Value)
            : null;
    }

    /// <summary>The id that device has now, or null when it is gone.</summary>
    public static string? IdNow(TileDevice device, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(store);
        return TiedHardware.Resolve(device.Id, device.Name,
            store.Sensors.Where(s => s.HardwareKind == device.Kind).Select(s => (s.HardwareId, s.GroupName)).Distinct());
    }

    /// <summary>The sensor a single-sensor tile shows: its own, never another device's that got the same id; null when it is gone.</summary>
    public static SensorItem? SensorFor(TileSpec spec, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        if (spec.Sensors.Count == 0)
        {
            return null;
        }

        if (Of(spec, store) is { } device)
        {
            var now = IdNow(device, store);
            if (now != device.Id)
            {
                return now is null ? null : SameSensorOn(spec, device, now, store);
            }
        }

        return store.SensorsById.GetValueOrDefault(spec.Sensors[0]);
    }

    /// <summary>The tile's sensor (same kind and name) on another device, or null when that one has none.</summary>
    public static SensorItem? SameSensorOn(TileSpec spec, TileDevice from, string hardwareId, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(store);
        var id = spec.Sensors[0];
        if (store.Customizations.Known(id) is not { } known)
        {
            return null;
        }

        var name = known.FirstName ?? known.Name;
        var matches = store.Sensors.Where(s => s.HardwareId == hardwareId && s.Kind == known.Kind && s.OriginalName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        var sameId = id.StartsWith(from.Id, StringComparison.Ordinal) ? hardwareId + id[from.Id.Length..] : null;
        return matches.FirstOrDefault(s => s.Id == sameId) ?? matches.FirstOrDefault();
    }

    /// <summary>Both were set to the same device.</summary>
    public static bool IsSame(TileDevice a, TileDevice? b) => b is not null && a.Id == b.Id && a.Kind == b.Kind && TiedHardware.IsSame(a.Name, b.Name);

    /// <summary>Writes down the device's name with a single-sensor tile's sensor (a new tile, or after its sensor changed).</summary>
    public static void Remember(TileSpec spec, IEnumerable<SensorItem> sensors)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (IsSingleSensor(spec.Type))
        {
            spec.HardwareName = spec.Sensors.Count > 0
                && sensors.FirstOrDefault(s => s.Id == spec.Sensors[0]) is { HardwareKind: HardwareKind.Cpu or HardwareKind.Gpu } sensor ? sensor.GroupName : null;
        }
    }
}
