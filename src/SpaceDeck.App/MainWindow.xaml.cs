using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Layout;

namespace SpaceDeck.App;

public partial class MainWindow : Window
{
    /// <summary>The new look's menu shows icons only when there is little room; the classic one can't.</summary>
    private const double NewLookMinWidth = 768;
    private const double MinWidthInClassic = 960;

    private readonly MainViewModel _viewModel;
    private readonly AppSettings _settings;
    private readonly TrayService _tray;
    private readonly WindowReturn _return;
    private WindowState _lastShownState = WindowState.Normal;

    private const int WmSysCommand = 0x0112;
    private const int ScClose = 0xF060;

    /// <summary>Somebody closed the window: its button, Alt+F4, its menu or the taskbar. An installer only sends WM_CLOSE.</summary>
    private bool _closedByUser;

    private bool _isAsking;

    public MainWindow(MainViewModel viewModel, AppSettings settings, TrayService tray)
    {
        _viewModel = viewModel;
        _settings = settings;
        _tray = tray;
        InitializeComponent();
        DataContext = viewModel;
        Appearance.Attach(this, minWidth: () => Themes.SkinManager.NewLook ? NewLookMinWidth : MinWidthInClassic);

        // Kept in the settings as it changes; written to disk when SpaceDeck exits (or Windows signs out).
        _return = new WindowReturn(this, settings.MainWindowPlacement?.CurrentPlace());
        _return.Changed += place => (_settings.MainWindowPlacement ??= new WindowPlacement()).Set(place);
        if (!_return.Opened)
        {
            RestorePlacement();
        }

        // Pages that poll pause while the window is hidden in the tray (or was never shown: started with Windows).
        _viewModel.SetWindowShown(false);
        IsVisibleChanged += (_, e) => _viewModel.SetWindowShown(e.NewValue is true);
        Activated += (_, _) => _viewModel.LookForFanControl(); // perhaps just started
    }

    // Re-read FanControl's saved configs each time the picker opens, so new configs show up without a restart.
    private void FanProfiles_DropDownOpened(object? sender, EventArgs e) => _viewModel.RefreshFanProfiles();

    /// <summary>Ctrl+1–9 opens that dashboard tab; Ctrl+Z and Ctrl+Y undo and redo while a layout is being edited.</summary>
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control
            && e.Key is >= System.Windows.Input.Key.D1 and <= System.Windows.Input.Key.D9)
        {
            e.Handled = _viewModel.ShowDashboard(e.Key - System.Windows.Input.Key.D1);
        }
        else if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control
            && e.Key is System.Windows.Input.Key.Z or System.Windows.Input.Key.Y
            && _viewModel.SelectedNav?.Page is DashboardViewModel { IsEditing: true } dashboards
            && System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase) // text has its own undo
        {
            (e.Key == System.Windows.Input.Key.Z ? dashboards.UndoCommand : dashboards.RedoCommand).Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var byUser = _closedByUser;
        _closedByUser = false;
        switch (WindowClosing.Decide(AppLifetime.IsExiting || AppLifetime.IsInstallerOpening, _settings.CloseToTray, _settings.CloseAnswered, byUser, IsVisible, AppMode.IsReplay))
        {
            case CloseAction.Tray:
                // Keep running in the tray (alerts keep working). Exit from the tray menu.
                e.Cancel = true;
                HideToTray();
                return;
            case CloseAction.Ask:
                // Not in here: whatever ends SpaceDeck while the question is open must find a window that isn't closing already.
                e.Cancel = true;
                Dispatcher.BeginInvoke(AskAboutClosing);
                return;
        }

        RememberPlacement();
        AppLifetime.IsExiting = true;
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnMessage);
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmSysCommand && (wParam.ToInt64() & 0xFFF0) == ScClose)
        {
            _closedByUser = true; // Windows sends WM_CLOSE next
        }

        return IntPtr.Zero;
    }

    /// <summary>Goes on in the tray or ends, as answered; without an answer the window stays open and the next close asks again.</summary>
    private void AskAboutClosing()
    {
        if (_isAsking || AppLifetime.IsExiting || AppLifetime.IsInstallerOpening)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            RestoreFromTray(); // closed from the taskbar: the question belongs to a window that can be seen
        }

        var question = new CloseQuestionWindow(offerStart: !AppLifetime.StartsWithWindows) { Owner = this };
        _isAsking = true;
        try
        {
            question.ShowDialog();
        }
        finally
        {
            _isAsking = false;
        }

        if (AppLifetime.IsExiting || AppLifetime.IsInstallerOpening || question.KeepRunning is not { } keepRunning)
        {
            return;
        }

        var settings = _viewModel.TraySettings;
        settings.CloseToTray = keepRunning;
        if (question.StartWithWindows)
        {
            settings.StartWithWindows = true;
            if (settings.StartupStatus is { } problem)
            {
                MessageBox.Show(this, problem, "SpaceDeck", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        if (keepRunning)
        {
            HideToTray();
        }
        else
        {
            AppLifetime.IsExiting = true;
            Close();
        }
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
        }

        if (WindowState == WindowState.Minimized && _settings.MinimizeToTray)
        {
            HideToTray();
        }
    }

    /// <summary>Brings the saved place up to date now (closing, or Windows is signing out).</summary>
    public void RememberPlacement() => _return.Update();

    // A place saved by 0.2.3 or older (without its monitor): used if it's still on a monitor (monitors change),
    // otherwise the XAML default (centred).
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
        if (WindowPlacementRules.IsOnAMonitor(new SpaceDeck.Core.Screens.PixelRect(saved.Left, saved.Top, saved.Width, saved.Height), Monitors.WorkAreas()))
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

    private void HideToTray()
    {
        RememberPlacement();
        Hide();
        if (!_settings.TrayHintShown)
        {
            _settings.TrayHintShown = true;
            _settings.Save();
            _tray.Notify("SpaceDeck is still running", "It's in the tray, watching your sensors. Right-click the icon to open or exit.", critical: false);
        }
    }
}
