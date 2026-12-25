namespace SpaceDeck.Core.Model;

/// <summary>
/// Drops misread fan and pump speeds. A reading that jumps far from the last one shown is held back: once another reading
/// agrees with it, or goes on in the same direction (a fan speeding up), the speed really changed and is shown (one reading
/// late); if the speed snaps back the jump was a misread and is never shown. Readings that agree with nothing are held back
/// too, at most <see cref="MaxHeld"/>.
/// </summary>
/// <remarks>
/// <para>Measured 2026-12-20 on the owner's PC: the header feeding the Lian Li TL wireless fans read a steady 1,791 RPM but about 36
/// single readings an hour came in high (half of them exactly double) and about 15 low (850–1,180), each for one reading only,
/// while the fans kept full speed. A fan can't change speed and change back within a second, so every
/// <see cref="SensorKind.Fan"/> sensor goes through this. Only a large step waits a reading; the ordinary wobble and tach steps
/// pass straight through.</para>
/// <para>Two misreads in a row that agree are shown for a moment (seen twice in 18,000 readings), so the lowest and highest
/// speed are taken only while <see cref="IsSettled"/>. With no speed known (the start, or after a gap) the first reading waits
/// for a second one, unless it is about the speed from before the gap.</para>
/// Not thread-safe: the collector's poll loop calls it.
/// </remarks>
public sealed class SpeedGlitchFilter
{
    /// <summary>A step larger than this share of the last speed shown is a jump.</summary>
    public const float JumpShare = 0.15f;

    /// <summary>...and larger than this many RPM, so a fan starting from or stopping near zero isn't judged by its share.</summary>
    public const float MinJumpRpm = 150;

    /// <summary>No PC fan or pump turns faster: such a reading (or one below 0) is a misread whatever follows it.</summary>
    public const float MaxRpm = 30_000;

    /// <summary>Readings held back in a row at most: a sensor that never agrees with itself still shows something.</summary>
    public const int MaxHeld = 2;

    /// <summary>Readings in a row that must agree before a new speed counts for the lowest and highest.</summary>
    private const int SettledAfter = 3;

    private bool[] _applies = [];
    private State[] _states = [];
    private string[] _ids = [];

    private struct State
    {
        /// <summary>The last speed shown; null when none is known.</summary>
        public float? Shown;

        /// <summary>The speed shown before a gap.</summary>
        public float? BeforeGap;

        /// <summary>Readings held back, oldest first; null when none.</summary>
        public float? Held1;
        public float? Held2;

        /// <summary>Readings in a row that agreed with the speed shown.</summary>
        public int Agreed;

        /// <summary>Impossible readings in a row.</summary>
        public int Impossible;

        public int Dropped;
    }

    /// <summary>
    /// Sets the sensors, in catalog order. A sensor that was there before (same id) starts as after a gap, so a catalog that
    /// only grew doesn't blank every fan for a reading.
    /// </summary>
    public void SetSensors(IReadOnlyList<SensorInfo> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        _applies = [.. sensors.Select(s => s.Kind == SensorKind.Fan)];
        var before = _states;
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _ids.Length; i++)
        {
            places[_ids[i]] = i;
        }

        _ids = [.. sensors.Select(s => s.Id)];
        _states = new State[sensors.Count];
        for (var i = 0; i < _states.Length; i++)
        {
            if (places.TryGetValue(_ids[i], out var place))
            {
                _states[i].BeforeGap = before[place].Shown ?? before[place].BeforeGap;
            }
        }
    }

    /// <summary>True when the sensor at <paramref name="index"/> is a fan or pump speed this filters.</summary>
    public bool Applies(int index) => (uint)index < (uint)_applies.Length && _applies[index];

    /// <summary>
    /// Whether the speed <see cref="Filter"/> just returned may count for the lowest and highest: three readings in a row agreed
    /// on it and none is held back. True for sensors this doesn't filter.
    /// </summary>
    public bool IsSettled(int index) =>
        !Applies(index) || _states[index] is { Held1: null, Impossible: 0, Agreed: >= SettledAfter };

    /// <summary>
    /// Whether <see cref="Filter"/> held this poll's reading back and returned an older speed (or none) in its place: fine to
    /// show, but no proof of the speed now.
    /// </summary>
    public bool IsHeldBack(int index) => Applies(index) && _states[index] is { Held1: not null } or { Impossible: > 0 };

    /// <summary>The value to publish for this poll's <paramref name="value"/> of the sensor at <paramref name="index"/>.</summary>
    /// <param name="index">The sensor's place in the catalog.</param>
    /// <param name="value">What was read.</param>
    /// <param name="isRepeat">The same read handed out again because a new one is late: it can't confirm itself.</param>
    public float? Filter(int index, float? value, bool isRepeat = false)
    {
        if (!Applies(index))
        {
            return value;
        }

        ref var s = ref _states[index];
        if (value is not { } v || float.IsNaN(v))
        {
            // No reading: start over, so a sensor coming back isn't taken for a jump from a speed before the gap.
            Forget(ref s);
            return value;
        }

        if (isRepeat)
        {
            return s.Shown;
        }

        if (v is < 0 or > MaxRpm)
        {
            s.Dropped++;
            if (++s.Impossible > 1)
            {
                // Once can be a misread; twice there is no reading, and the old speed mustn't stand for one.
                Forget(ref s);
            }

            return s.Shown;
        }

        s.Impossible = 0;
        if (s.Shown is not { } last)
        {
            if (s.BeforeGap is { } before && !IsJump(before, v))
            {
                return Accept(ref s, v, agreed: 1);
            }
        }
        else if (!IsJump(last, v))
        {
            // Also back where it was: what was held was a misread.
            s.Dropped += (s.Held1 is null ? 0 : 1) + (s.Held2 is null ? 0 : 1);
            return Accept(ref s, v, s.Agreed + 1);
        }

        if (s.Held1 is not { } first)
        {
            s.Held1 = v;
            return s.Shown;
        }

        if (!IsJump(first, v))
        {
            s.Dropped += s.Held2 is null ? 0 : 1;
            return Accept(ref s, v, agreed: 2);
        }

        if (s.Held2 is { } second)
        {
            if (IsJump(second, v))
            {
                return Accept(ref s, Middle(first, second, v), agreed: 1);
            }

            s.Dropped++;
            return Accept(ref s, v, agreed: 2);
        }

        if (s.Shown is { } shown && (first > shown ? v > first : v < first))
        {
            return Accept(ref s, v, agreed: 1); // a fan speeding up or slowing down
        }

        s.Held2 = v;
        return s.Shown;
    }

    /// <summary>Misreads dropped per sensor index since the last call (only those with any), then starts counting again.</summary>
    public IReadOnlyList<(int Index, int Count)> TakeDropped()
    {
        var result = new List<(int, int)>();
        for (var i = 0; i < _states.Length; i++)
        {
            if (_states[i].Dropped > 0)
            {
                result.Add((i, _states[i].Dropped));
                _states[i].Dropped = 0;
            }
        }

        return result;
    }

    private static float Accept(ref State s, float value, int agreed)
    {
        s.Shown = value;
        s.BeforeGap = null;
        s.Held1 = null;
        s.Held2 = null;
        s.Agreed = Math.Min(agreed, SettledAfter);
        return value;
    }

    private static void Forget(ref State s)
    {
        s.BeforeGap = s.Shown ?? s.BeforeGap;
        s.Shown = null;
        s.Held1 = null;
        s.Held2 = null;
        s.Agreed = 0;
        s.Impossible = 0;
    }

    private static float Middle(float a, float b, float c) => Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));

    private static bool IsJump(float last, float value) =>
        Math.Abs(value - last) > Math.Max(Math.Abs(last) * JumpShare, MinJumpRpm);
}
