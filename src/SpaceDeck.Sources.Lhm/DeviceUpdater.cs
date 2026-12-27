using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Sources.Lhm;

/// <summary>
/// Reads LibreHardwareMonitor's devices one by one, so a device that fails doesn't stop the ones after it (their last
/// values would freeze and look live). Remembers which devices failed and which took long.
/// </summary>
/// <remarks>
/// <para>A motherboard chip is read only while this thread holds the lock other programs take for it (<see cref="ChipLock"/>):
/// without it LHM would skip the read and leave the old values. When the lock can't be had, the chip reads blank for that poll:
/// a gap is honest, an old pump speed is not. <see cref="ChipWait"/> outlasts one fan set by FanControl, and Windows hands the
/// lock to the one who waits, so only a program that holds it on and on costs readings.</para>
/// <para>An AMD processor is read behind such a lock too, but it isn't held here meanwhile: that read visits every core and can
/// take seconds on a busy PC, while other programs (FanControl's own LibreHardwareMonitor) wait only 10 ms and then go on with
/// an old processor temperature. So the lock is only waited for, and whether LHM got it is seen from its sensors
/// (<see cref="AmdCpuRead"/>).</para>
/// <para>One thread, except <see cref="CurrentDevice"/>.</para>
/// </remarks>
/// <param name="lockOf">The lock for a kind of device; null (or returning null) reads without one.</param>
/// <param name="time">For the log's hourly line (tests).</param>
internal sealed class DeviceUpdater(Func<HardwareType, IChipLock?>? lockOf = null, TimeProvider? time = null)
{
    /// <summary>How long one update waits for a chip's lock, for all chips behind that lock together.</summary>
    internal static readonly TimeSpan ChipWait = TimeSpan.FromMilliseconds(250);

    /// <summary>Reads a busy chip must miss in a row before the user is told.</summary>
    internal const int BusyShown = 10;

    /// <summary>A device that takes this long is named in the slow-poll log line.</summary>
    internal static readonly TimeSpan SlowDevice = TimeSpan.FromMilliseconds(200);

    /// <summary>Failed reads in a row before the user is told; a single glitch only blanks that reading.</summary>
    internal const int FailuresShown = 3;

    /// <summary>Distinct device ids remembered for "logged once".</summary>
    private const int MaxLogged = 200;

    private readonly Dictionary<IHardware, int> _failures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IHardware, int> _busy = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IHardware> _partly = new(ReferenceEqualityComparer.Instance); // of _busy: AMD processors that were read, but for what is behind the lock
    private readonly Dictionary<IHardware, AmdCpuRead> _amdCpus = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HardwareType, bool> _entered = []; // by lock: whether this update's first try got it
    private readonly Dictionary<HardwareType, ChipWaitLog> _waits = [];
    private bool _allFailed;
    private readonly HashSet<string> _logged = new(StringComparer.Ordinal);
    private readonly List<string> _notices = [];
    private readonly List<(string Name, long Ms)> _slow = [];
    private volatile string? _current;

    /// <summary>The device being read right now; null when none is. Any thread.</summary>
    public string? CurrentDevice => _current;

    /// <summary>"DIMM #1 3388, DIMM #3 3394": devices of the last <see cref="Update"/> over <see cref="SlowDevice"/>, or null.</summary>
    public string? SlowDevices => _slow.Count == 0 ? null : string.Join(", ", _slow.Select(d => FormattableString.Invariant($"{d.Name} {d.Ms}")));

    /// <summary>True when the device's last read failed or was skipped: its sensors hold old values.</summary>
    public bool HasFailed(IHardware hardware) => _allFailed || _failures.ContainsKey(hardware) || (_busy.ContainsKey(hardware) && !_partly.Contains(hardware));

    /// <summary>True when the sensor holds no reading: its device's last read failed or was skipped, or it is one LHM made up (<see cref="AmdCpuRead"/>).</summary>
    public bool IsBlank(IHardware hardware, ISensor sensor) =>
        HasFailed(hardware) || (_amdCpus.TryGetValue(hardware, out var read) && read.IsBlank(sensor));

    /// <summary>The sensor's reading; null while <see cref="IsBlank"/>.</summary>
    public float? ValueOf(IHardware hardware, ISensor sensor) =>
        HasFailed(hardware) ? null : _amdCpus.TryGetValue(hardware, out var read) ? read.ValueOf(sensor) : sensor.Value;

    /// <summary>A voltage that LHM may only make up (<see cref="AmdCpuRead.IsUnproven"/>).</summary>
    public bool IsUnproven(IHardware hardware, ISensor sensor) => IsAmdCpu(hardware) && AmdCpuRead.IsUnproven(sensor, _amdCpus.GetValueOrDefault(hardware));

    /// <summary>In the last read such a voltage turned out to be a real one.</summary>
    public bool HasNewVoltage => _amdCpus.Values.Any(r => r.HasNewVoltage);

    /// <summary>Reading stopped before or between the devices: all of them hold old values until an <see cref="Update"/> gets through.</summary>
    public void FailAll() => _allFailed = true;

    /// <summary>The devices that keep failing, for the status; null when none does.</summary>
    public string? Problem
    {
        get
        {
            var names = _failures.Where(f => f.Value >= FailuresShown).Select(f => NameOf(f.Key)).ToList();
            var busy = _busy.Where(b => b.Value >= BusyShown && !_partly.Contains(b.Key)).Select(b => NameOf(b.Key)).ToList();
            var partly = _busy.Where(b => b.Value >= BusyShown && _partly.Contains(b.Key)).Select(b => NameOf(b.Key)).ToList();
            return names.Count + busy.Count + partly.Count == 0 ? null
                : string.Join(" ", new[]
                {
                    names.Count == 0 ? null : $"{string.Join(", ", names)} can't be read right now, so {(names.Count == 1 ? "its" : "their")} sensors show no value.",
                    busy.Count == 0 ? null : $"Another program (such as FanControl) keeps {string.Join(", ", busy)} busy, so {(busy.Count == 1 ? "its" : "their")} sensors show no value.",
                    partly.Count == 0 ? null : $"Another program (such as FanControl) keeps {string.Join(", ", partly)} busy, so {(partly.Count == 1 ? "its" : "their")} temperature and total power show no value.",
                    "Other devices are read normally.",
                }.OfType<string>());
        }
    }

    /// <summary>Lines for the log since the last call (each failing device once), or null.</summary>
    public string? TakeNotice()
    {
        _notices.AddRange(_waits.Values.Select(w => w.Take()).OfType<string>());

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
        _entered.Clear();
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
        foreach (var gone in _failures.Keys.Concat(_busy.Keys).Where(h => !current.Contains(h)).ToList())
        {
            _failures.Remove(gone);
            _busy.Remove(gone);
            _partly.Remove(gone);
        }

        foreach (var gone in _amdCpus.Keys.Where(h => !current.Contains(h)).ToList())
        {
            _amdCpus.Remove(gone);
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
        var chip = lockOf?.Invoke(hw.HardwareType);
        _partly.Remove(hw);
        if (chip is not null && !TryEnter(chip, hw.HardwareType))
        {
            _busy[hw] = _busy.GetValueOrDefault(hw) + 1;
            NoteIfSlow(hw, started);
            return;
        }

        var misses = _busy.GetValueOrDefault(hw);
        _busy.Remove(hw);
        try
        {
            if (IsAmdCpu(hw))
            {
                chip?.Exit();
                if (!_amdCpus.TryGetValue(hw, out var read))
                {
                    _amdCpus[hw] = read = new AmdCpuRead(hw);
                }

                read.Starting();
                hw.Update();
                read.Ended();
                if (read.KeptOldTemperatures)
                {
                    _busy[hw] = misses + 1;
                    _partly.Add(hw);
                }
            }
            else
            {
                hw.Update();
                chip?.Exit();
            }

            _failures.Remove(hw);
        }
        catch (Exception ex)
        {
            chip?.ExitAll(); // LHM may have thrown before giving back its own hold: other programs would wait for good
            _failures[hw] = _failures.GetValueOrDefault(hw) + 1;
            var id = hw.Identifier?.ToString() ?? "";
            if (_logged.Count < MaxLogged && _logged.Add(id))
            {
                _notices.Add($"{NameOf(hw)} ({id}) couldn't be read: {ex.GetType().Name}: {ex.Message} Its sensors read blank until it works again (logged once per device).");
            }
        }

        NoteIfSlow(hw, started);
    }

    /// <summary>LHM reads its temperatures and power only while it has the PCI bus lock, and keeps the old values without a word when it doesn't get it.</summary>
    internal static bool IsAmdCpu(IHardware hw) =>
        hw.HardwareType == HardwareType.Cpu && hw.Identifier?.ToString().StartsWith("/amdcpu", StringComparison.Ordinal) == true;

    /// <summary>Waits for the chip's lock, but not again in this update once another program kept it for the whole wait.</summary>
    private bool TryEnter(IChipLock chip, HardwareType type)
    {
        if (_entered.TryGetValue(type, out var before))
        {
            return chip.TryEnter(before ? ChipWait : TimeSpan.Zero); // another chip behind the same lock: not counted again
        }

        var started = Stopwatch.GetTimestamp();
        var entered = _entered[type] = chip.TryEnter(ChipWait);
        if (!_waits.TryGetValue(type, out var log))
        {
            _waits[type] = log = new ChipWaitLog(time ?? TimeProvider.System, type switch
            {
                HardwareType.EmbeddedController => "embedded controller",
                HardwareType.Cpu => "processor's sensors",
                _ => "motherboard chip",
            });
        }

        log.Add(entered, Stopwatch.GetElapsedTime(started));
        return entered;
    }

    private void NoteIfSlow(IHardware hw, long started)
    {
        var elapsed = Stopwatch.GetElapsedTime(started);
        if (elapsed >= SlowDevice)
        {
            _slow.Add((NameOf(hw), (long)elapsed.TotalMilliseconds));
        }
    }

    private static string NameOf(IHardware hw) => DisplayNames.Sanitize(hw.Name, LhmMapping.FallbackName(LhmMapping.ToHardwareKind(hw.HardwareType)));
}
