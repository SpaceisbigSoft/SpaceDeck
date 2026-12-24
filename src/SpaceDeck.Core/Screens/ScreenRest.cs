using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Screens;

/// <summary>
/// Which cooler screens still show a picture nobody renews. The GA II LCD keeps the last frame for good (seen 2026-12-24:
/// five minutes and more), so old numbers would look like current ones: such a screen gets one black picture. Only screens
/// that were sent a frame are ever listed. Not thread-safe: its owner serializes the calls.
/// </summary>
public sealed class ScreenRest
{
    private readonly TimeProvider _time;
    private readonly Dictionary<string, (ScreenInfo Screen, long LastFrame)> _showing = new(StringComparer.Ordinal);

    public ScreenRest(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>A new frame for this screen is on its way.</summary>
    public void FrameSent(string screenId, ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screenId);
        ArgumentNullException.ThrowIfNull(screen);
        _showing[screenId] = (screen, _time.GetTimestamp());
    }

    /// <summary>
    /// The screens to turn black now, each named once until its next frame: those without a new one for
    /// <see cref="ScreenFrameRules.RestAfter"/>, or <paramref name="all"/> that show one.
    /// </summary>
    public IReadOnlyList<(string ScreenId, ScreenInfo Screen)> TakeDue(bool all)
    {
        var now = _time.GetTimestamp();
        var due = _showing
            .Where(s => all || _time.GetElapsedTime(s.Value.LastFrame, now) >= ScreenFrameRules.RestAfter)
            .Select(s => (s.Key, s.Value.Screen))
            .ToList();
        foreach (var (id, _) in due)
        {
            _showing.Remove(id);
        }

        return due;
    }

    /// <summary>A black picture of the screen's size. Black has no top or bottom, so it fits a cooler mounted any way round.</summary>
    public static byte[] Black(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return BaselineJpegEncoder.Encode(new byte[screen.Width * screen.Height * 3], screen.Width, screen.Height, quality: 85);
    }
}
