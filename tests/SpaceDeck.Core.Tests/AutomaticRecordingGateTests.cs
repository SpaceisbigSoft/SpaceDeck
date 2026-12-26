using SpaceDeck.Core.Replay;

namespace SpaceDeck.Core.Tests;

public sealed class AutomaticRecordingGateTests
{
    [Fact]
    public void AfterAFailure_ItWaits_AndTriesAgain()
    {
        var gate = new AutomaticRecordingGate();
        var retry = (long)AutomaticRecordingGate.RetryAfter.TotalMilliseconds;
        Assert.True(gate.MayStart(0));
        gate.Failed(1000);
        Assert.False(gate.MayStart(2000));
        Assert.False(gate.MayStart(1000 + retry - 1));
        Assert.True(gate.MayStart(1000 + retry));

        gate.Failed(5000);
        gate.RuleEnded();
        Assert.True(gate.MayStart(5001));
    }

    [Fact]
    public void AnAutomaticOneTheUserStopped_StaysStopped_WhenTheyStopTheirOwnToo()
    {
        var gate = new AutomaticRecordingGate();
        gate.StoppedByUser(wasAutomatic: false);
        Assert.True(gate.MayStart(0));
        gate.StoppedByUser(wasAutomatic: true);
        gate.StoppedByUser(wasAutomatic: false);
        Assert.False(gate.MayStart(long.MaxValue));
        gate.RuleEnded();
        Assert.True(gate.MayStart(0));
    }
}
