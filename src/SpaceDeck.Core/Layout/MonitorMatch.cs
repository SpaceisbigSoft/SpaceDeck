using System.Security.Cryptography;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Layout;

/// <summary>A monitor that is connected now. Rectangles in physical pixels of the whole desktop.</summary>
/// <param name="DeviceName">Windows' name (\\.\DISPLAY2). It can change at any restart or reconnection: never an identity.</param>
/// <param name="Ids">
/// The device paths shown on this part of the desktop: one, or several while displays are duplicated. Empty when
/// Windows doesn't say (a remote session).
/// </param>
/// <param name="Fingerprint">See <see cref="MonitorMatch.Fingerprint"/>; null when the monitor has no readable EDID.</param>
/// <param name="Name">The model name the monitor reports, e.g. "DELL U2720Q".</param>
/// <param name="Scale">Windows' scaling there: 1 = 100 %, 1.5 = 150 %.</param>
public sealed record ConnectedMonitor(
    string DeviceName,
    IReadOnlyList<string> Ids,
    string? Fingerprint,
    string? Name,
    PixelRect Bounds,
    PixelRect WorkArea,
    double Scale,
    bool IsPrimary);

/// <summary>A monitor as the settings remember it, so it is found again when Windows numbers the displays differently.</summary>
public sealed record RememberedMonitor
{
    /// <summary>The monitor's device path: model, and the connection it is on.</summary>
    public string? Id { get; init; }

    /// <summary>Finds it on another connection. Null while an identical monitor was connected too: it could be either.</summary>
    public string? Fingerprint { get; init; }

    public string DeviceName { get; init; } = "";

    public string? Name { get; init; }

    /// <summary>Its place on the desktop, in physical pixels.</summary>
    public double X { get; init; }

    public double Y { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    public double Scale { get; init; } = 1;
}

/// <summary>Finds a remembered monitor among the connected ones.</summary>
public static class MonitorMatch
{
    /// <summary>What to remember of <paramref name="monitor"/>.</summary>
    /// <param name="all">Every connected monitor, to notice an identical one.</param>
    public static RememberedMonitor Remember(ConnectedMonitor monitor, IReadOnlyList<ConnectedMonitor> all)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(all);
        var twin = monitor.Fingerprint is not null && all.Count(m => m.Fingerprint == monitor.Fingerprint) > 1;
        return new RememberedMonitor
        {
            Id = monitor.Ids.Count > 0 ? monitor.Ids[0] : null,
            Fingerprint = twin ? null : monitor.Fingerprint,
            DeviceName = monitor.DeviceName,
            Name = monitor.Name,
            X = monitor.Bounds.X,
            Y = monitor.Bounds.Y,
            Width = monitor.Bounds.Width,
            Height = monitor.Bounds.Height,
            Scale = monitor.Scale,
        };
    }

    /// <summary>
    /// The connected monitor that is <paramref name="remembered"/>, or null while it is away: the same device path, else
    /// the same monitor on another connection. Place and size decide only where Windows gives no identity: another
    /// monitor that slid into the empty place is not the remembered one.
    /// </summary>
    public static ConnectedMonitor? Find(RememberedMonitor remembered, IReadOnlyList<ConnectedMonitor> connected)
    {
        ArgumentNullException.ThrowIfNull(remembered);
        ArgumentNullException.ThrowIfNull(connected);
        if (!string.IsNullOrEmpty(remembered.Id)
            && connected.FirstOrDefault(m => m.Ids.Contains(remembered.Id, StringComparer.OrdinalIgnoreCase)) is { } same)
        {
            return same;
        }

        if (!string.IsNullOrEmpty(remembered.Fingerprint))
        {
            var moved = connected.Where(m => m.Fingerprint == remembered.Fingerprint).ToList();
            if (moved.Count > 0)
            {
                return moved.Count == 1 ? moved[0] : moved.FirstOrDefault(m => IsAt(remembered, m));
            }
        }

        return connected.FirstOrDefault(m => (m.Ids.Count == 0 || string.IsNullOrEmpty(remembered.Id)) && IsAt(remembered, m));
    }

    /// <summary>
    /// A short code for a monitor's EDID, the same on every connection. A hash, because the EDID holds the serial number
    /// and settings files get shared. Null when <paramref name="edid"/> isn't one.
    /// </summary>
    public static string? Fingerprint(ReadOnlySpan<byte> edid) =>
        Inventory.Edid.Parse(edid) is null ? null : Convert.ToHexString(SHA256.HashData(edid[..128]), 0, 8);

    /// <summary>True when nothing that matters for placing windows differs (a taskbar that moved doesn't).</summary>
    public static bool SameSet(IReadOnlyList<ConnectedMonitor> a, IReadOnlyList<ConnectedMonitor> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Count == b.Count && a.All(x => b.Any(y =>
            x.Bounds == y.Bounds && x.IsPrimary == y.IsPrimary && Math.Abs(x.Scale - y.Scale) < 0.001
            && x.Ids.SequenceEqual(y.Ids, StringComparer.OrdinalIgnoreCase)));
    }

    private static bool IsAt(RememberedMonitor remembered, ConnectedMonitor monitor) =>
        monitor.Bounds == new PixelRect(remembered.X, remembered.Y, remembered.Width, remembered.Height);
}
