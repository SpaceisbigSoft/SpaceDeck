namespace SpaceDeck.Core.GpuHost;

/// <summary>
/// Names and limits of the GPU reader (<c>docs/GPU-READER.md</c>): a child process of the collector that opens
/// LibreHardwareMonitor's GPU group only, so a crash in a vendor library (NVIDIA's <c>nvml.dll</c>) ends that process and
/// not the collector.
/// </summary>
/// <remarks>
/// The collector writes one <see cref="ReadRequest"/> byte to the child's standard input per poll; the child reads its
/// GPUs and answers on standard output with <see cref="SpaceDeck.Core.Protocol.FrameCodec"/> frames: a <c>SourceStatusMessage</c> and a
/// <c>CatalogMessage</c> after opening and whenever they change, then one <c>ValuesMessage</c> per request. The end of
/// standard input (the collector closed it, or ended) tells the child to close and exit.
/// </remarks>
public static class GpuHostProtocol
{
    /// <summary>The child's file name, next to <c>SpaceDeck.Collector.exe</c>.</summary>
    public const string ExeName = "SpaceDeck.GpuHost.exe";

    /// <summary>The byte the collector sends for "read the GPUs now and send the values".</summary>
    public const byte ReadRequest = 1;

    /// <summary>Largest frame the collector accepts from the child (a GPU catalog is a few KB).</summary>
    public const int MaxFrameBytes = 1024 * 1024;

    /// <summary>
    /// Lifetime caps of the kept catalog (<see cref="GpuHostFeed"/>), which collects every id the child ever sent; far
    /// above any real machine (a GPU has a few dozen sensors).
    /// </summary>
    public const int MaxHardware = 64;

    /// <inheritdoc cref="MaxHardware"/>
    public const int MaxSensors = 2048;
}
