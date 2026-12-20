using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Sources.Lhm;
using SpaceDeck.Sources.Lhm.SystemChecks;

// SpaceDeck GPU reader (docs/GPU-READER.md). Started by the collector only, from its own folder, with pipes for standard
// input and output: it opens LibreHardwareMonitor's GPU group (NVIDIA's NvAPI and NVML, AMD's ADL, Intel's GPUs), and for
// every request byte on standard input reads the GPUs and answers with FrameCodec frames on standard output. A crash
// inside a vendor library ends this process; the collector logs it and starts a new one. When standard input ends (the
// collector closed it, or the collector itself ended), it closes LHM and exits. Everything runs on this one thread: LHM
// is not thread-safe.

// First, before anything can load LHM: vendor DLLs (nvml.dll, nvapi64.dll) come from the program folder and System32 only,
// never from PATH or the current folder. This process runs as LocalSystem, like the collector that starts it.
if (DllSearch.RestrictToProgramAndSystemFolders() is { } dllSearchProblem)
{
    Console.Error.WriteLine(dllSearchProblem);
}

// Frames go to standard output, so nothing else may write there: a stray Console.Write (from any library) would break
// the framing. Standard error is free for diagnostics; the collector logs what arrives there.
using var output = Console.OpenStandardOutput();
Console.SetOut(TextWriter.Null);
using var input = Console.OpenStandardInput();

using var source = new LhmSource(new LhmOptions
{
    Cpu = false,
    Gpu = false,
    Motherboard = false,
    Memory = false,
    Controller = false,
    Psu = false,
    Battery = false,
    Storage = false,
    Network = false,
    GpusOnly = true,
});

try
{
    source.Open();
    var status = new SourceStatusEntry(source.Name, source.Status, source.StatusMessage);
    FrameCodec.Write(output, new SourceStatusMessage([status]));
    FrameCodec.Write(output, new CatalogMessage(source.Catalog));

    var requests = new byte[64];
    var readings = Array.Empty<SensorReading>();
    long sequence = 0;

    // One read takes every request byte waiting, so a backlog is answered once. 0 = standard input ended.
    while (input.Read(requests) > 0)
    {
        source.Update();
        if (source.TakeNotice() is { } notice)
        {
            Console.Error.WriteLine(notice); // the collector logs it
        }

        if (source.TryRefreshCatalog())
        {
            FrameCodec.Write(output, new CatalogMessage(source.Catalog));
        }

        if (source.Status != status.Status || !string.Equals(source.StatusMessage, status.Message, StringComparison.Ordinal))
        {
            status = new SourceStatusEntry(source.Name, source.Status, source.StatusMessage);
            FrameCodec.Write(output, new SourceStatusMessage([status]));
        }

        var catalog = source.Catalog;
        if (readings.Length != catalog.Sensors.Count)
        {
            readings = new SensorReading[catalog.Sensors.Count];
        }

        source.Read(readings);
        var values = new float?[readings.Length];
        var min = new float?[readings.Length];
        var max = new float?[readings.Length];
        for (var i = 0; i < readings.Length; i++)
        {
            values[i] = readings[i].Value;
            min[i] = readings[i].Min;
            max[i] = readings[i].Max;
        }

        FrameCodec.Write(output, new ValuesMessage(catalog.Version, ++sequence, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), values, min, max));
    }
}
catch (IOException ex)
{
    // A pipe to the collector broke: it is stopping, or it ended this reader. Closing LHM (below) is all that's left.
    Console.Error.WriteLine($"GPU reader pipe closed: {ex.Message}");
}

return 0;
