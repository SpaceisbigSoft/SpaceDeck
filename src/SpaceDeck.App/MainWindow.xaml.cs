using System.ComponentModel;
using System.Windows;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly AppSettings _settings;
    private readonly TrayService _tray;
    private WindowState _lastShownState = WindowState.Normal;

    public MainWindow(MainViewModel viewModel, AppSettings settings, TrayService tray)
    {
        _viewModel = viewModel;
        _settings = settings;
        _tray = tray;
        InitializeComponent();
        DataContext = viewModel;
        Appearance.Attach(this);
        RestorePlacement();

        // Kept in the settings as it changes; written to disk when SpaceDeck exits (or Windows signs out).
        LocationChanged += (_, _) => RememberPlacement();
        SizeChanged += (_, _) => RememberPlacement();

        // Pages that poll pause while the window is hidden in the tray (or was never shown: started with Windows).
        _viewModel.SetWindowShown(false);
        IsVisibleChanged += (_, e) => _viewModel.SetWindowShown(e.NewValue is true);
    }

    // Re-read FanControl's saved configs each time the picker opens, so new configs show up without a restart.
    private void FanProfiles_DropDownOpened(object? sender, EventArgs e) => _viewModel.RefreshFanProfiles();

    /// <summary>Ctrl+1–9 opens that dashboard tab.</summary>
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control
            && e.Key is >= System.Windows.Input.Key.D1 and <= System.Windows.Input.Key.D9)
        {
            e.Handled = _viewModel.ShowDashboard(e.Key - System.Windows.Input.Key.D1);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AppLifetime.IsExiting && _settings.CloseToTray)
        {
            // Keep running in the tray (alerts keep working). Exit from the tray menu.
            e.Cancel = true;
            HideToTray();
            return;
        }

        AppLifetime.IsExiting = true;
        base.OnClosing(e);
    }

    /// <summary>Shows the window again from the tray, as it was (maximized stays maximized).</summary>
    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _lastShownState;
        }

        Activate();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized)
        {
            _lastShownState = WindowState;
            RememberPlacement();
        }

        if (WindowState == WindowState.Minimized && _settings.MinimizeToTray)
        {
            HideToTray();
        }
    }

    // The saved place and size, if it's still on a monitor (monitors change); otherwise the XAML default (centred).
    private void RestorePlacement()
    {
        if (_settings.MainWindowPlacement is not { } placement)
        {
            return;
        }

        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var saved = new Rect(
            placement.Left,
            placement.Top,
            Math.Clamp(placement.Width, MinWidth, Math.Max(MinWidth, screen.Width)),
            Math.Clamp(placement.Height, MinHeight, Math.Max(MinHeight, screen.Height)));
        if (WindowPlacementRules.IsOnAMonitor(new SpaceDeck.Core.Screens.PixelRect(saved.Left, saved.Top, saved.Width, saved.Height), MonitorWorkAreas()))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = saved.Left;
            Top = saved.Top;
            Width = saved.Width;
            Height = saved.Height;
        }

        if (placement.Maximized)
        {
            // Maximize on the monitor the window was on, once it exists there.
            SourceInitialized += (_, _) => WindowState = WindowState.Maximized;
        }
    }

    /// <summary>
    /// Each monitor's work area in the units of a window's <see cref="Window.Left"/> and <see cref="Window.Top"/> there:
    /// SpaceDeck is per-monitor DPI aware, so a window on a monitor counts its physical pixels divided by that monitor's
    /// scale.
    /// </summary>
    private static IEnumerable<SpaceDeck.Core.Screens.PixelRect> MonitorWorkAreas()
    {
        foreach (var monitor in Monitors.All())
        {
            var scale = Monitors.ScaleOf(monitor);
            var area = monitor.WorkArea;
            yield return new SpaceDeck.Core.Screens.PixelRect(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);
        }
    }

    // The normal bounds, from Windows' own record of them (RestoreBounds reads GetWindowPlacement), so a move or resize
    // reported during a maximize, before WindowState says Maximized, can't store the maximized rectangle as the normal
    // one. Nothing while minimized or before the window first shows.
    private void RememberPlacement()
    {
        if (!IsLoaded || WindowState == WindowState.Minimized)
        {
            return;
        }

        var bounds = RestoreBounds;
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var placement = _settings.MainWindowPlacement ??= new WindowPlacement();
        placement.Left = bounds.Left;
        placement.Top = bounds.Top;
        placement.Width = bounds.Width;
        placement.Height = bounds.Height;
        placement.Maximized = WindowState == WindowState.Maximized;
    }

    private void HideToTray()
    {
        Hide();
        if (!_settings.TrayHintShown)
        {
            _settings.TrayHintShown = true;
            _settings.Save();
            _tray.Notify("SpaceDeck is still running", "It's in the tray, watching your sensors. Right-click the icon to open or exit.", critical: false);
        }
    }
}
