using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Services;

/// <summary>Keeps the tray icon's hover text current: CPU/GPU temperatures, pump, and any active alerts.</summary>
public sealed class TrayReadout
{
    private const long MinIntervalMs = 2000;

    private readonly SensorStore _store;
    private readonly TrayService _tray;
    private readonly AlertService _alerts;
    private SensorItem? _cpu;
    private SensorItem? _gpu;
    private IReadOnlyList<SensorItem> _pumps = [];
    private long _lastUpdate;

    public TrayReadout(SensorStore store, TrayService tray, AlertService alerts)
    {
        _store = store;
        _tray = tray;
        _alerts = alerts;
        store.CatalogApplied += FindSensors;
        store.CustomizationApplied += _ => FindSensors(); // a name can make a pump of a header
        store.ValuesApplied += OnValues;
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStore.ConnectionState) or nameof(SensorStore.IsStale))
            {
                ShowNoData();
            }
        };
    }

    private static string Offline => Themes.LookWords.Pick("SpaceDeck — collector offline", "SpaceDeck: background service not connected");

    /// <summary>
    /// Replaces the readings once they are too old, or says the collector is offline while there never were any. A quick
    /// reconnect changes nothing.
    /// </summary>
    private void ShowNoData()
    {
        _lastUpdate = 0; // the next readings show at once
        var offline = _store.ConnectionState != ConnectionState.Connected;
        if (_store.IsStale)
        {
            _tray.SetTooltip($"{(offline ? Offline : "SpaceDeck")}\n{_store.StaleText}");
        }
        else if (offline && _store.LastUpdate is null)
        {
            _tray.SetTooltip(Offline);
        }
    }

    private void FindSensors()
    {
        // Same names as the default dashboard (Intel and AMD CPUs), and the most important GPU (the discrete one), not
        // whichever comes first in the catalog.
        _cpu = DefaultDashboard.Pick(_store.Sensors, HardwareKind.Cpu, SensorKind.Temperature, DefaultDashboard.CpuTemperatureNames, anyFallback: false);
        _gpu = DefaultDashboard.GpusByImportance(_store.Sensors).FirstOrDefault() is { } gpu
            ? DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Temperature, DefaultDashboard.GpuTemperatureNames, anyFallback: false)
            : null;
        _pumps = DefaultDashboard.Pumps(_store.Sensors);
        _lastUpdate = 0;
    }

    private void OnValues(long timestampUnixMs)
    {
        if (_store.ConnectionState != ConnectionState.Connected)
        {
            return; // one last frame after a disconnect
        }

        // A timestamp going backwards (a replay looping, the clock set back) updates at once instead of freezing the
        // tooltip until time catches up with the last one.
        var elapsed = timestampUnixMs - _lastUpdate;
        if (elapsed is >= 0 and < MinIntervalMs)
        {
            return;
        }

        _lastUpdate = timestampUnixMs;
        var lines = new List<string> { "SpaceDeck" };
        var temps = new List<string>();
        if (_cpu is not null)
        {
            temps.Add($"CPU {_cpu.DisplayValue}");
        }

        if (_gpu is not null)
        {
            temps.Add($"GPU {_gpu.DisplayValue}");
        }

        if (temps.Count > 0)
        {
            lines.Add(string.Join(" · ", temps));
        }

        if (DefaultDashboard.PumpToShow(_pumps) is { } pump)
        {
            lines.Add($"Pump {pump.DisplayValue}");
        }

        if (_alerts.Active.Count > 0)
        {
            lines.Add(_alerts.Active.Count == 1 ? $"Alert: {_alerts.Active[0].Sensor.Name}" : $"{_alerts.Active.Count} alerts");
        }

        _tray.SetTooltip(string.Join("\n", lines));
    }
}
