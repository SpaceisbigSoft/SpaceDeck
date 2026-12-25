using System.IO;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.Services;

/// <summary>
/// Owns sensors.json: the user's renames, hidden sensors and scale/offset fixes, plus the last-known name of every
/// sensor seen (for re-linking sensors that disappear). Changes apply live through <see cref="Changed"/>.
/// </summary>
public sealed class SensorCustomizationService
{
    private readonly SafeJsonFile _file = new(Path.Combine(AppSettings.Directory, "sensors.json"));
    private readonly SensorCustomizations _data;
    private bool _hardwareAdded;

    public SensorCustomizationService()
    {
        _data = CustomizationStore.Load(_file);
        if (_file.Problem("your sensor names, hidden sensors and corrections") is { } problem)
        {
            StorageNotices.Shared.Report("sensors.json", problem);
        }
    }

    /// <summary>Raised with the sensor id whose customization changed (null = many changed, e.g. a profile import).</summary>
    public event Action<string?>? Changed;

    public int Count => _data.Overrides.Count;

    public SensorOverride? Get(string sensorId) => _data.Overrides.TryGetValue(sensorId, out var o) ? o : null;

    public KnownSensor? Known(string sensorId) => _data.Known.TryGetValue(sensorId, out var k) ? k : null;

    /// <summary>Every sensor ever seen, by id.</summary>
    public IReadOnlyDictionary<string, KnownSensor> KnownSensors => _data.Known;

    /// <summary>The name a processor or graphics card with this hardware id was first seen with; null when it never was.</summary>
    public string? FirstHardware(string hardwareId) =>
        _data.FirstHardware.TryGetValue(hardwareId, out var name) ? name : TiedHardware.NameFromSensors(_data.Known, hardwareId);

    /// <summary>The processor or graphics card a sensor id belongs to, also when it isn't there; null for other sensors.</summary>
    public string? FirstHardwareIdOf(string sensorId) =>
        _data.FirstHardware.Keys.FirstOrDefault(id => sensorId.StartsWith(id + "/", StringComparison.Ordinal));

    /// <summary>
    /// Remembers which processor or graphics card each hardware id belongs to, before <see cref="RecordKnown"/> overwrites
    /// what the sensors were last seen as.
    /// </summary>
    public void RecordHardware(IEnumerable<SensorItem> sensors)
    {
        foreach (var device in sensors.Where(s => s.HardwareKind is HardwareKind.Cpu or HardwareKind.Gpu).GroupBy(s => s.HardwareId))
        {
            _hardwareAdded |= TiedHardware.Remember(_data, device.Key, device.First().GroupName, device.Select(s => s.Id));
        }
    }

    /// <summary>Saves (or clears, when empty) a sensor's customization.</summary>
    public void Set(string sensorId, SensorOverride? value)
    {
        if (value is null || value.IsEmpty)
        {
            _data.Overrides.Remove(sensorId);
        }
        else
        {
            _data.Overrides[sensorId] = value;
        }

        Save();
        Changed?.Invoke(sensorId);
    }

    public void ResetAll()
    {
        _data.Overrides.Clear();
        Save();
        Changed?.Invoke(null);
    }

    /// <summary>Moves a customization (and last-known info) to a new id when a sensor is re-linked.</summary>
    public void Move(string fromId, string toId)
    {
        var changed = false;
        if (_data.Overrides.Remove(fromId, out var o))
        {
            // Keep the new sensor's own customization if it already has one.
            _data.Overrides.TryAdd(toId, o);
            changed = true;
        }

        changed |= _data.Known.Remove(fromId);
        if (changed)
        {
            Save();
            Changed?.Invoke(null);
        }
    }

    /// <summary>Everything that goes by a sensor's id, the overrides here included.</summary>
    public SensorSettings SettingsOf(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new SensorSettings(settings.AlertRules, settings.Automation.Rules, settings.CalculatedSensors, settings.HistorySensors, _data.Overrides);
    }

    /// <summary>Sensor ids another device has now, with what they were before.</summary>
    public IReadOnlyDictionary<string, SwappedSensor> Swapped => _data.Swapped;

    /// <summary>What was set for this id was made for a sensor that is gone, and the user hasn't decided about it yet.</summary>
    public bool IsMeantForAnother(string sensorId) => _data.Swapped.TryGetValue(sensorId, out var swapped) && !swapped.Settled;

    /// <summary>Notices ids that another device has now. Before <see cref="RecordKnown"/>, which saves it.</summary>
    public void RecordSwapped(IEnumerable<SensorItem> sensors, AppSettings settings) =>
        _hardwareAdded |= SwappedSensors.Track(_data, sensors.Select(s => new SensorNow(s.Id, s.OriginalName, s.Kind, s.GroupName)), SettingsOf(settings).KeysOf);

    /// <summary>The user decided what happens to these ids' settings, and it is done. Saves, also what <see cref="SettingsOf"/> moved.</summary>
    public void Settle(IEnumerable<string> sensorIds)
    {
        ArgumentNullException.ThrowIfNull(sensorIds);
        foreach (var id in sensorIds)
        {
            if (_data.Swapped.TryGetValue(id, out var swapped))
            {
                swapped.Settled = true;
            }
        }

        Save();
        Changed?.Invoke(null);
    }

    /// <summary>Remembers names/kinds of the sensors in the current catalog (saved only when something new appears).</summary>
    public void RecordKnown(IEnumerable<SensorItem> sensors)
    {
        var changed = _hardwareAdded;
        _hardwareAdded = false;
        foreach (var s in sensors)
        {
            if (!_data.Known.TryGetValue(s.Id, out var k) || k.Name != s.OriginalName || k.Kind != s.Kind || k.Hardware != s.GroupName)
            {
                _data.Known[s.Id] = new KnownSensor
                {
                    Name = s.OriginalName, Kind = s.Kind, Hardware = s.GroupName,
                    FirstName = k?.FirstName ?? (k is not null && k.Name != s.OriginalName ? k.Name : null),
                };
                changed = true;
            }
        }

        if (changed)
        {
            Save();
        }
    }

    public BoardProfile ExportProfile(string board) => new()
    {
        Board = board,
        Overrides = _data.Overrides.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal),
    };

    /// <summary>Applies a board profile on top of the current customizations (profile wins per sensor).</summary>
    public int Import(BoardProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        foreach (var (id, o) in profile.Overrides)
        {
            _data.Overrides[id] = o.Clone();
        }

        Save();
        Changed?.Invoke(null);
        return profile.Overrides.Count;
    }

    // A failed save shows in the notice bar; the changes stay in memory and the next save retries.
    private void Save() => StorageNotices.Shared.Save(_file, CustomizationStore.Serialize(_data));
}
