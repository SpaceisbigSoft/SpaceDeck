using System.Globalization;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>One line of what would be replaced: "GPU Hot Spot" → "GPU Hot Spot", "Temperature: 2 tiles, alert limits".</summary>
public sealed record RestRow(string Name, string NewName, string Uses)
{
    /// <summary>The whole line for a screen reader.</summary>
    public string Spoken => $"{Name}, replaced by {NewName}. {Uses}";
}

/// <summary>
/// After one sensor (or tile) of a graphics card, board, processor or drive that is gone was set to another one: everything
/// else that still uses the old device, and what takes its place there (<see cref="SensorCounterparts"/>).
/// </summary>
public sealed class RestOfDevice
{
    /// <summary>"E-Core #2" before "E-Core #10".</summary>
    private static readonly StringComparer ByName = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    private RestOfDevice(TileDevice from, string hardwareId, string newDevice)
    {
        From = from;
        HardwareId = hardwareId;
        NewDevice = newDevice;
    }

    public TileDevice From { get; }

    /// <summary>The device that takes over.</summary>
    public string HardwareId { get; }

    public string NewDevice { get; }

    public string OldDevice => From.Name is { } name ? DisplayNames.Short(name) : "the old one";

    /// <summary>Old sensor id → the new one, for every sensor that has a counterpart (used or not).</summary>
    public IReadOnlyDictionary<string, SensorItem> Sensors { get; private init; } = new Dictionary<string, SensorItem>();

    /// <summary>Of <see cref="Sensors"/> the used ones whose id is gone too: alert limits, rules and the like follow only there.</summary>
    public IReadOnlyList<KeyValuePair<string, SensorItem>> Gone { get; private init; } = [];

    public IReadOnlyList<RestRow> Rows { get; private init; } = [];

    /// <summary>Used sensors the new device has nothing for.</summary>
    public IReadOnlyList<string> Unmatched { get; private init; } = [];

    /// <summary>The device a sensor that is gone belonged to, as it was last seen; null when that isn't known.</summary>
    public static TileDevice? DeviceOf(string sensorId, SensorCustomizationService customizations)
    {
        ArgumentNullException.ThrowIfNull(customizations);
        return customizations.Known(sensorId) is { } known && HardwareIdOf(sensorId, customizations) is { } id
            ? new TileDevice(id, known.Hardware, ReadingState.KindOfId(sensorId))
            : null;
    }

    /// <summary>What is left to replace; null when there is nothing, or when the old device is still there.</summary>
    public static RestOfDevice? Find(TileDevice from, string hardwareId, SensorStore store, AppSettings settings, IReadOnlyList<DashboardDocument> dashboards)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dashboards);
        var there = store.Sensors.Where(s => s.HardwareId == hardwareId).ToList();
        if (store.IsSettling || there.Count == 0 || !SensorMatcher.IsSameHardware(from.Id, RelinkViewModel.CandidateOf(there[0])))
        {
            return null; // just started: the others may still turn up
        }

        var now = TiedHardware.Resolve(from.Id, from.Name, store.Sensors.Select(s => (s.HardwareId, s.GroupName)).Distinct());
        if (now is not null && now != hardwareId)
        {
            return null;
        }

        var customizations = store.Customizations;
        var gone = new List<GoneSensor>();
        foreach (var (id, known) in customizations.KnownSensors)
        {
            if (HardwareIdOf(id, customizations) != from.Id)
            {
                continue;
            }

            if (!store.SensorsById.ContainsKey(id))
            {
                if (TiedHardware.IsSame(from.Name, known.Hardware)) // else of a card that was there before or after it
                {
                    gone.Add(new(id, known.Name, known.Kind));
                }
            }
            else if (now is null)
            {
                gone.Add(new(id, known.FirstName ?? known.Name, known.Kind)); // the new card has the id now
            }
        }

        var sensors = new Dictionary<string, SensorItem>(StringComparer.Ordinal);
        foreach (var (id, match) in SensorCounterparts.Match(gone, [.. there.Select(RelinkViewModel.CandidateOf)]))
        {
            sensors[id] = store.SensorsById[match.Id];
        }

        var rows = new List<(SensorKind Kind, RestRow Row)>();
        var moving = new List<KeyValuePair<string, SensorItem>>();
        var unmatched = new List<string>();
        var tiles = dashboards.SelectMany(d => d.Tiles).ToList();
        foreach (var old in gone)
        {
            var replacement = sensors.GetValueOrDefault(old.Id);
            var uses = UsesOf(old.Id, replacement?.Id, from, store, settings, tiles);
            if (uses.IsEmpty)
            {
                continue;
            }

            var name = customizations.Get(old.Id)?.Name is { Length: > 0 } own && !store.SensorsById.ContainsKey(old.Id) ? own : old.Name;
            if (replacement is null)
            {
                unmatched.Add(name);
                continue;
            }

            rows.Add((old.Kind, new RestRow(name, replacement.Name, $"{SensorWords.For(old.Kind)}: {uses.Text}")));
            if (!store.SensorsById.ContainsKey(old.Id))
            {
                moving.Add(new(old.Id, replacement));
            }
        }

        var newDevice = DisplayNames.Short(there[0].GroupName);
        var sections = tiles.Count(t => IsSectionOf(t, from, hardwareId, store));
        if (rows.Count == 0 && sections == 0)
        {
            return null;
        }

        var result = new RestOfDevice(from, hardwareId, newDevice)
        {
            Sensors = sensors,
            Gone = moving,
            Unmatched = [.. unmatched.Distinct(StringComparer.OrdinalIgnoreCase).Order(ByName)],
            Rows =
            [
                .. sections == 0 ? Array.Empty<RestRow>()
                    : [new RestRow(from.Kind == HardwareKind.Cpu ? "Processor sections" : "Graphics card sections", newDevice, new SensorUses(sections).Text)],
                .. rows.OrderBy(r => r.Kind).ThenBy(r => r.Row.Name, ByName).Select(r => r.Row),
            ],
        };
        return result;
    }

    /// <summary>Both would do the same: nothing changed while the user looked at the list.</summary>
    public bool IsSameAs(RestOfDevice? other) => other is not null && HardwareId == other.HardwareId && Rows.SequenceEqual(other.Rows)
        && Gone.Select(g => (g.Key, g.Value.Id)).SequenceEqual(other.Gone.Select(g => (g.Key, g.Value.Id)));

    /// <summary>The section is set to the old device, which it doesn't find.</summary>
    public static bool IsSectionOf(TileSpec spec, TileDevice from, string hardwareId, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(store);
        return spec.Type == WidgetType.Section && TileDevices.Of(spec, store) is { } device && TileDevices.IsSame(from, device)
            && Sections.IsGone(spec, store.Sensors, store.Customizations.FirstHardware, out _)
            && store.Sensors.Any(s => s.HardwareId == hardwareId && s.HardwareKind == device.Kind);
    }

    /// <summary>The tile shows nothing for this sensor, and it was the old device's.</summary>
    public static bool IsMissingIn(TileSpec spec, string sensorId, TileDevice from, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        return !TileSpec.NeedsNoSensor(spec.Type) && spec.Sensors.Contains(sensorId) && TileDevices.SensorFor(spec, sensorId, store) is null
            && (!store.SensorsById.ContainsKey(sensorId) || (TileDevices.Of(spec, sensorId, store) is { } device && TileDevices.IsSame(from, device)));
    }

    private static SensorUses UsesOf(string id, string? newId, TileDevice from, SensorStore store, AppSettings settings, List<TileSpec> tiles)
    {
        var uses = new SensorUses(Tiles: tiles.Count(t => IsMissingIn(t, id, from, store)));
        return store.SensorsById.ContainsKey(id) ? uses // what isn't a tile goes by the id alone, and that has a reading
            : uses with
            {
                Limits = settings.AlertRules.Any(r => r.SensorId == id),
                HasOwnLimits = settings.AlertRules.Any(r => r.SensorId == newId),
                Rules = settings.Automation.Rules.Count(r => r.SensorId == id),
                Calculated = settings.CalculatedSensors.Count(c => c.Inputs.Contains(id) && (newId is null || !c.Inputs.Contains(newId))),
                History = settings.HistorySensors.Contains(id),
            };
    }

    private static string? HardwareIdOf(string sensorId, SensorCustomizationService customizations) =>
        customizations.FirstHardwareIdOf(sensorId) ?? SensorCounterparts.HardwareIdOf(sensorId);
}
