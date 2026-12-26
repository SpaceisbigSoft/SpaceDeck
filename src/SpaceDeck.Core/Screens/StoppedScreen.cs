namespace SpaceDeck.Core.Screens;

/// <summary>
/// A cooler screen when the readings stop: one frame with dashes and "No readings since …", then nothing, so the collector
/// turns the screen black about 20 s later instead of a dead dashboard for hours. Frames go on with the next reading.
/// </summary>
public sealed class StoppedScreen
{
    private bool _told;

    /// <summary>Whether to draw a frame now.</summary>
    public bool ShouldDraw(bool stopped)
    {
        _told &= stopped;
        return !_told;
    }

    /// <summary>
    /// Whether a frame drawn a moment ago may still go out: not when the readings stopped (its numbers are old) or came
    /// back since it was drawn.
    /// </summary>
    public static bool MaySend(bool drawnStopped, bool stopped) => drawnStopped == stopped;

    /// <summary>A frame went out.</summary>
    public void Sent(bool stopped) => _told = stopped;
}
