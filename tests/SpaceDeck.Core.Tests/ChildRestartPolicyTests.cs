using SpaceDeck.Core.GpuHost;

namespace SpaceDeck.Core.Tests;

public class ChildRestartPolicyTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void TheDefaults_Are1s5s15s30s_FiveCrashesIn10Minutes_ThenEvery5Minutes()
    {
        Assert.Equal(new[] { S(1), S(5), S(15), S(30) }, ChildRestartPolicy.DefaultDelays);
        Assert.Equal(5, ChildRestartPolicy.DefaultMaxCrashes);
        Assert.Equal(TimeSpan.FromMinutes(10), ChildRestartPolicy.DefaultWindow);
        Assert.Equal(TimeSpan.FromMinutes(5), ChildRestartPolicy.DefaultBackOff);
    }

    [Fact]
    public void CrashesCloseTogether_WaitLonger_ThenBackOff()
    {
        var policy = new ChildRestartPolicy();

        Assert.Equal(S(1), policy.RecordCrash(S(100)));
        Assert.Equal(S(5), policy.RecordCrash(S(110)));
        Assert.Equal(S(15), policy.RecordCrash(S(120)));
        Assert.Equal(S(30), policy.RecordCrash(S(140)));
        Assert.False(policy.BackingOff);
        Assert.Equal(4, policy.RecentCrashes);

        Assert.Equal(TimeSpan.FromMinutes(5), policy.RecordCrash(S(200)));
        Assert.True(policy.BackingOff);
        Assert.Equal(5, policy.RecentCrashes);
    }

    [Fact]
    public void WhileBackingOff_ItKeepsTrying_AndStartsOverOnceTheCrashesAreOld()
    {
        var policy = new ChildRestartPolicy([S(1)], maxCrashes: 2, window: TimeSpan.FromMinutes(10), backOff: TimeSpan.FromMinutes(5));

        Assert.Equal(S(1), policy.RecordCrash(S(0)));
        Assert.Equal(TimeSpan.FromMinutes(5), policy.RecordCrash(S(2)));

        // Crashing on every try: a try every 5 minutes, never none.
        Assert.Equal(TimeSpan.FromMinutes(5), policy.RecordCrash(TimeSpan.FromMinutes(5)));
        Assert.Equal(TimeSpan.FromMinutes(5), policy.RecordCrash(TimeSpan.FromMinutes(10)));
        Assert.True(policy.BackingOff);

        // Ran for an hour: the short delay again.
        Assert.Equal(S(1), policy.RecordCrash(TimeSpan.FromMinutes(70)));
        Assert.False(policy.BackingOff);
    }

    [Fact]
    public void CrashesOutsideTheWindow_AreForgotten()
    {
        var policy = new ChildRestartPolicy();
        var hour = TimeSpan.FromHours(1);

        // A crash an hour, all day: always the first, shortest delay, never giving up.
        for (var i = 0; i < 24; i++)
        {
            Assert.Equal(S(1), policy.RecordCrash(hour * i));
        }

        Assert.False(policy.BackingOff);
        Assert.Equal(1, policy.RecentCrashes);
    }

    [Fact]
    public void ACrashExactlyOneWindowLater_NoLongerCountsTheFirst()
    {
        var policy = new ChildRestartPolicy(window: TimeSpan.FromMinutes(10));

        policy.RecordCrash(S(0));
        policy.RecordCrash(S(60));

        Assert.Equal(S(5), policy.RecordCrash(TimeSpan.FromMinutes(10))); // the crash at 0 s is out, 60 s still in
        Assert.Equal(2, policy.RecentCrashes);
    }

    [Fact]
    public void TheLastDelay_Repeats()
    {
        var policy = new ChildRestartPolicy([S(2), S(4)], maxCrashes: 10);

        Assert.Equal(S(2), policy.RecordCrash(S(0)));
        Assert.Equal(S(4), policy.RecordCrash(S(1)));
        Assert.Equal(S(4), policy.RecordCrash(S(2)));
        Assert.Equal(S(4), policy.RecordCrash(S(3)));
    }

    [Fact]
    public void BadSettings_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => new ChildRestartPolicy([]));
        Assert.Throws<ArgumentException>(() => new ChildRestartPolicy([S(-1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChildRestartPolicy(maxCrashes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChildRestartPolicy(window: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChildRestartPolicy(backOff: S(-1)));
    }
}
