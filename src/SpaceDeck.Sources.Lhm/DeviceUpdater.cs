using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Sources.Lhm;

/// <summary>
/// Reads LibreHardwareMonitor's devices one by one, so a device that fails doesn't stop the ones after it (their last
/// values would freeze and look live). Remembers which devices failed and which took long.
/// </summary>
/// <remarks>One thread, except <see cref="CurrentDevice"/>.</remarks>
internal sealed class DeviceUpdater
{
    /// <summary>A device that takes this long is named in the slow-poll log line.</summary>
    internal static readonly TimeSpan SlowDevice = TimeSpan.FromMilliseconds(200);

    /// <summary>Failed reads in a row before the user is told; a single glitch only blanks that reading.</summary>
    internal const int FailuresShown = 3;

    /// <summary>Distinct device ids remembered for "logged once".</summary>
    private const int MaxLogged = 200;

    private readonly Dictionary<IHardware, int> _failures = new(ReferenceEqualityComparer.Instance);
    private bool _allFailed;
    private readonly HashSet<string> _logged = new(StringComparer.Ordinal);
    private readonly List<string> _notices = [];
    private readonly List<(string Name, long Ms)> _slow = [];
    private volatile string? _current;

    /// <summary>The device being read right now; null when none is. Any thread.</summary>
    public string? CurrentDevice => _current;

    /// <summary>"DIMM #1 3388, DIMM #3 3394": devices of the last <see cref="Update"/> over <see cref="SlowDevice"/>, or null.</summary>
    public string? SlowDevices => _slow.Count == 0 ? null : string.Join(", ", _slow.Select(d => FormattableString.Invariant($"{d.Name} {d.Ms}")));

    /// <summary>True when the device's last read failed: its sensors hold old values.</summary>
    public bool HasFailed(IHardware hardware) => _allFailed || _failures.ContainsKey(hardware);

    /// <summary>Reading stopped before or between the devices: all of them hold old values until an <see cref="Update"/> gets through.</summary>
    public void FailAll() => _allFailed = true;

    /// <summary>The devices that keep failing, for the status; null when none does.</summary>
    public string? Problem
    {
        get
        {
            var names = _failures.Where(f => f.Value >= FailuresShown).Select(f => NameOf(f.Key)).ToList();
            return names.Count == 0 ? null
                : $"{string.Join(", ", names)} can't be read right now, so {(names.Count == 1 ? "its" : "their")} sensors show no value. Other devices are read normally.";
        }
    }

    /// <summary>Lines for the log since the last call (each failing device once), or null.</summary>
    public string? TakeNotice()
    {
        if (_notices.Count == 0)
        {
            return null;
        }

        var notice = string.Join(" ", _notices);
        _notices.Clear();
        return notice;
    }

    /// <summary>Reads every device and sub-device except those <paramref name="skip"/> names.</summary>
    public void Update(IEnumerable<IHardware> hardware, Func<IHardware, bool>? skip = null)
    {
        _slow.Clear();
        _allFailed = true;
        try
        {
            UpdateAll(hardware, skip);
            _allFailed = false;
        }
        finally
        {
            _current = null;
        }
    }

    /// <summary>Forgets devices that are gone.</summary>
    public void Keep(IReadOnlySet<IHardware> current)
    {
        foreach (var gone in _failures.Keys.Where(h => !current.Contains(h)).ToList())
        {
            _failures.Remove(gone);
        }
    }

    private void UpdateAll(IEnumerable<IHardware> hardware, Func<IHardware, bool>? skip)
    {
        foreach (var hw in hardware)
        {
            if (skip?.Invoke(hw) != true)
            {
                UpdateOne(hw);
            }

            // Super I/O chips (motherboard voltages, temps, fans) live under the motherboard as sub-hardware.
            UpdateAll(hw.SubHardware, skip);
        }
    }

    private void UpdateOne(IHardware hw)
    {
        _current = NameOf(hw);
        var started = Stopwatch.GetTimestamp();
        try
        {
            hw.Update();
            _failures.Remove(hw);
        }
        catch (Exception ex)
        {
            _failures[hw] = _failures.GetValueOrDefault(hw) + 1;
            var id = hw.Identifier?.ToString() ?? "";
            if (_logged.Count < MaxLogged && _logged.Add(id))
            {
                _notices.Add($"{NameOf(hw)} ({id}) couldn't be read: {ex.GetType().Name}: {ex.Message} Its sensors read blank until it works again (logged once per device).");
            }
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        if (elapsed >= SlowDevice)
        {
            _slow.Add((NameOf(hw), (long)elapsed.TotalMilliseconds));
        }
    }

    private static string NameOf(IHardware hw) => DisplayNames.Sanitize(hw.Name, LhmMapping.FallbackName(LhmMapping.ToHardwareKind(hw.HardwareType)));
}
