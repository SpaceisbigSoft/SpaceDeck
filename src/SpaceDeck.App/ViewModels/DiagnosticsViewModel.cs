using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

public enum DiagnosticState
{
    Ok,
    Info,
    Warning,
    Error,
}

/// <summary>One line on the Diagnostics page: what was checked, the result, and a fix when there is one.</summary>
public sealed record DiagnosticCheck(string Title, DiagnosticState State, string Detail, string? ActionText = null, IRelayCommand? Action = null)
{
    /// <summary>Same visible content (the command instance differs on every refresh).</summary>
    public bool Looks(DiagnosticCheck other) =>
        other is not null && Title == other.Title && State == other.State && Detail == other.Detail && ActionText == other.ActionText;

    public bool HasAction => ActionText is not null && Action is not null;

    public string StateText => State switch
    {
        DiagnosticState.Ok => "OK",
        DiagnosticState.Info => "Note",
        DiagnosticState.Warning => "Check",
        _ => "Problem",
    };
}

/// <summary>
/// Diagnostics and first-run setup: checks PawnIO, the collector service, permissions, versions, sensors and
/// FanControl, offers fixes, and exports a hardware report for supporting other boards.
/// </summary>
public sealed partial class DiagnosticsViewModel : ObservableObject
{
    private const string PawnIoUrl = "https://pawnio.eu";

    /// <summary>The GPU reader's source name (<c>GpuHostSource.SourceName</c> in the collector).</summary>
    private const string GpuSourceName = "gpu";

    /// <summary>The collector's restart-loop entry (<c>PollingService.RestartLoopStatusSource</c>): not a sensor source.</summary>
    private const string RestartLoopSourceName = "collector";

    /// <summary>ERROR_CANCELLED: the user declined the UAC prompt.</summary>
    private const int ErrorCancelled = 1223;

    private static readonly JsonSerializerOptions ReportOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, // a sensor can read NaN
    };

    private readonly DispatcherTimer _refreshTimer;
    private bool _isPageVisible;

    private readonly SensorStore _store;
    private readonly FanProfileService _fans;
    private readonly AppSettings _settings;
    private readonly DialogService _dialogs;
    private readonly ReplayRecorder _recorder;
    private readonly StatusLineService? _status;

    /// <summary>What the Sensors check said last about <see cref="CountIsAtTheTop"/>.</summary>
    private bool _saidCountIsAtTheTop;
    private readonly DispatcherTimer _recordTimer;
    private readonly DispatcherTimer _startTimer;

    /// <summary>The rows were made without current readings: the next reading changes them.</summary>
    private bool _lacksReadings;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private string? _replayMessage;

    [ObservableProperty]
    private string _recordButtonText = "Record replay file";

    [ObservableProperty]
    private string? _reportMessage;

    [ObservableProperty]
    private bool _isFirstRun;

    /// <param name="status">For its count of sensors; null = the checklist gives only its own.</param>
    public DiagnosticsViewModel(SensorStore store, FanProfileService fans, AppSettings settings, DialogService dialogs, ReplayRecorder recorder,
        StatusLineService? status = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(recorder);
        _store = store;
        _fans = fans;
        _settings = settings;
        _dialogs = dialogs;
        _recorder = recorder;
        _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _recordTimer.Tick += (_, _) => ReplayMessage = $"Recording… {_recorder.Elapsed:m\\:ss} (stops by itself after {ReplayRecorder.MaxDuration.TotalMinutes:0} minutes).";
        var dispatcher = Dispatcher.CurrentDispatcher;
        recorder.AutoStopped += path => dispatcher.BeginInvoke(() => RecordingStopped(path, null));
        IsFirstRun = !settings.SetupCompleted;

        // Store changes come in bursts (a connect changes five properties); checks query Windows services, so batch
        // them and only run while the page is on screen.
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _refreshTimer.Tick += (_, _) =>
        {
            _refreshTimer.Stop();
            Refresh();
        };
        _startTimer = new DispatcherTimer();
        _startTimer.Tick += (_, _) =>
        {
            _startTimer.Stop();
            ScheduleRefresh();
        };
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SensorStore.LastUpdate) && _lacksReadings)
            {
                _lacksReadings = false; // once: every reading would put the refresh off again
                ScheduleRefresh();
            }

            if (e.PropertyName is nameof(SensorStore.ConnectionState) or nameof(SensorStore.SourceStatuses)
                or nameof(SensorStore.CollectorStatus) or nameof(SensorStore.ServerVersion) or nameof(SensorStore.HardwareCount)
                or nameof(SensorStore.ConnectionProblem) or nameof(SensorStore.IsStale))
            {
                ScheduleRefresh();
            }

            if (e.PropertyName == nameof(SensorStore.SupportsRestartSensors))
            {
                OnPropertyChanged(nameof(CanRestartSensors));
            }
        };
        store.CatalogApplied += ScheduleRefresh;
        _status = status;
        if (status is not null)
        {
            status.PropertyChanged += (_, e) =>
            {
                // The line's text can change with every reading: only whether it has the count matters.
                if (e.PropertyName == nameof(StatusLineService.SensorCount)
                    || (e.PropertyName == nameof(StatusLineService.Line) && CountIsAtTheTop != _saidCountIsAtTheTop))
                {
                    ScheduleRefresh();
                }
            };
        }
    }

    /// <summary>Set by the main window when this page is shown or left; checks run only while it's visible.</summary>
    public bool IsPageVisible
    {
        get => _isPageVisible;
        set
        {
            _isPageVisible = value;
            if (value)
            {
                Refresh();
            }
            else
            {
                _refreshTimer.Stop();
            }
        }
    }

    private void ScheduleRefresh()
    {
        if (_isPageVisible)
        {
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }
    }

    public ObservableCollection<DiagnosticCheck> Checks { get; } = [];

    public static string AppVersion => typeof(DiagnosticsViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Instance wrapper so XAML can bind it.</summary>
    public string AppVersionText => AppVersion;

    /// <summary>When the wait for the first reading began (<see cref="Environment.TickCount64"/>).</summary>
    internal long StartedMs { get; set; } = Environment.TickCount64;

    private TimeSpan StartLeft => StatusPicker.StartTakes - TimeSpan.FromMilliseconds(Environment.TickCount64 - StartedMs);

    /// <summary>The readings stopped, or none came in the time a start takes: a problem, as in the status line.</summary>
    private bool HasNoReadings => _store.IsStale || (_store.LastUpdate is null && StartLeft <= TimeSpan.Zero);

    /// <summary>"No readings since 9:14 PM" (classic: "No data since…"), as every other place says it.</summary>
    private string NoReadingsText => (_store.IsStale ? _store.StaleText : null) ?? Themes.LookWords.Pick("No data", "No readings");

    /// <summary>"All set" when nothing is a warning or problem.</summary>
    public string Summary => Checks.Any(c => c.State == DiagnosticState.Error)
        ? (_store.IsStale ? $"{NoReadingsText}. " : "") + "Something needs fixing before SpaceDeck can show everything."
        : _store.LastUpdate is null
        ? "Starting: waiting for the first readings."
        : Checks.Any(c => c.State == DiagnosticState.Warning)
            ? "SpaceDeck works; a few things could be better."
            : "Everything is set up.";

    /// <summary>Raised when the user finishes first-run setup (the window navigates to the dashboard).</summary>
    public event Action? SetupFinished;

    /// <summary>The checklist's button to the switch for USB fan and cooler controllers (new look).</summary>
    public event Action? ControllersSwitchWanted;

    [RelayCommand]
    public void Refresh()
    {
        List<DiagnosticCheck> fresh = [CheckPawnIo(), CheckCollectorService(), CheckConnection(), .. CheckSources(), CheckSensors(), CheckFanControl(), .. CheckControllers()];

        // Update rows in place and only when they changed, so a button isn't replaced under the mouse.
        for (var i = 0; i < fresh.Count; i++)
        {
            if (i >= Checks.Count)
            {
                Checks.Add(fresh[i]);
            }
            else if (!Checks[i].Looks(fresh[i]))
            {
                Checks[i] = fresh[i];
            }
        }

        while (Checks.Count > fresh.Count)
        {
            Checks.RemoveAt(Checks.Count - 1);
        }

        OnPropertyChanged(nameof(Summary));
        _lacksReadings = _store.LastUpdate is null || _store.IsStale;
        _startTimer.Stop();
        if (_store.LastUpdate is null && StartLeft is { Ticks: > 0 } left)
        {
            _startTimer.Interval = left + TimeSpan.FromMilliseconds(100); // from then on it is a problem
            _startTimer.Start();
        }
    }

    /// <summary>
    /// The collector can reopen its hardware sources and takes the request from this app (older ones can't, and one that
    /// refuses changes would say no: the button is hidden).
    /// </summary>
    public bool CanRestartSensors => _store.SupportsRestartSensors && _store.CollectorChangesRefused is null;

    /// <summary>
    /// "Restart sensors": the collector closes and reopens LibreHardwareMonitor and the GPU reader, without restarting the
    /// service. The button stays disabled a few seconds (the collector reopens at most every 5 s anyway).
    /// </summary>
    [RelayCommand]
    private async Task RestartSensorsAsync()
    {
        Message = await _store.RestartSensorsAsync() ?? "Asked the collector to restart the sensors; readings come back in a few seconds.";
        await Task.Delay(TimeSpan.FromSeconds(5));
        ScheduleRefresh();
    }

    [RelayCommand]
    private void FinishSetup()
    {
        _settings.SetupCompleted = true;
        _settings.Save();
        IsFirstRun = false;
        SetupFinished?.Invoke();
    }

    [RelayCommand]
    private void CopyDiagnostics()
    {
        try
        {
            Clipboard.SetText(BuildDiagnosticsText());
            ReportMessage = "Diagnostics copied to the clipboard.";
        }
        catch (COMException)
        {
            ReportMessage = "The clipboard is busy; try again.";
        }
    }

    [RelayCommand]
    private void SaveHardwareReport()
    {
        var board = _store.MotherboardName ?? "hardware";
        var path = _dialogs.PickSaveFile("Save hardware report", $"SpaceDeck report - {board}", "SpaceDeck hardware report (*.json)|*.json");
        if (path is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(path, BuildHardwareReport());
            ReportMessage = $"Saved {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportMessage = $"Couldn't save: {ex.Message}";
        }
    }

    /// <summary>This window is a replay (the replay section explains that instead of offering to record).</summary>
    public bool IsReplay => AppMode.IsReplay;

    public string ReplayDescription => AppMode.IsReplay
        ? $"This window replays {AppMode.ReplayName}. Its dashboards and settings are kept separately from your real ones; notifications, automation, hotkeys and FanControl switching are off."
        : "Record what your sensors do into a replay file, or open a recording (or a hardware report someone sent you) in a separate SpaceDeck window — handy for testing dashboards on other hardware and for screenshots. Nothing in your real setup changes.";

    [RelayCommand]
    private void ToggleRecording()
    {
        if (_recorder.IsRecording)
        {
            var result = _recorder.Stop();
            RecordingStopped(result?.Path, result?.Frames);
            return;
        }

        if (_store.ConnectionState != ConnectionState.Connected)
        {
            ReplayMessage = "Not connected to the collector, so there's nothing to record.";
            return;
        }

        var path = Path.Combine(ReplayRecorder.Directory, $"Recording {DateTime.Now:yyyy-MM-dd HHmmss}{Core.Replay.SensorRecording.FileExtension}");
        try
        {
            _recorder.Start(path, $"{_store.MotherboardName ?? "Unknown board"} · SpaceDeck {AppVersion}");
            RecordButtonText = "Stop recording";
            ReplayMessage = "Recording…";
            _recordTimer.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReplayMessage = $"Couldn't start recording: {ex.Message}";
        }
    }

    private void RecordingStopped(string? path, int? frames)
    {
        _recordTimer.Stop();
        RecordButtonText = "Record replay file";
        ReplayMessage = path is null ? null
            : frames is { } n ? $"Saved {Path.GetFileName(path)} ({n} samples)."
            : $"Recording stopped (the {ReplayRecorder.MaxDuration.TotalMinutes:0}-minute limit, or the disk is full); saved {Path.GetFileName(path)}.";
    }

    [RelayCommand]
    private void OpenReplay()
    {
        var file = _dialogs.PickOpenFile("Open a recording or hardware report",
            "Recordings and hardware reports (*.sdrec;*.json)|*.sdrec;*.json|All files (*.*)|*.*");
        if (file is null)
        {
            return;
        }

        ReplayMessage = ReplayHost.Launch(file, out var error)
            ? $"Opening {Path.GetFileName(file)} in a new window…"
            : $"Couldn't open the replay: {error}";
    }

    [RelayCommand]
    private void OpenReplaysFolder() => OpenFolder(ReplayRecorder.Directory, "No recordings yet.", m => ReplayMessage = m);

    [RelayCommand]
    private void OpenCollectorLogs() =>
        OpenFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpaceDeck", "logs"),
            "No collector logs yet (the collector writes them once it has run).");

    [RelayCommand]
    private void OpenAppData() => OpenFolder(AppSettings.Directory, "The settings folder doesn't exist yet.");

    private void OpenFolder(string path, string missing, Action<string?>? show = null)
    {
        var message = !Directory.Exists(path) ? missing
            : CollectorServiceStatus.OpenUrl(path) ? null
            : $"Couldn't open {path}.";
        (show ?? (m => ReportMessage = m))(message);
    }

    // ── Checks ──────────────────────────────────────────────────────────

    private DiagnosticCheck CheckPawnIo()
    {
        var driverMissing = _store.SourceStatuses.Any(s => s.Status == SourceStatus.DriverMissing);
        var (state, detail) = QueryPawnIo();
        var canRestart = CanRestartSensors;
        if (driverMissing && state is "running" or "stopped")
        {
            // Installed after the collector opened the hardware: it reads it only once the sensors are opened again.
            return canRestart
                ? new DiagnosticCheck("PawnIO driver", DiagnosticState.Warning, "PawnIO installed — restart sensors to start reading.",
                    "Restart sensors", RestartSensorsCommand)
                : new DiagnosticCheck("PawnIO driver", DiagnosticState.Warning,
                    "PawnIO installed — restart the collector service (or the PC) to start reading.");
        }

        if (driverMissing || state == "missing")
        {
            return new DiagnosticCheck("PawnIO driver", DiagnosticState.Error,
                "PawnIO isn't installed. It's the signed driver LibreHardwareMonitor uses to read motherboard and CPU sensors. Install it, then "
                + (canRestart ? "restart sensors." : "restart the collector."),
                "Get PawnIO", new RelayCommand(() => CollectorServiceStatus.OpenUrl(PawnIoUrl)));
        }

        return state == "running"
            ? new DiagnosticCheck("PawnIO driver", DiagnosticState.Ok, detail)
            : new DiagnosticCheck("PawnIO driver", DiagnosticState.Info, detail);
    }

    /// <summary>Looks for the PawnIO driver service ("running" / "stopped" / "missing" / "unknown").</summary>
    private static (string State, string Detail) QueryPawnIo()
    {
        try
        {
            var drivers = ServiceController.GetDevices();
            try
            {
                var pawn = drivers.FirstOrDefault(d => d.ServiceName.Contains("PawnIO", StringComparison.OrdinalIgnoreCase)
                                                       || d.DisplayName.Contains("PawnIO", StringComparison.OrdinalIgnoreCase));
                return pawn is null
                    ? ("missing", "Not installed.")
                    : pawn.Status == ServiceControllerStatus.Running
                        ? ("running", "Installed and running.")
                        : ("stopped", "Installed. Windows starts it when the collector needs it.");
            }
            finally
            {
                foreach (var d in drivers)
                {
                    d.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return ("unknown", "Couldn't check (not critical if sensors show up).");
        }
    }

    private DiagnosticCheck CheckCollectorService()
    {
        var connected = _store.ConnectionState == ConnectionState.Connected;
        var asService = _store.CollectorStatus?.IsService;
        switch (CollectorServiceStatus.Query())
        {
            case CollectorInstallState.Running:
                return new DiagnosticCheck("Collector service", DiagnosticState.Ok, "Installed and running; it starts with Windows.");

            case CollectorInstallState.Stopped:
                return new DiagnosticCheck("Collector service", connected ? DiagnosticState.Warning : DiagnosticState.Error,
                    connected
                        ? "The service is installed but stopped; a collector started from a terminal is running instead."
                        : "The service is installed but stopped, so there's no sensor data.",
                    "Start service", new RelayCommand(StartService));

            case CollectorInstallState.NotInstalled:
                var script = FindInstallScript();
                return new DiagnosticCheck("Collector service", connected ? DiagnosticState.Warning : DiagnosticState.Error,
                    (connected && asService != true
                        ? "Not installed as a service: the collector is running from a terminal and stops when you close it. "
                        : "The collector service isn't installed. ")
                    + (script is not null ? "Install it once (asks for administrator rights)." : "Run scripts\\Install-Collector.ps1 as administrator."),
                    script is not null ? "Install service" : null,
                    script is not null ? new RelayCommand(() => RunInstallScript(script)) : null);

            default:
                return new DiagnosticCheck("Collector service", DiagnosticState.Info, "Couldn't query Windows services.");
        }
    }

    private DiagnosticCheck CheckConnection()
    {
        if (_store.ConnectionState != ConnectionState.Connected)
        {
            if (_store.ConnectionProblem is null && !HasNoReadings)
            {
                return new DiagnosticCheck("Connection", DiagnosticState.Info, "Connecting to the collector…"); // part of every start
            }

            return new DiagnosticCheck("Connection", DiagnosticState.Error,
                _store.ConnectionProblem
                ?? (_store.ConnectionState == ConnectionState.Connecting ? "Connecting to the collector…" : "Not connected to the collector."));
        }

        var version = _store.ServerVersion ?? "?";
        if (_store.CollectorProtocolVersion != ProtocolInfo.Version)
        {
            var fix = _store.CollectorProtocolVersion < ProtocolInfo.Version
                ? "Update (rebuild/reinstall) the collector and restart it."
                : "Update this app to match the collector.";
            return new DiagnosticCheck("Connection", DiagnosticState.Warning,
                $"Connected, but the collector speaks protocol {_store.CollectorProtocolVersion} and this app {ProtocolInfo.Version}. {fix}");
        }

        return version == AppVersion
            ? new DiagnosticCheck("Connection", DiagnosticState.Ok, $"Connected to collector {version}.")
            : new DiagnosticCheck("Connection", DiagnosticState.Info, $"Connected to collector {version} (app {AppVersion}).");
    }

    private IEnumerable<DiagnosticCheck> CheckSources()
    {
        foreach (var source in _store.SourceStatuses)
        {
            if (source.Source == ScreenPipeProtocol.StatusSource)
            {
                // Next to the lianli source: the cooler screen pipe (connected, frames sent, frames dropped, frames a second).
                yield return new DiagnosticCheck("Cooler screen pipe", source.Status == SourceStatus.Ok ? DiagnosticState.Ok : DiagnosticState.Info,
                    source.Message ?? source.Status.ToString());
                continue;
            }

            if (source.Source == FanMisreads.StatusSource)
            {
                // Odd readings the collector left out in the last hour: worth knowing, a warning when a fan has very many.
                yield return new DiagnosticCheck("Fan speeds", FanMisreads.IsProblem(source.Message) ? DiagnosticState.Warning : DiagnosticState.Info, source.Message ?? source.Status.ToString());
                continue;
            }

            if (source.Source == RestartLoopSourceName)
            {
                // The collector keeps stopping unexpectedly: sent as an error, shown as one.
                yield return new DiagnosticCheck("Collector restarts", source.Status == SourceStatus.Ok ? DiagnosticState.Ok : DiagnosticState.Error,
                    source.Message ?? source.Status.ToString());
                continue;
            }

            // A GPU reader that is down, backing off, found no GPU or reads frozen values: reopening is the fix.
            var isGpu = source.Source == GpuSourceName;
            var restart = isGpu && CanRestartSensors ? RestartSensorsCommand : null;
            switch (source.Status)
            {
                case SourceStatus.Ok when isGpu && source.Message is { } note:
                    yield return new DiagnosticCheck($"Sensor source: {source.Source}", DiagnosticState.Info, note,
                        restart is null ? null : "Restart sensors", restart);
                    break;
                case SourceStatus.Ok when HasNoReadings:
                    yield return new DiagnosticCheck($"Sensor source: {source.Source}", DiagnosticState.Info, "Reports no problem, but no readings arrive.");
                    break;
                case SourceStatus.Ok:
                    yield return new DiagnosticCheck($"Sensor source: {source.Source}", DiagnosticState.Ok, "Reading hardware normally.");
                    break;
                case SourceStatus.NotElevated:
                    yield return new DiagnosticCheck($"Sensor source: {source.Source}", DiagnosticState.Error,
                        source.Message ?? "The collector isn't running as administrator, so many sensors are missing. Install it as a service, or start it from an elevated terminal.");
                    break;
                case SourceStatus.DriverMissing:
                    break; // covered by the PawnIO check
                default:
                    yield return new DiagnosticCheck($"Sensor source: {source.Source}", DiagnosticState.Warning, source.Message ?? source.Status.ToString(),
                        restart is null ? null : "Restart sensors", restart);
                    break;
            }
        }
    }

    /// <summary>The status line names the number of sensors only when it has nothing else to say.</summary>
    private bool CountIsAtTheTop => _status?.Line.Severity == StatusSeverity.Calm;

    private DiagnosticCheck CheckSensors()
    {
        _saidCountIsAtTheTop = CountIsAtTheTop;
        var connected = _store.ConnectionState == ConnectionState.Connected;
        if (HasNoReadings && (connected || _store.IsStale))
        {
            var canRestart = connected && CanRestartSensors && !AppMode.IsReplay;
            var why = AppMode.IsReplay ? "The replay has stopped."
                : !connected ? "There is no connection to the collector."
                : "The collector is running but sends none. "
                    + (canRestart ? "Restart the sensors; if that doesn't help, restart the PC." : "If this stays, restart the PC.");
            return new DiagnosticCheck("Sensors", DiagnosticState.Error, $"{NoReadingsText}. {why}",
                canRestart ? "Restart sensors" : null, canRestart ? RestartSensorsCommand : null);
        }

        var count = _store.Sensors.Count;
        if (count == 0)
        {
            return new DiagnosticCheck("Sensors", connected && _store.LastUpdate is not null ? DiagnosticState.Error : DiagnosticState.Info,
                "No sensors yet.");
        }

        var board = _store.MotherboardName is { } b ? $" · {b}" : "";
        var used = Themes.SkinManager.NewLook && _status is { SensorCount: > 0 and var n } && n < count
            ? $" {n} of them are in the lists or on dashboards{(_saidCountIsAtTheTop ? ": those are the ones counted at the top" : "")}. The others are advanced, hidden or calculated, or have not sent a reading yet."
            : "";
        return new DiagnosticCheck("Sensors", DiagnosticState.Ok, $"{count} sensors on {_store.HardwareCount} devices{board}.{used}");
    }

    /// <summary>
    /// Two programs talking to one USB controller can disturb each other. Whether they do share one can't be seen from here, so
    /// it only asks to check. After <see cref="CheckFanControl"/>, which looks for FanControl. New look only.
    /// </summary>
    private IEnumerable<DiagnosticCheck> CheckControllers()
    {
        if (Themes.SkinManager.NewLook && _store.CollectorStatus is { ControllersEnabled: true } && _fans.Install is not null)
        {
            yield return new DiagnosticCheck("USB fan and cooler controllers", DiagnosticState.Warning,
                "SpaceDeck reads these itself, and FanControl is installed too. If FanControl or one of its plugins uses the same controller, the two can disturb each other: then turn this off.",
                "Show the switch", new RelayCommand(() => ControllersSwitchWanted?.Invoke()));
        }
    }

    private DiagnosticCheck CheckFanControl()
    {
        if (_fans.Install is null)
        {
            _fans.Refresh();
        }

        return _fans.Install is { } install
            ? new DiagnosticCheck("FanControl", DiagnosticState.Ok, $"Found {install.ExePath} with {_fans.Configs.Count} saved configs.")
            : _fans.Rejected is { } rejected
                ? new DiagnosticCheck("FanControl", DiagnosticState.Warning,
                    $"Found but not used automatically: {rejected}. Set its location in Settings to use it anyway.")
                : new DiagnosticCheck("FanControl", DiagnosticState.Info,
                    "Not found. Optional: SpaceDeck can switch FanControl configs if it's installed (set its location in Settings).");
    }

    // ── Actions ─────────────────────────────────────────────────────────

    private void StartService()
    {
        Message = CollectorServiceStatus.TryStart(out var error) ? "Starting the collector service…" : error;
    }

    /// <summary>
    /// scripts\Install-Collector.ps1 in the source tree, only when the app runs from that tree's build output. It is
    /// run as administrator, so it is never searched for above an installed app (any user can create C:\scripts).
    /// </summary>
    private static string? FindInstallScript()
    {
        var candidate = CollectorServiceStatus.SourceTreeRoot() is { } root ? Path.Combine(root, "scripts", "Install-Collector.ps1") : null;
        return candidate is not null && File.Exists(candidate) ? candidate : null;
    }

    private void RunInstallScript(string script)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                // Full path: this runs as administrator, so don't let the search path pick the program.
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -NoExit -File \"{script}\"",
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(script)) ?? "",
            })?.Dispose();
            Message = "The installer is running in an administrator window. Stop any collector running in a terminal first.";
        }
        catch (Win32Exception ex)
        {
            Message = ex.NativeErrorCode == ErrorCancelled ? "The administrator prompt was canceled." : ex.Message;
        }
    }

    // ── Reports ─────────────────────────────────────────────────────────

    private string BuildDiagnosticsText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"SpaceDeck {AppVersion} diagnostics — {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Windows {Environment.OSVersion.Version} · .NET {Environment.Version}");
        sb.AppendLine($"Collector {_store.ServerVersion ?? "not connected"} (protocol {_store.CollectorProtocolVersion}) · {_store.ConnectionState}");
        if (_store.CollectorStatus is { } s)
        {
            sb.AppendLine($"Collector: {(s.IsService ? "service" : "terminal")}, {(s.IsElevated ? "admin" : "not admin")}, every {s.PollIntervalMs} ms, storage {s.StorageEnabled}, network {s.NetworkEnabled}, controllers {s.ControllersEnabled}");
        }

        foreach (var check in Checks)
        {
            sb.AppendLine($"[{check.StateText}] {check.Title}: {check.Detail}");
        }

        return sb.ToString();
    }

    private string BuildHardwareReport()
    {
        var report = new
        {
            Generated = DateTimeOffset.Now,
            App = AppVersion,
            Collector = _store.ServerVersion,
            Windows = Environment.OSVersion.Version.ToString(),
            Board = _store.MotherboardName,
            // What Windows lists (PC and BIOS, CPU, graphics cards, drives, monitors, USB coolers and hubs), no serials.
            Detected = HardwareInventory.Collect(),
            // Calculated sensors are this app's own (recreated from settings), so they're left out.
            Sensors = _store.Sensors.Where(s => !s.Id.StartsWith("calc:", StringComparison.Ordinal)).Select(s => new
            {
                s.Id,
                Name = s.OriginalName,
                s.HardwareId,
                Hardware = s.GroupName,
                HardwareKind = s.HardwareKind.ToString(),
                Kind = s.Kind.ToString(),
                s.Unit,
                Value = s.RawValue,
                Min = s.ToRaw(s.Min),
                Max = s.ToRaw(s.Max),
                s.Nominal,
            }),
        };
        return JsonSerializer.Serialize(report, ReportOptions);
    }
}
