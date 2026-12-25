using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Collector.Stability;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Tests;

/// <summary>The stability monitor over a fake System log: reports, the logbook and what it publishes.</summary>
public sealed class StabilityMonitorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-stability-" + Guid.NewGuid().ToString("N"));

    // The crash was logged an hour ago (Kernel-Power 41 at the start after it); the collector started two minutes later.
    private readonly long _logged;
    private readonly long _now;

    public StabilityMonitorTests()
    {
        var hour = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 3_600_000L * 3_600_000L;
        _logged = hour - 3_600_000L;
        _now = _logged + 120_000;
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string Reports => Path.Combine(_dir, "crash-reports");

    private string Ring => Path.Combine(_dir, "ring");

    private static string Time(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).UtcDateTime.ToString("o", CultureInfo.InvariantCulture);

    private static string Event(string provider, int id, int level, long time, long record, string data) => $"""
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="{provider}" />
            <EventID>{id}</EventID>
            <Level>{level}</Level>
            <TimeCreated SystemTime="{Time(time)}" />
            <EventRecordID>{record}</EventRecordID>
          </System>
          <EventData>{data}</EventData>
        </Event>
        """;

    private FakeLog CrashLog(long? oldest = null)
    {
        var log = new FakeLog { Oldest = oldest ?? _now - (40L * 86_400_000) };
        log.Add(StabilityEvents.KernelPowerProvider, 41, Event(StabilityEvents.KernelPowerProvider, 41, 1, _logged, 500,
            "<Data Name=\"BugcheckCode\">292</Data><Data Name=\"BugcheckParameter1\">0x0</Data><Data Name=\"BugcheckParameter2\">0xffff</Data>"
            + "<Data Name=\"BugcheckParameter3\">0xbe000000</Data><Data Name=\"BugcheckParameter4\">0x800400</Data><Data Name=\"PowerButtonTimestamp\">0</Data>"));
        log.Add(StabilityEvents.BugCheckProvider, 1001, Event(StabilityEvents.BugCheckProvider, 1001, 2, _logged + 60_000, 520,
            "<Data Name=\"param1\">0x00000124 (0x0000000000000000, 0x000000000000ffff, 0x00000000be000000, 0x0000000000800400)</Data>"
            + "<Data Name=\"param2\">C:\\nowhere\\MEMORY.DMP</Data>"));
        log.Add(StabilityEvents.WheaProvider, null, Event(StabilityEvents.WheaProvider, 18, 2, _logged + 5_000, 510,
            "<Data Name=\"ErrorSource\">0</Data><Data Name=\"ApicId\">2</Data>"));
        log.Add(StabilityEvents.WheaProvider, null, Event(StabilityEvents.WheaProvider, 19, 3, _logged - (3L * 86_400_000), 100,
            "<Data Name=\"ErrorSource\">1</Data>"));
        return log;
    }

    /// <summary>The collector ran before the crash: two minutes of readings, the last 10 s before the log entry.</summary>
    private IReadOnlyList<string> RecordBeforeCrash()
    {
        using (var before = new CrashRingRecorder(Ring, startTimer: false))
        {
            before.SetSensors(CrashRingRecorderTests.Catalog(1, ("cpu temp", SensorKind.Temperature), ("net", SensorKind.Throughput)));
            for (var t = _logged - 130_000; t <= _logged - 10_000; t += 1000)
            {
                before.Append(t, [t == _logged - 60_000 ? 95f : 70f, 5f]);
            }
        }

        using var after = new CrashRingRecorder(Ring, startTimer: false);
        return after.LastRunFiles;
    }

    private StabilityMonitor Monitor(SensorHub hub, IStabilityEventLog log, IReadOnlyList<string> lastRun) =>
        new(hub, log, Reports, lastRun, NullLogger<StabilityMonitor>.Instance, new FixedTime(_now), bootUnixMs: _logged - 20_000);

    [Fact]
    public void AfterACrash_WritesAReportWithTheReadingsFromBefore()
    {
        var hub = new SensorHub(10, 1000);
        using var monitor = Monitor(hub, CrashLog(), RecordBeforeCrash());

        monitor.Initialize();

        var stability = hub.Stability;
        Assert.NotNull(stability);
        Assert.False(stability.Scanning);
        Assert.Null(stability.Problem);
        Assert.Equal(_logged, stability.LastUnexpectedShutdownUnixMs);
        Assert.Equal(2, stability.WheaInLogbook);
        Assert.Equal(1, stability.WheaThisBoot);
        Assert.Equal(_logged + 5_000, stability.LastWheaUnixMs);

        var report = Assert.Single(stability.CrashReports);
        Assert.Equal(0x124u, report.BugCheckCode);
        Assert.Equal("WHEA_UNCORRECTABLE_ERROR", report.BugCheckName);
        Assert.Equal(_logged - 10_000, report.LastReadingUnixMs);
        Assert.True(report.DumpWritten); // 1001 says it was saved, even though the file is gone now
        Assert.Equal(@"C:\nowhere\MEMORY.DMP", report.DumpPath);
        Assert.Equal(1, report.WheaNearby); // the fatal one logged at the start; the one 3 days before doesn't count
        var cpu = Assert.Single(report.Sensors); // throughput isn't recorded
        Assert.Equal(95f, cpu.Max);
        Assert.Equal(70f, cpu.Last);
        Assert.True(File.Exists(Path.Combine(Reports, $"crash-{report.Id}.json")));
    }

    [Fact]
    public void ARestartAfterwards_KeepsTheReportAndItsReadings()
    {
        var lastRun = RecordBeforeCrash();
        using (var first = Monitor(new SensorHub(10, 1000), CrashLog(), lastRun))
        {
            first.Initialize();
        }

        // The collector restarts later in the same Windows session: its recorder files are from this start now.
        var hub = new SensorHub(10, 1000);
        using var second = Monitor(hub, CrashLog(), []);
        second.Initialize();

        var report = Assert.Single(hub.Stability!.CrashReports);
        Assert.Single(report.Sensors);
        Assert.Equal(_logged - 10_000, report.LastReadingUnixMs);
    }

    [Fact]
    public void ACleanShutdownInBetween_MeansTheReadingsArentShown()
    {
        var log = CrashLog();
        log.Add(StabilityEvents.EventLogProvider, 6006, Event(StabilityEvents.EventLogProvider, 6006, 4, _logged - 5_000, 499, ""));
        var hub = new SensorHub(10, 1000);
        using var monitor = Monitor(hub, log, RecordBeforeCrash());

        monitor.Initialize();

        var report = Assert.Single(hub.Stability!.CrashReports);
        Assert.Empty(report.Sensors);
        Assert.NotNull(report.SensorNote);
    }

    [Fact]
    public void AnUnreadableLog_IsReported_NotThrown()
    {
        var hub = new SensorHub(10, 1000);
        using var monitor = Monitor(hub, new FakeLog { Failure = new UnauthorizedAccessException("Access is denied.") }, []);

        monitor.Initialize();

        var stability = hub.Stability;
        Assert.NotNull(stability);
        Assert.False(stability.Scanning);
        Assert.Contains("Access is denied.", stability.Problem, StringComparison.Ordinal);
        Assert.Empty(stability.CrashReports);
    }

    [Fact]
    public void ALogThatWorksLater_IsReadThen_AndTheProblemGoes()
    {
        var hub = new SensorHub(10, 1000);
        var log = CrashLog();
        log.Failure = new InvalidOperationException("The RPC server is unavailable.");
        using var monitor = Monitor(hub, log, RecordBeforeCrash());
        monitor.Initialize();
        Assert.NotNull(hub.Stability!.Problem);

        log.Failure = null;
        monitor.Rescan();
        monitor.PublishIfChanged();

        Assert.Null(hub.Stability.Problem);
        Assert.Equal(2, hub.Stability.WheaInLogbook);
        Assert.Equal(95f, Assert.Single(Assert.Single(hub.Stability.CrashReports).Sensors).Max);
        log.Raise(Event(StabilityEvents.WheaProvider, 19, 3, _now - 1_000, 600, "<Data Name=\"ErrorSource\">1</Data>")); // and it watches now
        monitor.PublishIfChanged();
        Assert.Equal(3, hub.Stability.WheaInLogbook);
    }

    [Fact]
    public void ACollectorRestartBeforeTheReport_DoesntLoseTheReadings()
    {
        RecordBeforeCrash();
        using (var afterCrash = new CrashRingRecorder(Ring, startTimer: false))
        {
            afterCrash.SetSensors(CrashRingRecorderTests.Catalog(1, ("cpu temp", SensorKind.Temperature)));
            afterCrash.Append(_logged + 30_000, [40f]);
        }

        using var now = new CrashRingRecorder(Ring, startTimer: false);
        var hub = new SensorHub(10, 1000);
        using var monitor = new StabilityMonitor(hub, CrashLog(), Reports, now.LastRunFiles, NullLogger<StabilityMonitor>.Instance,
            new FixedTime(_now), bootUnixMs: _logged - 20_000, now.OlderRunFiles);

        monitor.Initialize();

        Assert.Equal(95f, Assert.Single(Assert.Single(hub.Stability!.CrashReports).Sensors).Max);
    }

    [Fact]
    public void APowerCutMinutesAfterABlueScreen_GetsItsOwnReport()
    {
        var log = CrashLog();
        log.Add(StabilityEvents.KernelPowerProvider, 41, Event(StabilityEvents.KernelPowerProvider, 41, 1, _logged + 300_000, 530,
            "<Data Name=\"BugcheckCode\">0</Data><Data Name=\"PowerButtonTimestamp\">0</Data>"));
        var hub = new SensorHub(10, 1000);
        using var monitor = Monitor(hub, log, RecordBeforeCrash());

        monitor.Initialize();

        var reports = hub.Stability!.CrashReports; // newest first
        Assert.Equal(2, reports.Length);
        Assert.Equal(0u, reports[0].BugCheckCode);
        Assert.False(reports[0].DumpWritten);
        Assert.Empty(reports[0].Sensors); // those readings are from before the first crash
        Assert.Equal(0x124u, reports[1].BugCheckCode);
        Assert.Single(reports[1].Sensors);
    }

    [Fact]
    public void LiveWheaEvents_AreCountedOnce()
    {
        var hub = new SensorHub(10, 1000);
        var log = CrashLog();
        using var monitor = Monitor(hub, log, []);
        monitor.Initialize();

        var live = Event(StabilityEvents.WheaProvider, 19, 3, _now - 1_000, 600, "<Data Name=\"ErrorSource\">1</Data>");
        log.Raise(live);
        log.Raise(live);
        monitor.PublishIfChanged();

        Assert.Equal(3, hub.Stability!.WheaInLogbook);
        Assert.Equal(2, hub.Stability.WheaThisBoot);
    }

    private string Note(long time, long record) => Event(StabilityEvents.WheaProvider, 3, 4, time, record, "<Data Name=\"Length\">254</Data>");

    [Fact]
    public void HarmlessWheaNotes_ArentCounted_AndAreNamedInTheLog()
    {
        var hub = new SensorHub(10, 1000);
        var log = CrashLog();
        log.Add(StabilityEvents.WheaProvider, null, Note(_logged + 2_000, 505));
        var lines = new Lines();
        using var monitor = new StabilityMonitor(hub, log, Reports, [], lines, new FixedTime(_now), bootUnixMs: _logged - 20_000);
        monitor.Initialize();

        log.Raise(Note(_now - 500, 601));
        log.Raise(Event(StabilityEvents.WheaProvider, 19, 3, _now - 400, 602, "<Data Name=\"ErrorSource\">1</Data><Data Name=\"ApicId\">4</Data>"));
        monitor.PublishIfChanged();

        Assert.Equal(3, hub.Stability!.WheaInLogbook); // the two of CrashLog and the live one
        Assert.DoesNotContain(hub.Stability.RecentWhea, e => e.EventId == 3);
        Assert.Equal(1, Assert.Single(hub.Stability.CrashReports).WheaNearby);
        Assert.Contains(lines.Text, l => l.Contains("event 3: 1", StringComparison.Ordinal));
        Assert.Contains(lines.Text, l => l.Contains("event 3, level 4, record 601", StringComparison.Ordinal));
        Assert.Contains(lines.Text, l => l.Contains("event 19, level 3, record 602", StringComparison.Ordinal) && l.Contains("APIC ID 4", StringComparison.Ordinal));
    }

    [Fact]
    public void AFinishedReportThatCountedNotes_IsCorrected()
    {
        var file = SavedReport(r => r with { WheaNearby = 3 }); // an older version counted two notes
        var hub = new SensorHub(10, 1000);
        using var monitor = Monitor(hub, CrashLog(), []);

        monitor.Initialize();

        var report = Assert.Single(hub.Stability!.CrashReports);
        Assert.Equal(1, report.WheaNearby);
        Assert.Single(report.Sensors);
        Assert.Equal(1, CrashReportJson.Deserialize(File.ReadAllText(file))!.WheaNearby);
    }

    [Fact]
    public void AFinishedReport_StaysAsItIs_WhenTheLogNoLongerReachesBack()
    {
        SavedReport(r => r with { WheaNearby = 3 });
        var hub = new SensorHub(10, 1000);
        var log = CrashLog(oldest: _logged - 60_000);
        using var monitor = Monitor(hub, log, []);

        monitor.Initialize();

        Assert.Equal(3, Assert.Single(hub.Stability!.CrashReports).WheaNearby);
    }

    /// <summary>Has the monitor write the crash's report, changes it and returns its file.</summary>
    private string SavedReport(Func<SpaceDeck.Core.Protocol.CrashReport, SpaceDeck.Core.Protocol.CrashReport> change)
    {
        using (var first = Monitor(new SensorHub(10, 1000), CrashLog(), RecordBeforeCrash()))
        {
            first.Initialize();
        }

        var file = Assert.Single(Directory.GetFiles(Reports, "crash-*.json"));
        File.WriteAllText(file, CrashReportJson.Serialize(change(CrashReportJson.Deserialize(File.ReadAllText(file))!)));
        return file;
    }

    [Fact]
    public void ALockedReport_IsntWrittenOver_AndIsReadLater()
    {
        var file = SavedReport(r => r);
        var other = Path.Combine(Reports, "crash-20200101-000000-1.json"); // read before or after the locked one
        File.WriteAllText(other, CrashReportJson.Serialize(CrashReportJson.Deserialize(File.ReadAllText(file))! with { Id = "20200101-000000-1", LoggedUnixMs = 1 }));
        var hub = new SensorHub(10, 1000);
        using var monitor = Monitor(hub, CrashLog(), []); // its recorder files are gone

        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            monitor.Initialize();
        }

        Assert.Equal(2, hub.Stability!.CrashReports.Length); // the other one was read all the same
        Assert.Single(CrashReportJson.Deserialize(File.ReadAllText(file))!.Sensors);

        monitor.Rescan(); // as one minute after the start
        monitor.PublishIfChanged();
        Assert.All(hub.Stability.CrashReports, r => Assert.Single(r.Sensors));
    }

    [Fact]
    public void AReportThatCouldntBeSaved_IsSavedLater()
    {
        var file = SavedReport(r => r);
        File.Delete(file);
        Directory.CreateDirectory(file); // nothing can be written there
        using var monitor = Monitor(new SensorHub(10, 1000), CrashLog(), []);
        monitor.Initialize();
        Assert.False(File.Exists(file));

        Directory.Delete(file);
        monitor.Recheck();

        Assert.True(File.Exists(file));
    }

    [Fact]
    public void AWatchThatEnds_IsStartedAgain_AndTheGapIsRead()
    {
        var hub = new SensorHub(10, 1000);
        var log = CrashLog();
        using var monitor = Monitor(hub, log, []);
        monitor.Initialize();

        log.EndWatch(new InvalidOperationException("The event log service stopped."));
        monitor.PublishIfChanged();
        Assert.NotNull(hub.Stability!.Problem);
        log.Add(StabilityEvents.WheaProvider, null, Event(StabilityEvents.WheaProvider, 19, 3, _now - 2_000, 700, "")); // nobody watches
        monitor.Recheck();
        log.Raise(Event(StabilityEvents.WheaProvider, 19, 3, _now - 1_000, 701, ""));
        monitor.PublishIfChanged();

        Assert.Null(hub.Stability.Problem);
        Assert.Equal(4, hub.Stability.WheaInLogbook);
    }

    [Fact]
    public void AWatchThatEndsWhileItStarts_IsStillAProblem()
    {
        var hub = new SensorHub(10, 1000);
        var log = CrashLog();
        log.EndAtStart = new InvalidOperationException("The event log service stopped.");
        using var monitor = Monitor(hub, log, []);
        monitor.Initialize();
        Assert.NotNull(hub.Stability!.Problem);

        log.EndAtStart = null;
        monitor.Recheck();
        monitor.PublishIfChanged();
        Assert.Null(hub.Stability.Problem);
    }

    [Fact]
    public void AReportMadeWhileTheErrorsCouldntBeRead_CountsThemLater()
    {
        var hub = new SensorHub(10, 1000);
        var log = CrashLog();
        log.WheaFailure = new InvalidOperationException("Busy.");
        using var monitor = Monitor(hub, log, RecordBeforeCrash());
        monitor.Initialize();
        Assert.Equal(0, Assert.Single(hub.Stability!.CrashReports).WheaNearby);

        log.WheaFailure = null;
        monitor.Rescan();
        monitor.PublishIfChanged();

        Assert.Equal(1, Assert.Single(hub.Stability.CrashReports).WheaNearby);
    }

    [Fact]
    public async Task AWatchEndedByAStop_IsntLogged()
    {
        var log = CrashLog();
        var lines = new Lines();
        using var monitor = new StabilityMonitor(new SensorHub(10, 1000), log, Reports, [], lines, new FixedTime(_now), bootUnixMs: _logged - 20_000);
        monitor.Initialize();

        await monitor.StopAsync(CancellationToken.None);
        log.EndWatch(new OperationCanceledException());

        Assert.DoesNotContain(lines.Text, l => l.Contains("watch failed", StringComparison.Ordinal));
    }

    [Fact]
    public void Counts_AgeOnAQuietPc()
    {
        var hub = new SensorHub(10, 1000);
        var time = new FixedTime(_now);
        using var monitor = new StabilityMonitor(hub, CrashLog(), Reports, [], NullLogger<StabilityMonitor>.Instance, time, bootUnixMs: _logged - 20_000);
        monitor.Initialize();
        Assert.Equal(2, hub.Stability!.WheaInLogbook);

        time.UnixMs += 28L * 86_400_000; // the one from 3 days before the crash is over 30 days old now
        monitor.PublishIfChanged();

        Assert.Equal(1, hub.Stability.WheaInLogbook);
    }

    private sealed class FixedTime(long unixMs) : TimeProvider
    {
        public long UnixMs { get; set; } = unixMs;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(UnixMs);
    }

    private sealed class Lines : ILogger<StabilityMonitor>
    {
        public List<string> Text { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Text.Add(formatter(state, exception));
    }

    /// <summary>Answers a query with the events of its provider (and id, when the query names one).</summary>
    private sealed class FakeLog : IStabilityEventLog
    {
        private readonly List<(string Provider, int? Id, string Xml)> _events = [];
        private Action<RawEvent>? _watch;
        private Action<Exception>? _watchFailed;

        public long? Oldest { get; init; }

        public Exception? Failure { get; set; }

        /// <summary>Only reading the past WHEA events fails.</summary>
        public Exception? WheaFailure { get; set; }

        /// <summary>The watch ends with this before <see cref="Watch"/> returns.</summary>
        public Exception? EndAtStart { get; set; }

        public void Add(string provider, int? id, string xml) => _events.Add((provider, id, xml));

        public void Raise(string xml) => _watch?.Invoke(new RawEvent(xml, null));

        /// <summary>The watch ends with an error: no more events until a new one starts.</summary>
        public void EndWatch(Exception error)
        {
            _watch = null;
            _watchFailed?.Invoke(error);
        }

        public IReadOnlyList<RawEvent> Query(string xpath, int max, bool withDescription)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            if (WheaFailure is not null && xpath.Contains(StabilityEvents.WheaProvider, StringComparison.Ordinal))
            {
                throw WheaFailure;
            }

            return [.. _events
                .Where(e => xpath.Contains($"@Name='{e.Provider}'", StringComparison.Ordinal)
                    && (e.Id is null || xpath.Contains($"EventID={e.Id}", StringComparison.Ordinal)))
                .Select(e => new RawEvent(e.Xml, null))
                .Take(max)];
        }

        public long? OldestEventUnixMs() => Failure is not null ? throw Failure : Oldest;

        public void Watch(string xpath, Action<RawEvent> onEvent, Action<Exception> onError)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            _watch = onEvent;
            _watchFailed = onError;
            if (EndAtStart is not null)
            {
                EndWatch(EndAtStart);
            }
        }

        public void Dispose()
        {
        }
    }
}
