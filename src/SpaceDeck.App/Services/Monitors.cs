using System.Globalization;
using System.Runtime.InteropServices;
using SpaceDeck.Core.Layout;
using CoreRect = SpaceDeck.Core.Screens.PixelRect;

namespace SpaceDeck.App.Services;

/// <summary>A connected monitor, in physical pixels.</summary>
/// <param name="DeviceName">Windows' device name (e.g. \\.\DISPLAY2). Windows may number the displays differently next time.</param>
public sealed record MonitorInfo(string DeviceName, string Label, PixelRect Bounds, PixelRect WorkArea, bool IsPrimary);

/// <summary>Lists monitors and their scaling. Labels use Windows' device numbers (usually, not always, those in Settings → Display).</summary>
public static class Monitors
{
    public static IReadOnlyList<MonitorInfo> All() => [.. Connected().Select(ToInfo)];

    /// <summary>
    /// Every connected monitor with its identity, left to right, read live from Windows (WinForms' Screen keeps a copy
    /// that can be old while displays change). Empty when there is none.
    /// </summary>
    public static IReadOnlyList<ConnectedMonitor> Connected()
    {
        var identities = MonitorIdentities.Read();
        var result = new List<ConnectedMonitor>();
        bool Add(IntPtr handle, IntPtr hdc, IntPtr rect, IntPtr data)
        {
            var info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoEx(handle, ref info))
            {
                var identity = identities.GetValueOrDefault(info.szDevice);
                result.Add(new ConnectedMonitor(
                    info.szDevice,
                    identity?.Paths ?? [],
                    identity?.Fingerprint,
                    identity?.Name,
                    ToCore(info.rcMonitor),
                    ToCore(info.rcWork),
                    ScaleOf(handle),
                    (info.dwFlags & MonitorInfoPrimary) != 0));
            }

            return true;
        }

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Add, IntPtr.Zero);
        return [.. result.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y)];
    }

    /// <summary>The sidebar's monitor, or the main one while it isn't connected (or none was chosen).</summary>
    public static MonitorInfo FindFor(SidebarSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ToInfo(SidebarMonitor.Resolve(settings.Monitor, settings.MonitorIdentity, Connected()));
    }

    /// <summary><see cref="FindFor"/>, and notes in the settings which monitor that is and its device name now.</summary>
    /// <param name="settingsChanged">True when the settings say something else than before: save them.</param>
    public static MonitorInfo FollowFor(SidebarSettings settings, out bool settingsChanged)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var choice = SidebarMonitor.Resolve(settings.Monitor, settings.MonitorIdentity, Connected());
        settingsChanged = choice.DeviceName != settings.Monitor || choice.Identity != settings.MonitorIdentity;
        settings.Monitor = choice.DeviceName;
        settings.MonitorIdentity = choice.Identity;
        return ToInfo(choice);
    }

    private static MonitorInfo ToInfo(SidebarMonitorChoice choice) => choice.Monitor is { } monitor ? ToInfo(monitor) : NoMonitor;

    // While Windows reports no display at all (a moment during a change): something to measure with, until the next look.
    private static readonly MonitorInfo NoMonitor = new("", "", new PixelRect(0, 0, 1024, 768), new PixelRect(0, 0, 1024, 768), true);

    private static MonitorInfo ToInfo(ConnectedMonitor monitor)
    {
        var name = PlacedWindows.DisplayNumber(monitor.DeviceName);
        var b = ToPixels(monitor.Bounds);
        var label = string.Create(CultureInfo.CurrentCulture, $"{name} · {b.Width}×{b.Height}{(monitor.IsPrimary ? " (main)" : "")}");
        return new MonitorInfo(monitor.DeviceName, label, b, ToPixels(monitor.WorkArea), monitor.IsPrimary);
    }

    private static PixelRect ToPixels(CoreRect r) => new((int)r.X, (int)r.Y, (int)r.Right, (int)r.Bottom);

    private static CoreRect ToCore(NativeRect r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    /// <summary>The monitor's current work area (without the taskbar and reserved bars), read live from Windows.</summary>
    public static PixelRect WorkAreaOf(MonitorInfo monitor)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        var info = new MonitorInfoNative { cbSize = Marshal.SizeOf<MonitorInfoNative>() };
        var handle = MonitorFromPoint(CenterOf(monitor), MonitorDefaultToNearest);
        return GetMonitorInfo(handle, ref info)
            ? new PixelRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom)
            : monitor.WorkArea;
    }

    /// <summary>The monitor's scale factor (1.0 = 100 %, 1.5 = 150 %).</summary>
    public static double ScaleOf(MonitorInfo monitor)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        return ScaleOf(MonitorFromPoint(CenterOf(monitor), MonitorDefaultToNearest));
    }

    private static double ScaleOf(IntPtr handle)
    {
        try
        {
            return GetDpiForMonitor(handle, MdtEffectiveDpi, out var dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 1.0;
        }
    }

    /// <summary>
    /// Each monitor's work area in the units of a window's Left and Top there:
    /// SpaceDeck is per-monitor DPI aware, so a window on a monitor counts its physical pixels divided by that monitor's
    /// scale.
    /// </summary>
    public static IEnumerable<CoreRect> WorkAreas()
    {
        foreach (var monitor in All())
        {
            var scale = ScaleOf(monitor);
            var area = monitor.WorkArea;
            yield return new CoreRect(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);
        }
    }

    private static Point CenterOf(MonitorInfo monitor) => new()
    {
        X = monitor.Bounds.Left + (monitor.Bounds.Width / 2),
        Y = monitor.Bounds.Top + (monitor.Bounds.Height / 2),
    };

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfoNative
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    private const uint MonitorInfoPrimary = 1;

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoEx(IntPtr hMonitor, ref MonitorInfoEx lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoNative lpmi);

    private const int MdtEffectiveDpi = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
