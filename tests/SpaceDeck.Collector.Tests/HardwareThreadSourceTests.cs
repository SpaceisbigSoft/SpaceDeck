using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Collector.Tests;

public sealed class HardwareThreadSourceTests : IDisposable
{
    private readonly ManualTimeProvider _time = new();
    private readonly BlockingSource _inner = new();
    private readonly HardwareThreadSource _source;

    public HardwareThreadSourceTests()
    {
        _source = new HardwareThreadSource(_inner, NullLogger.Instance, _time, wait: TimeSpan.FromMilliseconds(200), hold: TimeSpan.FromSeconds(3));
        _source.Open();
    }

    public void Dispose()
    {
        _inner.Gate.Set();
        _source.Dispose();
    }

    private float?[] Values()
    {
        var into = new SensorReading[_source.Catalog.Sensors.Count];
        _source.Read(into);
        return [.. into.Select(r => r.Value)];
    }

    [Fact]
    public void AReopenRequest_IsPassedThrough()
    {
        Assert.False(_source.WantsReopen);
        _inner.Reopen = true; // e.g. PawnIO installed after the start
        Assert.True(_source.WantsReopen);
    }

    [Fact]
    public void AQuickRead_IsPublishedInTheSamePoll()
    {
        Assert.Equal([1f], Values()); // primed by Open

        _inner.Next = 2;
        _source.Update();

        Assert.False(_source.TryRefreshCatalog());
        Assert.Equal([2f], Values());
    }

    [Fact]
    public void AStuckRead_DoesntHoldThePoll_ShowsOldValues_ThenBlank_AndIsNotStartedTwice()
    {
        _inner.Gate.Reset();
        _inner.Next = 2;

        _source.Update(); // returns after the wait, not when the read does
        Assert.Equal([1f], Values());

        _time.Advance(TimeSpan.FromSeconds(3));
        _source.Update();
        _source.Update();
        Assert.Equal([null], Values());
        Assert.True(_source.IsLate);
        Assert.Equal(1, _inner.Updates);

        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5))); // the read has returned
        Assert.Equal([null], Values()); // but wasn't taken yet: the values are still the old ones
        _inner.Next = 3;
        _source.Update(); // takes the late read, then starts a new one
        Assert.Equal([3f], Values());
        Assert.Equal(2, _inner.Updates);
    }

    [Fact]
    public void OldValues_AreShownForEightSecondsAtMost_AndMarkedAsRepeated()
    {
        Assert.Equal(TimeSpan.FromSeconds(8), HardwareThreadSource.DefaultHold);
        Assert.True(HardwareThreadSource.DefaultHold < HardwareThreadSource.ToldAfter); // no numbers of a device said not to answer
        _source.Update();
        Values();
        Assert.False(_source.IsRepeating);

        _inner.Gate.Reset();
        _source.Update();
        Assert.Equal([1f], Values());
        Assert.True(_source.IsRepeating); // no proof that the pump turns now
        Assert.False(_source.IsRepeatingLong);

        _time.Advance(TimeSpan.FromSeconds(2));
        Values();
        Assert.True(_source.IsRepeating);
        Assert.True(_source.IsRepeatingLong); // 0.3.0 blanked here

        _time.Advance(TimeSpan.FromSeconds(3));
        _source.Update();
        Assert.Equal([null], Values());
        Assert.False(_source.IsRepeating); // blank says it by itself

        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5)));
        _source.Update();
        Values();
        Assert.False(_source.IsRepeating);
    }

    /// <summary>A late read that ended just after its poll is handed out by the next one, which can be 5 s later.</summary>
    [Fact]
    public void ALateRead_SaysWhenItBegan()
    {
        _source.Update();
        Values();
        Assert.Equal(_time.GetTimestamp(), _source.ReadAt);

        _inner.Gate.Reset();
        _inner.Next = 2;
        var began = _time.GetTimestamp();
        _source.Update();
        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5)));
        _time.Advance(TimeSpan.FromSeconds(2.9));

        _inner.Gate.Reset(); // and the next read is late too
        _source.Update();
        Assert.Equal([2f], Values());
        Assert.False(_source.IsRepeating);
        Assert.Equal(began, _source.ReadAt);

        _time.Advance(TimeSpan.FromSeconds(3));
        _source.Update();
        Assert.Equal([null], Values());
        Assert.Null(_source.ReadAt); // blank values are of no time
    }

    [Fact]
    public void AReadThatHangs_IsAnErrorNamingTheDevice()
    {
        _inner.Gate.Reset();
        _inner.CurrentDevice = "DIMM #1";
        _source.Update();
        _time.Advance(TimeSpan.FromSeconds(9));
        _source.Update();
        Assert.Equal((SourceStatus.Ok, null), (_source.Status, _source.StatusMessage));

        _time.Advance(TimeSpan.FromSeconds(1));
        _source.Update();
        Assert.Equal(SourceStatus.Error, _source.Status);
        Assert.StartsWith("DIMM #1 hasn't answered for over 10 seconds", _source.StatusMessage, StringComparison.Ordinal);

        _source.OnResumed(); // the time asleep doesn't count
        Assert.Equal(SourceStatus.Ok, _source.Status);

        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5)));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(SourceStatus.Ok, _source.Status);
    }

    [Fact]
    public void AReadThatReturnsBetweenStatusAndMessage_DoesntMixThem()
    {
        _inner.Gate.Reset();
        _source.Update();
        _time.Advance(HardwareThreadSource.ToldAfter);
        _source.Update();
        Assert.Equal(SourceStatus.Error, _source.Status);

        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5)));
        Assert.NotNull(_source.StatusMessage); // still this poll's answer

        _source.Update();
        Assert.Equal((SourceStatus.Ok, null), (_source.Status, _source.StatusMessage));
    }

    [Fact]
    public void OpeningThatHangs_DoesntHoldThePoll_AndJoinsInLater()
    {
        var inner = new BlockingSource();
        inner.OpenGate.Reset();
        using var source = new HardwareThreadSource(inner, NullLogger.Instance, _time, wait: TimeSpan.FromMilliseconds(200), openWait: TimeSpan.FromMilliseconds(50));

        source.Open();
        Assert.Equal(SourceStatus.Error, source.Status);
        Assert.Contains("taking long", source.StatusMessage, StringComparison.Ordinal);
        source.Update();
        Assert.False(source.TryRefreshCatalog());
        source.Read([]);
        Assert.Equal(0, inner.Updates); // no read while it still opens

        inner.OpenGate.Set();
        Assert.True(SpinWait.SpinUntil(() => !source.IsBusy, TimeSpan.FromSeconds(5)));
        source.Update();
        Assert.True(source.TryRefreshCatalog());
        Assert.Single(source.Catalog.Sensors);
        Assert.Equal(SourceStatus.Ok, source.Status);
    }

    [Fact]
    public void TheNextSource_OpensOnlyAfterAHungOneClosed()
    {
        // LHM's locks belong to the process: an old instance that closes late would take the new one's away.
        var turn = new HardwareTurn();
        var old = new BlockingSource { CurrentDevice = "DIMM #1" };
        var first = new HardwareThreadSource(old, NullLogger.Instance, _time, wait: TimeSpan.FromMilliseconds(50), disposeWait: TimeSpan.FromMilliseconds(50), turn: turn);
        first.Open();
        old.Gate.Reset();
        first.Update();
        first.Dispose();

        var inner = new BlockingSource { MayOpen = () => old.Disposed };
        using var next = new HardwareThreadSource(inner, NullLogger.Instance, _time, wait: TimeSpan.FromMilliseconds(200), openWait: TimeSpan.FromMilliseconds(50), turn: turn);
        next.Open();
        Assert.Equal(SourceStatus.Error, next.Status);
        Assert.StartsWith("DIMM #1 still hasn't answered", next.StatusMessage, StringComparison.Ordinal);

        old.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !next.IsBusy, TimeSpan.FromSeconds(5)));
        next.Update(); // throws if it opened too early
        Assert.True(next.TryRefreshCatalog());
        Assert.Equal(SourceStatus.Ok, next.Status);
    }

    [Fact]
    public void WhileTheOldReadHangs_OpeningTheNextDoesntHoldThePoll()
    {
        var turn = new HardwareTurn();
        var old = new BlockingSource();
        var first = new HardwareThreadSource(old, NullLogger.Instance, _time, wait: TimeSpan.FromMilliseconds(50), disposeWait: TimeSpan.FromMilliseconds(50), turn: turn);
        first.Open();
        old.Gate.Reset();
        first.Update();
        first.Dispose();

        using var next = new HardwareThreadSource(new BlockingSource(), NullLogger.Instance, _time, turn: turn); // its usual wait: 30 s
        var watch = System.Diagnostics.Stopwatch.StartNew();
        next.Open();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"opening took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(SourceStatus.Error, next.Status);
        old.Gate.Set();
    }

    [Fact]
    public void ReadingsFromBeforeASleep_AreBlankUntilAReadBegunAfterIt()
    {
        _inner.Gate.Reset();
        _inner.Next = 2;
        _source.Update(); // the PC goes to sleep in the middle of this read
        _source.OnResumed();
        Assert.Equal([null], Values());

        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5)));
        _inner.Next = 3;
        _source.Update(); // drops the read from before the sleep for a new one
        Assert.Equal([3f], Values());

        _source.OnResumed();
        _inner.Gate.Reset();
        _source.Update(); // the first read after the sleep takes long
        Assert.Equal([null], Values());
    }

    [Fact]
    public void ReadingsNobodyAskedForInALongTime_AreNotShownAsNew()
    {
        _time.Advance(TimeSpan.FromSeconds(5)); // the slowest interval
        _inner.Gate.Reset();
        _source.Update();
        Assert.Equal([1f], Values());

        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5)));
        _source.Update();
        _time.Advance(TimeSpan.FromMinutes(1));
        _inner.Gate.Reset();
        _source.Update();
        Assert.Equal([null], Values());
    }

    [Fact]
    public void ALateRead_IsWaitedForOnlyByThePollThatStartedIt()
    {
        // At a 250 ms interval a read stuck for long must not make every poll (and every other source) wait the full wait.
        var inner = new BlockingSource();
        using var source = new HardwareThreadSource(inner, NullLogger.Instance, _time, wait: TimeSpan.FromSeconds(1));
        source.Open();
        inner.Gate.Reset();

        source.Update(); // starts the read and waits for it
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 5; i++)
        {
            source.Update();
        }

        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(500), $"5 polls took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(1, inner.Updates);
        inner.Gate.Set();
    }

    [Fact]
    public void AHungRead_IsBusy_AndClosingWaitsOnlySoLong()
    {
        var inner = new BlockingSource();
        var source = new HardwareThreadSource(inner, NullLogger.Instance, _time, wait: TimeSpan.FromMilliseconds(50),
            disposeWait: TimeSpan.FromMilliseconds(300));
        source.Open();
        Assert.False(source.IsBusy);
        inner.Gate.Reset();

        source.Update();
        Assert.True(source.IsBusy);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        source.Dispose(); // the poll thread goes on; the hardware thread closes the source once the read returns
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"closing took {watch.ElapsedMilliseconds} ms");
        Assert.False(inner.Disposed);

        inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => inner.Disposed, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void TheStatus_IsTakenWithTheRead_OnTheHardwareThread()
    {
        // Set on the hardware thread: the poll sees it with the read that set it, never half of a change.
        _inner.Gate.Reset();
        _source.Update();
        _inner.Message = "device gone";
        Assert.Null(_source.StatusMessage);

        _inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !_source.IsBusy, TimeSpan.FromSeconds(5)));
        _source.Update();
        Assert.Equal("device gone", _source.StatusMessage);
    }

    [Fact]
    public void EveryCall_RunsOnOneThread_NotThePollThread()
    {
        _source.Update();
        _source.OnResumed();
        _source.Update();
        _source.Dispose();

        var thread = Assert.Single(_inner.Threads.Distinct());
        Assert.NotEqual(Environment.CurrentManagedThreadId, thread);
        Assert.True(_inner.Disposed);
    }

    [Fact]
    public void ANewCatalog_ComesWithItsReadings_WhenThePollAsks()
    {
        _inner.Sensors = 2;
        _inner.Next = 5;
        _source.Update();

        Assert.Single(_source.Catalog.Sensors);
        Assert.Equal([1f], Values()); // the old catalog's readings until the poll takes the new one
        Assert.True(_source.TryRefreshCatalog());
        Assert.Equal(2, _source.Catalog.Sensors.Count);
        Assert.Equal([5f, 5f], Values());
    }

    [Fact]
    public void AFailingUpdate_IsThrownToThePoll_Once()
    {
        _inner.Fail = true;
        Assert.Throws<InvalidOperationException>(() => _source.Update());

        _inner.Fail = false;
        _inner.Next = 3;
        _source.Update();
        Assert.Equal([3f], Values());
    }

    [Fact]
    public void NotOpened_DisposesInPlace()
    {
        var inner = new BlockingSource();
        var source = new HardwareThreadSource(inner, NullLogger.Instance);

        source.Update();
        source.Dispose();

        Assert.Equal(0, inner.Updates);
        Assert.True(inner.Disposed);
    }

    /// <summary>2026-12-26 00:00:18: the log couldn't tell a late read from a poll thread that stood still itself.</summary>
    [Fact]
    public void AWaitThatOverruns_IsLogged()
    {
        var log = new Lines();
        var inner = new BlockingSource();
        using var source = new HardwareThreadSource(inner, log, _time, wait: TimeSpan.FromMilliseconds(100));
        source.Open();
        inner.Gate.Reset();
        source.Update();
        Assert.Empty(log.Texts);

        inner.Gate.Set();
        Assert.True(SpinWait.SpinUntil(() => !source.IsBusy, TimeSpan.FromSeconds(5)));
        inner.OnUpdate = () => _time.Advance(TimeSpan.FromSeconds(6.5));
        source.Update();
        Assert.StartsWith("The poll waited 6.5 s for the hardware read instead of 0.1 s", Assert.Single(log.Texts), StringComparison.Ordinal);

        for (var i = 0; i < 2 * HardwareThreadSource.OverrunLinesPerHour; i++)
        {
            source.Update();
        }

        Assert.Equal(HardwareThreadSource.OverrunLinesPerHour, log.Texts.Count);
        _time.Advance(TimeSpan.FromHours(1));
        source.Update();
        Assert.Equal("21 more polls that waited too long in the last hour weren't logged.", log.Texts[^2]);
    }

    [Fact]
    public void AWaitThePcSleptThrough_IsNotLogged()
    {
        var log = new Lines();
        var inner = new BlockingSource();
        var asleep = TimeSpan.Zero;
        using var source = new HardwareThreadSource(inner, log, _time, wait: TimeSpan.FromMilliseconds(100), sleepClock: () => asleep);
        source.Open();
        inner.OnUpdate = () =>
        {
            asleep += TimeSpan.FromSeconds(20);
            _time.Advance(TimeSpan.FromSeconds(20));
        };
        source.Update();
        inner.OnUpdate = () => _time.Advance(TimeSpan.FromHours(8)); // one Windows doesn't tell of
        source.Update();
        Assert.Empty(log.Texts);
    }

    private sealed class Lines : ILogger
    {
        public List<string> Texts { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Texts.Add(formatter(state, exception));
    }

    [Fact]
    public void Clues_NameTheProcessorsAndTheBusiestProgram()
    {
        var trace = new PollTrace(_time);
        var clues = new StuckReadClues(TimeProvider.System);
        var lateClues = new StuckReadClues(_time);
        trace.Begin("lhm.update");
        lateClues.Look(trace.Current!, () => 3); // a read always is on some processor: not late yet
        Assert.Equal("", lateClues.Take());

        _time.Advance(TimeSpan.FromSeconds(1));
        lateClues.Look(trace.Current!, () => 8);
        lateClues.Look(trace.Current!, () => null);
        lateClues.Look(trace.Current!, () => 10);
        Assert.Equal(" Seen tied to processor 8, 10.", lateClues.Take());
        Assert.Equal("", lateClues.Take());

        clues.StartCounting();
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var before = me.TotalProcessorTime;
        while (me.TotalProcessorTime - before < TimeSpan.FromSeconds(0.5))
        {
            me.Refresh();
        }

        var text = clues.Take();
        Assert.Contains("Most processor time in the last", text, StringComparison.Ordinal);
        Assert.Contains("(priority ", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ThreadProbe_NeverThrows()
    {
        Assert.Null(ThreadProbe.OnlyProcessor(0));
        Assert.Null(ThreadProbe.OnlyProcessor(int.MaxValue));
        Assert.Equal("thread state unknown", ThreadProbe.Describe(0));
        Assert.NotNull(ThreadProbe.Describe(int.MaxValue));
    }

    /// <summary>One value per sensor, the same for all; Update waits for <see cref="Gate"/>.</summary>
    private sealed class BlockingSource : ISensorSource
    {
        private SensorCatalog _catalog = SensorCatalog.Empty;
        private float _value = 1;
        private int _version;

        public ManualResetEventSlim Gate { get; } = new(true);

        public ManualResetEventSlim OpenGate { get; } = new(true);

        public Func<bool> MayOpen { get; init; } = () => true;

        public string? CurrentDevice { get; set; }

        public volatile int Sensors = 1;

        public volatile bool Fail;

        public float Next { get; set; } = 1;

        public int Updates;

        public List<int> Threads { get; } = [];

        public volatile bool Disposed;

        public volatile bool Reopen;

        public Action? OnUpdate { get; set; }

        public bool WantsReopen => Reopen;

        public string Name => "fake";

        public SourceStatus Status => SourceStatus.Ok;

        public volatile string? Message;

        public string? StatusMessage => Message;

        public SensorCatalog Catalog => _catalog;

        public void Open()
        {
            Record();
            OpenGate.Wait();
            if (!MayOpen())
            {
                throw new InvalidOperationException("opened too early");
            }

            Rebuild();
        }

        public void Update()
        {
            Record();
            Interlocked.Increment(ref Updates);
            Gate.Wait();
            OnUpdate?.Invoke();
            if (Fail)
            {
                throw new InvalidOperationException("device gone");
            }

            _value = Next;
        }

        public bool TryRefreshCatalog()
        {
            Record();
            if (_catalog.Sensors.Count == Sensors)
            {
                return false;
            }

            Rebuild();
            return true;
        }

        public void Read(Span<SensorReading> into)
        {
            Record();
            for (var i = 0; i < into.Length; i++)
            {
                into[i] = new SensorReading(_value, null, null);
            }
        }

        public void OnResumed() => Record();

        public void Dispose()
        {
            Record();
            Disposed = true;
        }

        private void Record()
        {
            lock (Threads)
            {
                Threads.Add(Environment.CurrentManagedThreadId);
            }
        }

        private void Rebuild() => _catalog = new SensorCatalog(++_version, [new HardwareInfo("h", "H", HardwareKind.Cpu, null, Name)],
            [.. Enumerable.Range(0, Sensors).Select(i => new SensorInfo($"fake/{i}", "h", $"S{i}", SensorKind.Temperature, "°C", Name, null))]);
    }
}
