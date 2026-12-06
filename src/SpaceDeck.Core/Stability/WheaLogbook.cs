using System.Globalization;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Stability;

/// <summary>
/// Counts WHEA hardware errors: per local day, since Windows started, and the newest ones. Fed from the System log at
/// start (past events) and live; an event seen twice (both ways) counts once. Not thread-safe: the owner locks.
/// </summary>
public sealed class WheaLogbook
{
    /// <summary>Days of events the logbook keeps.</summary>
    public const int DaysKept = 30;

    /// <summary>Newest events kept in full.</summary>
    public const int MaxRecent = 200;

    /// <summary>Record ids remembered for spotting duplicates; past this the memory starts over (the overlap is long gone).</summary>
    private const int MaxRememberedIds = 100_000;

    private readonly TimeZoneInfo _timeZone;
    private readonly HashSet<long> _seen = [];
    private readonly SortedDictionary<DateOnly, (int Corrected, int Fatal)> _perDay = new();
    private readonly List<WheaEventInfo> _recent = [];
    private readonly List<long> _times = [];

    /// <param name="timeZone">For the per-day counts (tests pass a fixed one); the machine's own by default.</param>
    public WheaLogbook(long bootUnixMs, TimeZoneInfo? timeZone = null)
    {
        BootUnixMs = bootUnixMs;
        _timeZone = timeZone ?? TimeZoneInfo.Local;
    }

    public long BootUnixMs { get; }

    /// <summary>Events since Windows started.</summary>
    public int ThisBoot { get; private set; }

    /// <summary>Events in the logbook (the last <see cref="DaysKept"/> days).</summary>
    public int Total => _times.Count;

    public long? LastUnixMs => _times.Count == 0 ? null : _times[^1];

    /// <summary>Adds an event. False when it was already counted (same record id) or is older than the logbook keeps.</summary>
    public bool Add(WheaEventInfo e, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.TimeUnixMs < Cutoff(nowUnixMs))
        {
            return false;
        }

        if (e.RecordId != 0)
        {
            if (_seen.Count >= MaxRememberedIds)
            {
                _seen.Clear();
            }

            if (!_seen.Add(e.RecordId))
            {
                return false;
            }
        }

        var day = Day(e.TimeUnixMs);
        var (corrected, fatal) = _perDay.GetValueOrDefault(day);
        _perDay[day] = e.IsFatal ? (corrected, fatal + 1) : (corrected + 1, fatal);
        if (e.TimeUnixMs >= BootUnixMs)
        {
            ThisBoot++;
        }

        InsertSorted(_times, e.TimeUnixMs);
        var at = _recent.FindIndex(r => r.TimeUnixMs < e.TimeUnixMs);
        _recent.Insert(at < 0 ? _recent.Count : at, e); // newest first
        if (_recent.Count > MaxRecent)
        {
            _recent.RemoveAt(_recent.Count - 1);
        }

        return true;
    }

    /// <summary>Drops events older than the logbook keeps (call now and then; the collector does every few minutes).</summary>
    public void Prune(long nowUnixMs)
    {
        var cutoff = Cutoff(nowUnixMs);
        var old = _times.FindIndex(t => t >= cutoff);
        _times.RemoveRange(0, old < 0 ? _times.Count : old);
        _recent.RemoveAll(r => r.TimeUnixMs < cutoff);
        var firstDay = Day(cutoff);
        foreach (var day in _perDay.Keys.Where(d => d < firstDay).ToList())
        {
            _perDay.Remove(day);
        }
    }

    /// <summary>Per-day counts, newest day first.</summary>
    public WheaDayCount[] PerDay() =>
        [.. _perDay.Reverse().Select(p => new WheaDayCount(p.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), p.Value.Corrected, p.Value.Fatal))];

    /// <summary>The newest events, newest first.</summary>
    public WheaEventInfo[] Recent() => [.. _recent];

    /// <summary>Events from <paramref name="fromUnixMs"/> to <paramref name="toUnixMs"/>, both included.</summary>
    public int CountBetween(long fromUnixMs, long toUnixMs)
    {
        var start = LowerBound(_times, fromUnixMs);
        var end = LowerBound(_times, toUnixMs == long.MaxValue ? toUnixMs : toUnixMs + 1);
        return Math.Max(0, end - start);
    }

    public static long Cutoff(long nowUnixMs) => nowUnixMs - (DaysKept * 86_400_000L);

    private DateOnly Day(long unixMs) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTimeOffset.FromUnixTimeMilliseconds(unixMs).UtcDateTime, _timeZone));

    private static void InsertSorted(List<long> list, long value)
    {
        // Events mostly arrive in order (live) or newest first (the start scan): both are cheap here.
        var at = LowerBound(list, value + 1);
        list.Insert(at, value);
    }

    /// <summary>Index of the first element ≥ value.</summary>
    private static int LowerBound(List<long> list, long value)
    {
        var index = list.BinarySearch(value);
        if (index < 0)
        {
            return ~index;
        }

        while (index > 0 && list[index - 1] == value)
        {
            index--;
        }

        return index;
    }
}
