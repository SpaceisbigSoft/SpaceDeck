using SpaceDeck.Core.Layout;

namespace SpaceDeck.Core.Tests;

public sealed class WindowClosingTests
{
    private static CloseAction Decide(bool isExiting = false, bool keepsRunning = false, bool isAnswered = false, bool byUser = true, bool isShown = true, bool isReplay = false) =>
        WindowClosing.Decide(isExiting, keepsRunning, isAnswered, byUser, isShown, isReplay);

    [Fact]
    public void TheFirstClose_Asks_AndTheAnswerHolds()
    {
        Assert.Equal(CloseAction.Ask, Decide());
        Assert.Equal(CloseAction.Exit, Decide(isAnswered: true));
        Assert.Equal(CloseAction.Tray, Decide(isAnswered: true, keepsRunning: true));
    }

    [Fact]
    public void WhoChoseTheTrayBefore_IsNotAsked() => Assert.Equal(CloseAction.Tray, Decide(keepsRunning: true));

    [Fact]
    public void AnExit_NeverAsks_AndNeverGoesToTheTray()
    {
        Assert.Equal(CloseAction.Exit, Decide(isExiting: true));
        Assert.Equal(CloseAction.Exit, Decide(isExiting: true, keepsRunning: true));
    }

    [Fact]
    public void AnInstaller_AHiddenWindow_AndAReplay_AreNotAsked()
    {
        Assert.Equal(CloseAction.Exit, Decide(byUser: false));
        Assert.Equal(CloseAction.Exit, Decide(isShown: false));
        Assert.Equal(CloseAction.Exit, Decide(isReplay: true));
    }

    [Theory]
    [InlineData(750, 680, 680)] // 125 % text on a 1080p laptop at 150 %
    [InlineData(600, 680, 600)]
    [InlineData(600, 0, 600)] // no monitor known
    [InlineData(600, double.NaN, 600)]
    public void AMinimum_IsNeverMoreThanTheMonitorHas(double minimum, double room, double expected) =>
        Assert.Equal(expected, WindowPlacementRules.MinimumThatFits(minimum, room));
}
