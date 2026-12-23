using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Layout;

/// <summary>A dashboard's own window, and the monitor it belongs to.</summary>
/// <param name="MonitorLabel">E.g. "DELL U2720Q", or "Display 2" when it reports no name; null until SpaceDeck has seen the window.</param>
/// <param name="IsConnected">False while that monitor is away: the window goes back when it returns.</param>
public sealed record PlacedWindow(string DashboardId, string Name, bool IsOpen, string? MonitorLabel, bool IsConnected);

/// <summary>Describes where windows belong, for a list of them.</summary>
public static class PlacedWindows
{
    public static PlacedWindow Describe(string dashboardId, string name, bool isOpen, RememberedPlace? place, IReadOnlyList<ConnectedMonitor> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (place is not { IsUsable: true })
        {
            return new PlacedWindow(dashboardId, name, isOpen, null, false);
        }

        var connected = MonitorMatch.Find(place.Monitor, monitors);
        return new PlacedWindow(dashboardId, name, isOpen, Label(place.Monitor, connected, monitors), connected is not null);
    }

    /// <summary>Where the window is, or where it will open, in one or two sentences.</summary>
    public static string StateText(PlacedWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window switch
        {
            { IsOpen: true, MonitorLabel: null } => "Open.",
            { IsOpen: false, MonitorLabel: null } => "Closed.",
            { IsOpen: true, IsConnected: true } => $"Open on {window.MonitorLabel}.",
            { IsOpen: false, IsConnected: true } => $"Closed. It opens on {window.MonitorLabel}.",
            { IsOpen: true } => $"{window.MonitorLabel} is not connected. The window goes back there when it returns.",
            _ => $"Closed. {window.MonitorLabel} is not connected.",
        };
    }

    /// <summary>"Display 2" for \\.\DISPLAY2.</summary>
    public static string DisplayNumber(string deviceName)
    {
        ArgumentNullException.ThrowIfNull(deviceName);
        var digits = deviceName.Length;
        while (digits > 0 && char.IsDigit(deviceName[digits - 1]))
        {
            digits--;
        }

        return digits < deviceName.Length ? $"Display {deviceName[digits..]}" : deviceName;
    }

    /// <summary>
    /// Full screen on the monitor a layout was made for, the main one last; null when no monitor has that size (or the
    /// layout is for a cooler).
    /// </summary>
    public static RememberedPlace? FullScreenFor(DashboardScreen? screen, IReadOnlyList<ConnectedMonitor> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (screen is not { IsMonitor: true }
            || monitors.OrderBy(m => m.IsPrimary).FirstOrDefault(m => (int)m.Bounds.Width == screen.Width && (int)m.Bounds.Height == screen.Height) is not { } monitor)
        {
            return null;
        }

        return new RememberedPlace
        {
            Monitor = MonitorMatch.Remember(monitor, monitors),
            Width = monitor.Bounds.Width / monitor.Scale,
            Height = monitor.Bounds.Height / monitor.Scale,
            Maximized = true,
        };
    }

    private static string Label(RememberedMonitor remembered, ConnectedMonitor? connected, IReadOnlyList<ConnectedMonitor> monitors)
    {
        var number = DisplayNumber(connected?.DeviceName ?? remembered.DeviceName);
        var name = connected?.Name ?? remembered.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            return number;
        }

        // Two of the same model: the number tells them apart.
        return connected is not null && monitors.Count(m => m.Name == name) > 1 ? $"{name} ({number})" : name;
    }
}
