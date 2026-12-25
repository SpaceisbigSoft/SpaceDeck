using System.Globalization;
using Microsoft.Extensions.Options;
using SpaceDeck.Collector;
using SpaceDeck.Collector.Logging;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Collector.Stability;
using SpaceDeck.Collector.Storage;
using SpaceDeck.Sources.Lhm.SystemChecks;

// SpaceDeck collector: reads sensors on one thread and serves them to UI clients over \\.\pipe\SpaceDeck.
// Runs as a Windows Service (installed by scripts\Install-Collector.ps1) or as a console app when debugging:
//   dotnet run --project src/SpaceDeck.Collector        (from an elevated terminal for full sensors)
// Demo/replay mode (no admin, no hardware access; the app starts this itself for Diagnostics → Open replay):
//   SpaceDeck.Collector.exe --replay recording.sdrec --pipe SpaceDeck-replay [--parent-pid 1234]

// First, before anything can load LHM: vendor DLLs are looked for in the program folder and System32 only, never on PATH
// (a user-writable PATH folder would otherwise run its DLL as LocalSystem). Logged once the logger exists.
var dllSearchProblem = DllSearch.RestrictToProgramAndSystemFolders();

var builder = Host.CreateApplicationBuilder(args);
var switchMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["--replay"] = "Collector:ReplayFile",
    ["--pipe"] = "Collector:PipeName",
    ["--parent-pid"] = "Collector:ParentProcessId",
};

// Replay settings come from the command line only: collector.json must never be able to switch the service
// (LocalSystem) into replay mode or make it open a file of someone else's choosing.
var commandLine = new ConfigurationBuilder().AddCommandLine(args, switchMappings).Build();
var replayFile = commandLine[$"{CollectorOptions.SectionName}:{nameof(CollectorOptions.ReplayFile)}"];
int? parentProcessId = int.TryParse(commandLine[$"{CollectorOptions.SectionName}:{nameof(CollectorOptions.ParentProcessId)}"],
    NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : null;
var isReplay = !string.IsNullOrWhiteSpace(replayFile);

// Lock the data folder down before anything in it is read (collector.json) or written (logs, history). Only an
// elevated collector can; an unelevated debug run can't write there anyway.
string? dataDirectoryProblem = null;
var removedEntries = new List<string>();
if (!isReplay && Elevation.IsElevated())
{
    dataDirectoryProblem = DataDirectorySecurity.Secure(CollectorConfigFile.DataDirectory, removedEntries);
    if (dataDirectoryProblem is not null)
    {
        Console.Error.WriteLine(dataDirectoryProblem);
    }
}

var dataDirectoryUsable = dataDirectoryProblem is null;

// Optional settings file; see docs/PROTOCOL.md for the keys. The command line comes last so it wins.
string? configProblem = null;
if (dataDirectoryUsable)
{
    try
    {
        // Tried on its own first: a file the loader can't read or bind (a typo, a duplicate key, "PollIntervalMs":
        // "fast") would otherwise stop the service from starting at all, before it can log why. The collector then runs
        // on its defaults and logs the problem.
        var probe = new ConfigurationBuilder()
            .AddJsonFile(CollectorConfigFile.DefaultPath, optional: true, reloadOnChange: false)
            .Build();
        try
        {
            _ = probe.GetSection(CollectorOptions.SectionName).Get<CollectorOptions>();
        }
        finally
        {
            (probe as IDisposable)?.Dispose();
        }

        builder.Configuration.AddJsonFile(CollectorConfigFile.DefaultPath, optional: true, reloadOnChange: false);
    }
    catch (Exception ex) when (ex is InvalidDataException or FormatException or InvalidOperationException or IOException
                                   or UnauthorizedAccessException or System.Text.Json.JsonException)
    {
        configProblem = ex.Message;
        Console.Error.WriteLine($"collector.json ignored: {ex.Message}");
    }
}

builder.Configuration.AddCommandLine(args, switchMappings);

builder.Services.AddWindowsService(options => options.ServiceName = "SpaceDeckCollector");
SafeLoggerFactory.Register(builder.Services);
builder.Services.Configure<CollectorOptions>(builder.Configuration.GetSection(CollectorOptions.SectionName));
builder.Services.PostConfigure<CollectorOptions>(o =>
{
    o.ReplayFile = replayFile;
    o.ParentProcessId = parentProcessId;
});

var collectorOptions = builder.Configuration.GetSection(CollectorOptions.SectionName).Get<CollectorOptions>() ?? new CollectorOptions();
collectorOptions.ReplayFile = replayFile;
collectorOptions.ParentProcessId = parentProcessId;

// A replay must not touch the real collector's files (history, logs, settings), which may also be admin-only. Each
// replay window gets its own folder (by the app's process id), so two replays never append to the same log file.
var dataDirectory = isReplay
    ? Path.Combine(Path.GetTempPath(), "SpaceDeck-replay", (parentProcessId ?? Environment.ProcessId).ToString(CultureInfo.InvariantCulture))
    : CollectorConfigFile.DataDirectory;

DiskHistory? disk = null;
string? diskProblem = null;
if (collectorOptions.DiskHistoryEnabled && !isReplay && dataDirectoryUsable)
{
    try
    {
        disk = new DiskHistory(new DiskHistoryOptions
        {
            Directory = Path.Combine(dataDirectory, "history"),
            RawHours = Math.Clamp(collectorOptions.DiskRawHours, 1, 24 * 7),
            MinuteDays = Math.Clamp(collectorOptions.DiskMinuteDays, 1, 366),
            HourDays = Math.Clamp(collectorOptions.DiskHourDays, 1, 3660),
            MaxBytes = Math.Clamp(collectorOptions.DiskHistoryMaxMB, 50, 100_000) * 1024L * 1024L,
        });
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        diskProblem = ex.Message;
        Console.Error.WriteLine($"Disk history disabled: {ex.Message}");
    }
}

// Crash reports and the crash recorder (docs/PROTOCOL.md, Stability): the recorder moves the previous run's readings
// aside before it writes anything, so they are still there for a report when this start follows a crash.
var crashReportDirectory = !isReplay && dataDirectoryUsable ? Path.Combine(dataDirectory, "crash-reports") : null;
CrashRingRecorder? crashRing = null;
string? crashRingProblem = null;
if (collectorOptions.CrashRecorderEnabled && crashReportDirectory is not null)
{
    try
    {
        crashRing = new CrashRingRecorder(Path.Combine(crashReportDirectory, "ring"));
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        crashRingProblem = ex.Message;
        Console.Error.WriteLine($"Crash recorder disabled: {ex.Message}");
    }
}

// A run that ended without stopping (crash, error exit) is counted at the next start; several in a few minutes make a
// restart loop, and then the collector stays on instead of ending again (Windows would restart it without end).
var restartHistory = !isReplay && dataDirectoryUsable;
var nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
long[] unexpectedEnds = restartHistory ? RestartHistory.Start(dataDirectory, nowUnixMs, bootUnixMs: nowUnixMs - Environment.TickCount64) : [];
var restartLoop = SpaceDeck.Core.Stability.RestartLoop.IsLooping(unexpectedEnds) ? unexpectedEnds.Length : 0;

var persistBlockedReason = dataDirectoryProblem is null ? null : $"Settings can't be saved: {dataDirectoryProblem}";
builder.Services.AddSingleton(new SensorHub(collectorOptions.HistoryCapacity(), collectorOptions.PollIntervalMs, disk, crashRing) { DiskProblem = diskProblem });

// Readings from SpaceDeck's FanControl plugin (docs/PLUGIN-PIPE.md). One bridge source for the collector's lifetime,
// shared by the plugin pipe server (which feeds it) and the source factory (which hands the same instance to every
// re-open of the poll loop's sources), so a sensor-group change neither loses its catalog nor the connected plugin.
// A replay plays its recording only: no plugin pipe, no bridge.
if (!isReplay)
{
    builder.Services.AddSingleton(_ => new PluginBridgeSource());
    builder.Services.AddSingleton<IPluginClientVerifier, FanControlClientVerifier>();
    builder.Services.AddHostedService(sp => new PluginPipeServer(
        sp.GetRequiredService<PluginBridgeSource>(),
        sp.GetRequiredService<IPluginClientVerifier>(),
        sp.GetRequiredService<ILogger<PluginPipeServer>>()));

    // Cooler screens (docs/SCREEN-PIPE.md): app clients send frames for screens the plugin listed; the screen pipe hands
    // them to the same plugin, checked like the plugin pipe's client.
    builder.Services.AddSingleton(sp => new ScreenRelay(sp.GetRequiredService<PluginBridgeSource>(), sp.GetRequiredService<ILogger<ScreenRelay>>()));
    builder.Services.AddHostedService(sp => new ScreenPipeServer(
        sp.GetRequiredService<ScreenRelay>(),
        sp.GetRequiredService<IPluginClientVerifier>(),
        sp.GetRequiredService<ILogger<ScreenPipeServer>>()));

    // The user's "Restart cooler USB": Windows restarts a hung cooler's USB device (docs/PROTOCOL.md). Never by itself.
    builder.Services.AddHostedService(sp => new CoolerUsbRestarter(
        sp.GetRequiredService<SensorHub>(),
        sp.GetRequiredService<PluginBridgeSource>(),
        new WindowsCoolerUsb(),
        new CoolerRestartLog(dataDirectoryUsable ? dataDirectory : null),
        sp.GetRequiredService<ILogger<CoolerUsbRestarter>>()));
}

FileLoggerProvider? fileLogger = null;
var crashing = false;

// A failing background service makes the host stop cleanly, which Windows doesn't count as a crash: the service would
// stay stopped. Ending the process with an error code instead lets Windows restart it. What is queued is written first.
void ExitAfterCrash()
{
    crashing = true; // the host stops on the way out: this end must still count at the next start
    disk?.Dispose();
    crashRing?.Dispose();
    fileLogger?.Dispose();
    Environment.Exit(1);
}

builder.Services.AddSingleton<ISensorSourceFactory>(sp => new DefaultSensorSourceFactory(sp.GetService<PluginBridgeSource>(), sp.GetRequiredService<ILoggerFactory>(),
    dataDirectory: dataDirectoryUsable ? dataDirectory : null));
builder.Services.AddHostedService(sp => new PollingService(
    sp.GetRequiredService<SensorHub>(),
    sp.GetRequiredService<ISensorSourceFactory>(),
    sp.GetRequiredService<IOptions<CollectorOptions>>(),
    sp.GetRequiredService<ILogger<PollingService>>(),
    configPath: null,
    persistBlockedReason: persistBlockedReason,
    extraStatuses: sp.GetService<ScreenRelay>() is { } screens ? screens.StatusEntries : null,
    fatalExit: isReplay ? null : ExitAfterCrash,
    restartLoop: restartLoop));
builder.Services.AddHostedService<PipeServer>();

// WHEA logbook and crash reports from the System log; off the poll thread. A replay plays a recording: not this PC.
if (!isReplay)
{
    builder.Services.AddHostedService(sp => new StabilityMonitor(
        sp.GetRequiredService<SensorHub>(),
        new WindowsStabilityEventLog(),
        crashReportDirectory,
        crashRing?.LastRunFiles ?? [],
        sp.GetRequiredService<ILogger<StabilityMonitor>>(),
        olderRunFiles: crashRing?.OlderRunFiles));
}
if (parentProcessId is { } parentPid)
{
    builder.Services.AddHostedService(sp => new ParentProcessWatcher(parentPid, sp.GetRequiredService<IHostApplicationLifetime>()));
}

string? fileLogProblem = null;
if (dataDirectoryUsable)
{
    try
    {
        fileLogger = new FileLoggerProvider(Path.Combine(dataDirectory, "logs"));
        builder.Logging.AddProvider(fileLogger);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        fileLogProblem = ex.Message;
        Console.Error.WriteLine($"File logging disabled: {ex.Message}");
    }
}

using var host = builder.Build();
var startupLogger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SpaceDeck.Collector.Startup");
if (dllSearchProblem is not null)
{
    DllSearchLog.LogNotRestricted(startupLogger, dllSearchProblem);
}

if (dataDirectoryProblem is not null)
{
    DataDirectorySecurity.LogUnsafe(startupLogger, CollectorConfigFile.DataDirectory, dataDirectoryProblem);
}

foreach (var path in removedEntries)
{
    DataDirectorySecurity.LogRemoved(startupLogger, path);
}

if (configProblem is not null)
{
    CollectorConfigFile.LogIgnored(startupLogger, CollectorConfigFile.DefaultPath, configProblem);
}

if (fileLogProblem is not null)
{
    // Goes to Windows' event log, the only other place a service can write to.
    FileLoggerProvider.LogDisabled(startupLogger, fileLogProblem);
}

if (crashRingProblem is not null)
{
    CrashRecorderLog.LogDisabled(startupLogger, crashRingProblem);
}

if (!isReplay)
{
    // A clean stop isn't counted at the next start. Marked as soon as stopping starts: at a Windows shutdown or update
    // reboot the process can be ended before RunAsync returns.
    host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(() =>
    {
        // Stopping because a side service failed: end with an error code before Windows hears of a clean stop, or the
        // collector would stay off. Not in a restart loop: then it is what keeps failing.
        if (!crashing && restartLoop == 0 && FailedServices.Find(host.Services.GetServices<IHostedService>()) is { } failed)
        {
            FailedServices.LogFailed(startupLogger, failed.Error, failed.Name);
            ExitAfterCrash();
        }

        if (!crashing && restartHistory)
        {
            RestartHistory.Stopped(dataDirectory);
        }
    });
}

await host.RunAsync();

disk?.Dispose(); // writes the last minute and closes files
crashRing?.Dispose(); // writes the last queued readings

// Instances passed to AddProvider aren't disposed by the host; flush queued log lines ourselves.
fileLogger?.Dispose();
