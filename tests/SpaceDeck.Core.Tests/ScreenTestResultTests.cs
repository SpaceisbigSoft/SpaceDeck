using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Tests;

/// <summary>Whether a cooler screen test may say it worked (<see cref="ScreenPipeCounts.AllLost"/>).</summary>
public sealed class ScreenTestResultTests
{
    private static ScreenPipeCounts Counts(long sent, long dropped = 0, long refused = 0) => new(sent, dropped, 0, refused);

    [Fact]
    public void AllRefusedOrDropped_IsNoSuccess()
    {
        Assert.True(ScreenPipeCounts.AllLost(Counts(100), Counts(100, dropped: 30), 30, heldScreen: true)); // no plugin
        Assert.True(ScreenPipeCounts.AllLost(Counts(100, refused: 5), Counts(400, refused: 35), 30, heldScreen: false)); // the app kept the screen
        Assert.True(ScreenPipeCounts.AllLost(null, Counts(0, dropped: 30), 30, heldScreen: true));
    }

    [Fact]
    public void OneThatArrived_OrCountsThatDontSay_AreNoFailure()
    {
        Assert.False(ScreenPipeCounts.AllLost(Counts(100), Counts(101, dropped: 29), 30, heldScreen: true));
        Assert.False(ScreenPipeCounts.AllLost(Counts(100), Counts(130, dropped: 30), 30, heldScreen: true));
        Assert.False(ScreenPipeCounts.AllLost(Counts(100), Counts(130, refused: 900), 30, heldScreen: true)); // the app was refused
        Assert.False(ScreenPipeCounts.AllLost(null, Counts(1000, dropped: 30, refused: 900), 30, heldScreen: false)); // from before the test
        Assert.False(ScreenPipeCounts.AllLost(null, null, 30, heldScreen: false));
        Assert.False(ScreenPipeCounts.AllLost(Counts(1), Counts(1), 0, heldScreen: false));
    }
}
