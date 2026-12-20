using System.Diagnostics.Eventing.Reader;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Stability;

/// <summary>
/// The stability logbook and crash reports: reads WHEA-Logger events from the System log (the last 30 days at start,
/// then live), and after a start that followed an unexpected shutdown (Kernel-Power 41, EventLog 6008, BugCheck 1001)
/// writes a crash report with the crash recorder's readings from the minutes before. Publishes both to the
/// <see cref="SensorHub"/> as a <see cref="StabilityMessage"/>.
/// </summary>
/// <remarks>
/// Runs on the thread pool, never on the poll thread: reading the event log can take seconds. A log that can't be read
/// is logged once per kind of problem and reported to the app (<see cref="StabilityMessage.Problem"/>); the collector
/// carries on without it. Reports go to <c>%ProgramData%\SpaceDeck\crash-reports\crash-&lt;id&gt;.json</c>. Windows logs the
/// dump (1001) only once it has saved it, which can take minutes after the start, so for <see cref="DumpWait"/> a
/// report of this start is looked at again every minute until the dump is known.
/// </remarks>
internal sealed partial class StabilityMonitor : BackgroundService
{
    /// <summary>Most WHEA events read at start (newest first); a storm of corrected errors can log thousands.</summary>
    internal const int MaxWheaRead = 2000;

    /// <summary>Most Kernel-Power 41 / 1001 / 6008 / 6006 events read per kind.</summary>
    private const int MaxCrashEventsRead = 500;

    /// <summary>Most crash reports sent to clients (newest first); every report stays on disk.</summary>
    internal const int MaxReportsSent = 20;

    /// <summary>Live WHEA events written to the collector log per run (all of them are counted).</summary>
    private const int MaxLiveLogged = 20;

    /// <summary>How often changes are published at most (a WHEA storm must not flood the clients).</summary>
    private static readonly TimeSpan PublishInterval = TimeSpan.FromSeconds(5);

    /// <summary>How long after the collector starts a report of this start waits for Windows to log its dump.</summary>
    internal static readonly TimeSpan DumpWait = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan RescanInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// When the log is read again after the collector's start, whatever the first read found: right after a boot the
    /// Event Log service may not answer yet, or the crash may not be in the log yet.
    /// </summary>
    internal static readonly IReadOnlyList<TimeSpan> ScansAfterStart =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    /// <summary>A Kernel-Power 41 logged this close after the boot belongs to this start.</summary>
    private static readonly TimeSpan BootSlack = TimeSpan.FromMinutes(10);

    private readonly SensorHub _hub;
    private readonly IStabilityEventLog _log;
    private readonly string? _reportDirectory;

    /// <summary>The recorder's files per earlier run, newest run first.</summary>
    private readonly IReadOnlyList<IReadOnlyList<string>> _earlierRunFiles;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly long _bootUnixMs;
    private readonly long _startedUnixMs;

    /// <summary>Guards everything below: the watcher's thread and the monitor's loop both change it.</summary>
    private readonly Lock _lock = new();
    private readonly WheaLogbook _whea;
    private readonly Dictionary<string, CrashReport> _reports = new(StringComparer.Ordinal);
    private readonly HashSet<string> _loggedProblems = new(StringComparer.Ordinal);
    private List<IReadOnlyList<CrashRingData>>? _earlierRuns;
    private long? _lastUnexpectedUnixMs;
    private long _logbookFromUnixMs;
    private long? _wheaTruncatedFromUnixMs;

    /// <summary>What can't be read from the System log, per kind of read; a later read that works takes its entry out.</summary>
    private readonly Dictionary<string, string> _problems = new(StringComparer.Ordinal);
    private bool _watching;
    private bool _scanning = true;
    private bool _dirty = true;
    private bool _awaitingDump;
    private string? _ringErrorLogged;
    private int _liveLogged;

    /// <param name="reportDirectory">Where reports are saved; null keeps them in memory only (the data folder isn't safe to
    /// write to).</param>
    /// <param name="lastRunFiles">The crash recorder's files from before this start (<see cref="CrashRingRecorder.LastRunFiles"/>).</param>
    /// <param name="bootUnixMs">When Windows started (tests); from the tick count otherwise.</param>
    /// <param name="olderRunFiles">The files of the runs before that (<see cref="CrashRingRecorder.OlderRunFiles"/>).</param>
    public StabilityMonitor(SensorHub hub, IStabilityEventLog log, string? reportDirectory, IReadOnlyList<string> lastRunFiles,
        ILogger<StabilityMonitor> logger, TimeProvider? time = null, long? bootUnixMs = null,
        IReadOnlyList<IReadOnlyList<string>>? olderRunFiles = null)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(lastRunFiles);
        ArgumentNullException.ThrowIfNull(logger);
        _hub = hub;
        _log = log;
        _reportDirectory = reportDirectory;
        _earlierRunFiles = [lastRunFiles, .. olderRunFiles ?? []];
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _startedUnixMs = Now();
        _bootUnixMs = bootUnixMs ?? _startedUnixMs - Environment.TickCount64;
        _whea = new WheaLogbook(_bootUnixMs);
        _logbookFromUnixMs = WheaLogbook.Cutoff(_startedUnixMs);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Run(Initialize, stoppingToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(PublishInterval, _time);
            var nextRescan = Now() + (long)RescanInterval.TotalMilliseconds;
            var scansDone = 0;
            do
            {
                try
                {
                    if (scansDone < ScansAfterStart.Count && Now() - _startedUnixMs >= (long)ScansAfterStart[scansDone].TotalMilliseconds)
                    {
                        scansDone++;
                        Rescan();
                    }
                    else if (_awaitingDump && Now() >= nextRescan)
                    {
                        nextRescan = Now() + (long)RescanInterval.TotalMilliseconds;
                        ScanCrashes();
                    }

                    CheckRecorder();
                    PublishIfChanged();
                }
                catch (Exception ex)
                {
                    LogOnce("loop", ex);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception ex)
        {
            // Never take the collector down: sensors and the pipe go on without the logbook.
            LogMonitorFailed(_logger, ex);
        }
    }

    public override void Dispose()
    {
        _log.Dispose();
        base.Dispose();
    }

    /// <summary>Loads saved reports, starts the live WHEA watch, reads the past events and publishes. Tests call it directly.</summary>
    internal void Initialize()
    {
        LoadReports();
        PublishIfChanged(); // the saved reports, and "reading the log" for the app, while the log is read

        // Watch first, then read the past: an event logged in between shows up in both and is counted once.
        StartWatching();
        ScanWhea();
        ScanCrashes();
        lock (_lock)
        {
            _scanning = false;
            _dirty = true;
        }

        PublishIfChanged();
    }

    /// <summary>Looks for crashes again, and repeats whatever else couldn't be read before.</summary>
    internal void Rescan()
    {
        bool wheaFailed;
        lock (_lock)
        {
            wheaFailed = _problems.ContainsKey("whea");
        }

        if (!_watching)
        {
            StartWatching();
        }

        if (wheaFailed)
        {
            ScanWhea();
        }

        ScanCrashes();
    }

    private void StartWatching()
    {
        try
        {
            _log.Watch(StabilityEvents.LiveQuery(StabilityEvents.WheaProvider), OnLiveEvent, ex => LogOnce("watch", ex));
            _watching = true;
            Works("watch");
        }
        catch (Exception ex) when (IsLogProblem(ex))
        {
            LogOnce("watch", ex);
        }
    }

    /// <summary>The WHEA events of the last 30 days.</summary>
    private void ScanWhea()
    {
        try
        {
            var oldest = _log.OldestEventUnixMs();
            var raw = _log.Query(StabilityEvents.Query(StabilityEvents.WheaProvider, null, WheaLogbook.DaysKept), MaxWheaRead, withDescription: true);
            var now = Now();
            lock (_lock)
            {
                long? oldestRead = null;
                foreach (var e in raw)
                {
                    if (StabilityEvents.Whea(SystemEvent.Parse(e.Xml), e.Description) is { } whea)
                    {
                        _whea.Add(whea, now);
                        oldestRead = oldestRead is { } r ? Math.Min(r, whea.TimeUnixMs) : whea.TimeUnixMs;
                    }
                }

                // Read newest first: at the cap, older events weren't read, so the logbook starts at the oldest one read.
                _wheaTruncatedFromUnixMs = raw.Count >= MaxWheaRead ? oldestRead : null;
                if (oldest is { } o && o > _logbookFromUnixMs)
                {
                    _logbookFromUnixMs = o;
                }

                if (_wheaTruncatedFromUnixMs is { } t && t > _logbookFromUnixMs)
                {
                    _logbookFromUnixMs = t;
                }

                _dirty = true;
            }

            Works("whea");
        }
        catch (Exception ex) when (IsLogProblem(ex))
        {
            LogOnce("whea", ex);
        }
    }

    private void OnLiveEvent(RawEvent raw)
    {
        Works("watch");
        if (StabilityEvents.Whea(SystemEvent.Parse(raw.Xml), raw.Description) is not { } whea)
        {
            return;
        }

        lock (_lock)
        {
            if (_whea.Add(whea, Now()))
            {
                _dirty = true;
            }
        }

        // A storm of corrected errors (a flaky PCIe link) can log thousands: the first few per run are enough in the log.
        if (Interlocked.Increment(ref _liveLogged) <= MaxLiveLogged)
        {
            LogWhea(_logger, whea.IsFatal ? "Fatal" : "Corrected", whea.Component, whea.ErrorSource, whea.ErrorType ?? "-");
        }
    }

    /// <summary>Makes or completes a report for every unexpected shutdown of the last 30 days that hasn't a full one.</summary>
    internal void ScanCrashes()
    {
        try
        {
            var kernelPower = Read(StabilityEvents.KernelPowerProvider, StabilityEvents.KernelPowerUnexpected)
                .Select(StabilityEvents.KernelPower).OfType<KernelPowerEvent>().OrderBy(k => k.Time).ToList();
            if (kernelPower.Count == 0)
            {
                lock (_lock)
                {
                    _awaitingDump = false;
                }

                Works("crash");
                return;
            }

            var bugChecks = Read(StabilityEvents.BugCheckProvider, StabilityEvents.BugCheckSaved).Select(StabilityEvents.BugCheck).OfType<BugCheckEvent>().ToList();
            var dirty = Read(StabilityEvents.EventLogProvider, StabilityEvents.DirtyShutdown).Select(StabilityEvents.Dirty).OfType<DirtyShutdownEvent>().ToList();
            var cleanStops = Read(StabilityEvents.EventLogProvider, StabilityEvents.CleanStop).Select(e => e.TimeUnixMs).ToList();

            var records = CrashReports.Match(kernelPower, bugChecks, dirty);

            var now = Now();
            var awaiting = false;
            var dumpsUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < kernelPower.Count; i++)
            {
                var kp = kernelPower[i];
                var id = CrashReports.Id(kp);
                CrashReport? existing;
                lock (_lock)
                {
                    _reports.TryGetValue(id, out existing);
                }

                var (bugCheck, dirtyShutdown) = records[i];

                // Complete, unless Windows logged a stop code after all for what looked like a power cut.
                if (existing is { DumpWritten: not null } && (existing.BugCheckCode != 0 || bugCheck is not { Code: not 0 }))
                {
                    if (existing.DumpPath is { } used)
                    {
                        dumpsUsed.Add(used);
                    }

                    continue;
                }

                var logged = kp.Time.ToUnixTimeMilliseconds();
                var thisStart = logged >= _bootUnixMs - (long)BootSlack.TotalMilliseconds;
                var mayStillCome = thisStart && now - _startedUnixMs < (long)DumpWait.TotalMilliseconds;
                long? next = i + 1 < kernelPower.Count ? kernelPower[i + 1].Time.ToUnixTimeMilliseconds() : null;
                long? previous = i > 0 ? kernelPower[i - 1].Time.ToUnixTimeMilliseconds() : null;

                // A report written earlier keeps its readings: the recorder's files of that time may be gone by now.
                var sensors = existing is not null
                    ? new CrashSensorSummary(existing.Sensors, existing.LastReadingUnixMs, existing.SensorWindowSeconds, existing.SensorNote)
                    : SensorsFor(logged, previous, thisStart, cleanStops);
                var dump = FindDump(kp, bugCheck, sensors.LastReadingUnixMs, previous, next, dumpsUsed, mayStillCome);
                if (dump.Path is { } path)
                {
                    dumpsUsed.Add(path);
                }

                int wheaNearby;
                lock (_lock)
                {
                    var reference = sensors.LastReadingUnixMs ?? logged;
                    wheaNearby = _whea.CountBetween(reference - 3_600_000L, logged + (long)BootSlack.TotalMilliseconds);
                }

                var report = CrashReports.Build(kp, bugCheck, dirtyShutdown, sensors, dump, wheaNearby, now);
                Save(report);
                lock (_lock)
                {
                    _reports[report.Id] = report;
                    _dirty = true;
                }

                if (existing is null)
                {
                    LogCrashReport(_logger, report.Id, report.Cause, report.Sensors.Length);
                }

                awaiting |= dump.Written is null;
            }

            lock (_lock)
            {
                _lastUnexpectedUnixMs = kernelPower[^1].Time.ToUnixTimeMilliseconds();
                _awaitingDump = awaiting;
                _dirty = true;
            }

            Works("crash");
        }
        catch (Exception ex) when (IsLogProblem(ex))
        {
            LogOnce("crash", ex);
        }
    }

    /// <summary>The recorder's readings for a crash, from the run that ended with it, or why there are none.</summary>
    private CrashSensorSummary SensorsFor(long loggedUnixMs, long? previousLoggedUnixMs, bool thisStart, IReadOnlyList<long> cleanStops)
    {
        var any = false;
        foreach (var run in EarlierRuns())
        {
            if (run.All(d => d.Rows.Count == 0))
            {
                continue;
            }

            any = true;
            var summary = CrashReports.Summarize(run, CrashReports.SensorWindow);
            if (summary.LastReadingUnixMs is { } last && CrashReports.RingBelongsToCrash(last, loggedUnixMs, cleanStops, previousLoggedUnixMs))
            {
                return summary;
            }
        }

        return CrashSensorSummary.None(
            !thisStart ? "No readings: SpaceDeck's crash recorder only keeps the minutes before its latest starts."
            : !any ? "No readings: SpaceDeck's collector wasn't recording before this crash."
            : "No readings: SpaceDeck's last readings are from before an earlier clean shutdown or restart.");
    }

    /// <summary>The recorder's files from before this start, newest run first, read once.</summary>
    private List<IReadOnlyList<CrashRingData>> EarlierRuns()
    {
        if (_earlierRuns is not null)
        {
            return _earlierRuns;
        }

        var runs = new List<IReadOnlyList<CrashRingData>>();
        foreach (var files in _earlierRunFiles)
        {
            var parts = new List<CrashRingData>();
            foreach (var path in files)
            {
                try
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    parts.Add(CrashRing.Read(stream));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    LogOnce("ring-read", ex);
                }
            }

            runs.Add(parts);
        }

        _earlierRuns = runs;
        return runs;
    }

    /// <summary>
    /// The dump of a crash: the file 1001 names, else a minidump or MEMORY.DMP written between the last reading (or an hour
    /// before the log) and half an hour after the start, not reaching into the crash before or after it. Only a blue
    /// screen writes one, so without a stop code none is looked for: it would be another crash's.
    /// </summary>
    private static DumpInfo FindDump(KernelPowerEvent kp, BugCheckEvent? bugCheck, long? lastReadingUnixMs, long? previousLoggedUnixMs,
        long? nextLoggedUnixMs, IReadOnlySet<string> usedByEarlier, bool mayStillCome)
    {
        if (bugCheck?.DumpPath is { } named && SafeExists(named))
        {
            return new DumpInfo(true, named);
        }

        if (kp.BugCheckCode == 0 && bugCheck is null)
        {
            return new DumpInfo(false, null); // no blue screen: nothing to dump
        }

        var logged = kp.Time.ToUnixTimeMilliseconds();
        var from = Math.Max((lastReadingUnixMs ?? logged - 3_600_000L) - 60_000L, previousLoggedUnixMs ?? 0);
        var to = Math.Min(logged + 1_800_000L, nextLoggedUnixMs ?? long.MaxValue);
        if (FindDumpFile(DateTimeOffset.FromUnixTimeMilliseconds(from).UtcDateTime, DateTimeOffset.FromUnixTimeMilliseconds(to).UtcDateTime, usedByEarlier) is { } found)
        {
            return new DumpInfo(true, found);
        }

        if (bugCheck?.DumpPath is { } gone)
        {
            return new DumpInfo(true, gone); // Windows saved it; it has been deleted or moved since
        }

        return mayStillCome ? new DumpInfo(null, null) : new DumpInfo(false, null);
    }

    private static string? FindDumpFile(DateTime fromUtc, DateTime toUtc, IReadOnlySet<string> usedByEarlier)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrEmpty(windows))
        {
            return null;
        }

        try
        {
            var candidates = new List<FileInfo>();
            var minidumps = new DirectoryInfo(Path.Combine(windows, "Minidump"));
            if (minidumps.Exists)
            {
                candidates.AddRange(minidumps.EnumerateFiles("*.dmp"));
            }

            var full = new FileInfo(Path.Combine(windows, "MEMORY.DMP"));
            if (full.Exists)
            {
                candidates.Add(full);
            }

            return candidates
                .Where(f => f.LastWriteTimeUtc >= fromUtc && f.LastWriteTimeUtc <= toUtc && !usedByEarlier.Contains(f.FullName))
                .OrderBy(f => f.LastWriteTimeUtc)
                .FirstOrDefault()?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool SafeExists(string path)
    {
        try
        {
            return File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private List<SystemEvent> Read(string provider, int eventId) =>
        [.. _log.Query(StabilityEvents.Query(provider, eventId, WheaLogbook.DaysKept), MaxCrashEventsRead, withDescription: false)
            .Select(e => SystemEvent.Parse(e.Xml))
            .OfType<SystemEvent>()];

    private void LoadReports()
    {
        if (_reportDirectory is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_reportDirectory);
            foreach (var file in new DirectoryInfo(_reportDirectory).EnumerateFiles("crash-*.json"))
            {
                if (file.Length > CrashReportJson.MaxFileBytes)
                {
                    continue;
                }

                if (CrashReportJson.Deserialize(File.ReadAllText(file.FullName)) is { } report)
                {
                    lock (_lock)
                    {
                        _reports[report.Id] = report;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogOnce("reports-read", ex);
        }
    }

    /// <summary>Writes a report (to a temporary file first, so a crash meanwhile never leaves half a report).</summary>
    private void Save(CrashReport report)
    {
        if (_reportDirectory is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_reportDirectory);
            var path = Path.Combine(_reportDirectory, CrashReportJson.FileName(report.Id));
            var temp = path + ".tmp";
            File.WriteAllText(temp, CrashReportJson.Serialize(report));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogOnce("reports-write", ex);
        }
    }

    /// <summary>Logs a crash recorder write problem once per distinct message.</summary>
    private void CheckRecorder()
    {
        var error = _hub.CrashRing?.LastError;
        if (error is not null && error != _ringErrorLogged)
        {
            LogRecorderFailed(_logger, error);
        }

        _ringErrorLogged = error;
    }

    /// <summary>Sends the logbook to the hub when something changed since the last time.</summary>
    internal void PublishIfChanged()
    {
        StabilityMessage message;
        lock (_lock)
        {
            if (!_dirty)
            {
                return;
            }

            _dirty = false;
            var now = Now();
            _whea.Prune(now);
            _logbookFromUnixMs = Math.Max(_logbookFromUnixMs, WheaLogbook.Cutoff(now));
            message = new StabilityMessage(
                _bootUnixMs,
                _logbookFromUnixMs,
                _whea.ThisBoot,
                _whea.Total,
                _whea.LastUnixMs,
                _lastUnexpectedUnixMs,
                _whea.PerDay(),
                _whea.Recent(),
                [.. _reports.Values.OrderByDescending(r => r.LoggedUnixMs).Take(MaxReportsSent)],
                _problems.Values.FirstOrDefault(),
                _scanning);
        }

        _hub.PublishStability(message);
    }

    private long Now() => _time.GetUtcNow().ToUnixTimeMilliseconds();

    private static bool IsLogProblem(Exception ex) =>
        ex is EventLogException or UnauthorizedAccessException or InvalidOperationException or IOException;

    /// <summary>Logs a problem once per kind (the log may stay unreadable all day); the app is told too.</summary>
    private void LogOnce(string kind, Exception ex)
    {
        bool first;
        lock (_lock)
        {
            first = _loggedProblems.Add(kind);
            if (kind is "watch" or "whea" or "crash")
            {
                _problems[kind] = $"Windows' System log couldn't be read: {ex.Message}";
                _dirty = true;
            }
        }

        if (first)
        {
            LogProblem(_logger, ex, kind);
        }
    }

    /// <summary>This kind of read worked: the app no longer shows that it failed before.</summary>
    private void Works(string kind)
    {
        lock (_lock)
        {
            _dirty |= _problems.Remove(kind);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stability logbook: {Kind} failed (logged once).")]
    private static partial void LogProblem(ILogger logger, Exception ex, string kind);

    [LoggerMessage(Level = LogLevel.Error, Message = "Stability monitor stopped.")]
    private static partial void LogMonitorFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Crash report {Id}: {Cause} ({Sensors} sensors from before the crash).")]
    private static partial void LogCrashReport(ILogger logger, string id, string cause, int sensors);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WHEA {Severity} hardware error: {Component}, {Source}, {Type}.")]
    private static partial void LogWhea(ILogger logger, string severity, string component, string source, string type);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Crash recorder can't write: {Error}")]
    private static partial void LogRecorderFailed(ILogger logger, string error);
}
