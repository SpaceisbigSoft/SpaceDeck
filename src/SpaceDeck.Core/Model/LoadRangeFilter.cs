namespace SpaceDeck.Core.Model;

/// <summary>
/// Holds back load readings that can't be real: a load (or AMD's frames per second) below 0, or a Direct3D engine load ("D3D …") far above 100 %.
/// Such a reading is replaced by the last good one (or no reading, if there was none just before it).
/// </summary>
/// <remarks>
/// Seen 2026-12-22 in an AMD tester's report: an RTX 4080's "D3D 3D" load recorded a minimum of -252,158 %, a bad sample
/// from Windows' GPU engine counters. Other loads may go above 100 % on purpose (NVIDIA's "GPU Power" is a share of the
/// power limit), so only the D3D engine loads get the upper bound. Those are
/// running time divided by elapsed time, so a fully busy engine reads a little over 100 % from timing alone: up to
/// <see cref="MaxOvershoot"/> is shown as 100 %. Not thread-safe: the collector's poll loop calls it.
/// </remarks>
public sealed class LoadRangeFilter
{
    private const string D3DPrefix = "D3D ";

    /// <summary>The highest D3D engine reading that is timing jitter on a busy engine, not a bad sample.</summary>
    public const float MaxOvershoot = 110;

    /// <summary>After this many bad readings in a row the last good one is too old to show.</summary>
    public const int MaxHeld = 3;

    private bool[] _applies = [];
    private bool[] _capped = [];
    private float?[] _lastGood = [];
    private int[] _held = [];
    private int[] _dropped = [];

    /// <summary>Sets the sensors, in catalog order; forgets every reading seen so far.</summary>
    public void SetSensors(IReadOnlyList<SensorInfo> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        _applies = [.. sensors.Select(s => s.Kind == SensorKind.Load || s.Name == "Fullscreen FPS")]; // AMD's says -1 until the driver has counted
        _capped = [.. sensors.Select(s => s.Kind == SensorKind.Load && s.Name.StartsWith(D3DPrefix, StringComparison.Ordinal))];
        _lastGood = new float?[sensors.Count];
        _held = new int[sensors.Count];
        _dropped = new int[sensors.Count];
    }

    /// <summary>True when the sensor at <paramref name="index"/> is a load this filters.</summary>
    public bool Applies(int index) => (uint)index < (uint)_applies.Length && _applies[index];

    /// <summary>The value to publish for this poll's <paramref name="value"/> of the sensor at <paramref name="index"/>.</summary>
    public float? Filter(int index, float? value)
    {
        if (!Applies(index))
        {
            return value;
        }

        if (value is not { } v || float.IsNaN(v))
        {
            _lastGood[index] = null; // a gap (sleep, a reader restart): what came before it says nothing about now
            _held[index] = 0;
            return value;
        }

        if (v < 0 || float.IsInfinity(v) || (_capped[index] && v > MaxOvershoot))
        {
            _dropped[index]++;
            if (++_held[index] > MaxHeld)
            {
                _lastGood[index] = null;
            }

            return _lastGood[index];
        }

        if (_capped[index] && v > 100)
        {
            v = 100;
        }

        _held[index] = 0;
        _lastGood[index] = v;
        return v;
    }

    /// <summary>Impossible readings dropped per sensor index since the last call (only those with any), then starts counting again.</summary>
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
