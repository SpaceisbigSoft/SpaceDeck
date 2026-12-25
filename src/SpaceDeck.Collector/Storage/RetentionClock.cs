namespace SpaceDeck.Collector.Storage;

/// <summary>
/// The time by which old history may be deleted. The PC's clock alone won't do: one sample dated a year ahead (a wrong date
/// at a start, before Windows has corrected it, or somebody trying something) would make everything look expired. The clock
/// counts at once only after it ran evenly for a while and goes on from the days that are stored; otherwise the
/// day before last that has readings does, which is late rather than wrong.
/// </summary>
internal sealed class RetentionClock
{
    /// <summary>A difference to the running time that is no longer drift or a slow poll.</summary>
    private const long JumpMs = 5 * 60_000;

    private const long HourMs = 3_600_000;
    private const long DayMs = 24 * HourMs;

    /// <summary>The three newest days with readings lie this close together, or they don't confirm each other.</summary>
    private const long CloseDays = 14;

    private long _last = long.MinValue;
    private long _lastRunning;
    private long _evenSince;
    private long _hold = HourMs;

    /// <summary>How far the clock is ahead of where it last ran evenly for long enough.</summary>
    private long _ahead;

    /// <summary>Notes a sample's time.</summary>
    /// <param name="runningMs">Milliseconds that only run forward. If they stand still while the PC sleeps, waking up looks
    /// like a jump, which only delays a cleanup.</param>
    public void Sample(long unixMs, long runningMs)
    {
        if (_last == long.MinValue)
        {
            _evenSince = runningMs;
        }
        else if (unixMs - _last - (runningMs - _lastRunning) is var jump && Math.Abs(jump) > JumpMs)
        {
            // The further it jumped, the longer it has to hold. Jumps before that add up: a small one after a large one
            // doesn't make the date any surer, and one back takes the doubt away.
            _ahead = _lastRunning - _evenSince >= _hold ? jump : _ahead + jump;
            _evenSince = runningMs;
            _hold = Math.Clamp(_ahead, HourMs, DayMs);
        }

        _last = unixMs;
        _lastRunning = runningMs;
    }

    /// <summary>The latest time that is certain, never later than the last sample; null = none, so nothing may be deleted by its age.</summary>
    /// <param name="storedDays">Days since 1970 that have readings on disk, in any order.</param>
    public long? CertainTime(IEnumerable<long> storedDays)
    {
        if (_last == long.MinValue)
        {
            return null;
        }

        // Days after today come from a clock that was ahead for a while: they say nothing.
        var today = _last / DayMs;
        long[] days = [.. storedDays.Append(today).Where(d => d <= today).Distinct().OrderDescending().Take(3)];
        var earliest = days[^1];
        if (today - earliest > CloseDays)
        {
            return null;
        }

        var isEven = _lastRunning - _evenSince >= _hold;
        if (isEven && (days.Length == 1 || days[1] == today - 1))
        {
            return _last;
        }

        return days.Length == 1 ? null : Math.Min(_last, (earliest + 1) * DayMs);
    }
}
