using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Tests;

public class ReadingFreshnessTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 21, 0, 0, TimeSpan.Zero);
    private readonly ReadingFreshness _freshness = new();
    private long _now = 1_000_000;

    private DateTimeOffset Wall => Start.AddMilliseconds(_now - 1_000_000);

    private void Data() => _freshness.DataArrived(_now, Wall);

    /// <summary>One check a second for this long; true if any found the readings stale.</summary>
    private bool Run(int seconds, bool connected = true, int poll = 1000, bool data = false)
    {
        var stale = false;
        for (var i = 0; i < seconds; i++)
        {
            _now += 1000;
            if (data)
            {
                Data();
            }

            stale |= _freshness.Check(_now, Wall, connected, poll);
        }

        return stale;
    }

    [Theory]
    [InlineData(250, 8_000)]
    [InlineData(1_000, 8_000)]
    [InlineData(3_000, 9_000)]
    [InlineData(5_000, 15_000)]
    public void Limit_IsEightSecondsOrThreePolls(int poll, long expected) => Assert.Equal(expected, ReadingFreshness.LimitMs(poll));

    [Fact]
    public void StaysFreshWhileReadingsCome() => Assert.False(Run(60, data: true));

    [Fact]
    public void GoesStaleWhenReadingsStopAndFreshWithTheNextOne()
    {
        Run(3, data: true);
        var last = Wall;

        Assert.False(Run(7)); // a stall of the whole collector, 2026-12-26
        Assert.True(Run(1));
        Assert.Equal(last, _freshness.StaleSince);

        Run(600);
        Assert.Equal(last, _freshness.StaleSince);

        Data();
        Assert.False(_freshness.IsStale);
        Assert.Null(_freshness.StaleSince);
        Assert.False(Run(7));
    }

    [Fact]
    public void SlowPollingGetsThreePolls()
    {
        Run(1, poll: 5000, data: true);
        Assert.False(Run(14, poll: 5000));
        Assert.True(Run(1, poll: 5000));
    }

    [Fact]
    public void QuickReconnectIsNotStale()
    {
        Run(3, data: true);
        Assert.False(Run(3, connected: false));
        Assert.False(Run(1));
        Assert.False(Run(5, data: true));
    }

    [Fact]
    public void LostConnectionDoesNotWaitForThreeSlowPolls()
    {
        Run(1, poll: 5000, data: true);
        Assert.False(Run(5, connected: false, poll: 5000));
        Assert.True(Run(1, connected: false, poll: 5000));
    }

    [Theory]
    [InlineData(true, 8)]
    [InlineData(false, 5)]
    public void AfterSleepOrAStallTheReadingsGetTimeToComeBack(bool connected, int seconds)
    {
        Run(3, data: true);
        _now += 8 * 3600 * 1000;

        Assert.False(Run(seconds, connected));
        Assert.True(Run(1, connected));
    }

    [Fact]
    public void SleepDoesNotMakeStaleReadingsFresh()
    {
        Run(3, data: true);
        Run(10);
        _now += 3600 * 1000;
        Assert.True(Run(1));
    }

    [Fact]
    public void NothingHasStoppedBeforeTheFirstConnection()
    {
        Assert.False(Run(60, connected: false));
        Assert.Null(_freshness.StaleSince);
    }

    [Fact]
    public void ConnectedButNeverAReadingIsStale()
    {
        Assert.False(Run(8));
        Assert.True(Run(1));
        Assert.Equal(Start.AddSeconds(1), _freshness.StaleSince);
    }
}
