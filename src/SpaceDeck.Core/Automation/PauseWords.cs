using System.Globalization;

namespace SpaceDeck.Core.Automation;

/// <summary>What picking a profile oneself does to automatic switching, said before one does it.</summary>
public static class PauseWords
{
    /// <summary>Beside the buttons that switch by hand; null while nothing switches by itself.</summary>
    public static string? BeforeSwitching(AutomationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Enabled)
        {
            return null;
        }

        var howLong = settings.HoldMinutes switch
        {
            <= 0 => "until you press Resume on the Automatic switching tab",
            1 => "for 1 minute",
            var minutes => string.Create(CultureInfo.CurrentCulture, $"for {minutes} minutes"),
        };
        return $"Automatic switching is on. Switching here pauses its rules {howLong}.{(HasAlertProfile(settings) ? " An alert can still switch." : "")}";
    }

    private static bool HasAlertProfile(AutomationSettings settings) =>
        !string.IsNullOrWhiteSpace(settings.Alerts.WarningProfile) || !string.IsNullOrWhiteSpace(settings.Alerts.CriticalProfile);
}
