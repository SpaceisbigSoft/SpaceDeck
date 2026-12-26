using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// "100 %" as the highest reading seen for each sensor, remembered across restarts in a map of the settings (saved now
/// and then): fans FanControl hasn't calibrated (<see cref="FanScale"/>), power bars (<see cref="PowerScale"/>) and the
/// other section bars without a fixed top (<see cref="BarPeakScale"/>). Only a level held for
/// <see cref="SustainedLevel.DefaultHold"/> counts (<see cref="SustainedLevel"/>), so a one-sample glitch can't become
/// the 100 %. A voltage counts every reading, for its lowest one too: a processor's changes many times a second, so its peaks
/// never last, and the bar must end at the peak shown beside it (owner, 2026-12-24). The collector's own min/max (since it started) is used for voltages only: it keeps single glitches too.
/// </summary>
public sealed class HighestSeenScale
{
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);

    // One gate for every scale: they share settings.json, so two never save it at once.
    private static readonly Lock Gate = new();
    private static DateTime _savedUtc = DateTime.MinValue;
    private static bool _dirty;

    /// <summary>A sensor's 100 % was learned or corrected (its id), so bars redraw also while the reading itself stays the same.</summary>
    internal static event Action<string>? Learned;

    private readonly Func<AppSettings, Dictionary<string, float>> _map;
    private readonly Func<SensorKind, float> _limit;
    private readonly bool _isLowest;
    private readonly SustainedLevel _held = new();
    private AppSettings? _settings;

    /// <param name="map">The settings map holding the highest reading per sensor id.</param>
    /// <param name="limit">Readings above this are sensor glitches, never a new highest.</param>
    public HighestSeenScale(Func<AppSettings, Dictionary<string, float>> map, float limit)
        : this(map, _ => limit)
    {
    }

    /// <param name="map">The settings map holding the highest reading per sensor id.</param>
    /// <param name="limit">Per kind of sensor: readings above this are sensor glitches, never a new highest.</param>
    /// <param name="isLowest">Learns the lowest reading instead.</param>
    public HighestSeenScale(Func<AppSettings, Dictionary<string, float>> map, Func<SensorKind, float> limit, bool isLowest = false)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(limit);
        _map = map;
        _limit = limit;
        _isLowest = isLowest;
    }

    /// <summary>Call once at startup.</summary>
    public void Initialize(AppSettings settings) => _settings = settings;

    /// <summary>The highest (or lowest) reading learned for this sensor; null until a level has held long enough to learn (a voltage: until its first reading).</summary>
    public float? LevelFor(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        lock (Gate)
        {
            var learned = _settings is { } settings ? _map(settings).GetValueOrDefault(sensor.Id) : 0;
            return HighestSeen.Max(learned, null, _limit(sensor.Kind));
        }
    }

    /// <summary>
    /// Remembers a new highest (or lowest) level for the sensor once its reading has held there for a few seconds, a voltage's at
    /// once (zero, negative, NaN and glitches are ignored).
    /// </summary>
    public void Observe(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        Observe(sensor, sensor.ValueNow);
    }

    /// <summary>The same for a scale that counts only some of the readings: null for one that doesn't count starts the hold over.</summary>
    internal void Observe(SensorItem sensor, float? value)
    {
        if (_settings is not { } settings)
        {
            return;
        }

        var raised = false;
        lock (Gate)
        {
            var limit = _limit(sensor.Kind);
            var level = sensor.Kind == SensorKind.Voltage ? value : _held.Add(sensor.Id, Environment.TickCount64, value, limit);
            if (level is { } held
                && (_isLowest ? HighestSeen.Lower(_map(settings), sensor.Id, held, limit) : HighestSeen.Raise(_map(settings), sensor.Id, held, limit)))
            {
                _dirty = true;
                raised = true;
            }

            SaveIfDue(settings);
        }

        if (raised)
        {
            Learned?.Invoke(sensor.Id);
        }
    }

    /// <summary>Forgets what was learned for these sensors (the section's "Reset learned maximums"); saves now.</summary>
    public void Reset(IEnumerable<string> sensorIds)
    {
        ArgumentNullException.ThrowIfNull(sensorIds);
        if (_settings is not { } settings)
        {
            return;
        }

        lock (Gate)
        {
            var map = _map(settings);
            foreach (var id in sensorIds)
            {
                _dirty |= map.Remove(id);
                _held.Forget(id);
            }

            SaveNow(settings);
        }
    }

    /// <summary>Stores a value in a settings map of the scales (e.g. a fan's speed at full duty) and saves now and then.</summary>
    internal static void Store(AppSettings settings, Dictionary<string, float> map, string id, float value)
    {
        var changed = false;
        lock (Gate)
        {
            if (!map.TryGetValue(id, out var known) || known != value)
            {
                map[id] = value;
                _dirty = true;
                changed = true;
            }

            SaveIfDue(settings);
        }

        if (changed)
        {
            Learned?.Invoke(id);
        }
    }

    /// <summary>Removes values from a settings map of the scales and saves now.</summary>
    internal static void Remove(AppSettings settings, Dictionary<string, float> map, IEnumerable<string> ids)
    {
        lock (Gate)
        {
            foreach (var id in ids)
            {
                _dirty |= map.Remove(id);
            }

            SaveNow(settings);
        }
    }

    private static void SaveIfDue(AppSettings settings)
    {
        if (_dirty && DateTime.UtcNow - _savedUtc > SaveEvery)
        {
            SaveNow(settings);
        }
    }

    private static void SaveNow(AppSettings settings)
    {
        if (!_dirty)
        {
            return;
        }

        _dirty = false;
        _savedUtc = DateTime.UtcNow;
        settings.Save();
    }
}
