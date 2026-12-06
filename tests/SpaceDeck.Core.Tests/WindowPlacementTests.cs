using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Tests;

public class WindowPlacementTests
{
    // An L-shaped layout: a 1920 × 1080 monitor, and a 1080 × 1920 one to its right whose top is level with the first.
    // The box around both runs 3000 × 1920, so its lower-left corner (under the first monitor) shows nothing.
    private static readonly PixelRect[] LShape = [new(0, 0, 1920, 1040), new(1920, 0, 1080, 1880)];

    [Fact]
    public void AWindowOnEitherMonitor_IsOnAMonitor()
    {
        Assert.True(WindowPlacementRules.IsOnAMonitor(new PixelRect(100, 100, 1280, 800), LShape));
        Assert.True(WindowPlacementRules.IsOnAMonitor(new PixelRect(2000, 1200, 800, 600), LShape));
    }

    [Fact]
    public void AWindowInTheEmptyCornerOfAnLShapedLayout_IsNotOnAMonitor()
    {
        // Inside the box around the monitors, but on neither of them.
        Assert.False(WindowPlacementRules.IsOnAMonitor(new PixelRect(200, 1300, 1280, 500), LShape));
    }

    [Fact]
    public void AWindowMostlyOffScreen_NeedsEightyByEightyOnOneMonitor()
    {
        Assert.True(WindowPlacementRules.IsOnAMonitor(new PixelRect(-1200, 960, 1280, 800), LShape)); // 80 × 80 at the corner
        Assert.False(WindowPlacementRules.IsOnAMonitor(new PixelRect(-1201, 960, 1280, 800), LShape)); // 79 across
        Assert.False(WindowPlacementRules.IsOnAMonitor(new PixelRect(-1200, 961, 1280, 800), LShape)); // 79 down
        Assert.False(WindowPlacementRules.IsOnAMonitor(new PixelRect(5000, 5000, 800, 600), LShape));
    }

    [Fact]
    public void AWindowAcrossTwoMonitors_CountsOnlyWhatOneOfThemShows()
    {
        // 60 px on each side of the seam between the monitors: 120 across in all, but under 80 on either.
        Assert.False(WindowPlacementRules.IsOnAMonitor(new PixelRect(1860, -700, 120, 760), LShape));
        Assert.True(WindowPlacementRules.IsOnAMonitor(new PixelRect(1840, -700, 160, 780), LShape));
    }

    [Fact]
    public void NoMonitors_NothingIsOnOne() =>
        Assert.False(WindowPlacementRules.IsOnAMonitor(new PixelRect(0, 0, 800, 600), []));
}
