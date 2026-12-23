namespace SpaceDeck.Core.Model;

/// <summary>
/// Holds back load readings that can't be real: a load below 0 %, or a Direct3D engine load ("D3D …") above 100 %.
/// Such a reading is replaced by the last good one (or no reading, if there was none yet).
/// </summary>
/// <remarks>
/// Seen 2026-12-22 in an AMD tester's report: an RTX 4080's "D3D 3D" load recorded a minimum of -252,158 %, a bad sample
/// from Windows' GPU engine counters. Other loads may go above 100 % on purpose (NVIDIA's "GPU Power" is a share of the
/// power limit), so only the D3D engine loads get the upper bound. Not thread-safe: the collector's poll loop calls it.
/// </remarks>
public sealed class LoadRangeFilter
{
    private const string D3DPrefix = "D3D ";

    private bool[] _applies = [];
    private bool[] _capped = [];
    private float?[] _lastGood = [];
    private int[] _dropped = [];

    /// <summary>Sets the sensors, in catalog order; forgets every reading seen so far.</summary>
    public void SetSensors(IReadOnlyList<SensorInfo> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        _applies = [.. sensors.Select(s => s.Kind == SensorKind.Load)];
        _capped = [.. sensors.Select(s => s.Kind == SensorKind.Load && s.Name.StartsWith(D3DPrefix, StringComparison.Ordinal))];
        _lastGood = new float?[sensors.Count];
        _dropped = new int[sensors.Count];
    }

    /// <summary>True when the sensor at <paramref name="index"/> is a load this filters.</summary>
    public bool Applies(int index) => (uint)index < (uint)_applies.Length && _applies[index];

    /// <summary>The value to publish for this poll's <paramref name="value"/> of the sensor at <paramref name="index"/>.</summary>
    public float? Filter(int index, float? value)
    {
        if (!Applies(index) || value is not { } v || float.IsNaN(v))
        {
            return value;
        }

        if (v < 0 || float.IsInfinity(v) || (_capped[index] && v > 100))
        {
            _dropped[index]++;
            return _lastGood[index];
        }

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
