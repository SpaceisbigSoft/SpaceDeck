using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>The processor or graphics card a tile was set to.</summary>
/// <param name="Name">Its name when it was chosen or first seen; null when unknown.</param>
public sealed record TileDevice(string Id, string? Name, HardwareKind Kind)
{
    public string ShortName => Core.Formatting.DisplayNames.Short(Name ?? "");

    /// <summary>Tells two cards of the same model apart, and two that had the same id one after the other.</summary>
    public string Key => $"{Id} {ShortName}";
}

/// <summary>
/// Which processor or graphics card a tile's sensors belong to, and whether that one is still there
/// (<see cref="TiedHardware"/>): another card can get the same ids.
/// </summary>
public static class TileDevices
{
    /// <summary>Behind a missing device's name in a list: "RTX 3060 Ti (not found)", or "(switched off)". The classic look keeps its words from 0.2.3.</summary>
    public static string MissingNote(SensorStore store, HardwareKind? kind)
    {
        ArgumentNullException.ThrowIfNull(store);
        return kind is { } hardware && store.IsSwitchedOff(hardware) ? "switched off" : Themes.SkinManager.NewLook ? "not found" : "not found right now";
    }

    public static bool IsSingleSensor(WidgetType type) => !TileSpec.NeedsNoSensor(type) && !TileSpec.IsMultiSensor(type);

    /// <summary>
    /// The device a section or single-sensor tile was set to; null for one that isn't about a processor or graphics card, and
    /// for a tile with several sensors (each has its own).
    /// </summary>
    public static TileDevice? Of(TileSpec spec, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        return spec.Type == WidgetType.Section
            ? spec.Hardware is { } id && Sections.DeviceKind(spec.Section) is { } kind ? new TileDevice(id, spec.HardwareName ?? store.Customizations.FirstHardware(id), kind) : null
            : IsSingleSensor(spec.Type) && spec.Sensors.Count > 0 ? Of(spec, spec.Sensors[0], store)
            : null;
    }

    /// <summary>The device one of a tile's sensors was chosen from; null for a sensor of anything but a processor or graphics card.</summary>
    public static TileDevice? Of(TileSpec spec, string sensorId, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(sensorId);
        ArgumentNullException.ThrowIfNull(store);
        var (id, kind) = store.SensorsById.TryGetValue(sensorId, out var sensor)
            ? (sensor.HardwareId, sensor.HardwareKind)
            : (store.Customizations.FirstHardwareIdOf(sensorId), ReadingState.KindOfId(sensorId));
        var name = IsSingleSensor(spec.Type) ? spec.HardwareName : spec.SensorDevices?.GetValueOrDefault(sensorId);
        return id is not null && kind is HardwareKind.Cpu or HardwareKind.Gpu
            ? new TileDevice(id, name ?? store.Customizations.FirstHardware(id), kind)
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

    /// <summary>The sensor a single-sensor tile shows; null when it is gone or was never chosen.</summary>
    public static SensorItem? SensorFor(TileSpec spec, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.Sensors.Count == 0 ? null : SensorFor(spec, spec.Sensors[0], store);
    }

    /// <summary>What a tile shows for one of its sensors: its own, never another device's that got the same id; null when it is gone.</summary>
    public static SensorItem? SensorFor(TileSpec spec, string sensorId, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        if (Of(spec, sensorId, store) is { } device)
        {
            var now = IdNow(device, store);
            if (now != device.Id)
            {
                return now is null ? null : SameSensorOn(sensorId, device, now, store);
            }
        }

        return store.SensorsById.GetValueOrDefault(sensorId);
    }

    /// <summary>The same sensor (kind and name) on another device, or null when that one has none.</summary>
    public static SensorItem? SameSensorOn(string sensorId, TileDevice from, string hardwareId, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(sensorId);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(store);
        if (store.Customizations.Known(sensorId) is not { } known || store.Customizations.NameOn(sensorId, from.Name) is not { } name)
        {
            return null;
        }

        name = GpuNames.ReadingName(sensorId, known.Kind, name);
        var matches = store.Sensors.Where(s => s.HardwareId == hardwareId && s.Kind == known.Kind
            && GpuNames.ReadingName(s.Id, s.Kind, s.OriginalName).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        var sameId = sensorId.StartsWith(from.Id, StringComparison.Ordinal) ? hardwareId + sensorId[from.Id.Length..] : null;
        return matches.FirstOrDefault(s => s.Id == sameId) ?? matches.FirstOrDefault();
    }

    /// <summary>
    /// Another device's sensors for those of a tile that came from <paramref name="from"/>: sensor id → the new one. Empty when
    /// the tile has none of it, or that device has no such sensors.
    /// </summary>
    public static IReadOnlyDictionary<string, SensorItem> Replacements(TileSpec spec, TileDevice from, string hardwareId, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(from);
        var result = new Dictionary<string, SensorItem>(StringComparer.Ordinal);
        foreach (var id in TileSpec.NeedsNoSensor(spec.Type) ? [] : IsSingleSensor(spec.Type) ? spec.Sensors.Take(1) : spec.Sensors)
        {
            if (Of(spec, id, store) is { } device && IsSame(from, device) && SameSensorOn(id, device, hardwareId, store) is { } sensor)
            {
                result[id] = sensor;
            }
        }

        return result;
    }

    /// <summary>Puts one sensor in another's place, once, and writes down its device.</summary>
    public static void Replace(TileSpec spec, string sensorId, SensorItem sensor) =>
        Replace(spec, new Dictionary<string, SensorItem>(StringComparer.Ordinal) { [sensorId] = sensor });

    /// <summary>The same for several at once: the new card may use the old one's ids for other sensors, so not one after another.</summary>
    public static void Replace(TileSpec spec, IReadOnlyDictionary<string, SensorItem> sensors)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(sensors);
        spec.Sensors = [.. spec.Sensors.Select(id => sensors.TryGetValue(id, out var sensor) ? sensor.Id : id).Distinct(StringComparer.Ordinal)];
        Remember(spec, sensors.Values);
    }

    /// <summary>Both were set to the same device.</summary>
    public static bool IsSame(TileDevice a, TileDevice? b) => b is not null && a.Id == b.Id && a.Kind == b.Kind && TiedHardware.IsSame(a.Name, b.Name);

    /// <summary>Writes down the devices of a tile's sensors (a new tile, or after its sensors changed).</summary>
    /// <param name="chosen">
    /// The sensors that were chosen just now, or all there are for a new tile. Not all of them for an old one: one of its
    /// sensors may be missing although another device has its id.
    /// </param>
    public static void Remember(TileSpec spec, IEnumerable<SensorItem> chosen)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(chosen);
        var devices = chosen.Where(s => s.HardwareKind is HardwareKind.Cpu or HardwareKind.Gpu && spec.Sensors.Contains(s.Id))
            .DistinctBy(s => s.Id).ToDictionary(s => s.Id, s => s.GroupName, StringComparer.Ordinal);
        if (IsSingleSensor(spec.Type))
        {
            spec.HardwareName = spec.Sensors.Count > 0 ? devices.GetValueOrDefault(spec.Sensors[0]) : null;
        }
        else if (TileSpec.IsMultiSensor(spec.Type))
        {
            foreach (var (id, name) in spec.SensorDevices ?? [])
            {
                if (spec.Sensors.Contains(id))
                {
                    devices.TryAdd(id, name);
                }
            }

            spec.SensorDevices = devices.Count > 0 ? devices : null;
        }
    }
}
