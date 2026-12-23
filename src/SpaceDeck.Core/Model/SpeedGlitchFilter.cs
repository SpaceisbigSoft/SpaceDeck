namespace SpaceDeck.Core.Model;

/// <summary>
/// Drops single misread fan and pump speeds. A reading that jumps far from the last one shown is held back for one reading:
/// if the next reading agrees with the jump the speed really changed and is shown (one reading late); if it snaps back the
/// jump was a misread and is never shown.
/// </summary>
/// <remarks>
/// Measured 2026-12-20 on the owner's PC: the header feeding the Lian Li TL wireless fans read a steady 1,791 RPM but about 36
/// single readings an hour came in high (half of them exactly double) and about 15 low (850–1,180), each for one reading only,
/// while the fans kept full speed. A fan can't change speed and change back within a second, so every
/// <see cref="SensorKind.Fan"/> sensor goes through this. Only a large step waits a reading; the ordinary wobble and tach steps
/// pass straight through. Two misreads in a row are not caught (seen twice in 18,000 readings).
/// Not thread-safe: the collector's poll loop calls it.
/// </remarks>
public sealed class SpeedGlitchFilter
{
    /// <summary>A step larger than this share of the last speed shown is a jump.</summary>
    public const float JumpShare = 0.15f;

    /// <summary>...and larger than this many RPM, so a fan starting from or stopping near zero isn't judged by its share.</summary>
    public const float MinJumpRpm = 150;

    private bool[] _applies = [];
    private float?[] _shown = [];
    private float?[] _held = [];
    private int[] _dropped = [];

    /// <summary>Sets the sensors, in catalog order; forgets every speed seen so far.</summary>
    public void SetSensors(IReadOnlyList<SensorInfo> sensors)
    {
        _applies = [.. sensors.Select(s => s.Kind == SensorKind.Fan)];
        _shown = new float?[sensors.Count];
        _held = new float?[sensors.Count];
        _dropped = new int[sensors.Count];
    }

    /// <summary>True when the sensor at <paramref name="index"/> is a fan or pump speed this filters.</summary>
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
            // No reading: start over, so a sensor coming back isn't compared with a speed from before the gap.
            _shown[index] = null;
            _held[index] = null;
            return value;
        }

        if (_shown[index] is not { } last)
        {
            _shown[index] = v;
            return v;
        }

        if (_held[index] is not null)
        {
            _held[index] = null;
            if (!IsJump(last, v))
            {
                // Back where it was: the held reading was a misread.
                _dropped[index]++;
            }

            _shown[index] = v;
            return v;
        }

        if (IsJump(last, v))
        {
            _held[index] = v;
            return last;
        }

        _shown[index] = v;
        return v;
    }

    /// <summary>Misreads dropped per sensor index since the last call (only those with any), then starts counting again.</summary>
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

    private static bool IsJump(float last, float value) =>
        Math.Abs(value - last) > Math.Max(Math.Abs(last) * JumpShare, MinJumpRpm);
}
