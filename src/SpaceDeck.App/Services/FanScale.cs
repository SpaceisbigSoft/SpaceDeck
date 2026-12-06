using SpaceDeck.Core.Dashboards;
using SpaceDeck.Integrations.FanControl;

namespace SpaceDeck.App.Services;

/// <summary>Where a fan's 100 % comes from (<see cref="FanScale.MaxFor"/>).</summary>
public enum FanMaxSource
{
    /// <summary>Nothing learned yet.</summary>
    None,

    /// <summary>FanControl's calibration of the fan.</summary>
    Calibration,

    /// <summary>The fan's average speed while its duty sat at 100 % (<see cref="FullSpeedLearner"/>).</summary>
    FullDuty,

    /// <summary>The highest speed it has held for a few seconds.</summary>
    HighestSeen,
}

/// <summary>
/// What "100 %" means for each fan: the maximum RPM FanControl measured when it calibrated the fan; else its average
/// speed while its duty (LibreHardwareMonitor's control sensor for the same header) sat at 100 %; else the highest RPM
/// it has held for a few seconds. The last two are remembered across restarts.
/// </summary>
public static class FanScale
{
    /// <summary>Readings above this are sensor glitches (e.g. 65535 from a misread register), not a real fan.</summary>
    internal const float MaxPlausibleRpm = 30_000;

    /// <summary>
    /// A fan bar at or above this share of its 100 % shows full: a steady fan wobbles a few percent around its full speed
    /// (owner, 2026-12-05: fans at 100 % duty read 96–98 %).
    /// </summary>
    public const double FullShare = 0.97;

    private static readonly TimeSpan ReloadAfter = TimeSpan.FromMinutes(2);
    private static readonly Lock Gate = new();
    private static readonly HighestSeenScale Seen = new(settings => settings.FanMaxRpm, MaxPlausibleRpm);
    private static readonly FullSpeedLearner FullSpeed = new();
    private static AppSettings? _settings;
    private static Func<string, SensorItem?> _find = _ => null;
    private static FanProfileService? _fans;
    private static IReadOnlyDictionary<string, FanCalibration> _calibrations = new Dictionary<string, FanCalibration>();
    private static DateTime _loadedUtc = DateTime.MinValue;

    /// <summary>Call once at startup.</summary>
    /// <param name="find">Looks up a sensor by id (the fan's duty sensor).</param>
    public static void Initialize(AppSettings settings, FanProfileService fans, Func<string, SensorItem?> find)
    {
        ArgumentNullException.ThrowIfNull(find);
        _settings = settings;
        _fans = fans;
        _find = find;
        Seen.Initialize(settings);
    }

    /// <summary>The RPM shown as 100 % for this fan, and where it came from; null max when nothing is known yet.</summary>
    public static (float? MaxRpm, FanMaxSource Source) MaxFor(SensorItem fan)
    {
        ArgumentNullException.ThrowIfNull(fan);
        lock (Gate)
        {
            ReloadIfStale();

            // FanControl names LibreHardwareMonitor fans by LHM's own identifier; ours adds the "lhm:" prefix.
            var colon = fan.Id.IndexOf(':', StringComparison.Ordinal);
            var fanControlId = colon >= 0 ? fan.Id[(colon + 1)..] : fan.Id;
            if (_calibrations.TryGetValue(fanControlId, out var calibration) && calibration.MaxRpm > 0)
            {
                return (calibration.MaxRpm, FanMaxSource.Calibration);
            }

            if (_settings?.FanFullRpm.GetValueOrDefault(fan.Id) is > 0 and <= MaxPlausibleRpm and var full)
            {
                return (full, FanMaxSource.FullDuty);
            }

            return Seen.MaxFor(fan) is { } seen ? (seen, FanMaxSource.HighestSeen) : (null, FanMaxSource.None);
        }
    }

    /// <summary>
    /// Learns from a fan's reading (saved now and then): its speed at full duty when its duty sensor reads 100 %, and its
    /// highest held speed.
    /// </summary>
    public static void Observe(SensorItem fan)
    {
        ArgumentNullException.ThrowIfNull(fan);
        Seen.Observe(fan);
        if (_settings is not { } settings || FullSpeedLearner.ControlIdFor(fan.Id) is not { } controlId)
        {
            return;
        }

        var duty = _find(controlId)?.Value;
        float? full;
        lock (Gate)
        {
            full = FullSpeed.Add(fan.Id, Environment.TickCount64, fan.Value, duty, MaxPlausibleRpm);
        }

        // Kept as the highest 10-second average at full duty, raised only by more than 0.5 %: a header whose duty stays
        // at 100 % while something else sets the speed (the pump, driven over USB) then learns its top speed, not
        // whatever it runs at now; and the wobble of a steady fan doesn't rewrite the setting.
        if (full is { } rpm && rpm > settings.FanFullRpm.GetValueOrDefault(fan.Id) * 1.005f)
        {
            HighestSeenScale.Store(settings, settings.FanFullRpm, fan.Id, MathF.Round(rpm));
        }
    }

    /// <summary>Forgets the learned speeds of these fans (FanControl's calibration stays).</summary>
    public static void Reset(IReadOnlyCollection<string> fanIds)
    {
        ArgumentNullException.ThrowIfNull(fanIds);
        Seen.Reset(fanIds);
        if (_settings is { } settings)
        {
            lock (Gate)
            {
                foreach (var id in fanIds)
                {
                    FullSpeed.Forget(id);
                }
            }

            HighestSeenScale.Remove(settings, settings.FanFullRpm, fanIds);
        }
    }

    private static void ReloadIfStale()
    {
        if (DateTime.UtcNow - _loadedUtc < ReloadAfter || AppMode.IsReplay)
        {
            return;
        }

        _loadedUtc = DateTime.UtcNow;
        try
        {
            var install = _fans?.Install ?? FanControlLocator.Find(_settings?.FanControlExePath);
            _calibrations = install is null ? new Dictionary<string, FanCalibration>() : FanCalibrations.Read(install);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // FanControl saving a config at that moment, or its folder unreadable: keep the last calibrations and try
            // again at the next reload (this runs inside property getters, which must not throw).
        }
    }
}
