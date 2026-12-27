using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Status;
using SpaceDeck.Core.Storage;
using SpaceDeck.Integrations.FanControl;

namespace SpaceDeck.App;

public partial class App : Application
{
    /// <summary>Held while this (normal, non-replay) instance runs; one per Windows session.</summary>
    private const string InstanceMutexName = @"Local\SpaceDeck.App";

    /// <summary>Set by a second start to ask the running instance to show its window.</summary>
    private const string ShowEventName = @"Local\SpaceDeck.App.Show";

    /// <summary>ASFW_ANY: any process may take the foreground (lets the running instance bring its window to the front).</summary>
    private const uint AllowAnyProcess = uint.MaxValue;

    private ServiceProvider? _services;
    private ReplayHost? _replay;
    private Mutex? _instanceMutex;
    private bool _ownsInstanceMutex;
    private EventWaitHandle? _showRequested;
    private RegisteredWaitHandle? _showWait;

    /// <summary>False until startup got to its end.</summary>
    private bool _started;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Last-resort safety net: log, tell the user, keep running.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogCrash(args.Exception);
            args.SetObserved();
        };

        try
        {
            StartApp(e);
            _started = true;
        }
        catch (Exception ex)
        {
            StartupFailed(ex);
        }
    }

    /// <summary>
    /// Without this, the safety net would keep a half-started app running without a window, and every later start would
    /// hand over to it and show nothing either.
    /// </summary>
    private void StartupFailed(Exception exception)
    {
        _errorShowing = true; // no second box from whatever is half there
        var path = LogCrash(exception);
        AppLifetime.IsExiting = true;
        var answer = MessageBox.Show(
            $"SpaceDeck couldn't start. Restart the PC and try again; if that doesn't help, install SpaceDeck again (your settings stay).\n\nFor a report, the details are in {path}:\n{exception.Message}\n\nOpen the folder with SpaceDeck's settings and this file?",
            "SpaceDeck",
            MessageBoxButton.YesNo,
            MessageBoxImage.Error);
        if (answer == MessageBoxResult.Yes)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppSettings.Directory) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                // The message named the folder.
            }
        }

        Shutdown(1);
    }

    private void StartApp(StartupEventArgs e)
    {
        AppMode.Parse(e.Args);
        // The previous instance must have exited (and saved) before a restore replaces its files; if it hasn't,
        // the restore stays staged for the next start.
        var previousGone = WaitForPreviousInstance();

        // One normal instance per user session: a second one would run its own automation (switching FanControl against
        // the first), notify every alert twice and overwrite the first one's settings. It shows the running one instead
        // and exits, before a staged restore could be applied. Replays are separate by design.
        if (!AppMode.IsReplay && !AcquireSingleInstance(showOther: !e.Args.Contains(AppLifetime.TrayArgument, StringComparer.OrdinalIgnoreCase)))
        {
            Shutdown();
            return;
        }

        // First start after the rename from SensorDeck: bring the old settings, dashboards and start-with-Windows entry over.
        if (!AppMode.IsReplay)
        {
            LegacyMigration.Run();
        }

        // Restarted after a restore and the previous instance took longer than the wait above, but has let go of the
        // instance name by now: it is all but gone, so give it a moment more and apply the restore after all.
        if (!previousGone && !AppMode.IsReplay)
        {
            previousGone = WaitForPreviousInstance();
        }

        // Memory part numbers come from WMI, which can be slow: read them off the UI thread before a RAM tile needs them
        // (a tile that asks first waits for this same query, never a second one).
        _ = Task.Run(() => MemoryModules.All);

        // Before anything can change them, a staged restore included.
        if (!AppMode.IsReplay
            && LayoutCopy.BeforeFirstStart(AppSettings.Directory, typeof(App).Assembly.GetName().Version ?? new Version(0, 0), BackupService.WithoutSecrets) is { } copyProblem)
        {
            StorageNotices.Shared.Report("layout copy", copyProblem);
        }

        var restoreMessage = AppMode.IsReplay || !previousGone ? null : BackupService.ApplyPendingRestore();

        var settings = AppSettings.Load();
        if (AppMode.IsReplay)
        {
            settings.NewLook &= settings.SetupCompleted; // a replay's first start isn't a new install: as before
            settings.SetupCompleted = true; // a replay has nothing to set up
        }
        else
        {
            AppLifetime.KeepStartWithWindows(settings);
        }

        // Skin first: converters and views resolve "Skin.*" resources as soon as they're created.
        ChosenLook.Start(settings);

        Appearance.Set(settings.UiScale, settings.ClockFormat);

        var services = new ServiceCollection();
        services.AddSingleton(settings);
        services.AddSingleton<SensorCustomizationService>();
        services.AddSingleton<SensorLinker>();
        services.AddSingleton(_ => new CollectorClient(AppMode.PipeName));
        services.AddSingleton<ReplayRecorder>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<SensorStore>();
        services.AddSingleton<FanProfileService>();
        services.AddSingleton(new DashboardRepository(Path.Combine(AppSettings.Directory, "dashboards")));
        services.AddSingleton<DialogService>();
        services.AddSingleton<TrayService>();
        services.AddSingleton<AlertService>();
        services.AddSingleton<GlobalHotkeyService>();
        services.AddSingleton<NtfyService>();
        services.AddSingleton<SpaceDeck.App.Remote.RemoteServer>();
        services.AddSingleton<RemoteSettingsViewModel>();
        services.AddSingleton<SidebarService>();
        services.AddSingleton<SidebarSettingsViewModel>();
        services.AddSingleton<RecordingService>();
        services.AddSingleton<RecordingsViewModel>();
        services.AddSingleton<StabilityViewModel>();
        services.AddSingleton<HistoryLoader>();
        services.AddSingleton<HistoryMarks>();
        services.AddSingleton<AutomationService>();
        services.AddSingleton<AutomationViewModel>();
        services.AddSingleton<AlertsViewModel>();
        services.AddSingleton<TrayReadout>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<StatusLineService>();
        services.AddSingleton<CoolerScreenService>();
        services.AddSingleton<CoolerRestartViewModel>();
        services.AddSingleton<SensorsViewModel>();
        services.AddSingleton<VoltagesViewModel>();
        services.AddSingleton<FansViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<DiagnosticsViewModel>();
        services.AddSingleton<AboutViewModel>();
        services.AddSingleton<FanProfilesViewModel>();
        services.AddSingleton<ScreensPageViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();

        // Build the UI first (the store subscribes to the client), then start connecting.
        // Alerts and the tray readout watch the store from the first reading on, whichever page is open.
        var sensorStore = _services.GetRequiredService<SensorStore>();
        FanScale.Initialize(settings, _services.GetRequiredService<FanProfileService>(), id => sensorStore.SensorsById.GetValueOrDefault(id));
        PowerScale.Initialize(settings);
        BarPeakScale.Initialize(settings);
        BarLearning.Attach(sensorStore);
        ReadingStates.Attach(sensorStore);
        _services.GetRequiredService<AlertService>();
        _services.GetRequiredService<TrayReadout>();
        // Applies restored collector settings once connected, or says why the collector refused them.
        _services.GetRequiredService<BackupService>().CollectorRestoreRefused += message =>
            Dispatcher.BeginInvoke(() => MessageBox.Show(LookWords.Of(message), "SpaceDeck", MessageBoxButton.OK, MessageBoxImage.Warning));

        if (AppMode.IsReplay)
        {
            _replay = new ReplayHost();
            if (!_replay.Start(out var replayError))
            {
                MessageBox.Show(LookWords.Of($"Couldn't start the replay of {AppMode.ReplayName}.\n\n{replayError}"), "SpaceDeck", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }

            // Only that process may answer on this window's replay pipe (another program could create the name first).
            if (_replay.ProcessId is { } replayProcessId)
            {
                _services.GetRequiredService<CollectorClient>().TrustServerProcess(replayProcessId);
            }
        }

        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;
        var pages = _services.GetRequiredService<MainViewModel>();
        ActiveWarningsTile.Attach(
            _services.GetRequiredService<StatusLineService>(),
            action =>
            {
                pages.RunStatusActionCommand.Execute(action);
                if (action.LeadsToAPage)
                {
                    window.RestoreFromTray(); // the tile can be on the sidebar or in a window of its own
                }
            },
            sensor => _services.GetRequiredService<SensorsViewModel>().EditLimitCommand.Execute(sensor),
            _services.GetRequiredService<AlertsViewModel>().LimitsWithoutSensor);
        _services.GetRequiredService<DialogService>().Attach(
            sensor => _services.GetRequiredService<SensorsViewModel>().EditLimitCommand.Execute(sensor),
            sensor =>
            {
                pages.RunStatusActionCommand.Execute(new StatusAction(StatusActionKind.ShowGraph, "", sensor.Id));
                window.RestoreFromTray(); // the dashboard can be in a window of its own
            });
        if (AppMode.IsReplay)
        {
            window.Title = $"SpaceDeck — replay of {AppMode.ReplayName}";
        }

        // Started with Windows: stay in the tray until the user opens the window.
        if (!e.Args.Contains(AppLifetime.TrayArgument, StringComparer.OrdinalIgnoreCase))
        {
            window.Show();
        }

        _services.GetRequiredService<DashboardViewModel>().RestoreWindows();

        // Cooler screens draw only once turned on in Settings, and only while the collector is connected.
        _services.GetRequiredService<CoolerScreenService>();

        // Signing out / shutting down Windows: a real exit (not close-to-tray); keep dashboard windows for next time.
        SessionEnding += (_, _) =>
        {
            AppLifetime.IsExiting = true;
            _services.GetRequiredService<DashboardViewModel>().SaveNudges();
            _services.GetRequiredService<DialogService>().SaveDashboardWindowsForExit();
            window.RememberPlacement();
            settings.Save();
        };
        _services.GetRequiredService<CollectorClient>().Start();
        var tray = _services.GetRequiredService<TrayService>();
        var dialogs = _services.GetRequiredService<DialogService>();
        tray.ClickThroughToggled += dialogs.ToggleClickThrough;
        tray.IsClickThrough = () => dialogs.AnyClickThrough;
        var sidebar = _services.GetRequiredService<SidebarService>();
        tray.SidebarToggled += () => sidebar.SetEnabled(!sidebar.Settings.Enabled);
        tray.IsSidebarOn = () => sidebar.IsOpen;
        if (!AppMode.IsReplay)
        {
            var fans = _services.GetRequiredService<FanProfileService>();
            tray.GetFanProfiles = () =>
            {
                fans.Refresh();
                return (fans.Configs.Select(c => c.Name).ToList(), fans.LastProfile);
            };
            tray.FanProfilePicked += async name =>
            {
                var result = await fans.SwitchAsync(name);
                if (!result.IsDone)
                {
                    tray.Notify("Fan profile", result.Message, critical: false);
                }
            };
        }

        sidebar.Apply();

        // A replay window only shows recorded data: nothing that acts on this PC or reaches other devices.
        if (!AppMode.IsReplay)
        {
            _services.GetRequiredService<AutomationService>().Start();
            _services.GetRequiredService<GlobalHotkeyService>().Start();
            _ = _services.GetRequiredService<SpaceDeck.App.Remote.RemoteServer>().ApplyAsync(); // starts only if turned on
            UpdateService.CleanUpDownloads(); // installers from earlier updates
            _services.GetRequiredService<UpdateService>().StartAutomaticCheck();
        }

        if (restoreMessage is not null)
        {
            Dispatcher.BeginInvoke(() => MessageBox.Show(restoreMessage, "SpaceDeck", MessageBoxButton.OK,
                restoreMessage.StartsWith("Restored", StringComparison.Ordinal) ? MessageBoxImage.Information : MessageBoxImage.Warning));
        }
    }

    /// <summary>
    /// True when this is the only normal instance in this Windows session. Otherwise asks the running one to show its
    /// window (unless <paramref name="showOther"/> is false, e.g. started with Windows into the tray) and returns false.
    /// </summary>
    private bool AcquireSingleInstance(bool showOther)
    {
        try
        {
            _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);

            // Restarting after a restore (--wait-for): the previous instance may still be closing. It lets go of the
            // name when it exits, so wait for that instead of handing over to an instance that is going away.
            _ownsInstanceMutex = createdNew || (AppMode.WaitForProcessId is not null && TakeOverFromExitingInstance(_instanceMutex));
            _showRequested = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            if (!_ownsInstanceMutex)
            {
                if (showOther)
                {
                    _ = AllowSetForegroundWindow(AllowAnyProcess);
                    _showRequested.Set();
                }

                return false;
            }

            // A later start asks for the window: shown on the UI thread, the same way as the tray's "Open SpaceDeck".
            _showWait = ThreadPool.RegisterWaitForSingleObject(
                _showRequested, (_, _) => Dispatcher.BeginInvoke(new Action(ShowForOtherStart)), null, Timeout.Infinite, executeOnlyOnce: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            // Another program holds the name with an ACL we can't open: run anyway rather than refuse to start.
            return true;
        }
    }

    /// <summary>Waits for the exiting instance to release the instance mutex; true once this one owns it.</summary>
    private static bool TakeOverFromExitingInstance(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.FromSeconds(30));
        }
        catch (AbandonedMutexException)
        {
            return true; // it exited without releasing it: ours now
        }
    }

    private void ShowForOtherStart()
    {
        if (!AppLifetime.IsExiting && MainWindow is global::SpaceDeck.App.MainWindow main)
        {
            main.RestoreFromTray();
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);

    /// <summary>After "restore from backup" the new instance starts before the old one has exited and saved.</summary>
    private static bool WaitForPreviousInstance()
    {
        if (AppMode.WaitForProcessId is not { } pid)
        {
            return true;
        }

        try
        {
            using var previous = System.Diagnostics.Process.GetProcessById(pid);
            return previous.WaitForExit(TimeSpan.FromSeconds(20));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return true; // already gone
        }
    }

    /// <summary>An error box is open: further errors are only logged (the box's message loop keeps rendering, so an error
    /// in drawing would otherwise open a new box at every repaint — 2026-12-05, a stack of them).</summary>
    private static bool _errorShowing;

    private static string? _lastErrorShown;
    private static DateTime _lastErrorShownUtc = DateTime.MinValue;

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var path = LogCrash(e.Exception);
        e.Handled = true;
        if (_drawingStopped)
        {
            return; // SpaceDeck is ending
        }

        if (IsDrawingStopped(e.Exception))
        {
            _drawingStopped = true;
            ((App)Current).RestartToDraw();
            return;
        }

        // One box at a time, and the same error at most once a minute; every one is still in the log.
        var message = e.Exception.Message;
        if (_errorShowing || (message == _lastErrorShown && DateTime.UtcNow - _lastErrorShownUtc < TimeSpan.FromMinutes(1)))
        {
            return;
        }

        _errorShowing = true;
        try
        {
            MessageBox.Show(
                $"Something went wrong in SpaceDeck, and what you did last may not have worked. SpaceDeck keeps running. If this comes back, close it and start it again.\n\nFor a report, the details are in {path}:\n{message}",
                "SpaceDeck",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _errorShowing = false;
            _lastErrorShown = message;
            _lastErrorShownUtc = DateTime.UtcNow;
        }
    }

    /// <summary>UCEERR_RENDERTHREADFAILURE: Windows' part of the drawing has ended (a graphics driver that crashed, no video memory).</summary>
    private const int RenderThreadFailure = unchecked((int)0x88980406);

    /// <summary>So soon after a start a restart would likely fail the same way, again and again.</summary>
    private static readonly TimeSpan TooSoonToRestart = TimeSpan.FromMinutes(5);

    private static bool _drawingStopped;
    private static Timer? _endAnyway;

    internal static bool IsDrawingStopped(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception.HResult == RenderThreadFailure)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Nothing is drawn any more until SpaceDeck starts again, so it does that itself: everything is saved, and the new one
    /// waits for this one to end.
    /// </summary>
    private void RestartToDraw()
    {
        _endAnyway = new Timer(_ => Environment.Exit(1), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        var endsAnyway = AppLifetime.IsExiting || AppLifetime.IsInstallerOpening;
        SaveEverything(); // first: closing windows may fail as well
        if (endsAnyway)
        {
            // Tray Exit, an update or Windows shutting down: neither a new SpaceDeck nor a question, only an end that is sure to come.
            AppLifetime.IsExiting = true;
            _endAnyway.Change(TimeSpan.FromSeconds(15), Timeout.InfiniteTimeSpan);
            Shutdown(1);
            return;
        }

        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var restarts = !AppMode.IsReplay && DateTime.Now - self.StartTime > TooSoonToRestart
            && BackupService.Restart(inTray: MainWindow is not { IsVisible: true });
        AppLifetime.IsExiting = true;
        if (!restarts)
        {
            _errorShowing = true;
            MessageBox.Show(
                "Windows stopped drawing SpaceDeck's windows, often because the graphics driver was restarted. SpaceDeck closes now; start it again to go on.",
                "SpaceDeck",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        _endAnyway.Change(TimeSpan.FromSeconds(15), Timeout.InfiniteTimeSpan);
        Shutdown(1);
    }

    private void SaveEverything()
    {
        try
        {
            _services?.GetService<DashboardViewModel>()?.SaveNudges();
            (MainWindow as global::SpaceDeck.App.MainWindow)?.RememberPlacement();
            _services?.GetService<DialogService>()?.SaveDashboardWindowsForExit(); // the settings too
        }
        catch (Exception ex)
        {
            LogCrash(ex);
        }
    }

    private static string LogCrash(Exception exception)
    {
        var path = Path.Combine(AppSettings.Directory, "app-errors.log");
        LogFiles.Append(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {exception}{Environment.NewLine}{Environment.NewLine}");

        return path;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_started)
        {
            _services?.GetService<DashboardViewModel>()?.SaveNudges();
            _services?.GetService<AppSettings>()?.Save();
            _services?.Dispose();
        }
        else
        {
            // Half started, nothing to save: whatever fails to close must not keep the process alive.
            try
            {
                _services?.Dispose();
            }
            catch (Exception ex)
            {
                LogCrash(ex);
            }
        }

        _replay?.Dispose();
        _showWait?.Unregister(null);
        _showRequested?.Dispose();
        if (_ownsInstanceMutex)
        {
            _instanceMutex?.ReleaseMutex(); // same (UI) thread that created it
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
