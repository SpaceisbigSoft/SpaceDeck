using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Services;

/// <summary>
/// Calculated sensors that have no value because one of their inputs gives none: a limit or fan rule on them does nothing then,
/// and says so.
/// </summary>
public static class BlockedSensors
{
    /// <summary>Why this sensor has no value; null when it has one, isn't calculated, or readings are only waited for.</summary>
    public static StatusBlocked? Of(SensorStore store, string? sensorId)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (sensorId is null || store.IsSettling || store.IsStale || !store.SensorsById.TryGetValue(sensorId, out var sensor)
            || sensor.Value is not null || store.CalculatedSensors.FirstOrDefault(c => c.SensorId == sensorId) is not { } calculated)
        {
            return null;
        }

        var off = calculated.Inputs.Where(id => IsSwitchedOff(store, id)).ToList();
        var gone = calculated.Inputs.Where(id => !store.SensorsById.ContainsKey(id) && !off.Contains(id)).ToList();

        // One missed reading is nothing yet; one that never came since the start is.
        var silent = calculated.Inputs.Select(id => store.SensorsById.GetValueOrDefault(id)).OfType<SensorItem>()
            .Where(s => s.Value is null && !off.Contains(s.Id) && (s.IsLost || !s.HasDelivered)).ToList();
        var missing = off.Count + gone.Count + silent.Count;
        if (missing == 0 || (!calculated.NeedsAll && missing < calculated.Inputs.Count))
        {
            return null;
        }

        return new StatusBlocked(sensorId, sensor.Name, [.. gone.Select(id => NameOf(store, id))], [.. silent.Select(s => s.Name)])
        {
            SwitchedOff = [.. off.Select(id => NameOf(store, id))],
        };
    }

    /// <summary>Those that a limit in use, a tile's own limit or an active fan rule goes by.</summary>
    public static IReadOnlyList<StatusBlocked> InUse(SensorStore store, AutomationSettings automation, IEnumerable<TileSpec> tiles)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(automation);
        ArgumentNullException.ThrowIfNull(tiles);
        if (store.CalculatedSensors.Count == 0)
        {
            return [];
        }

        var used = tiles.Where(t => t.Warning is not null || t.Critical is not null).SelectMany(t => t.Sensors).ToHashSet(StringComparer.Ordinal);
        if (automation.Enabled)
        {
            used.UnionWith(automation.Rules.Where(r => r is { Enabled: true, IsSensorRule: true }).Select(r => r.SensorId).OfType<string>());
        }

        return [.. store.CalculatedSensors.Select(c => c.SensorId)
            .Where(id => used.Contains(id) || store.SensorsById.GetValueOrDefault(id)?.Rule is { Enabled: true, HasLimits: true })
            .Select(id => Of(store, id)).OfType<StatusBlocked>()];
    }

    /// <summary>Not there, or there without a value (a memory stick's temperature), because of its switch.</summary>
    internal static bool IsSwitchedOff(SensorStore store, string id) => store.SensorsById.TryGetValue(id, out var sensor)
        ? sensor.Value is null && store.IsSwitchedOff(sensor.HardwareKind, sensor.Kind)
        : store.IsSwitchedOff(ReadingState.KindOfId(id));

    private static string NameOf(SensorStore store, string id) =>
        store.Customizations.Get(id)?.Name is { Length: > 0 } given ? given : store.SensorsById.GetValueOrDefault(id)?.Name ?? store.Customizations.Known(id)?.Name ?? id;
}
