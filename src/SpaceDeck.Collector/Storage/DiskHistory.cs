using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using SpaceDeck.Core.History;

namespace SpaceDeck.Collector.Storage;

/// <summary>Which on-disk history a query reads.</summary>
public enum HistoryTier
{
    /// <summary>Every sample (kept <see cref="DiskHistoryOptions.RawHours"/>).</summary>
    Raw,

    /// <summary>One min/avg/max row per minute (kept <see cref="DiskHistoryOptions.MinuteDays"/>).</summary>
    Minute,

    /// <summary>
    /// One min/avg/max row per UTC hour, built from the minute rows (kept <see cref="DiskHistoryOptions.HourDays"/>).
    /// Since 0.2.3; older collectors don't know the <c>hour-</c> files, so they neither read nor delete them.
    /// </summary>
    Hour,
}

/// <summary>Where disk history is kept and how much (the collector clamps the configured values).</summary>
public sealed class DiskHistoryOptions
{
    public string Directory { get; init; } = "";

    public int RawHours { get; init; } = 24;

    public int MinuteDays { get; init; } = 7;

    public int HourDays { get; init; } = 366;

    public long MaxBytes { get; init; } = 1024L * 1024 * 1024;

    /// <summary>
    /// Room inside <see cref="MaxBytes"/> that raw and minute files can't take from hourly files: an eighth of the cap,
    /// at most 128 MB (a year of hourly rows is about 105 KB per sensor, so 128 MB holds a year of ~1,200 sensors).
    /// </summary>
    public long HourReserveBytes => Math.Min(MaxBytes / 8, 128L * 1024 * 1024);

    /// <summary>
    /// Milliseconds that only ever run forward, whatever is done to the PC's clock (<see cref="RetentionClock"/>). Given the
    /// time of the sample being written, so that tests can let both run together.
    /// </summary>
    internal Func<long, long> RunningMs { get; init; } = static _ => Environment.TickCount64;
}

/// <summary>
/// History on disk so it survives restarts and reaches back further than the in-memory hour:
/// <list type="bullet">
/// <item>raw: every sample, one file per UTC hour (<c>raw-yyyyMMdd-HH-hash.sdh</c>), kept 24 h;</item>
/// <item>minute: min/avg/max per minute, one file per UTC day (<c>min-yyyyMMdd-hash.sdh</c>), kept 7 days;</item>
/// <item>hour: min/avg/max per hour, rolled up from the minute rows, one file per UTC month (<c>hour-yyyyMM-hash.sdh</c>), kept 366 days.</item>
/// </list>
/// Files start with the list of sensor ids (the hash identifies that list), followed by fixed-size records:
/// Int64 Unix ms + Float32 per sensor (raw) or 3 × Float32 per sensor (minute, hour). Appended on the poll thread; read by
/// pipe sessions concurrently (writers flush before a read). Oldest files are deleted past the retention or size cap.
/// </summary>
public sealed class DiskHistory : IDisposable
{
    private const string Magic = "SDH1";
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(5);

    private readonly DiskHistoryOptions _options;

    /// <summary>Where the files are.</summary>
    internal string Folder => _options.Directory;

    private readonly Lock _lock = new();
    private string[] _ids = [];
    private string _hash = "";
    private Segment? _raw;
    private Segment? _minute;
    private long _lastFlush;

    // Hours before this are in the hour files (long.MinValue: nothing yet); found from the files at the first roll-up.
    private long _rolledUpTo = long.MinValue;
    private bool _rolledUpKnown;
    private bool _backfilling;

    // Days before this were checked for hours saved without some of their sensors (once per start, see RepairOneDay).
    private long _repairedTo = long.MinValue;
    private bool _repairDone;

    // Days (their start) whose minutes couldn't all be read or written into the hour files in this run: kept for the next one.
    private readonly HashSet<long> _unsavedDays = [];
    private int _failedRollUps;
    private readonly RetentionClock _clock = new();
    private string? _notice;
    private long _lastCleanupHour = long.MinValue;

    // Current minute's aggregate.
    private long _minuteStart = long.MinValue;
    private float[] _minLow = [];
    private float[] _minHigh = [];
    private double[] _minSum = [];
    private int[] _minCount = [];

    public DiskHistory(DiskHistoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        System.IO.Directory.CreateDirectory(options.Directory);
    }

    /// <summary>
    /// Time of the first row at or after <paramref name="fromUnixMs"/> that is still on disk (long.MaxValue: none), for
    /// choosing a tier by what exists: retention deletes whole files, and the size cap can delete them much earlier.
    /// </summary>
    public long FirstTime(HistoryTier tier, long fromUnixMs)
    {
        FlushForRead();
        var first = long.MaxValue;
        foreach (var file in Files(tier).Where(f => f.End > fromUnixMs).OrderBy(f => f.Start))
        {
            if (file.Start >= first)
            {
                break;
            }

            try
            {
                first = Math.Min(first, FirstTimeInFile(file.Path, tier, fromUnixMs));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Deleted meanwhile, or damaged: reading skips it too.
            }
        }

        return first;
    }

    /// <summary>Starts writing a new column layout (the catalog changed).</summary>
    public void SetSensors(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        lock (_lock)
        {
            Guard(FlushMinute);
            _ids = [.. ids];
            _hash = Hash(_ids);
            SafeDispose(ref _raw);
            SafeDispose(ref _minute);
            ResetMinute(long.MinValue);
        }
    }

    /// <summary>Appends one sample row (values in the order given to <see cref="SetSensors"/>).</summary>
    public void Append(long timestampUnixMs, ReadOnlySpan<float?> values)
    {
        lock (_lock)
        {
            if (values.Length != _ids.Length || _ids.Length == 0)
            {
                return;
            }

            try
            {
                AppendLocked(timestampUnixMs, values);
                LastError = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Disk full, folder not writable…: keep collecting; try again (new files) next sample.
                LastError = ex.Message;
                SafeDispose(ref _raw);
                SafeDispose(ref _minute);
            }
        }
    }

    /// <summary>The last write problem, or null when writing works.</summary>
    public string? LastError { get; private set; }

    /// <summary>A line for the collector's log (the hour backfill's progress), or null; each is returned once. Poll thread.</summary>
    public string? TakeNotice()
    {
        var notice = _notice;
        _notice = null;
        return notice;
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
        }
    }

    private void AppendLocked(long timestampUnixMs, ReadOnlySpan<float?> values)
    {
        _clock.Sample(timestampUnixMs, _options.RunningMs(timestampUnixMs));
        var hour = timestampUnixMs / 3_600_000L;
        if (_raw is null || _raw.Period != hour)
        {
            SafeDispose(ref _raw);
            _raw = Segment.Open(_options.Directory, HistoryTier.Raw, hour, _ids, _hash);
        }

        var record = new byte[8 + (values.Length * 4)];
        BinaryPrimitives.WriteInt64LittleEndian(record, timestampUnixMs);
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(8 + (i * 4)), values[i] ?? float.NaN);
        }

        _raw.Write(record);

        // Minute aggregate.
        var minute = timestampUnixMs / 60_000L * 60_000L;
        if (minute != _minuteStart)
        {
            FlushMinute();
            ResetMinute(minute);
            RollUp(HourRollup.HourStart(minute));
        }

        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] is { } v && !float.IsNaN(v))
            {
                _minLow[i] = float.IsNaN(_minLow[i]) ? v : Math.Min(_minLow[i], v);
                _minHigh[i] = float.IsNaN(_minHigh[i]) ? v : Math.Max(_minHigh[i], v);
                _minSum[i] += v;
                _minCount[i]++;
            }
        }

        if (Environment.TickCount64 - _lastFlush > FlushInterval.TotalMilliseconds)
        {
            _raw.Flush();
            _lastFlush = Environment.TickCount64;
        }

        if (hour != _lastCleanupHour)
        {
            _lastCleanupHour = hour;
            Cleanup(timestampUnixMs);
        }
    }

    /// <summary>Rows for these sensors with timestamps in [from, to], oldest first (NaN = no reading / unknown sensor).</summary>
    /// <param name="maxRows">Stop after this many rows (files are read oldest first), for paged answers.</param>
    public HistoryTable Read(HistoryTier tier, IReadOnlyList<string> ids, long fromUnixMs, long toUnixMs, int maxRows = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(ids);
        FlushForRead();
        return ReadFiles(tier, ids, fromUnixMs, toUnixMs, maxRows);
    }

    /// <summary>
    /// Hour rows up to <paramref name="toUnixMs"/>: from the hour files, and from the minute rows for hours not in them
    /// yet (the hour that is running, or the days a backfill hasn't reached). The ids <see cref="HourRollup.MinutesId"/>
    /// and <see cref="HourRollup.MinutesIdOf"/> give how many minutes of each hour had readings (in the highest values, which
    /// stay right when two rows of an hour are put together).
    /// </summary>
    public HistoryTable ReadHours(IReadOnlyList<string> ids, long fromUnixMs, long toUnixMs, int maxRows = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(ids);
        FlushForRead();
        long saved;
        lock (_lock)
        {
            saved = _rolledUpKnown ? _rolledUpTo : LastRolledUp(toUnixMs);
        }

        var table = saved > fromUnixMs
            ? ReadFiles(HistoryTier.Hour, ids, fromUnixMs, Math.Min(toUnixMs, saved - 1), maxRows)
            : new HistoryTable(ids.Count, withRange: true);
        var restFrom = Math.Max(fromUnixMs, saved);
        if (restFrom <= toUnixMs)
        {
            var minutes = ReadFiles(HistoryTier.Minute, ids, restFrom, toUnixMs, maxRows);
            var rest = HourRollup.Build(minutes);
            var counts = HourRollup.MinuteCounts(minutes);
            var columnOf = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var c = 0; c < ids.Count; c++)
            {
                columnOf.TryAdd(HourRollup.MinutesIdOf(ids[c]), c);
            }

            for (var c = 0; c < ids.Count; c++)
            {
                if (ids[c] == HourRollup.MinutesId)
                {
                    rest = rest.With(HourRollup.MinutesPerHour(minutes), c);
                }
                else if (columnOf.TryGetValue(ids[c], out var of))
                {
                    rest = rest.With([.. counts.Select(row => (float)row[of])], c);
                }
            }

            if (rest.Count > 0)
            {
                rest.Times[0] = Math.Max(rest.Times[0], fromUnixMs); // never before what was asked for
            }

            table.Append(rest);
        }

        return table;
    }

    private void FlushForRead()
    {
        lock (_lock)
        {
            Guard(() =>
            {
                _raw?.Flush();
                _minute?.Flush();
            });
        }
    }

    /// <param name="onLocked">Told that a file was there but couldn't be opened or read just now (not one that is damaged or gone).</param>
    private HistoryTable ReadFiles(HistoryTier tier, IReadOnlyList<string> ids, long fromUnixMs, long toUnixMs, int maxRows = int.MaxValue, Action? onLocked = null)
    {
        var table = new HistoryTable(ids.Count, withRange: tier != HistoryTier.Raw);
        foreach (var file in Files(tier).OrderBy(f => f.Start))
        {
            if (file.End <= fromUnixMs || file.Start > toUnixMs)
            {
                continue;
            }

            // Whole periods are done once enough rows were found before this file's start (later files are later).
            if (table.Count >= maxRows)
            {
                Tidy(table);
                if (table.Count >= maxRows && table.Times[^1] < file.Start)
                {
                    break;
                }
            }

            try
            {
                ReadFile(file.Path, tier, ids, fromUnixMs, toUnixMs, table);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Deleted by retention meanwhile, or damaged: skip it.
                if (IsLocked(ex))
                {
                    onLocked?.Invoke();
                }
            }
        }

        Tidy(table);
        return table;
    }

    /// <summary>A problem that may be over in a moment, unlike a damaged or deleted file.</summary>
    private static bool IsLocked(Exception ex) =>
        ex is UnauthorizedAccessException or (IOException and not (EndOfStreamException or FileNotFoundException or DirectoryNotFoundException));

    /// <summary>
    /// Sorted, and one row per minute or hour: a restart or a changed sensor list within a minute leaves two rows for it
    /// (each without the other's sensors), and repaired hours are in a file of their own (<see cref="RepairOneDay"/>).
    /// </summary>
    private static void Tidy(HistoryTable table)
    {
        table.SortByTime();
        if (table.Min is not null)
        {
            table.MergeSameTimes();
        }
    }

    /// <summary>Total size of the history folder.</summary>
    public long SizeBytes() => AllFiles().Sum(f => f.Length);

    public void Dispose()
    {
        lock (_lock)
        {
            Guard(FlushMinute);
            SafeDispose(ref _raw);
            SafeDispose(ref _minute);
        }
    }

    /// <summary>
    /// Writes hour rows for finished hours (before <paramref name="currentHourStart"/>) not yet in the hour files, from the
    /// minute rows on disk. Called when a minute ends; reads at most one day of minute files per call, so a first start
    /// with a week of minute files (or a restart after a gap) catches up over a few minutes instead of in one slow poll.
    /// </summary>
    private void RollUp(long currentHourStart)
    {
        // Also after the clock was set back: from a date far ahead, nothing would be rolled up until that day came again.
        if (!_rolledUpKnown || _rolledUpTo > currentHourStart + HourRollup.HourMs)
        {
            _rolledUpTo = LastRolledUp(currentHourStart - 1);
            _rolledUpKnown = true;
        }

        if (_rolledUpTo >= currentHourStart)
        {
            RepairOneDay();
            return;
        }

        // The first day with minute rows not rolled up yet (days without files, PC off, are skipped).
        var dayStart = Files(HistoryTier.Minute).Where(f => f.End > _rolledUpTo).Select(f => f.Start).DefaultIfEmpty(long.MaxValue).Min();
        if (dayStart >= currentHourStart)
        {
            _rolledUpTo = currentHourStart;
            EndBackfill();
            return;
        }

        var from = Math.Max(_rolledUpTo, dayStart);
        var to = Math.Min(dayStart + 86_400_000L, currentHourStart);

        // By the sensors in the minute files, not only today's: one that went away since (a memory stick or USB device
        // missing after a crash) keeps the hour it was there for. Today's list comes first and whole, so that normally
        // the same hour file goes on.
        var isLocked = false;
        string[] ids = [.. _ids, .. IdsInMinuteFiles(from, to, () => isLocked = true).Except(_ids, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var minutes = ReadFiles(HistoryTier.Minute, ids, from, to - 1, onLocked: () => isLocked = true);
        var hours = HourRollup.Build(minutes);
        if (isLocked)
        {
            // Again a minute later, or these hours would stay without the readings of that file. Not for ever: then the hours
            // are saved without it, and the file is kept for the repair after the next start.
            if (++_failedRollUps < MostFailedRollUps)
            {
                return;
            }

            _unsavedDays.Add(dayStart);
        }

        _failedRollUps = 0;
        int[] columns = [.. Enumerable.Range(0, ids.Length).Where(c => c < _ids.Length || hours.Values.Any(row => !float.IsNaN(row[c])))];

        // With how much of each hour there was, in more columns: collectors before 0.3.0 pass over ids they don't know. One for
        // all, and one of its own for each sensor that had fewer.
        var all = HourRollup.MinutesPerHour(minutes);
        var counts = HourRollup.MinuteCounts(minutes);
        int[] partly = [.. columns.Where(c => counts.Where((row, r) => row[c] > 0 && row[c] < all[r]).Any())];
        var table = hours.Select(columns).With(all);
        foreach (var c in partly)
        {
            table = table.With([.. counts.Select(row => (float)row[c])]);
        }

        WriteHours(table, [.. columns.Select(c => ids[c]), HourRollup.MinutesId, .. partly.Select(c => HourRollup.MinutesIdOf(ids[c]))]);

        _rolledUpTo = to;

        // More than the hour that just ended: the backfill (said in the log, so slow "disk" steps in it are explained).
        if (to < currentHourStart)
        {
            _backfilling = true;
            _notice = string.Create(CultureInfo.InvariantCulture,
                $"Hour history: backfill from the minute files (the first start with hourly history, or after the collector was off), {hours.Count} hours up to {DateTimeOffset.FromUnixTimeMilliseconds(to):yyyy-MM-dd HH:mm} UTC; one day of files a minute, so polls during it can be slow at the disk step.");
        }
        else
        {
            _backfilling |= from < currentHourStart - HourRollup.HourMs;
            EndBackfill();
        }
    }

    private const int MostFailedRollUps = 10;

    /// <summary>Appends rows to the hour files of these sensors, which are open only meanwhile (about once an hour), so no
    /// hour file stays open for retention or the size cap.</summary>
    /// <param name="mark">Added to the file name, for a file apart from the usual one.</param>
    private void WriteHours(HistoryTable hours, string[] ids, string mark = "")
    {
        var hash = Hash(ids) + mark;
        Segment? segment = null;
        try
        {
            for (var r = 0; r < hours.Count; r++)
            {
                var month = MonthOf(hours.Times[r]);
                if (segment is null || segment.Period != month)
                {
                    segment?.Dispose();
                    segment = null;
                    segment = Segment.Open(_options.Directory, HistoryTier.Hour, month, ids, hash);
                }

                segment.Write(RangeRecord(hours.Times[r], hours.Min![r], hours.Values[r], hours.Max![r]));
            }

            // Here and not only in SafeDispose, which hides a full disk: these hours must then be tried again.
            segment?.Flush();
        }
        finally
        {
            SafeDispose(ref segment);
        }
    }

    /// <summary>All sensors in the minute files that overlap [from, to).</summary>
    private HashSet<string> IdsInMinuteFiles(long from, long to, Action? onLocked = null)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Files(HistoryTier.Minute).Where(f => f.End > from && f.Start < to))
        {
            try
            {
                using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                ids.UnionWith(ReadHeader(reader));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Damaged: its rows can't be read either.
                if (IsLocked(ex))
                {
                    onLocked?.Invoke();
                }
            }
        }

        return ids;
    }

    /// <summary>
    /// Until 0.3.0 an hour was saved with the sensors there at that moment, so the others lost it. While the minute files
    /// still have it, the missing values are added in a file of their own (<c>hour-yyyyMM-hash-fix.sdh</c>): nothing
    /// written before is touched, and reading puts the rows together. One day a minute, once per start; a day without
    /// anything missing writes nothing.
    /// </summary>
    private void RepairOneDay()
    {
        if (_repairDone)
        {
            return;
        }

        var day = Files(HistoryTier.Minute).Select(f => f.Start).Where(start => start >= _repairedTo && start < _rolledUpTo)
            .DefaultIfEmpty(long.MaxValue).Min();
        if (day == long.MaxValue)
        {
            _repairDone = true;
            return;
        }

        // First, so a day that can't be written isn't tried every minute. Its files stay for the next start's repair.
        _repairedTo = day + 86_400_000L;
        _unsavedDays.Add(day);
        var end = Math.Min(_repairedTo, _rolledUpTo);
        var isLocked = false;
        string[] ids = [.. IdsInMinuteFiles(day, end, () => isLocked = true).Order(StringComparer.Ordinal)];
        var minutes = ReadFiles(HistoryTier.Minute, ids, day, end - 1, onLocked: () => isLocked = true);
        var saved = ReadFiles(HistoryTier.Hour, ids, day, end - 1, onLocked: () => isLocked = true);
        if (isLocked)
        {
            return;
        }

        var missing = HourRollup.Missing(HourRollup.Build(minutes), saved);
        int[] columns = [.. Enumerable.Range(0, ids.Length).Where(c => missing.Values.Any(row => !float.IsNaN(row[c])))];
        if (missing.Count > 0)
        {
            // With their own minutes: these sensors were gone for a part of the hour.
            var built = HourRollup.Build(minutes).Times;
            var counts = HourRollup.MinuteCounts(minutes);
            var table = missing.Select(columns);
            foreach (var c in columns)
            {
                table = table.With([.. missing.Times.Select(t => (float)counts[built.BinarySearch(t)][c])]);
            }

            WriteHours(table, [.. columns.Select(c => ids[c]), .. columns.Select(c => HourRollup.MinutesIdOf(ids[c]))], "-fix");
        }

        _unsavedDays.Remove(day);
        if (missing.Count == 0)
        {
            return;
        }

        _notice = string.Create(CultureInfo.InvariantCulture,
            $"Hour history: added {columns.Length} sensors missing from {missing.Count} hours of {DateTimeOffset.FromUnixTimeMilliseconds(day):yyyy-MM-dd} UTC, from the minute files.");
    }

    private void EndBackfill()
    {
        if (_backfilling)
        {
            _backfilling = false;
            _notice = "Hour history: backfill done.";
        }
    }

    /// <summary>End of the newest hour row in any hour file (long.MinValue when there is none).</summary>
    /// <param name="notAfter">Rows that start later don't count: they come from a clock that was ahead for a while.</param>
    private long LastRolledUp(long notAfter)
    {
        var latest = long.MinValue;
        foreach (var file in Files(HistoryTier.Hour))
        {
            try
            {
                using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                var count = ReadHeader(reader).Length;
                var headerEnd = stream.Position;
                var recordSize = 8 + (count * 12L);
                var whole = (stream.Length - headerEnd) / recordSize;
                for (var row = whole - 1; row >= 0; row--)
                {
                    stream.Position = headerEnd + (row * recordSize);
                    if (reader.ReadInt64() is var time && time <= notAfter)
                    {
                        latest = Math.Max(latest, time + HourRollup.HourMs);
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Damaged or just deleted: the hours it held are rolled up again only if their minute rows still exist.
            }
        }

        return latest;
    }

    private static byte[] RangeRecord(long time, float[] low, float[] avg, float[] high)
    {
        var record = new byte[8 + (avg.Length * 12)];
        BinaryPrimitives.WriteInt64LittleEndian(record, time);
        for (var i = 0; i < avg.Length; i++)
        {
            var offset = 8 + (i * 12);
            BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(offset), low[i]);
            BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(offset + 4), avg[i]);
            BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(offset + 8), high[i]);
        }

        return record;
    }

    /// <summary>Months since January 1970 (the hour tier's file period).</summary>
    private static long MonthOf(long unixMs)
    {
        var date = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).UtcDateTime;
        return ((date.Year - 1970) * 12L) + date.Month - 1;
    }

    /// <summary>Start of a file period: hour (raw), day (minute) or month (hour) number since the Unix epoch.</summary>
    private static long PeriodStart(HistoryTier tier, long period) => tier switch
    {
        HistoryTier.Raw => period * 3_600_000L,
        HistoryTier.Minute => period * 86_400_000L,
        _ => new DateTimeOffset((int)(1970 + (period / 12)), (int)(period % 12) + 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(),
    };

    /// <summary>Disposing flushes, which can throw again on a full disk: never let that escape.</summary>
    private void SafeDispose(ref Segment? segment)
    {
        try
        {
            segment?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
        }

        segment = null;
    }

    private void ResetMinute(long start)
    {
        _minuteStart = start;
        _minLow = new float[_ids.Length];
        _minHigh = new float[_ids.Length];
        Array.Fill(_minLow, float.NaN);
        Array.Fill(_minHigh, float.NaN);
        _minSum = new double[_ids.Length];
        _minCount = new int[_ids.Length];
    }

    /// <summary>Writes the finished minute (if it has any reading) to the day's minute file.</summary>
    private void FlushMinute()
    {
        if (_minuteStart == long.MinValue || _ids.Length == 0 || !_minCount.Any(c => c > 0))
        {
            return;
        }

        var day = _minuteStart / 86_400_000L;
        if (_minute is null || _minute.Period != day)
        {
            SafeDispose(ref _minute);
            _minute = Segment.Open(_options.Directory, HistoryTier.Minute, day, _ids, _hash);
        }

        var avg = new float[_ids.Length];
        for (var i = 0; i < _ids.Length; i++)
        {
            avg[i] = _minCount[i] == 0 ? float.NaN : (float)(_minSum[i] / _minCount[i]);
        }

        _minute.Write(RangeRecord(_minuteStart, _minLow, avg, _minHigh));
        _minute.Flush();
        _minuteStart = long.MinValue;
    }

    /// <summary>Deletes files past retention, then the oldest files while over the size cap.</summary>
    private void Cleanup(long timestampUnixMs)
    {
        // By a time that is certain: a clock set wrong for a moment would delete a year of readings.
        var stored = Files(HistoryTier.Raw).Concat(Files(HistoryTier.Minute)).Select(f => f.Start / 86_400_000L);
        if (_clock.CertainTime(stored) is { } certain)
        {
            DeleteExpired(Math.Min(certain, timestampUnixMs));
        }

        KeepToSize();
    }

    private void DeleteExpired(long nowUnixMs)
    {
        var rawCutoff = nowUnixMs - (_options.RawHours * 3_600_000L);
        var minuteCutoff = nowUnixMs - (_options.MinuteDays * 86_400_000L);
        foreach (var file in Files(HistoryTier.Raw).Where(f => f.End <= rawCutoff))
        {
            TryDelete(file.Path);
        }

        // Not before they are in the hour files: after more than a week without the collector they are all past retention
        // at the first cleanup, and the backfill takes one day a minute.
        foreach (var file in Files(HistoryTier.Minute).Where(f => f.End <= minuteCutoff && RolledUp(f)))
        {
            TryDelete(file.Path);
        }

        var hourCutoff = nowUnixMs - (_options.HourDays * 86_400_000L);
        foreach (var file in Files(HistoryTier.Hour).Where(f => f.End <= hourCutoff))
        {
            TryDelete(file.Path);
        }
    }

    private void KeepToSize()
    {
        var total = SizeBytes();
        if (total <= _options.MaxBytes)
        {
            return;
        }

        // Over the cap, never the files being written: hourly files beyond their reserve first (oldest first), so they
        // can't crowd out the other tiers; then raw (the big tier), then minute; hourly files within the reserve last,
        // so a busy minute tier can't push a year of hourly rows out.
        var open = new[] { _raw?.Path, _minute?.Path };
        bool Deletable((string Path, long Start, long End) f) => !open.Contains(f.Path, StringComparer.OrdinalIgnoreCase);
        var hourFiles = Files(HistoryTier.Hour).OrderBy(f => f.Start).ToList();
        var hourBytes = hourFiles.Sum(f => Length(f.Path));
        foreach (var file in hourFiles.Where(Deletable))
        {
            if (total <= _options.MaxBytes || hourBytes <= _options.HourReserveBytes)
            {
                break;
            }

            var size = Length(file.Path);
            if (TryDelete(file.Path))
            {
                total -= size;
                hourBytes -= size;
            }
        }

        var victims = Files(HistoryTier.Raw).OrderBy(f => f.Start)
            .Concat(Files(HistoryTier.Minute).OrderBy(f => RolledUp(f) ? 0 : 1).ThenBy(f => f.Start))
            .Concat(Files(HistoryTier.Hour).OrderBy(f => f.Start))
            .Where(Deletable);
        foreach (var file in victims)
        {
            if (total <= _options.MaxBytes)
            {
                break;
            }

            var size = Length(file.Path);
            if (TryDelete(file.Path))
            {
                total -= size;
            }
        }
    }

    /// <summary>
    /// True when every finished hour of this minute file is in the hour files, with all its sensors: hours saved before
    /// 0.3.0 may lack some until the repair has been there, which starts with the oldest day after the backfill.
    /// </summary>
    private bool RolledUp((string Path, long Start, long End) file) => _rolledUpKnown && file.End <= _rolledUpTo
        && (_repairDone || file.End <= _repairedTo) && !_unsavedDays.Contains(file.Start);

    private static long Length(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private IEnumerable<FileInfo> AllFiles()
    {
        try
        {
            return new DirectoryInfo(_options.Directory).EnumerateFiles("*.sdh").ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>History files of a tier with the time span their name covers.</summary>
    internal IEnumerable<(string Path, long Start, long End)> Files(HistoryTier tier)
    {
        var prefix = Prefix(tier) + "-";
        foreach (var file in AllFiles())
        {
            if (!file.Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var parts = file.Name[prefix.Length..].Split('-');
            if (tier == HistoryTier.Raw && parts.Length >= 3
                && DateTime.TryParseExact($"{parts[0]}{parts[1]}", "yyyyMMddHH", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var hour))
            {
                var start = new DateTimeOffset(hour, TimeSpan.Zero).ToUnixTimeMilliseconds();
                yield return (file.FullName, start, start + 3_600_000L);
            }
            else if (tier == HistoryTier.Minute && parts.Length >= 2
                     && DateTime.TryParseExact(parts[0], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var day))
            {
                var start = new DateTimeOffset(day, TimeSpan.Zero).ToUnixTimeMilliseconds();
                yield return (file.FullName, start, start + 86_400_000L);
            }
            else if (tier == HistoryTier.Hour && parts.Length >= 2
                     && DateTime.TryParseExact(parts[0], "yyyyMM", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var month))
            {
                var start = new DateTimeOffset(month, TimeSpan.Zero);
                yield return (file.FullName, start.ToUnixTimeMilliseconds(), start.AddMonths(1).ToUnixTimeMilliseconds());
            }
        }
    }

    private static string Prefix(HistoryTier tier) => tier switch
    {
        HistoryTier.Raw => "raw",
        HistoryTier.Minute => "min",
        _ => "hour",
    };

    private static void ReadFile(string path, HistoryTier tier, IReadOnlyList<string> ids, long from, long to, HistoryTable table)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var fileIds = ReadHeader(reader);
        var columns = new int[ids.Count];
        var index = new Dictionary<string, int>(fileIds.Length, StringComparer.Ordinal);
        for (var i = 0; i < fileIds.Length; i++)
        {
            index.TryAdd(fileIds[i], i);
        }

        var any = false;
        for (var c = 0; c < ids.Count; c++)
        {
            columns[c] = index.TryGetValue(ids[c], out var i) ? i : -1;
            any |= columns[c] >= 0;
        }

        if (!any)
        {
            return;
        }

        var perSensor = tier == HistoryTier.Raw ? 4 : 12;
        var recordSize = 8 + (fileIds.Length * perSensor);
        // About 64 KB, below the 85 KB large-object threshold (264 sensors: 61 raw / 20 minute records per read).
        var buffer = new byte[recordSize * Math.Max(1, (1 << 16) / recordSize)];
        var filled = 0;
        while (true)
        {
            var read = stream.Read(buffer, filled, buffer.Length - filled);
            filled += read;
            var whole = filled / recordSize;
            for (var r = 0; r < whole; r++)
            {
                var record = buffer.AsSpan(r * recordSize, recordSize);
                var time = BinaryPrimitives.ReadInt64LittleEndian(record);
                if (time < from || time > to)
                {
                    continue;
                }

                var values = new float[ids.Count];
                float[]? lows = tier != HistoryTier.Raw ? new float[ids.Count] : null;
                float[]? highs = tier != HistoryTier.Raw ? new float[ids.Count] : null;
                for (var c = 0; c < ids.Count; c++)
                {
                    if (columns[c] < 0)
                    {
                        values[c] = float.NaN;
                        if (lows is not null)
                        {
                            lows[c] = float.NaN;
                            highs![c] = float.NaN;
                        }

                        continue;
                    }

                    var offset = 8 + (columns[c] * perSensor);
                    if (tier == HistoryTier.Raw)
                    {
                        values[c] = BinaryPrimitives.ReadSingleLittleEndian(record[offset..]);
                    }
                    else
                    {
                        lows![c] = BinaryPrimitives.ReadSingleLittleEndian(record[offset..]);
                        values[c] = BinaryPrimitives.ReadSingleLittleEndian(record[(offset + 4)..]);
                        highs![c] = BinaryPrimitives.ReadSingleLittleEndian(record[(offset + 8)..]);
                    }
                }

                table.Add(time, values, lows, highs);
            }

            // Keep a partial record (still being written) for the next read; stop at end of file.
            var leftover = filled - (whole * recordSize);
            Buffer.BlockCopy(buffer, whole * recordSize, buffer, 0, leftover);
            filled = leftover;
            if (read == 0)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Time of the earliest record at or after <paramref name="from"/> (long.MaxValue: none). Looks at every record's time (at
    /// most an hour of samples, a day of minutes or a month of hours): after the clock was set back they aren't in order.
    /// </summary>
    private static long FirstTimeInFile(string path, HistoryTier tier, long from)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var count = ReadHeader(reader).Length;
        var headerEnd = stream.Position;
        var recordSize = 8 + (count * (tier == HistoryTier.Raw ? 4L : 12L));
        var records = (stream.Length - headerEnd) / recordSize;
        var first = long.MaxValue;
        var buffer = new byte[(int)Math.Clamp(records * recordSize, 8, 1 << 16)];
        long start = 0, filled = 0; // the part of the file in the buffer
        for (var r = 0L; r < records; r++)
        {
            var at = headerEnd + (r * recordSize);
            if (at + 8 > start + filled)
            {
                (start, filled) = (at, RandomAccess.Read(stream.SafeFileHandle, buffer, at));
                if (filled < 8)
                {
                    break;
                }
            }

            var time = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan((int)(at - start)));
            if (time >= from && time < first)
            {
                first = time;
            }
        }

        return first;
    }

    private static string[] ReadHeader(BinaryReader reader)
    {
        var magic = Encoding.ASCII.GetString(reader.ReadBytes(4));
        if (magic.Length < 4)
        {
            throw new EndOfStreamException(); // cut off, like a header that ends further on
        }

        if (magic != Magic)
        {
            throw new InvalidDataException("Not a SpaceDeck history file.");
        }

        _ = reader.ReadInt32(); // tier
        var count = reader.ReadInt32();
        if (count is < 0 or > 100_000)
        {
            throw new InvalidDataException("Bad sensor count.");
        }

        var ids = new string[count];
        for (var i = 0; i < count; i++)
        {
            try
            {
                ids[i] = reader.ReadString();
            }
            catch (FormatException ex)
            {
                // A damaged 7-bit string length: the same "damaged file" both callers already handle (skip the file).
                throw new InvalidDataException("Damaged sensor list.", ex);
            }
        }

        return ids;
    }

    /// <summary>Stable FNV-1a hash of the id list (string.GetHashCode differs between runs).</summary>
    internal static string Hash(IReadOnlyList<string> ids)
    {
        var hash = 2166136261u;
        foreach (var id in ids)
        {
            foreach (var b in Encoding.UTF8.GetBytes(id))
            {
                hash = (hash ^ b) * 16777619u;
            }

            hash = (hash ^ 0x1F) * 16777619u;
        }

        return hash.ToString("x8", CultureInfo.InvariantCulture);
    }

    /// <summary>One open history file being appended to.</summary>
    private sealed class Segment : IDisposable
    {
        private readonly FileStream _stream;

        private Segment(string path, long period, FileStream stream)
        {
            Path = path;
            Period = period;
            _stream = stream;
        }

        public string Path { get; }

        /// <summary>Hour (raw), day (minute) or month (hour) number since the Unix epoch.</summary>
        public long Period { get; }

        /// <summary>Opens (or creates) the file for this period and id list, positioned after its last whole record.</summary>
        public static Segment Open(string directory, HistoryTier tier, long period, string[] ids, string hash)
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds(PeriodStart(tier, period)).UtcDateTime;
            var stamp = start.ToString(tier switch { HistoryTier.Raw => "yyyyMMdd-HH", HistoryTier.Minute => "yyyyMMdd", _ => "yyyyMM" }, CultureInfo.InvariantCulture);
            var prefix = Prefix(tier);
            var path = System.IO.Path.Combine(directory, $"{prefix}-{stamp}-{hash}.sdh");

            for (var attempt = 0; ; attempt++)
            {
                var candidate = attempt == 0 ? path : System.IO.Path.Combine(directory, $"{prefix}-{stamp}-{hash}-{attempt}.sdh");
                var stream = new FileStream(candidate, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
                var endsInHeader = false;
                try
                {
                    if (stream.Length == 0)
                    {
                        WriteHeader(stream, tier, ids);
                        return new Segment(candidate, period, stream);
                    }

                    using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
                    {
                        if (ReadHeader(reader).SequenceEqual(ids))
                        {
                            // Drop a partial record left by a crash, then append.
                            var headerEnd = stream.Position;
                            var recordSize = 8 + (ids.Length * (tier == HistoryTier.Raw ? 4 : 12));
                            var whole = (stream.Length - headerEnd) / recordSize;
                            stream.SetLength(headerEnd + (whole * recordSize));
                            stream.Seek(0, SeekOrigin.End);
                            return new Segment(candidate, period, stream);
                        }
                    }
                }
                catch (EndOfStreamException)
                {
                    endsInHeader = true; // see below
                }
                catch (InvalidDataException)
                {
                    // Damaged, or another file's layout: try the next name.
                }
                catch
                {
                    stream.Dispose(); // never leak the handle (it would lock the file until GC)
                    throw;
                }

                // The file ends inside its header. No longer than this id list's header means it is this file's own header
                // cut off (crash or full disk while it was written): no records can follow, so it is started again
                // instead of leaving one more unusable file per attempt. Anything longer may be another layout or
                // damage: left alone, next name.
                if (endsInHeader)
                {
                    try
                    {
                        if (stream.Length <= HeaderLength(tier, ids))
                        {
                            stream.SetLength(0);
                            stream.Position = 0;
                            WriteHeader(stream, tier, ids);
                            return new Segment(candidate, period, stream);
                        }
                    }
                    catch
                    {
                        stream.Dispose();
                        throw;
                    }
                }

                stream.Dispose();
                if (attempt > 20)
                {
                    throw new IOException($"Couldn't open a history file for {stamp}.");
                }
            }
        }

        public void Write(byte[] record) => _stream.Write(record);

        public void Flush() => _stream.Flush();

        public void Dispose() => _stream.Dispose();

        /// <summary>Length in bytes of the header <see cref="WriteHeader"/> writes for <paramref name="ids"/>.</summary>
        private static long HeaderLength(HistoryTier tier, string[] ids)
        {
            using var probe = new MemoryStream();
            WriteHeader(probe, tier, ids);
            return probe.Length;
        }

        private static void WriteHeader(Stream stream, HistoryTier tier, string[] ids)
        {
            using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            writer.Write(Encoding.ASCII.GetBytes(Magic));
            writer.Write((int)tier);
            writer.Write(ids.Length);
            foreach (var id in ids)
            {
                writer.Write(id);
            }

            writer.Flush();
        }
    }
}
