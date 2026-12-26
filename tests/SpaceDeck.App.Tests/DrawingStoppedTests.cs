using System.Runtime.InteropServices;

namespace SpaceDeck.App.Tests;

public sealed class DrawingStoppedTests
{
    [Fact]
    public void OnlyWindowsOwnDrawingFailure_RestartsSpaceDeck()
    {
        var failure = new COMException("UCEERR_RENDERTHREADFAILURE", unchecked((int)0x88980406));
        Assert.True(App.IsDrawingStopped(failure));
        Assert.True(App.IsDrawingStopped(new InvalidOperationException("outer", failure)));
        Assert.False(App.IsDrawingStopped(new InvalidOperationException("other")));
        Assert.False(App.IsDrawingStopped(null));
    }
}
