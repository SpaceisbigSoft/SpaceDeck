namespace SpaceDeck.Core.Layout;

/// <summary>What closing the main window does.</summary>
public enum CloseAction
{
    /// <summary>SpaceDeck ends.</summary>
    Exit,

    /// <summary>It goes on in the tray.</summary>
    Tray,

    /// <summary>The window stays, and the user is asked which of the two it should be, once.</summary>
    Ask,
}

/// <summary>Decides what closing the main window does.</summary>
public static class WindowClosing
{
    /// <param name="isExiting">SpaceDeck is ending anyway: tray Exit, an update, a restore, Windows shutting down.</param>
    /// <param name="keepsRunning">The setting "Keep running when I close the window".</param>
    /// <param name="isAnswered">The question was answered before, or the setting was chosen in Settings.</param>
    /// <param name="byUser">
    /// Somebody closed the window (its button, Alt+F4, the taskbar). An installer sends a window a plain close message: a
    /// question would keep it waiting.
    /// </param>
    /// <param name="isShown">The window is on screen; a hidden one has nobody to ask.</param>
    /// <param name="isReplay">A replay window: it has no alerts or phone page that could go on.</param>
    public static CloseAction Decide(bool isExiting, bool keepsRunning, bool isAnswered, bool byUser, bool isShown, bool isReplay) =>
        isExiting ? CloseAction.Exit
        : keepsRunning ? CloseAction.Tray
        : isAnswered || !byUser || !isShown || isReplay ? CloseAction.Exit
        : CloseAction.Ask;
}
