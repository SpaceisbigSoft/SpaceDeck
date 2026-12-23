namespace SpaceDeck.Core.Layout;

/// <summary>Which monitor the sidebar is on, from what the settings remember.</summary>
/// <param name="Monitor">Where to dock: the chosen monitor, else the main one. Null when there is no monitor at all.</param>
/// <param name="IsChosen">False while the chosen monitor is away (or none was chosen).</param>
/// <param name="DeviceName">What the settings should hold as the device name now.</param>
/// <param name="Identity">What the settings should hold as the identity now.</param>
public sealed record SidebarMonitorChoice(ConnectedMonitor? Monitor, bool IsChosen, string? DeviceName, RememberedMonitor? Identity);

/// <summary>
/// Finds the sidebar's monitor. Settings up to 0.2.3 hold only Windows' device name; it is trusted once, and the
/// monitor's identity is remembered from then on.
/// </summary>
public static class SidebarMonitor
{
    /// <param name="deviceName">The chosen monitor's device name; null = the main monitor, whichever that is.</param>
    /// <param name="identity">Its identity, when known.</param>
    public static SidebarMonitorChoice Resolve(string? deviceName, RememberedMonitor? identity, IReadOnlyList<ConnectedMonitor> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        var main = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        if (deviceName is null)
        {
            return new SidebarMonitorChoice(main, false, null, null);
        }

        // Another device name than the identity's: chosen since, by the user or an older SpaceDeck.
        if (identity is not null && !string.Equals(identity.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
        {
            identity = null;
        }

        var chosen = identity is null
            ? monitors.FirstOrDefault(m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
            : MonitorMatch.Find(identity, monitors);
        if (chosen is null)
        {
            return new SidebarMonitorChoice(main, false, deviceName, identity);
        }

        // Only what Windows can tell now: a remote session without identities doesn't erase the known one.
        var known = identity?.Id is null || chosen.Ids.Count > 0;
        return known
            ? new SidebarMonitorChoice(chosen, true, chosen.DeviceName, MonitorMatch.Remember(chosen, monitors))
            : new SidebarMonitorChoice(chosen, true, deviceName, identity);
    }
}
