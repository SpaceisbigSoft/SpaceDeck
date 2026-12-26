using System.Text.Json.Serialization;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Layout;

/// <summary>Where a window belongs: its monitor, and its place there independent of that monitor's scaling.</summary>
public sealed record RememberedPlace
{
    public RememberedMonitor Monitor { get; init; } = new();

    /// <summary>From the monitor's left edge, in device-independent pixels (physical pixels / scale), like the rest.</summary>
    public double X { get; init; }

    public double Y { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    public bool Maximized { get; init; }

    /// <summary>False for a hand-edited or damaged place: it is ignored.</summary>
    [JsonIgnore]
    public bool IsUsable =>
        Monitor is { Scale: >= 0.5 and <= 10, Width: > 0, Height: > 0 } m && Width > 0 && Height > 0
        && new[] { m.X, m.Y, m.Width, m.Height, X, Y, Width, Height }.All(v => Math.Abs(v) < 1_000_000);

    /// <summary>
    /// The place in the units of a WPF window's Left, Top, Width and Height, as SpaceDeck up to 0.2.3 stores it. Still
    /// written beside this place, so going back to an older version keeps the window's position.
    /// </summary>
    public PixelRect ToWindowUnits() => new((Monitor.X / Monitor.Scale) + X, (Monitor.Y / Monitor.Scale) + Y, Width, Height);

    /// <summary>
    /// Whether the old-style position beside this place still says the same. If not, an older SpaceDeck moved the
    /// window since, and its position is the newer one.
    /// </summary>
    public bool Agrees(PixelRect windowUnits, bool maximized)
    {
        var mine = ToWindowUnits();
        return Maximized == maximized && Math.Abs(mine.X - windowUnits.X) < 1 && Math.Abs(mine.Y - windowUnits.Y) < 1
            && Math.Abs(mine.Width - windowUnits.Width) < 1 && Math.Abs(mine.Height - windowUnits.Height) < 1;
    }
}

/// <summary>A window as it is now, in physical pixels.</summary>
/// <param name="Normal">Its rectangle when not maximized.</param>
/// <param name="Shown">What it covers now (the whole monitor when maximized).</param>
public readonly record struct WindowSnapshot(PixelRect Normal, PixelRect Shown, bool Maximized, bool Minimized = false);

/// <summary>Where a window should go, in physical pixels.</summary>
public sealed record WindowTarget(PixelRect Normal, bool Maximized, ConnectedMonitor Monitor);

/// <summary>
/// Keeps one window on the monitor it belongs to. A window whose monitor is gone stays where it can be seen, and goes
/// back when the monitor returns, unless the user moved it meanwhile. Only decides: the app reads the monitors and the
/// window, and moves it.
/// </summary>
public sealed class WindowHome
{
    /// <summary>Smaller differences are rounding, not a move.</summary>
    private const double Tolerance = 2;

    /// <summary>How often a window that Windows moved after a display change is put right before it is left alone.</summary>
    private const int MaxCorrections = 2;

    private IReadOnlyList<ConnectedMonitor>? _monitors;
    private WindowSnapshot? _settled;
    private int _corrections;

    public WindowHome(RememberedPlace? home) => Home = home is { IsUsable: true } ? home : null;

    /// <summary>The place to save. Changes only when the user moves the window, never because a monitor went away.</summary>
    public RememberedPlace? Home { get; private set; }

    /// <summary>Where to open the window; null when nothing is remembered yet or there is no monitor.</summary>
    public WindowTarget? Start(IReadOnlyList<ConnectedMonitor> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (Home is null || monitors.Count == 0)
        {
            return null;
        }

        var target = MonitorMatch.Find(Home.Monitor, monitors) is { } monitor ? OnHome(Home, monitor, monitors) : WithoutHome(Home, monitors);
        Settle(monitors, Expected(target));
        return target;
    }

    /// <summary>
    /// Call after the window or the displays changed and things have settled. Remembers what the user did, and returns
    /// where to move the window when Windows left it in the wrong place (then call <see cref="Moved"/>).
    /// </summary>
    /// <param name="userMoved">The user dragged or resized the window since the last call.</param>
    /// <param name="displaysChanging">A display change or wake was a moment ago: Windows may still be moving windows.</param>
    public WindowTarget? Check(IReadOnlyList<ConnectedMonitor> monitors, WindowSnapshot now, bool userMoved, bool displaysChanging)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (monitors.Count == 0 || now.Minimized)
        {
            return null; // nothing settled: looked at again when it is restored
        }

        if (Home is null)
        {
            Remember(monitors, now);
            return null;
        }

        var home = MonitorMatch.Find(Home.Monitor, monitors);
        if (_monitors is null || _settled is not { } settled || !MonitorMatch.SameSet(_monitors, monitors))
        {
            _corrections = 0;
            if (userMoved && WindowPlacementRules.IsOnAMonitor(now.Shown, monitors.Select(m => m.WorkArea)))
            {
                Remember(monitors, now); // the user was quicker than us
                return null;
            }

            return Place(home, monitors, now);
        }

        if (IsNear(settled, now, monitors))
        {
            return null;
        }

        if (settled.Maximized != now.Maximized && !userMoved && IsOnlyMaximizeOrRestore(settled, now, monitors))
        {
            Home = Home with { Maximized = now.Maximized };
            Settle(monitors, now);
            return null;
        }

        if (displaysChanging && !userMoved)
        {
            if (_corrections++ < MaxCorrections)
            {
                return Place(home, monitors, now);
            }

            Settle(monitors, now); // something else insists on this place: leave it, but don't take it for the user's choice
            return null;
        }

        if (home is null && IsNear(settled.Normal.X, now.Normal.X) && IsNear(settled.Normal.Y, now.Normal.Y))
        {
            Settle(monitors, now); // only resized while its monitor is away: that doesn't make this its new monitor
            return null;
        }

        Remember(monitors, now);
        return null;
    }

    /// <summary>Tells what the window looks like after it was moved to a target (it may have its own smallest size).</summary>
    public void Moved(IReadOnlyList<ConnectedMonitor> monitors, WindowSnapshot now)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        Settle(monitors, now);
    }

    private WindowTarget? Place(ConnectedMonitor? home, IReadOnlyList<ConnectedMonitor> monitors, WindowSnapshot now)
    {
        WindowTarget target;
        if (home is not null)
        {
            target = OnHome(Home!, home, monitors);
            if (IsNear(Expected(target), now, monitors))
            {
                Settle(monitors, now);
                return null;
            }
        }
        else if (WindowPlacementRules.IsOnAMonitor(now.Shown, monitors.Select(m => m.WorkArea)))
        {
            Settle(monitors, now); // its monitor is away, but it can be seen: don't move it again
            return null;
        }
        else
        {
            target = OnMain(Home!, monitors);
        }

        Settle(monitors, Expected(target));
        return target;
    }

    private void Settle(IReadOnlyList<ConnectedMonitor> monitors, WindowSnapshot at)
    {
        _monitors = monitors;
        _settled = at;
    }

    private void Remember(IReadOnlyList<ConnectedMonitor> monitors, WindowSnapshot now)
    {
        Settle(monitors, now);
        var monitor = Under(now.Maximized ? now.Shown : now.Normal, monitors);

        // A maximized window can keep a normal place on another monitor; opening there would maximize it on that one.
        var normal = now.Maximized && Under(now.Normal, monitors) != monitor ? FitInto(now.Normal, monitor.WorkArea) : now.Normal;
        if (normal.Width <= 0 || normal.Height <= 0)
        {
            return;
        }

        Home = new RememberedPlace
        {
            Monitor = MonitorMatch.Remember(monitor, monitors),
            X = (normal.X - monitor.Bounds.X) / monitor.Scale,
            Y = (normal.Y - monitor.Bounds.Y) / monitor.Scale,
            Width = normal.Width / monitor.Scale,
            Height = normal.Height / monitor.Scale,
            Maximized = now.Maximized,
        };
    }

    private static WindowTarget OnHome(RememberedPlace home, ConnectedMonitor monitor, IReadOnlyList<ConnectedMonitor> monitors)
    {
        var rect = Scaled(home, monitor.Bounds.X, monitor.Bounds.Y, monitor.Scale);
        var unchanged = monitor.Bounds.Width == home.Monitor.Width && monitor.Bounds.Height == home.Monitor.Height
            && Math.Abs(monitor.Scale - home.Monitor.Scale) < 0.001;

        // The same monitor as before: exactly there, also when the user had it partly over an edge.
        return unchanged && WindowPlacementRules.IsOnAMonitor(rect, monitors.Select(m => m.WorkArea))
            ? new WindowTarget(rect, home.Maximized, monitor)
            : new WindowTarget(FitInto(rect, monitor.WorkArea), home.Maximized, monitor);
    }

    /// <summary>Opening while its monitor is away: the same spot of the desktop if a monitor shows it, else the main one.</summary>
    private static WindowTarget WithoutHome(RememberedPlace home, IReadOnlyList<ConnectedMonitor> monitors)
    {
        var there = Scaled(home, home.Monitor.X, home.Monitor.Y, home.Monitor.Scale);
        if (!WindowPlacementRules.IsOnAMonitor(there, monitors.Select(m => m.WorkArea)))
        {
            return OnMain(home, monitors);
        }

        var monitor = Under(there, monitors);
        var rect = Rounded(there.X, there.Y, home.Width * monitor.Scale, home.Height * monitor.Scale);
        return new WindowTarget(FitInto(rect, monitor.WorkArea), home.Maximized, monitor);
    }

    private static WindowTarget OnMain(RememberedPlace home, IReadOnlyList<ConnectedMonitor> monitors)
    {
        var main = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return new WindowTarget(FitInto(Scaled(home, main.Bounds.X, main.Bounds.Y, main.Scale), main.WorkArea), home.Maximized, main);
    }

    private static PixelRect Scaled(RememberedPlace place, double left, double top, double scale) =>
        Rounded(left + (place.X * scale), top + (place.Y * scale), place.Width * scale, place.Height * scale);

    private static PixelRect Rounded(double x, double y, double width, double height) =>
        new(Math.Round(x), Math.Round(y), Math.Round(width), Math.Round(height));

    private static PixelRect FitInto(PixelRect rect, PixelRect area)
    {
        var width = Math.Min(rect.Width, area.Width);
        var height = Math.Min(rect.Height, area.Height);
        return new PixelRect(
            Math.Clamp(rect.X, area.X, area.Right - width),
            Math.Clamp(rect.Y, area.Y, area.Bottom - height),
            width,
            height);
    }

    private static WindowSnapshot Expected(WindowTarget target) =>
        new(target.Normal, target.Maximized ? target.Monitor.Bounds : target.Normal, target.Maximized);

    /// <summary>The monitor that shows most of <paramref name="rect"/>, else the nearest one.</summary>
    private static ConnectedMonitor Under(PixelRect rect, IReadOnlyList<ConnectedMonitor> monitors)
    {
        var most = monitors.MaxBy(m => Overlap(rect, m.Bounds))!;
        return Overlap(rect, most.Bounds) > 0 ? most : monitors.MinBy(m => Distance(rect, m.Bounds))!;
    }

    private static double Overlap(PixelRect a, PixelRect b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    private static double Distance(PixelRect a, PixelRect b)
    {
        var across = Math.Max(0, Math.Max(a.X - b.Right, b.X - a.Right));
        var down = Math.Max(0, Math.Max(a.Y - b.Bottom, b.Y - a.Bottom));
        return (across * across) + (down * down);
    }

    private static bool IsNear(WindowSnapshot a, WindowSnapshot b, IReadOnlyList<ConnectedMonitor> monitors)
    {
        if (a.Maximized != b.Maximized)
        {
            return false;
        }

        // Maximized: only the monitor counts; the normal place behind it can't be seen.
        return a.Maximized ? Under(a.Shown, monitors) == Under(b.Shown, monitors) : IsNear(a.Normal, b.Normal);
    }

    /// <summary>Maximized or restored on the spot (F11, double-click): the window belongs where it did before.</summary>
    private static bool IsOnlyMaximizeOrRestore(WindowSnapshot before, WindowSnapshot now, IReadOnlyList<ConnectedMonitor> monitors) =>
        now.Maximized ? Under(before.Shown, monitors) == Under(now.Shown, monitors) : IsNear(before.Normal, now.Normal);

    private static bool IsNear(PixelRect a, PixelRect b) =>
        IsNear(a.X, b.X) && IsNear(a.Y, b.Y) && IsNear(a.Width, b.Width) && IsNear(a.Height, b.Height);

    private static bool IsNear(double a, double b) => Math.Abs(a - b) <= Tolerance;
}
