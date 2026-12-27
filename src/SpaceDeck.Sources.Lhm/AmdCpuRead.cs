using LibreHardwareMonitor.Hardware;

namespace SpaceDeck.Sources.Lhm;

/// <summary>
/// Tells which of an AMD processor's sensors hold a reading of the last read. LibreHardwareMonitor reads the processor's
/// temperature, watts and SVI2 voltages only while it has the PCI bus lock. Without it the first two keep their old values
/// without a word, and the voltages come out as 1.550 V, which is what its formula makes of a register it didn't read.
/// Without a working PawnIO driver every register reads 0 and LibreHardwareMonitor takes that for a reading: 0 °C, 0 W, 1.55 V.
/// </summary>
/// <remarks>Not thread-safe: the hardware thread uses it.</remarks>
internal sealed class AmdCpuRead(IHardware cpu)
{
    /// <summary>What LibreHardwareMonitor makes of a voltage register that holds 0.</summary>
    private const float NoVoltage = 1.55f;

    private readonly HashSet<ISensor> _blank = new(ReferenceEqualityComparer.Instance);

    /// <summary>SVI2 voltages that have read something else than <see cref="NoVoltage"/> since the hardware was opened.</summary>
    private readonly HashSet<ISensor> _measured = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The last read didn't write the processor's own temperature, although it has a value: that is from an earlier read, and so
    /// are the watts. The temperatures from the power controller's table ("Package", "SoC", "IOD Hotspot") don't count: LHM reads
    /// that table by itself and waits up to 5 s for it, so they are new also when the others are old.
    /// </summary>
    public bool KeptOldTemperatures { get; private set; }

    /// <summary>The highest and average chiplet temperature, worked out again without a chiplet that wasn't read.</summary>
    private readonly Dictionary<ISensor, float> _corrected = new(ReferenceEqualityComparer.Instance);

    /// <summary>The sensor's reading; null for one that is none.</summary>
    public float? ValueOf(ISensor sensor) => _blank.Contains(sensor) ? null : _corrected.TryGetValue(sensor, out var value) ? value : sensor.Value;

    /// <summary>What this sensor holds is no reading.</summary>
    public bool IsBlank(ISensor sensor) => _blank.Contains(sensor);

    /// <summary>An SVI2 voltage that has read nothing but <see cref="NoVoltage"/>: not to be listed.</summary>
    public static bool IsUnproven(ISensor sensor, AmdCpuRead? read) => IsSvi2(sensor) && read?._measured.Contains(sensor) != true;

    /// <summary>An SVI2 voltage gave its first real reading in the last read: it belongs in the list now.</summary>
    public bool HasNewVoltage { get; private set; }

    /// <summary>LHM sets a sensor's lowest value again whenever it writes the sensor: the mark for a new one. SpaceDeck keeps its own lowest values.</summary>
    public void Starting()
    {
        foreach (var sensor in cpu.Sensors.Where(s => s.SensorType != SensorType.Load))
        {
            sensor.ResetMin();
        }
    }

    public void Ended()
    {
        _blank.Clear();
        _corrected.Clear();
        HasNewVoltage = false;
        var sensors = cpu.Sensors;
        var known = sensors.Where(s => IsOwnTemperature(s) && s.Value is { } v && float.IsFinite(v)).ToList();
        var written = known.Exists(s => s.Min is not null);
        KeptOldTemperatures = known.Count > 0 && !written;
        if (written && known.Exists(IsRegisterZero))
        {
            // The loads come from Windows. The clocks, multipliers and watts are read another way than the temperatures, and stay when that works.
            var isDriverAway = sensors.Where(IsCoreVoltage).All(s => s.Value == NoVoltage);
            _blank.UnionWith(sensors.Where(s => isDriverAway ? s.SensorType != SensorType.Load : IsBehindLock(s) && s.SensorType != SensorType.Power));
        }
        else if (!written)
        {
            // Also at the first read, before there is any temperature. The program that has the bus may have kept the power controller's
            // table from LHM too, and a core's counters can fail by themselves: only what was surely written now is new.
            _blank.UnionWith(sensors.Where(s => s.SensorType != SensorType.Load && (s.Min is null || IsSvi2(s))));
            var clocks = sensors.Where(IsCoreClock).ToList();
            if (clocks.Exists(s => s.Min is null && !s.Name.EndsWith(')')))
            {
                _blank.UnionWith(clocks); // LHM writes the effective clocks and the averages each time, also from a core's old numbers
            }
        }
        else
        {
            // Laptop and newer Threadripper processors have no such register: 1.550 V for ever. One that works passes with any
            // value, 1.550 V too, as soon as it has read another one.
            foreach (var voltage in sensors.Where(IsSvi2))
            {
                if (voltage.Value is { } v && v != NoVoltage)
                {
                    HasNewVoltage |= _measured.Add(voltage);
                }
                else if (!_measured.Contains(voltage))
                {
                    _blank.Add(voltage);
                }
            }

            LeaveOutOldChiplets(sensors);
        }
    }

    /// <summary>
    /// LHM keeps a chiplet's last temperature without a word when its register reads nothing, and goes on taking it into the
    /// highest and the average: an alert on "CCDs Max (Tdie)" would never end.
    /// </summary>
    private void LeaveOutOldChiplets(ISensor[] sensors)
    {
        var chiplets = sensors.Where(s => IsChiplet(s) && !IsOfAllChiplets(s) && s.Value is not null).ToLookup(s => s.Min is not null);
        if (!chiplets[false].Any())
        {
            return;
        }

        _blank.UnionWith(chiplets[false]);
        foreach (var all in sensors.Where(IsOfAllChiplets))
        {
            if (!chiplets[true].Any())
            {
                _blank.Add(all);
            }
            else
            {
                _corrected[all] = all.Name.StartsWith("CCDs Max", StringComparison.Ordinal) ? chiplets[true].Max(s => s.Value!.Value) : chiplets[true].Average(s => s.Value!.Value);
            }
        }
    }

    /// <summary>"Core (Tctl/Tdie)", or "Core (Tctl)" and "Core (Tdie)".</summary>
    private static bool IsOwnTemperature(ISensor sensor) =>
        sensor.SensorType == SensorType.Temperature && sensor.Name.StartsWith("Core (T", StringComparison.Ordinal);

    /// <summary>
    /// The temperature register read exactly 0: it wasn't read. "Core (Tdie)" is that value less a fixed offset, so it doesn't tell.
    /// A processor cooled to exactly 0.0 °C loses one reading by this.
    /// </summary>
    private static bool IsRegisterZero(ISensor sensor) => sensor.Name is "Core (Tctl/Tdie)" or "Core (Tctl)" && sensor.Value == 0;

    /// <summary>"CCD1 (Tdie)" …, and the highest and average of them: "CCDs Max (Tdie)", "CCDs Average (Tdie)".</summary>
    private static bool IsChiplet(ISensor sensor) =>
        sensor.SensorType == SensorType.Temperature && sensor.Name.StartsWith("CCD", StringComparison.Ordinal) && sensor.Name.EndsWith("(Tdie)", StringComparison.Ordinal);

    private static bool IsOfAllChiplets(ISensor sensor) => IsChiplet(sensor) && sensor.Name.StartsWith("CCDs ", StringComparison.Ordinal);

    /// <summary>"Core #1 VID": from a register that never is 0 for every core while the driver works.</summary>
    private static bool IsCoreVoltage(ISensor sensor) => sensor.SensorType == SensorType.Voltage && sensor.Name.EndsWith(" VID", StringComparison.Ordinal);

    /// <summary>"Core #1", "Core #1 (Effective)", "Cores (Average)", "Cores (Average Effective)".</summary>
    private static bool IsCoreClock(ISensor sensor) => sensor.SensorType == SensorType.Clock && sensor.Name.StartsWith("Core", StringComparison.Ordinal);

    /// <summary>What LHM reads or writes only while it has the PCI bus lock.</summary>
    private static bool IsBehindLock(ISensor sensor) =>
        IsOwnTemperature(sensor) || IsChiplet(sensor) || IsSvi2(sensor) || (sensor.SensorType == SensorType.Power && sensor.Name == "Package");

    /// <summary>"Core (SVI2 TFN)" and "SoC (SVI2 TFN)".</summary>
    private static bool IsSvi2(ISensor sensor) =>
        sensor.SensorType == SensorType.Voltage && sensor.Name.EndsWith("(SVI2 TFN)", StringComparison.Ordinal);
}
