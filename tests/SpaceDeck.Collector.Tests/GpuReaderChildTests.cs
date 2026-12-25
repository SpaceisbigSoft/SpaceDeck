using System.Diagnostics;
using Microsoft.Extensions.Logging;
using SpaceDeck.Collector.GpuHost;
using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// The GPU source with a reader process that really runs and answers over its pipes (<see cref="TestChild"/>): the way
/// SpaceDeck reads GPUs unless told otherwise. The clock is moved by hand; only the child's answers are waited for.
/// </summary>
public sealed class GpuReaderChildTests : IDisposable
{
    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(1);

    private readonly ManualTimeProvider _time = new();
    private readonly ChildRestartPolicy _policy = new([RestartDelay], maxCrashes: 3);
    private readonly Lines _log = new();
    private readonly GpuHostSource _source;
    private SensorReading[] _readings = [];

    public GpuReaderChildTests()
    {
        TestChild.ShareRuntime();
        _source = new GpuHostSource(TestChild.ExePath, _log, _time, _policy);
    }

    public void Dispose()
    {
        _source.Dispose();
        Environment.SetEnvironmentVariable(TestChild.ReaderVariable, null);
    }

    private static void NextReader(TestChild.Reader reader) => Environment.SetEnvironmentVariable(TestChild.ReaderVariable, reader.ToString());

    private void Open(TestChild.Reader reader)
    {
        NextReader(reader);
        _source.Open();
        _readings = new SensorReading[_source.Catalog.Sensors.Count];
    }

    /// <summary>One poll, as the collector does it.</summary>
    private void Poll()
    {
        _source.Update();
        if (_source.TryRefreshCatalog())
        {
            _readings = new SensorReading[_source.Catalog.Sensors.Count];
        }

        _source.Read(_readings);
    }

    /// <summary>Polls until it is so. A poll waits for the reader's answer, so this takes a few of them; the limit is for a test that fails.</summary>
    private void PollUntil(Func<bool> done)
    {
        var started = Stopwatch.GetTimestamp();
        do
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(20), $"Waited in vain. {_source.Status}: {_source.StatusMessage}");
            Poll();
        }
        while (!done());
    }

    private int? ReaderProcess => (int?)_readings[0].Value;

    private float? Answered => _readings[1].Value;

    [Fact]
    public void ValuesOfTheReader_Arrive_AndItEndsWithTheSource()
    {
        Open(TestChild.Reader.Answers);

        Assert.Equal(["lhm:/gpu-fake/0/load/0", "lhm:/gpu-fake/0/load/1"], _source.Catalog.Sensors.Select(s => s.Id)); // the first catalog has them
        PollUntil(() => Answered >= 4);
        Assert.Equal((SourceStatus.Ok, null), (_source.Status, _source.StatusMessage));
        Assert.Equal(Answered, _readings[1].Max);
        Assert.True(_readings[1].Min < _readings[1].Max);
        Assert.Equal(0, _policy.RecentCrashes);
        var process = ReaderProcess!.Value;
        Assert.NotEqual(Environment.ProcessId, process);
        Assert.True(TestChild.IsRunning(process));

        _source.Dispose();

        Assert.False(TestChild.IsRunning(process));
    }

    [Fact]
    public void AReaderThatCrashes_LeavesItsSensorsBlank_AndTheNextOneGoesOnWithThem()
    {
        Open(TestChild.Reader.Crashes);
        PollUntil(() => Answered == 2);
        var first = ReaderProcess;
        var catalog = _source.Catalog;

        PollUntil(() => _source.Status == SourceStatus.Error);
        Assert.Contains("crashed (exit code 3)", _source.StatusMessage, StringComparison.Ordinal);
        Assert.Same(catalog, _source.Catalog);
        Assert.All(_readings, r => Assert.Null(r.Value));
        Assert.Equal(2, _readings[1].Max); // kept
        Assert.Equal(1, _policy.RecentCrashes);

        NextReader(TestChild.Reader.Answers);
        _time.Advance(RestartDelay);
        PollUntil(() => Answered >= 1);
        Assert.NotEqual(first, ReaderProcess);
        Assert.Equal(SourceStatus.Ok, _source.Status);
        Assert.Same(catalog, _source.Catalog); // the same sensors: dashboards and history don't notice
    }

    [Fact]
    public void AReaderThatStopsAnswering_IsEnded_AndStartedAgain()
    {
        Open(TestChild.Reader.Stalls);
        PollUntil(() => Answered == 2);
        var first = ReaderProcess!.Value;
        Poll(); // asks a third time: never answered
        Poll();
        Assert.Equal(2, Answered); // slow so far, not hung
        Assert.Equal(SourceStatus.Ok, _source.Status);

        _time.Advance(GpuHostSource.AnswerTimeout + TimeSpan.FromSeconds(1));
        Poll();
        Assert.Equal(SourceStatus.Error, _source.Status);
        Assert.Contains("stopped answering", _source.StatusMessage, StringComparison.Ordinal);
        Assert.Null(Answered);

        NextReader(TestChild.Reader.Answers);
        _time.Advance(RestartDelay);
        PollUntil(() => Answered >= 1);
        Assert.NotEqual(first, ReaderProcess);
        Assert.False(TestChild.IsRunning(first));
    }

    [Fact]
    public void FrozenValues_StayBlank_HoweverOftenTheReaderIsStartedAgain()
    {
        const string restarted = "read the same GPU values";
        Open(TestChild.Reader.Frozen);
        PollUntil(() => _readings[1].Value == 97);
        PollUntil(() =>
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            return _readings[1].Value is null && _log.Has(restarted);
        });

        PollUntil(() => _source.StatusMessage?.Contains("stopped changing", StringComparison.Ordinal) == true);

        // On to the next restart, 10 minutes later, and past it. Time moves only while the reader answers.
        PollUntil(() =>
        {
            Assert.All(_readings, r => Assert.Null(r.Value));
            Assert.Equal(SourceStatus.Error, _source.Status); // also while the new reader opens
            _time.Advance(TimeSpan.FromSeconds(1));
            return _log.Count(restarted) >= 2;
        });
        for (var i = 0; i < 20; i++)
        {
            Poll();
            Assert.Contains("stopped changing", _source.StatusMessage, StringComparison.Ordinal);
            Assert.All(_readings, r => Assert.Null(r.Value));
        }

        Assert.Equal(1, _log.Count("GPU values stopped changing again")); // told once
        Assert.Equal(0, _policy.RecentCrashes);
    }

    [Fact]
    public void AReaderThatWontEnd_IsRememberedUntilItIsGone()
    {
        using var child = Process.Start(new ProcessStartInfo(TestChild.ExePath)
        {
            Environment = { [TestChild.ReaderVariable] = nameof(TestChild.Reader.Answers) },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        var stuck = new StuckReaders();
        for (var i = 0; i < StuckReaders.Max; i++)
        {
            Assert.False(stuck.IsFull);
            stuck.Add(child.Id);
        }

        Assert.True(stuck.IsFull);
        child.Kill();
        child.WaitForExit();
        Assert.True(SpinWait.SpinUntil(() => !stuck.IsFull, TimeSpan.FromSeconds(10)));
        stuck.Add(child.Id); // gone already: nothing to remember
        Assert.False(stuck.IsFull);
    }

    [Fact]
    public void ASensorThatAppearsLater_IsAdded_AndTheOthersKeepTheirPlace()
    {
        Open(TestChild.Reader.Grows);
        PollUntil(() => Answered == 2);
        var before = _source.Catalog;

        PollUntil(() => _source.Catalog.Sensors.Count == 3 && _readings[2].Value is not null);

        Assert.True(_source.Catalog.Version > before.Version);
        Assert.Equal(before.Sensors.Select(s => s.Id), _source.Catalog.Sensors.Take(2).Select(s => s.Id));
        Assert.Equal(50, _readings[2].Value);
        Assert.Equal(1, _readings[1].Min); // its lowest value since the start is still known
        Assert.Equal(0, _policy.RecentCrashes);
    }

    [Fact]
    public void AReaderThatSendsRubbish_IsEnded_NotTheCollector()
    {
        Open(TestChild.Reader.WritesRubbish);
        PollUntil(() => Answered == 2);
        var process = ReaderProcess!.Value;

        PollUntil(() => _source.Status == SourceStatus.Error);

        Assert.Contains("unreadable", _source.StatusMessage, StringComparison.Ordinal);
        Assert.All(_readings, r => Assert.Null(r.Value));
        Assert.Equal(1, _policy.RecentCrashes);

        // Killed a moment ago: Windows may still be taking it down.
        var started = Stopwatch.GetTimestamp();
        Assert.True(SpinWait.SpinUntil(() => !TestChild.IsRunning(process), TimeSpan.FromSeconds(20)), $"still there after {Stopwatch.GetElapsedTime(started)}");
    }

    [Fact]
    public void AfterAResume_AWorkingReader_IsReplaced_NotCountedAsACrash()
    {
        Open(TestChild.Reader.Answers);
        PollUntil(() => Answered >= 1);
        var first = ReaderProcess;

        _source.OnResumed();
        PollUntil(() => Answered >= 1 && ReaderProcess != first);

        Assert.Equal((0, SourceStatus.Ok), (_policy.RecentCrashes, _source.Status));
    }

    [Fact]
    public void AReaderWithoutAGpu_IsNoError_AndLooksAgain()
    {
        Open(TestChild.Reader.FindsNoGpu);
        Assert.Empty(_source.Catalog.Sensors);
        Poll();
        Assert.Equal(SourceStatus.Ok, _source.Status);
        Assert.Contains("No GPU found", _source.StatusMessage, StringComparison.Ordinal);

        NextReader(TestChild.Reader.Answers); // the display driver is ready now
        for (var i = 0; i < 12 && !_log.Has("starting it again"); i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _source.Update();
        }

        Assert.True(_log.Has("starting it again"));
        PollUntil(() => _readings.Length == 2 && Answered >= 1);
        Assert.Equal((SourceStatus.Ok, null), (_source.Status, _source.StatusMessage));
        Assert.Equal(0, _policy.RecentCrashes);
    }

    private sealed class Lines : ILogger
    {
        private readonly List<string> _lines = [];

        public bool Has(string part)
        {
            lock (_lines)
            {
                return _lines.Exists(l => l.Contains(part, StringComparison.Ordinal));
            }
        }

        public int Count(string part)
        {
            lock (_lines)
            {
                return _lines.Count(l => l.Contains(part, StringComparison.Ordinal));
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_lines) // the reader's own lines come from another thread
            {
                _lines.Add(formatter(state, exception));
            }
        }
    }
}
