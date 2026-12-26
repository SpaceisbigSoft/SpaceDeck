using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceDeck.Core.Layout;
using CoreRect = SpaceDeck.Core.Screens.PixelRect;

namespace SpaceDeck.App.Services;

/// <summary>
/// Opens a window on the monitor it belongs to and brings it back there after a monitor was switched off or unplugged,
/// after sleep, or after a change of scaling. <see cref="WindowHome"/> decides; this reads and moves the window, in
/// physical pixels, because WPF's Left and Top mean something else on every monitor with another scaling.
/// </summary>
public sealed class WindowReturn
{
    /// <summary>Display changes come in bursts and Windows moves windows itself: look once it is quiet.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(800);

    /// <summary>For this long after a display change, a move nobody made with the mouse is taken for Windows' own.</summary>
    private static readonly TimeSpan DisplaysChangingFor = TimeSpan.FromSeconds(5);

    /// <summary>The same after opening, when WPF may still adjust the window to its monitor's scaling.</summary>
    private static readonly TimeSpan OpeningFor = TimeSpan.FromSeconds(2);

    private readonly Window _window;
    private readonly WindowHome _home;
    private readonly DispatcherTimer _timer;
    private IntPtr _hwnd;
    private bool _dragging;
    private bool _userMoved;
    private bool _moving;
    private NativeRect _dragStart;
    private long _changingUntil;

    /// <summary>Call from the window's constructor, before it has a handle.</summary>
    public WindowReturn(Window window, RememberedPlace? place)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
        _home = new WindowHome(place);
        _timer = new DispatcherTimer { Interval = SettleDelay };
        _timer.Tick += (_, _) => Check();

        if (_home.Start(Monitors.Connected()) is { } target)
        {
            // Close enough for WPF to create the window with; exact once it exists.
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = target.Normal.X / target.Monitor.Scale;
            window.Top = target.Normal.Y / target.Monitor.Scale;
            window.Width = target.Normal.Width / target.Monitor.Scale;
            window.Height = target.Normal.Height / target.Monitor.Scale;
            Opened = true;
        }

        window.SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            ExpectChanges(OpeningFor);
            if (_home.Start(Monitors.Connected()) is { } place) // again: a window that starts in the tray gets here much later
            {
                Move(place);
            }
        };
        window.LocationChanged += (_, _) => Schedule();
        window.SizeChanged += (_, _) => Schedule();
        window.StateChanged += (_, _) => Schedule();
        window.IsVisibleChanged += (_, _) => Schedule();
        window.Closed += (_, _) => _timer.Stop();
    }

    /// <summary>The window was given its remembered place. False: nothing is remembered yet, place it the old way.</summary>
    public bool Opened { get; }

    /// <summary>Raised when the place to save has changed.</summary>
    public event Action<RememberedPlace>? Changed;

    /// <summary>Looks now instead of after the delay: the window is about to close or hide.</summary>
    public void Update()
    {
        if (_hwnd != IntPtr.Zero)
        {
            Check();
        }
    }

    private void ExpectChanges(TimeSpan duration)
    {
        _changingUntil = Math.Max(_changingUntil, Environment.TickCount64 + (long)duration.TotalMilliseconds);
        Schedule();
    }

    private void Schedule()
    {
        if (_hwnd == IntPtr.Zero || _moving)
        {
            return;
        }

        _timer.Stop();
        _timer.Start();
    }

    private void Check()
    {
        _timer.Stop();
        if (_dragging || !IsWindow(_hwnd))
        {
            return; // looked at when the mouse button goes up
        }

        // WPF maximizes a hidden window only once it shows; until then it can't be moved to another monitor.
        if (!_window.IsVisible && (IsZoomed(_hwnd) || _home.Home is { Maximized: true }))
        {
            return;
        }

        var before = _home.Home;
        var target = _home.Check(Monitors.Connected(), Snapshot(), _userMoved, Environment.TickCount64 < _changingUntil);
        _userMoved = false;
        if (_home.Home is { } home && home != before)
        {
            Changed?.Invoke(home);
        }

        if (target is not null)
        {
            Move(target);
            _home.Moved(Monitors.Connected(), Snapshot());
        }
    }

    private WindowSnapshot Snapshot()
    {
        GetWindowRect(_hwnd, out var rect);
        var shown = ToCore(rect);
        if (!IsZoomed(_hwnd))
        {
            return new WindowSnapshot(shown, shown, Maximized: false, IsIconic(_hwnd));
        }

        // Windows' record of the place behind a maximized window; WPF gives it in this window's units.
        var normal = _window.RestoreBounds;
        var scale = VisualTreeHelper.GetDpi(_window).DpiScaleX;
        return normal.IsEmpty
            ? new WindowSnapshot(shown, shown, Maximized: true)
            : new WindowSnapshot(new CoreRect(normal.X * scale, normal.Y * scale, normal.Width * scale, normal.Height * scale), shown, Maximized: true);
    }

    private void Move(WindowTarget target)
    {
        _moving = true;
        try
        {
            // A maximized window maximizes on the monitor of its normal place, so it has to go there first.
            _window.WindowState = WindowState.Normal;

            // Crossing to a monitor with another scaling resizes the window during the first call: set the size again.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var to = target.Normal;
                SetWindowPos(_hwnd, IntPtr.Zero, (int)to.X, (int)to.Y, (int)to.Width, (int)to.Height, SwpNoZOrder | SwpNoOwnerZOrder | SwpNoActivate);
                if (GetWindowRect(_hwnd, out var now) && ToCore(now) == to)
                {
                    break;
                }
            }

            if (target.Maximized)
            {
                _window.WindowState = WindowState.Maximized;
            }
        }
        finally
        {
            _moving = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case DisplayMessages.DisplayChange:
                ExpectChanges(DisplaysChangingFor); // plugged, unplugged, resolution or scaling
                break;
            case DisplayMessages.PowerBroadcast when DisplayMessages.IsResume(wParam):
                ExpectChanges(DisplaysChangingFor); // monitors come back one after the other, each with a display change
                break;
            case DisplayMessages.DpiChanged:
                Schedule(); // also sent when the user drags it to another monitor
                break;
            case WmEnterSizeMove:
                _dragging = true;
                GetWindowRect(hwnd, out _dragStart);
                break;
            case WmExitSizeMove:
                _dragging = false;
                _userMoved |= GetWindowRect(hwnd, out var end) && ToCore(end) != ToCore(_dragStart); // a mere click isn't a move
                Schedule();
                break;
        }

        return IntPtr.Zero;
    }

    private static CoreRect ToCore(NativeRect r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}

/// <summary>The window messages that say the displays may have changed.</summary>
internal static class DisplayMessages
{
    public const int DisplayChange = 0x007E; // WM_DISPLAYCHANGE
    public const int DpiChanged = 0x02E0; // WM_DPICHANGED
    public const int PowerBroadcast = 0x0218; // WM_POWERBROADCAST

    /// <summary>PBT_APMRESUMESUSPEND (woken by the user) or PBT_APMRESUMEAUTOMATIC (any wake).</summary>
    public static bool IsResume(IntPtr wParam) => wParam.ToInt64() is 0x7 or 0x12;
}
