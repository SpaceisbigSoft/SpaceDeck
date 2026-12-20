namespace SpaceDeck.Core.Alerts;

/// <summary>Whether an alert may make a sound (on top of the sound switches on the Automation page).</summary>
public static class AlertSound
{
    /// <summary>
    /// Sounds have their own switches, with the critical one on by default, so a user who turned notifications off may
    /// still have it on. The kinds of alert added later ("Monitoring stopped", a fan that never started) must not make a
    /// PC like that beep where it was silent before: they need notifications on (Windows or phone) as well.
    /// </summary>
    public static bool Allowed(bool isNewKind, bool notificationsOn) => !isNewKind || notificationsOn;
}
