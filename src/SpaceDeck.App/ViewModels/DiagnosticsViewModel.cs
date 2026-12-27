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
using Microsoft.Win32;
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

    /// <summary>The main source's name (<c>LhmMapping.SourceName</c>): processor, motherboard, memory and drives.</summary>
    private const string MainSourceName = "lhm";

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
    private readonly UpdateService? _updates;

    /// <summary>New sensors have no values yet: look again when they do.</summary>
    private bool _hasNewSensors;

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
    /// <param name="updates">For the line about new versions; null = without it.</param>
    public DiagnosticsViewModel(SensorStore store, FanProfileService fans, AppSettings settings, DialogService dialogs, ReplayRecorder recorder,
        StatusLineService? status = null, UpdateService? updates = null)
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
            if (e.PropertyName == nameof(SensorStore.LastUpdate) && (_lacksReadings || _hasNewSensors))
            {
                _lacksReadings = _hasNewSensors = false; // once: every reading would put the refresh off again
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
        store.CatalogApplied += () =>
        {
            _hasNewSensors = true;
            ScheduleRefresh();
        };
        _updates = updates;
        if (updates is not null)
        {
            updates.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(UpdateService.ChecksDaily))
                {
                    ScheduleRefresh();
                }
            };
        }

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
        : MissingSummary is { } missing
            ? Themes.LookWords.Of(missing)
        : Checks.Any(c => c.State == DiagnosticState.Warning)
            ? "SpaceDeck works; a few things could be better."
        : _store.SourceStatuses.Any(s => s is { Source: MainSourceName or GpuSourceName, Status: SourceStatus.Ok, Message.Length: > 0 })
            ? "SpaceDeck works; the lines below say which readings are missing or need attention."
        : Readings() is null ? "SpaceDeck is connected; no sensors yet."
            : "Everything is set up.";

    /// <summary>What isn't read, and what has failed; null when neither.</summary>
    private string? MissingSummary
    {
        get
        {
            var hasFailed = SourceWords.Summary(null, _store.SourceStatuses) is not null; // named, so not "a few other things" as well
            var hasOthers = !hasFailed && Checks.Any(c => c.State == DiagnosticState.Warning && c.Title != _readingTitles[0] && c.Title != _readingTitles[1]);
            return SourceWords.Summary(Readings()?.Summary(hasOthers), _store.SourceStatuses);
        }
    }

    private static readonly string[] _readingTitles = [.. new SetupReadings(true, true, false, false).Lines(canRestart: false).Select(l => l.Title)];

    /// <summary>Raised when the user finishes first-run setup (the window navigates to the dashboard).</summary>
    public event Action? SetupFinished;

    /// <summary>The checklist's button to the switch for USB fan and cooler controllers (new look).</summary>
    public event Action? ControllersSwitchWanted;

    /// <summary>The checklist's button to what is switched off (new look), with the key of the first of these rows.</summary>
    public event Action<string>? GroupSwitchWanted;

    [RelayCommand]
    public void Refresh()
    {
        List<DiagnosticCheck> fresh = [CheckPawnIo(), CheckCollectorService(), CheckConnection(), .. CheckSources(), CheckSensors(), .. CheckReadings(), .. CheckSwitchedOff(), CheckFanControl(), .. CheckControllers(),
            .. CheckUpdates(), CheckVersions()];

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
                ? new DiagnosticCheck("PawnIO driver", DiagnosticState.Warning, "PawnIO is installed. SpaceDeck notices within a minute and starts reading; restarting the sensors does it at once.",
                    "Restart sensors", RestartSensorsCommand)
                : new DiagnosticCheck("PawnIO driver", DiagnosticState.Warning,
                    "PawnIO installed — restart the collector service (or the PC) to start reading.");
        }

        if (driverMissing || state == "missing")
        {
            return new DiagnosticCheck("PawnIO driver", DiagnosticState.Error,
                "PawnIO isn't installed. It's the signed driver that reads the motherboard's and the processor's sensors. "
                + (canRestart ? "Install it. SpaceDeck notices within a minute." : "Install it, then restart the PC."),
                "Get PawnIO", new RelayCommand(() => CollectorServiceStatus.OpenUrl(PawnIoUrl)));
        }

        var version = PawnIoVersion();
        if (version is not null && detail.StartsWith("Installed", StringComparison.Ordinal))
        {
            detail = $"Version {version}. {detail}";
        }

        if (PawnIoVersions.IsOutdated(version))
        {
            return new DiagnosticCheck("PawnIO driver", DiagnosticState.Warning,
                $"Version {version} is outdated: some games' anti-cheat (FACEIT) blocks versions before 2.1. Install the current one over it.",
                "Get PawnIO", new RelayCommand(() => CollectorServiceStatus.OpenUrl(PawnIoUrl)));
        }

        return state == "running"
            ? new DiagnosticCheck("PawnIO driver", DiagnosticState.Ok, detail)
            : new DiagnosticCheck("PawnIO driver", DiagnosticState.Info, detail);
    }

    /// <summary>The version PawnIO's installer wrote down ("2.2.0"); null when it didn't.</summary>
    private static string? PawnIoVersion()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
                if (key?.GetValue("DisplayVersion") is string { Length: > 0 } version)
                {
                    return version;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Then it stays unknown.
            }
        }

        return null;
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
                    + (script is not null ? "Install it once (asks for administrator rights)." : "Install SpaceDeck again."),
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

    /// <summary>FanControl's Lian Li plugin, as the collector names it; also how its sensors' ids begin.</summary>
    private const string CoolerSourceName = "lianli";

    /// <summary>The plugin's cooler is in the sensor list, or was on this PC before: the service forgets it when it restarts.</summary>
    private bool HasHadCooler => _store.Hardware.Any(h => h.Source == CoolerSourceName)
        || _store.Customizations.KnownSensors.Keys.Any(id => id.StartsWith(CoolerSourceName + ":", StringComparison.Ordinal));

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

            if (source is { Source: CoolerSourceName, Status: SourceStatus.DeviceNotFound } && !HasHadCooler)
            {
                continue; // most PCs have no such cooler: a plugin they don't need is nothing to put right
            }

            var title = Themes.LookWords.Pick($"Sensor source: {source.Source}", SourceWords.Title(source.Source));

            // A GPU reader that is down, backing off, found no GPU or reads frozen values: reopening is the fix.
            var isGpu = source.Source == GpuSourceName;
            var restart = isGpu && CanRestartSensors ? RestartSensorsCommand : null;
            switch (source.Status)
            {
                case SourceStatus.Ok when source.Message is { Length: > 0 } note && source.Source == MainSourceName:
                    // It reads, but not everything: the message says what is missing (0.3.0).
                    yield return new DiagnosticCheck(title, DiagnosticState.Info, note);
                    break;
                case SourceStatus.Ok when isGpu && source.Message is { } note:
                    yield return new DiagnosticCheck(title, DiagnosticState.Info, note,
                        restart is null ? null : "Restart sensors", restart);
                    break;
                case SourceStatus.Ok when HasNoReadings:
                    yield return new DiagnosticCheck(title, DiagnosticState.Info, "Reports no problem, but no readings arrive.");
                    break;
                case SourceStatus.Ok:
                    yield return new DiagnosticCheck(title, DiagnosticState.Ok, "Reading hardware normally.");
                    break;
                case SourceStatus.NotElevated:
                    yield return new DiagnosticCheck(title, DiagnosticState.Error,
                        source.Message ?? "The collector isn't running as administrator, so many sensors are missing. Install it as a service, or start it from an elevated terminal.");
                    break;
                case SourceStatus.DriverMissing:
                    break; // covered by the PawnIO check
                default:
                    yield return new DiagnosticCheck(title, DiagnosticState.Warning, source.Message ?? source.Status.ToString(),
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

    /// <summary>What needs the driver, by what is really read; null while there are no readings to judge by.</summary>
    private SetupReadings? Readings()
    {
        if (_store.LastUpdate is null || _store.IsStale || _store.Sensors.Count == 0)
        {
            return null;
        }

        // Framework's PCs have their fans on the embedded controller and no other chip. On ASUS boards that one has only a few more.
        var isFramework = _store.MotherboardName?.StartsWith("Framework", StringComparison.OrdinalIgnoreCase) == true;
        return new SetupReadings(
            CpuTemperature: _store.Sensors.Any(s => s is { HardwareKind: HardwareKind.Cpu, Kind: SensorKind.Temperature } && RealReading.IsProcessorTemperature(s.RawValue)),
            BoardChip: _store.Sensors.Any(s => (s.HardwareKind == HardwareKind.SuperIo || (s.HardwareKind == HardwareKind.EmbeddedController && isFramework))
                && s.Kind is SensorKind.Voltage or SensorKind.Fan && RealReading.Is(s.RawValue)),
            HasBattery: _store.Sensors.Any(s => s.HardwareKind == HardwareKind.Battery),
            DriverMissing: _store.SourceStatuses.Any(s => s.Status == SourceStatus.DriverMissing));
    }

    private IEnumerable<DiagnosticCheck> CheckReadings()
    {
        foreach (var line in Readings()?.Lines(CanRestartSensors && !AppMode.IsReplay) ?? [])
        {
            var restarts = line.CanRestart;
            yield return new DiagnosticCheck(line.Title,
                line.Level switch { SetupLevel.Ok => DiagnosticState.Ok, SetupLevel.Note => DiagnosticState.Info, _ => DiagnosticState.Warning },
                line.Detail, restarts ? "Restart sensors" : null, restarts ? RestartSensorsCommand : null);
        }
    }

    /// <summary>What isn't read because its switch is off: drives are at first, which nobody would guess from a list without them.</summary>
    private IEnumerable<DiagnosticCheck> CheckSwitchedOff()
    {
        if (!AppMode.IsReplay && SwitchedOffGroups.Of(_store.CollectorStatus) is { Count: > 0 } off)
        {
            var newLook = Themes.SkinManager.NewLook; // the classic Settings page can't be opened at one switch
            yield return new DiagnosticCheck("Switched off", DiagnosticState.Info,
                SwitchedOffGroups.Text(off) + (newLook ? "" : " The switches are in Settings."),
                newLook ? "Show the switches" : null, newLook ? new RelayCommand(() => GroupSwitchWanted?.Invoke(off[0].Key)) : null);
        }
    }

    /// <summary>New versions are looked for only when the user wants it: this line says so and asks, without a pop-up.</summary>
    private IEnumerable<DiagnosticCheck> CheckUpdates()
    {
        if (_updates is null || AppMode.IsReplay)
        {
            yield break;
        }

        yield return _updates.ChecksDaily
            ? new DiagnosticCheck("New versions", DiagnosticState.Ok, "SpaceDeck looks for a new version once a day. Nothing is installed until you say so.")
            : new DiagnosticCheck("New versions", DiagnosticState.Info,
                "SpaceDeck doesn't look for new versions by itself, so you may miss fixes. If you want, it asks its page on GitHub once a day; nothing about you or your PC is sent.",
                "Check once a day", new RelayCommand(() => _updates.ChecksDaily = true));
    }

    /// <summary>Every version that matters when something doesn't work, in one line to read out or copy.</summary>
    private DiagnosticCheck CheckVersions()
    {
        var parts = new List<string> { $"SpaceDeck {AppVersion}", _store.ServerVersion is { } server ? $"collector {server}" : "collector not connected" };
        void Add(string name, string? version)
        {
            if (!string.IsNullOrWhiteSpace(version))
            {
                parts.Add($"{name} {version.Trim()}");
            }
        }

        Add("PawnIO", PawnIoVersion());
        if (_fans.Install is { } install)
        {
            Add("FanControl", FileVersion(install.ExePath));
            Add("Lian Li plugin", FileVersion(Path.Combine(Path.GetDirectoryName(install.ExePath) ?? "", "Plugins", "FanControl.LianLi-SpaceDeck.dll")));
        }

        Add(".NET", Environment.Version.ToString());
        Add("Windows", Environment.OSVersion.Version.ToString());
        return new DiagnosticCheck("Versions", _store.ServerVersion is null ? DiagnosticState.Info : DiagnosticState.Ok, string.Join(" · ", parts));
    }

    private static string? FileVersion(string path)
    {
        try
        {
            return File.Exists(path) ? FileVersionInfo.GetVersionInfo(path) is { } info ? info.ProductVersion?.Split('+')[0] ?? info.FileVersion : null : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Two programs talking to one USB controller can disturb each other. Whether they do share one can't be seen from here, so
    /// it only asks to check. After <see cref="CheckFanControl"/>, which looks for FanControl.
    /// </summary>
    private IEnumerable<DiagnosticCheck> CheckControllers()
    {
        if (_store.CollectorStatus is { ControllersEnabled: true } && _fans.Install is not null)
        {
            var newLook = Themes.SkinManager.NewLook; // the classic Settings page can't be opened at one switch
            yield return new DiagnosticCheck("USB fan and cooler controllers", DiagnosticState.Warning,
                "SpaceDeck reads these itself, and FanControl is installed too. If FanControl or one of its plugins uses the same controller, the two can disturb each other: then turn this off"
                + (newLook ? "." : " in Settings.") + " Readings that come through SpaceDeck's Lian Li plugin stay.",
                newLook ? "Show the switch" : null, newLook ? new RelayCommand(() => ControllersSwitchWanted?.Invoke()) : null);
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
            sb.AppendLine($"Collector: {(s.IsService ? "service" : "terminal")}, {(s.IsElevated ? "admin" : "not admin")}, every {s.PollIntervalMs} ms, storage {s.StorageEnabled}, network {s.NetworkEnabled}, controllers {s.ControllersEnabled}, memory temperatures {s.MemoryTemperaturesEnabled?.ToString() ?? "unknown"}, graphics cards {s.GpuEnabled?.ToString() ?? "unknown"}");
        }

        // The checks name the sources in plain words; who reads this report goes by their short names.
        sb.AppendLine($"Sensor sources: {string.Join(", ", _store.SourceStatuses.Select(source => $"{source.Source} {source.Status}"))}");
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
            PawnIo = PawnIoVersion(),
            Board = _store.MotherboardName,
            // Why a kind of sensor can be missing below; null when the collector hasn't said.
            SwitchedOff = _store.CollectorStatus is { } status ? SwitchedOffGroups.Of(status).Select(g => g.Name) : null,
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
        return Core.Inventory.ReportPrivacy.HideAddresses(JsonSerializer.Serialize(report, ReportOptions));
    }
}
