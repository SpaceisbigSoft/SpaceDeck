using SpaceDeck.Core.Model;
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
/// <param name="opensBy">
/// Set when the service has just started: it can't read anything until its hardware is open. Readings count as missing from
/// <paramref name="startedAt"/> or from <see cref="Opened"/>, whichever is later, but no later than this; and as it can't know
/// what it missed, a pump that reads normally again ends that alarm. <see cref="Interrupted"/> does the same later on.
/// </param>
public sealed class PumpWatch(TimeSpan startedAt, TimeSpan? opensBy = null)
{
    public const float AlarmRpm = 1000;

    /// <summary>One low reading can be a misread; the second is an alarm.</summary>
    public const int AlarmReadings = 2;

    /// <summary>No speed at all for this long is an alarm too.</summary>
    public static readonly TimeSpan BlindAfter = TimeSpan.FromSeconds(10);

    /// <summary>One reading could be a misread here too.</summary>
    public const int GoodReadings = 2;

    private readonly TimeSpan _startedAt = startedAt;
    private TimeSpan _lastReadingAt = opensBy ?? startedAt;
    private bool _isOpen = opensBy is null;
    private TimeSpan _seenAt = startedAt; // the last sign of the header, or the end of a sleep
    private bool _isExcused; // interrupted, and not read normally again since
    private int _low;
    private int _good;
    private int _heldBack;
    private string? _lowestHeader;
    private string? _missingHeader;

    /// <summary>When the first speed came, since the last <see cref="Interrupted"/> if there was one; null before that.</summary>
    public TimeSpan? FirstReadingAt { get; private set; }

    public float? LowestRpm { get; private set; }

    /// <summary>Readings couldn't come for a while (<see cref="Interrupted"/>, or the service's start).</summary>
    public bool WasInterrupted { get; private set; } = opensBy is not null;

    /// <summary>The worst seen so far; it stays (a pump that recovers was still in trouble), unless <see cref="MayEnd"/>.</summary>
    public CoolerPumpAlarm Alarm { get; private set; }

    /// <summary>The alarm is only that readings didn't come back after an interruption: a pump that reads normally ends it.</summary>
    public bool MayEnd { get; private set; }

    /// <summary>The header the alarm is about; without one that of <see cref="LowestRpm"/>.</summary>
    public string? Header => Alarm == CoolerPumpAlarm.NoReading ? _missingHeader ?? _lowestHeader : _lowestHeader;

    /// <param name="header">Where the speed is from, or which one is missing.</param>
    public void Add(TimeSpan at, float? rpm, string? header = null)
    {
        if (rpm is not { } v || !float.IsFinite(v))
        {
            _good = 0;
            _missingHeader = Alarm == CoolerPumpAlarm.NoReading ? _missingHeader ?? header : header;
            Check(at);
            return;
        }

        FirstReadingAt ??= at;
        _heldBack = 0;
        Seen(at);
        if (!(LowestRpm <= v))
        {
            (LowestRpm, _lowestHeader) = (v, header);
        }

        if (v < AlarmRpm && ++_low >= AlarmReadings)
        {
            (Alarm, MayEnd) = (CoolerPumpAlarm.Slow, false);
        }

        _good = v < AlarmRpm ? 0 : _good + 1;
        if (_good >= GoodReadings)
        {
            _isExcused = false;
            if (MayEnd)
            {
                (Alarm, MayEnd) = (CoolerPumpAlarm.None, false);
            }
        }
    }

    /// <summary>
    /// The header was read, but its speed isn't sure yet: neither a good nor a low reading, and no missing one. More of them
    /// without a sure speed than a filter holds back for one header (several can take turns) count as missing.
    /// </summary>
    public void HeldBack(TimeSpan at, string? header = null)
    {
        if (++_heldBack > SpeedGlitchFilter.MaxHeld)
        {
            Add(at, null, header);
            return;
        }

        _good = 0;
        Seen(at);
    }

    /// <summary>
    /// The sensors are being opened again, or the PC slept: that no readings come says nothing about the pump. They count as
    /// missing from <see cref="Opened"/>, but no later than <paramref name="limit"/> after the header was last read, so that
    /// opening again and again never hides a pump that is gone. An alarm that is there already stays.
    /// </summary>
    /// <param name="slept">The PC slept: until now nothing could be read, however long that was.</param>
    public void Interrupted(TimeSpan at, TimeSpan limit, bool slept = false)
    {
        _seenAt = slept && at > _seenAt ? at : _seenAt;
        _lastReadingAt = _seenAt + limit > _lastReadingAt ? _seenAt + limit : _lastReadingAt;
        _isOpen = false;
        _isExcused = true;
        _good = 0;
        FirstReadingAt = null;
        WasInterrupted = true;
    }

    private void Seen(TimeSpan at)
    {
        _isOpen = true;
        _lastReadingAt = at;
        _seenAt = at;
    }

    /// <summary>The hardware is open (it delivers other readings): from now on the pump's is expected.</summary>
    public void Opened(TimeSpan at)
    {
        if (!_isOpen)
        {
            _isOpen = true;
            var expected = at > _startedAt ? at : _startedAt;
            _lastReadingAt = expected < _lastReadingAt ? expected : _lastReadingAt;
        }
    }

    /// <summary>Notices that the readings stopped.</summary>
    public void Check(TimeSpan now)
    {
        if (Alarm == CoolerPumpAlarm.None && now - _lastReadingAt >= BlindAfter)
        {
            (Alarm, MayEnd) = (CoolerPumpAlarm.NoReading, opensBy is not null || _isExcused);
        }
    }
}
