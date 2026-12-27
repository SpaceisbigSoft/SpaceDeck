namespace SpaceDeck.Core.Model;

/// <summary>
/// Leaves out what a processor or graphics card can't read: a temperature below -50 °C or above 150 °C, more than 2,000 W, and a
/// frame rate below 0 (AMD's "Fullscreen FPS" is -1 while no game runs). A failed read looks like that: an AMD core chiplet
/// that doesn't answer comes out at -305 °C, and a card's missing value as 4,294,967,295.
/// </summary>
/// <remarks>
/// Only processors and graphics cards: a board's unused inputs read odd things too, but there LibreHardwareMonitor's numbers are
/// left alone. Loads have <see cref="LoadRangeFilter"/>. Not thread-safe: the collector's poll loop calls it.
/// </remarks>
public sealed class ImpossibleReadingFilter
{
    public const float LowestCelsius = -50;
    public const float HighestCelsius = 150;
    public const float HighestWatts = 2000;

    /// <summary>Per sensor, what it measures when it is one of these; null for one that isn't looked at.</summary>
    private SensorKind?[] _kinds = [];
    private int[] _dropped = [];

    /// <summary>Sets the sensors, in catalog order.</summary>
    public void SetSensors(IReadOnlyList<HardwareInfo> hardware, IReadOnlyList<SensorInfo> sensors)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(sensors);
        var ids = hardware.Where(h => h.Kind is HardwareKind.Cpu or HardwareKind.Gpu).ToLookup(h => h.Id, h => h.Kind, StringComparer.Ordinal);
        _kinds =
        [
            .. sensors.Select(s => !ids.Contains(s.HardwareId) ? (SensorKind?)null
                : s.Kind is SensorKind.Temperature or SensorKind.Power || (s.Kind == SensorKind.Factor && ids[s.HardwareId].Contains(HardwareKind.Gpu)) ? s.Kind
                : null),
        ];
        _dropped = new int[sensors.Count];
    }

    /// <summary>The value, or null for one that can't be.</summary>
    public float? Filter(int index, float? value)
    {
        if (value is not { } v || (uint)index >= (uint)_kinds.Length)
        {
            return value;
        }

        switch (_kinds[index])
        {
            case SensorKind.Temperature when v is < LowestCelsius or > HighestCelsius:
            case SensorKind.Power when v > HighestWatts:
                _dropped[index]++;
                return null;
            case SensorKind.Factor when v < 0:
                return null; // the usual state, not worth a line in the log
            default:
                return value;
        }
    }

    /// <summary>Readings left out per sensor index since the last call (only those with any), then starts counting again.</summary>
    public IReadOnlyList<(int Index, int Count)> TakeDropped()
    {
        var result = new List<(int, int)>();
        for (var i = 0; i < _dropped.Length; i++)
        {
            if (_dropped[i] > 0)
            {
                result.Add((i, _dropped[i]));
                _dropped[i] = 0;
            }
        }

        return result;
    }
}
