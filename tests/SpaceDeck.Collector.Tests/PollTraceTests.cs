using SpaceDeck.Collector.Polling;

namespace SpaceDeck.Collector.Tests;

public class PollTraceTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly PollTrace _trace;
    private readonly StuckPollWatch _watch;

    public PollTraceTests()
    {
        _trace = new PollTrace(_time);
        _watch = new StuckPollWatch(_trace, _time);
    }

    [Fact]
    public void Steps_ListTheSlowOnesWithTheirDevices()
    {
        _trace.Start();
        _trace.Begin("config");
        _time.Advance(TimeSpan.FromMilliseconds(5));
        _trace.Begin("lhm.update");
        _time.Advance(TimeSpan.FromMilliseconds(6790));
        _trace.EndStep("DIMM #1 3388, DIMM #3 3394");
        _trace.Begin("gpu.read");
        _time.Advance(TimeSpan.FromMilliseconds(41));

        Assert.Equal(TimeSpan.FromMilliseconds(6836), _trace.End());
        Assert.Equal("lhm.update 6790 [DIMM #1 3388, DIMM #3 3394], gpu.read 41", _trace.Steps);
        Assert.Null(_trace.Current);

        _trace.Start();
        Assert.Equal("no slow step", _trace.Steps);
    }

    /// <summary>One look a second for <paramref name="seconds"/>; what it reported.</summary>
    private List<StuckPollWatch.Report> Look(int seconds)
    {
        var reports = new List<StuckPollWatch.Report>();
        for (var i = 0; i < seconds; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            if (_watch.Look() is { } report)
            {
                reports.Add(report);
            }
        }

        return reports;
    }

    [Fact]
    public void AStuckStep_IsReportedNowAndThen_AndWhenItGoesOn()
    {
        _trace.Begin("lhm.update", () => "DIMM #1");
        Assert.Null(_watch.Look());
        Assert.Equal(
            [new(true, 5, "lhm.update (DIMM #1)"), new(true, 30, "lhm.update (DIMM #1)"), new(true, 630, "lhm.update (DIMM #1)")],
            Look(700));

        _trace.Begin("gpu.update");
        Assert.Equal([new(false, 701, "lhm.update (DIMM #1)")], Look(2));
    }

    [Fact]
    public void ShortStepsAndWaits_AreNotReported()
    {
        for (var i = 0; i < 20; i++)
        {
            _trace.Begin("lhm.update");
            Assert.Empty(Look(4));
            _trace.End();
            Assert.Empty(Look(10));
        }
    }

    [Fact]
    public void OpeningTheHardware_MayTakeLonger()
    {
        _trace.Begin(StuckPollWatch.OpenStep);
        Assert.Empty(Look(29));
        Assert.Equal([new(true, 30, StuckPollWatch.OpenStep)], Look(2));
    }

    [Fact]
    public void ANightAsleep_IsntAStuckPoll()
    {
        _trace.Begin("lhm.update");
        Look(2);
        _time.Advance(TimeSpan.FromHours(8));
        Assert.Null(_watch.Look());
        Assert.Empty(Look(2));
        _trace.End();
        Assert.Empty(Look(2));
    }

    [Fact]
    public void TheLogLimit_CountsWhatItLeavesOut()
    {
        var limit = new HourlyLogLimit(2, _time);
        Assert.True(limit.TryTake());
        Assert.True(limit.TryTake());
        Assert.False(limit.TryTake());
        Assert.False(limit.TryTake());
        Assert.Equal(0, limit.TakeLeftOut());

        _time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(2, limit.TakeLeftOut());
        Assert.Equal(0, limit.TakeLeftOut());
        Assert.True(limit.TryTake());
    }
}
