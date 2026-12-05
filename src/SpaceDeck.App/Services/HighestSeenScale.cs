using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>
/// "100 %" as the highest reading seen for each sensor, remembered across restarts in a map of the settings (saved now
/// and then): fans FanControl hasn't calibrated (<see cref="FanScale"/>), power bars (<see cref="PowerScale"/>) and the
/// other section bars without a fixed top (<see cref="BarPeakScale"/>).
/// </summary>
public sealed class HighestSeenScale
{
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);

    // One gate for every scale: they share settings.json, so two never save it at once.
    private static readonly Lock Gate = new();

    private readonly Func<AppSettings, Dictionary<string, float>> _map;
    private readonly Func<SensorKind, float> _limit;
    private AppSettings? _settings;
    private DateTime _savedUtc = DateTime.MinValue;
    private bool _dirty;

    /// <param name="map">The settings map holding the highest reading per sensor id.</param>
    /// <param name="limit">Readings above this are sensor glitches, never a new highest.</param>
    public HighestSeenScale(Func<AppSettings, Dictionary<string, float>> map, float limit)
        : this(map, _ => limit)
    {
    }

    /// <param name="map">The settings map holding the highest reading per sensor id.</param>
    /// <param name="limit">Per kind of sensor: readings above this are sensor glitches, never a new highest.</param>
    public HighestSeenScale(Func<AppSettings, Dictionary<string, float>> map, Func<SensorKind, float> limit)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(limit);
        _map = map;
        _limit = limit;
    }

    /// <summary>Call once at startup.</summary>
    public void Initialize(AppSettings settings) => _settings = settings;

    /// <summary>The reading shown as 100 % for this sensor; null when nothing is known yet.</summary>
    public float? MaxFor(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        lock (Gate)
        {
            var learned = _settings is { } settings ? _map(settings).GetValueOrDefault(sensor.Id) : 0;
            return HighestSeen.Max(learned, sensor.Max, _limit(sensor.Kind));
        }
    }

    /// <summary>Remembers a new highest reading for the sensor (zero, negative, NaN and glitches are ignored).</summary>
    public void Observe(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var limit = _limit(sensor.Kind);
        if (_settings is not { } settings || !HighestSeen.IsUsable(sensor.Value, limit))
        {
            return;
        }

        lock (Gate)
        {
            if (HighestSeen.Raise(_map(settings), sensor.Id, sensor.Value, limit))
            {
                _dirty = true;
            }

            if (_dirty && DateTime.UtcNow - _savedUtc > SaveEvery)
            {
                _dirty = false;
                _savedUtc = DateTime.UtcNow;
                settings.Save();
            }
        }
    }
}
