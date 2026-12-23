using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Cooling;

/// <param name="NowRpm">The newest speed; null when it is missing or too old to count as now.</param>
/// <param name="LowestRpm">The lowest speed of the last <see cref="CoolerRestartRules.PumpSteadyFor"/>.</param>
/// <param name="IsCovered">There were readings for all of that time.</param>
public readonly record struct PumpCheck(float? NowRpm, float? LowestRpm, bool IsCovered);

/// <summary>The pump header's last seconds. Times are from any clock that only goes forward. Not thread-safe.</summary>
public sealed class PumpHistory
{
    private readonly List<(TimeSpan At, float Rpm)> _samples = [];
    private TimeSpan _lastAt;
    private bool _lastMissing = true;

    /// <summary>Adds a poll's reading; a missing one starts the history over.</summary>
    public void Add(TimeSpan at, float? rpm)
    {
        _lastAt = at;
        _lastMissing = rpm is not { } v || !float.IsFinite(v);
        if (_lastMissing)
        {
            _samples.Clear();
            return;
        }

        _samples.Add((at, rpm!.Value));

        // One sample from before the window stays, to show that all of it is covered.
        while (_samples.Count > 1 && at - _samples[1].At >= CoolerRestartRules.PumpSteadyFor)
        {
            _samples.RemoveAt(0);
        }
    }

    /// <param name="maxGap">Readings further apart than this, or a newest one older than this, don't count as continuous.</param>
    public PumpCheck Check(TimeSpan now, TimeSpan maxGap)
    {
        if (_lastMissing || now - _lastAt > maxGap)
        {
            return default;
        }

        var covered = now - _samples[0].At >= CoolerRestartRules.PumpSteadyFor;
        for (var i = 1; i < _samples.Count; i++)
        {
            covered &= _samples[i].At - _samples[i - 1].At <= maxGap;
        }

        return new PumpCheck(_samples[^1].Rpm, _samples.Min(s => s.Rpm), covered);
    }

    /// <summary>How far apart readings may be at this poll interval: a slow poll now and then is normal.</summary>
    public static TimeSpan MaxGap(int pollIntervalMs) => TimeSpan.FromMilliseconds(Math.Max(3000, pollIntervalMs * 1.5));
}

/// <summary>Watches the pump header from the moment a restart starts. Not thread-safe.</summary>
public sealed class PumpWatch(TimeSpan startedAt)
{
    public const float AlarmRpm = 1000;

    /// <summary>One low reading can be a misread; the second is an alarm.</summary>
    public const int AlarmReadings = 2;

    /// <summary>No speed at all for this long is an alarm too.</summary>
    public static readonly TimeSpan BlindAfter = TimeSpan.FromSeconds(10);

    private TimeSpan _lastReadingAt = startedAt;
    private int _low;

    public float? LowestRpm { get; private set; }

    /// <summary>The worst seen so far; it stays (a pump that recovers was still in trouble).</summary>
    public CoolerPumpAlarm Alarm { get; private set; }

    public void Add(TimeSpan at, float? rpm)
    {
        if (rpm is not { } v || !float.IsFinite(v))
        {
            Check(at);
            return;
        }

        _lastReadingAt = at;
        LowestRpm = LowestRpm is { } lowest ? Math.Min(lowest, v) : v;
        if (v < AlarmRpm && ++_low >= AlarmReadings)
        {
            Alarm = CoolerPumpAlarm.Slow;
        }
    }

    /// <summary>Notices that the readings stopped.</summary>
    public void Check(TimeSpan now)
    {
        if (Alarm == CoolerPumpAlarm.None && now - _lastReadingAt >= BlindAfter)
        {
            Alarm = CoolerPumpAlarm.NoReading;
        }
    }
}
