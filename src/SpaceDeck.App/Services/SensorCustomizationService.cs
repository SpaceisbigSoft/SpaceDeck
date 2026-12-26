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
        // What the user changed is this sensor's, not that of the one that had the number before. Hiding says nothing about the name.
        var before = Get(sensorId) ?? new SensorOverride();
        var after = value ?? new SensorOverride();
        if ((before.Name, before.Scale, before.Offset) != (after.Name, after.Scale, after.Offset))
        {
            SwappedSensors.Claim(_data, sensorId, [SensorSettings.OwnKey]);
        }

        if (before.Hidden != after.Hidden)
        {
            SwappedSensors.Claim(_data, sensorId, [SensorSettings.HiddenKey]);
        }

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
        foreach (var id in _data.Swapped.Keys)
        {
            SwappedSensors.Claim(_data, id, [SensorSettings.OwnKey, SensorSettings.HiddenKey]);
        }

        Save();
        Changed?.Invoke(null);
    }

    /// <summary>
    /// The user put one sensor in the place of a missing one. What the missing one was stays known: it still has a claim to its
    /// own counterpart, and a tile that undo brings back can name it.
    /// </summary>
    /// <param name="arrived">What went along (<see cref="SensorSettings.Replace"/>).</param>
    public void Replaced(string oldId, string newId, bool isAlike, IReadOnlyCollection<string> arrived)
    {
        SwappedSensors.Claim(_data, newId, arrived);
        if (isAlike)
        {
            _data.Chosen[oldId] = newId;
        }

        Save();
        Changed?.Invoke(null);
    }

    /// <summary>Everything that goes by a sensor's id, the overrides here included.</summary>
    public SensorSettings SettingsOf(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new SensorSettings(settings.AlertRules, settings.Automation.Rules, settings.CalculatedSensors, settings.HistorySensors, _data.Overrides);
    }

    /// <summary>Sensor ids another device has now, with what they were before; see <see cref="SwappedAt"/> for all of it.</summary>
    public IReadOnlyDictionary<string, SwappedSensor> Swapped => _data.Swapped;

    /// <summary>What a sensor id was before, oldest first.</summary>
    public IEnumerable<SwappedSensor> SwappedAt(string sensorId) => SwappedSensors.Of(_data, sensorId);

    public bool HasUndecided => _data.Swapped.Keys.Any(IsMeantForAnother);

    /// <summary>Something was set for this id when it was a sensor that is gone, and the user hasn't decided about it yet.</summary>
    public bool IsMeantForAnother(string sensorId) => SwappedAt(sensorId).Any(e => !e.Settled);

    /// <summary>See <see cref="SwappedSensors.MeantForAnother"/>.</summary>
    public IReadOnlyList<string> MeantForAnother(string sensorId) => SwappedSensors.MeantForAnother(_data, sensorId);

    /// <summary>See <see cref="SensorCustomizations.Chosen"/>.</summary>
    public IReadOnlyDictionary<string, string> Chosen => _data.Chosen;

    /// <summary>What is left on these missing sensors can stay there: nothing more is said about it.</summary>
    public void ForgetChosen(IEnumerable<string> oldIds)
    {
        ArgumentNullException.ThrowIfNull(oldIds);
        foreach (var id in oldIds)
        {
            _data.Chosen.Remove(id);
        }

        Save();
        Changed?.Invoke(null);
    }

    /// <summary>See <see cref="SwappedSensors.NameOn"/>.</summary>
    public string? NameOn(string sensorId, string? hardware) => SwappedSensors.NameOn(_data, sensorId, hardware);

    /// <summary>The user changed one of this sensor's settings: from now on it is the sensor's own (<see cref="SwappedSensors.Claim"/>).</summary>
    public void Claim(string sensorId, string key)
    {
        if (SwappedSensors.Claim(_data, sensorId, [key]))
        {
            Save();
        }
    }

    /// <summary>Notices ids that another device has now. Before <see cref="RecordKnown"/>, which saves it.</summary>
    public void RecordSwapped(IEnumerable<SensorItem> sensors, AppSettings settings) =>
        _hardwareAdded |= SwappedSensors.Track(_data, sensors.Select(Now), SettingsOf(settings).KeysOf);

    /// <summary>The user decided about these, and it is done. Saves, also what <see cref="SettingsOf"/> moved.</summary>
    /// <param name="decided">
    /// With what still goes by the wrong reading afterwards: about that nothing is decided, and it is said until it is. Not by
    /// id: the entry is the one the user saw, whatever sensors came meanwhile.
    /// </param>
    public void Settle(IEnumerable<(SwappedSensor Entry, IReadOnlyList<string> Left)> decided)
    {
        ArgumentNullException.ThrowIfNull(decided);
        foreach (var (entry, left) in decided)
        {
            entry.Settings = [.. left];
            entry.Settled = left.Count == 0;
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
            changed |= SwappedSensors.Remember(_data, Now(s));
        }

        if (changed)
        {
            Save();
        }
    }

    private static SensorNow Now(SensorItem s) => new(s.Id, s.OriginalName, s.Kind, s.GroupName);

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
            SwappedSensors.Claim(_data, id, [SensorSettings.OwnKey, SensorSettings.HiddenKey]);
        }

        Save();
        Changed?.Invoke(null);
        return profile.Overrides.Count;
    }

    // A failed save shows in the notice bar; the changes stay in memory and the next save retries.
    private void Save() => StorageNotices.Shared.Save(_file, CustomizationStore.Serialize(_data));
}
