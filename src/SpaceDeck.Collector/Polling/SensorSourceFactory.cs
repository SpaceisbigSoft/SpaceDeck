using Microsoft.Extensions.Logging.Abstractions;
using SpaceDeck.Collector.GpuHost;
using SpaceDeck.Collector.Plugins;
using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Replay;
using SpaceDeck.Sources.Lhm;

namespace SpaceDeck.Collector.Polling;

/// <summary>Creates the sensor sources for the current settings. Swappable so tests can use fakes.</summary>
public interface ISensorSourceFactory
{
    IReadOnlyList<ISensorSource> Create(CollectorOptions options);
}

/// <summary>
/// Production sources: LibreHardwareMonitor (on PawnIO), the GPUs from the GPU reader process when that is how they are
/// read (<see cref="CollectorOptions.GpuReader"/>, <c>docs/GPU-READER.md</c>), then the Lian Li readings FanControl's
/// plugin sends over the plugin pipe (SpaceDeck never opens those devices itself: FanControl.LianLi owns them). In replay
/// mode only the recording is played; no hardware is touched and no plugin is listened to.
/// </summary>
/// <param name="pluginBridge">
/// The collector's one plugin bridge, fed by <see cref="PluginPipeServer"/>; null for none. Every <see cref="Create"/>
/// returns this same instance, so re-opening the sources (sensor groups changed) keeps its catalog and its pipe feed.
/// </param>
/// <param name="loggerFactory">Loggers for the GPU reader; null for none (tests).</param>
/// <param name="gpuHostPath">Full path of the GPU reader; null for <see cref="GpuHostProtocol.ExeName"/> next to the collector.</param>
/// <param name="dataDirectory">Where the hardware source remembers what an earlier start found; null when it may not write there.</param>
public sealed partial class DefaultSensorSourceFactory(PluginBridgeSource? pluginBridge = null, ILoggerFactory? loggerFactory = null,
    string? gpuHostPath = null, string? dataDirectory = null) : ISensorSourceFactory
{
    private readonly ILoggerFactory _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
    private readonly HardwareTurn _hardwareTurn = new();
    private readonly StuckReaders _stuckReaders = new();
    private readonly string _gpuHostPath = gpuHostPath ?? Path.Combine(AppContext.BaseDirectory, GpuHostProtocol.ExeName);

    public IReadOnlyList<ISensorSource> Create(CollectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.IsReplay)
        {
            return [new ReplaySource(options.ReplayFile!)];
        }

        var gpuReader = options.ReadsGpus ? options.GpuReader : GpuReaderMode.Off;
        string? note = null;
        if (gpuReader == GpuReaderMode.SeparateProcess && !File.Exists(_gpuHostPath))
        {
            // A debug run straight from the collector's build folder, or a damaged install: read the GPUs as before
            // rather than not at all.
            LogGpuHostMissing(_loggerFactory.CreateLogger<DefaultSensorSourceFactory>(), _gpuHostPath);
            gpuReader = GpuReaderMode.InCollector;
            note = $"The file {GpuHostProtocol.ExeName} is missing (an antivirus program may have removed it), so graphics cards are read in a less safe way. Installing SpaceDeck again puts it back.";
        }

        var sources = new List<ISensorSource>
        {
            // On its own thread: a device that takes seconds (the CPU waiting for a busy core) doesn't hold up the
            // GPU reader, the cooler or the clients.
            new HardwareThreadSource(new LhmSource(new LhmOptions
            {
                // Off in the collector unless it reads the GPUs itself: with the group closed, NVIDIA's NVML is never loaded here.
                Gpu = gpuReader == GpuReaderMode.InCollector,
                Storage = options.StorageEnabled,
                Network = options.NetworkEnabled,
                Controller = options.ControllersEnabled,
                MemoryTemperatures = options.MemoryTemperaturesEnabled,
                MemoryModulesFile = dataDirectory is null ? null : Path.Combine(dataDirectory, "memory-modules.txt"),
                Note = note,
            }), _loggerFactory.CreateLogger<HardwareThreadSource>(), turn: _hardwareTurn),
        };

        if (gpuReader == GpuReaderMode.SeparateProcess)
        {
            sources.Add(new GpuHostSource(_gpuHostPath, _loggerFactory.CreateLogger<GpuHostSource>(), stuck: _stuckReaders));
        }

        if (pluginBridge is not null)
        {
            sources.Add(pluginBridge);
        }

        return sources;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The GPU reader {Path} isn't there, so the collector reads the GPUs itself (a crash in a GPU driver library then ends the collector).")]
    private static partial void LogGpuHostMissing(ILogger logger, string path);
}
