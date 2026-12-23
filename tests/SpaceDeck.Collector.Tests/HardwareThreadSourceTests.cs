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

    [Fact]
    public void ThreadProbe_NeverThrows()
    {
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

        public volatile int Sensors = 1;

        public volatile bool Fail;

        public float Next { get; set; } = 1;

        public int Updates;

        public List<int> Threads { get; } = [];

        public volatile bool Disposed;

        public volatile bool Reopen;

        public bool WantsReopen => Reopen;

        public string Name => "fake";

        public SourceStatus Status => SourceStatus.Ok;

        public volatile string? Message;

        public string? StatusMessage => Message;

        public SensorCatalog Catalog => _catalog;

        public void Open()
        {
            Record();
            Rebuild();
        }

        public void Update()
        {
            Record();
            Interlocked.Increment(ref Updates);
            Gate.Wait();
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
