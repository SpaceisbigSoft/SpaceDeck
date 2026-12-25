namespace SpaceDeck.Core.Model;

/// <summary>
/// Leaves out what sensors say wrongly just after the PC woke up: a fixed voltage (+12V, +5V, +3.3V) that still reads exactly
/// 0 because its chip is asleep (13 s were measured on 2026-12-14), and the first power reading, worked out from a counter
/// that may have started over during the sleep. Both would otherwise stay as the lowest or highest reading.
/// </summary>
/// <remarks>Only for <see cref="Limit"/> after a wake: a voltage that stays at 0 is shown then. Not thread-safe: the poll loop calls it.</remarks>
public sealed class WakeFilter
{
    /// <summary>How long after a wake readings are looked at.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private const float ZeroVolts = 0.0005f;

    private SensorInfo[] _sensors = [];

    /// <summary>Per sensor: its readings pass until the next wake.</summary>
    private bool[] _awake = [];

    /// <summary>Per power sensor: the first reading since the wake. A slow device's reading is handed out more than once.</summary>
    private float?[] _first = [];
    private bool _active;

    /// <summary>Sets the sensors, in catalog order.</summary>
    public void SetSensors(IReadOnlyList<SensorInfo> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        _sensors = [.. sensors];
        _awake = new bool[sensors.Count];
        _first = new float?[sensors.Count];
    }

    /// <summary>The PC just woke up.</summary>
    public void Resumed()
    {
        _active = true;
        Array.Clear(_awake);
        Array.Clear(_first);
    }

    /// <summary>The value to go on with for the sensor at <paramref name="index"/>, <paramref name="sinceWake"/> after the wake.</summary>
    public float? Filter(int index, float? value, TimeSpan sinceWake)
    {
        if (!_active || value is not { } v || (uint)index >= (uint)_sensors.Length || _awake[index])
        {
            return value;
        }

        if (sinceWake >= Limit)
        {
            _active = false;
            return value;
        }

        switch (_sensors[index])
        {
            case { Kind: SensorKind.Voltage, NominalValue: not null } when Math.Abs(v) <= ZeroVolts:
                return null;
            case { Kind: SensorKind.Power } when _first[index] is not { } first || first.Equals(v):
                _first[index] = v;
                return null;
            default:
                _awake[index] = true;
                return value;
        }
    }
}
