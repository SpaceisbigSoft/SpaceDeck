using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Screens;

/// <summary>
/// Which cooler screens still show a picture nobody renews. The GA II LCD keeps the last frame for good (seen 2026-12-24:
/// five minutes and more), so old numbers would look like current ones: such a screen gets a black picture. It counts only
/// once it was written to the plugin (<see cref="Written"/>), until then it stays due; and it is sent a second time, because
/// the plugin can be in a pause of 15 s after a slow frame and lets a frame wait for 5 s only. Only screens
/// that were sent a frame are ever listed. Not thread-safe: its owner serializes the calls.
/// </summary>
public sealed class ScreenRest
{
    /// <summary>Black pictures written to the plugin before a screen is left alone.</summary>
    private const int Pictures = 2;

    private readonly TimeProvider _time;
    private readonly Dictionary<string, Shown> _showing = new(StringComparer.Ordinal);

    /// <param name="Since">When the last frame, the user's or a black one, was handed on.</param>
    /// <param name="Black">The black picture handed on last; null before it.</param>
    /// <param name="Written">Black pictures written to the plugin.</param>
    /// <param name="IsWaiting">The black picture handed on last isn't written yet.</param>
    /// <param name="IsLost">...and never will be: the next one is due at once.</param>
    private sealed record Shown(ScreenInfo Screen, long Since, byte[]? Black = null, int Written = 0, bool IsWaiting = false, bool IsLost = false);

    public ScreenRest(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>A black picture was handed on and isn't written yet.</summary>
    public bool IsWaiting => _showing.Values.Any(s => s.IsWaiting);

    /// <summary>Another connection to the plugin: a black picture the last one didn't write is due at once.</summary>
    public void Reconnected()
    {
        foreach (var (id, shown) in _showing.Where(s => s.Value.IsWaiting).ToList())
        {
            _showing[id] = shown with { IsLost = true };
        }
    }

    /// <summary>A new frame for this screen is on its way.</summary>
    public void FrameSent(string screenId, ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screenId);
        ArgumentNullException.ThrowIfNull(screen);
        _showing[screenId] = new Shown(screen, _time.GetTimestamp());
    }

    /// <summary>
    /// The screens to send a black picture now: those without a new frame for <see cref="ScreenFrameRules.RestAfter"/>, or
    /// <paramref name="all"/> that show one.
    /// </summary>
    public IReadOnlyList<(string ScreenId, byte[] Black)> TakeDue(bool all)
    {
        var now = _time.GetTimestamp();
        var due = new List<(string, byte[])>();
        foreach (var (id, shown) in _showing.ToList())
        {
            if (all || shown.IsLost || _time.GetElapsedTime(shown.Since, now) >= ScreenFrameRules.RestAfter)
            {
                var black = Black(shown.Screen);
                _showing[id] = shown with { Since = now, Black = black, IsWaiting = true, IsLost = false };
                due.Add((id, black));
            }
        }

        return due;
    }

    /// <summary>A picture for this screen was written to the plugin; counts when it is the black one handed on last.</summary>
    public void Written(string screenId, byte[] jpeg)
    {
        ArgumentNullException.ThrowIfNull(screenId);
        if (!_showing.TryGetValue(screenId, out var shown) || !ReferenceEquals(shown.Black, jpeg))
        {
            return;
        }

        if (shown.Written + 1 >= Pictures)
        {
            _showing.Remove(screenId);
        }
        else
        {
            _showing[screenId] = shown with { Written = shown.Written + 1, IsWaiting = false, IsLost = false };
        }
    }

    /// <summary>A black picture of the screen's size. Black has no top or bottom, so it fits a cooler mounted any way round.</summary>
    public static byte[] Black(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return BaselineJpegEncoder.Encode(new byte[screen.Width * screen.Height * 3], screen.Width, screen.Height, quality: 85);
    }
}
