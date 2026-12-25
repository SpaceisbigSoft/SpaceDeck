using SpaceDeck.Core.Model;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Stability;

/// <summary>
/// The crash recorder: the last minutes of temperatures, power, voltages, clocks, loads and fans in a small fixed-size
/// file (<see cref="CrashRing"/>) written through to the disk every <see cref="FlushInterval"/>, so they survive a blue
/// screen or a power cut. Disk history doesn't: it writes into the Windows file cache, which a crash loses.
/// </summary>
/// <remarks>
/// <para>The poll thread only queues samples (<see cref="SetSensors"/>, <see cref="Append"/>: no disk I/O there); a
/// timer writes them. At most one sample a second is kept, <see cref="Slots"/> of them (12 minutes at the default 1 s
/// interval, longer at slower ones).</para>
/// <para>Files: <c>current.sdr</c> is being written; when the catalog changes it becomes <c>previous.sdr</c> and a new
/// one starts, so a sensor-group change doesn't throw away the minutes before it. At start both are moved to
/// <c>last-run*.sdr</c>: those hold what the collector saw before this start, read by <see cref="StabilityMonitor"/>
/// for a crash report. The two runs before that are kept too (<c>last-run*-2.sdr</c>, <c>-3</c>), so a collector that
/// restarts before the report is written doesn't lose the minutes before the crash.</para>
/// </remarks>
public sealed class CrashRingRecorder : IDisposable
{
    /// <summary>12 minutes at one sample a second.</summary>
    public const int Slots = 720;

    /// <summary>How much a crash can lose; also how often the disk is written to (a few hundred bytes each time).</summary>
    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(2);

    /// <summary>Samples closer together than this are skipped (fast poll intervals would only shorten the window).</summary>
    private const long MinSpacingMs = 900;

    /// <summary>Samples a file must hold to push out <see cref="PreviousName"/>: two quick changes must not lose the minutes before.</summary>
    internal const int MinSamplesToKeep = 30;

    /// <summary>Tries (one per flush) to move a full file aside before it is given up, so recording never stands still for good.</summary>
    internal const int MaxMoveTries = 15;

    private const string CurrentName = "current.sdr";
    private const string PreviousName = "previous.sdr";

    private readonly string _directory;

    // Poll thread → writer handoff.
    private readonly Lock _pendingLock = new();
    private readonly List<(Layout Layout, long Time, float[] Values)> _pending = [];
    private Layout? _layout;
    private long? _lastQueuedUnixMs;

    // Writer side (timer, Dispose).
    private readonly Lock _ioLock = new();
    private readonly Timer? _timer;
    private Layout? _fileLayout;
    private FileStream? _stream;

    /// <summary>Samples written to <see cref="CurrentName"/>; also right after a write error closed it.</summary>
    private long _nextSlot;
    private int _moveTries;
    private bool _disposed;

    /// <param name="directory">Where the files go; created when missing.</param>
    /// <param name="startTimer">False in tests, which call <see cref="Flush"/> themselves.</param>
    /// <exception cref="IOException">The folder can't be created.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be created.</exception>
    public CrashRingRecorder(string directory, bool startTimer = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = directory;
        Directory.CreateDirectory(directory);
        LastRunFiles = RotateLastRun();
        OlderRunFiles = [.. OlderRuns.Select(FilesOfRun).Where(f => f.Length > 0)];
        if (startTimer)
        {
            _timer = new Timer(_ => Flush(), null, FlushInterval, FlushInterval);
        }
    }

    /// <summary>The files from before this start (oldest layout first); empty when there are none.</summary>
    public IReadOnlyList<string> LastRunFiles { get; }

    /// <summary>The files of the runs before that one, newest run first.</summary>
    public IReadOnlyList<IReadOnlyList<string>> OlderRunFiles { get; }

    /// <summary>The last write problem, or null while writing works.</summary>
    public string? LastError { get; private set; }

    /// <summary>Makes the next write fail (tests).</summary>
    internal bool FailNextWrite { get; set; }

    /// <summary>The catalog changed: samples from now on use its recorded sensors.</summary>
    public void SetSensors(SensorCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var hardware = catalog.Hardware.GroupBy(h => h.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
        var sensors = new List<CrashRingSensor>();
        var indices = new List<int>();
        for (var i = 0; i < catalog.Sensors.Count && sensors.Count < CrashRing.MaxSensors; i++)
        {
            var s = catalog.Sensors[i];
            if (CrashRing.IsRecorded(s.Kind))
            {
                sensors.Add(new CrashRingSensor(s.Id, s.Name, hardware.GetValueOrDefault(s.HardwareId, ""), s.Kind));
                indices.Add(i);
            }
        }

        var layout = new Layout(catalog.Sensors.Count, [.. indices], CrashRing.Header(sensors, Slots));
        lock (_pendingLock)
        {
            // The same sensors again (a plugin that reconnected): the file goes on.
            if (_layout is not { } old || !old.SameAs(layout) || sensors.Count == 0)
            {
                _layout = sensors.Count == 0 ? null : layout;
            }
        }
    }

    /// <summary>Queues one sample (values in catalog order); at most one a second is kept.</summary>
    public void Append(long timestampUnixMs, IReadOnlyList<float?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        lock (_pendingLock)
        {
            if (_layout is not { } layout || values.Count != layout.CatalogCount
                || (_lastQueuedUnixMs is { } last && timestampUnixMs - last < MinSpacingMs && timestampUnixMs >= last))
            {
                return;
            }

            var picked = new float[layout.Indices.Length];
            for (var i = 0; i < picked.Length; i++)
            {
                picked[i] = values[layout.Indices[i]] ?? float.NaN;
            }

            _lastQueuedUnixMs = timestampUnixMs;
            if (_pending.Count >= Slots)
            {
                _pending.RemoveAt(0); // the writer is stuck (disk gone): keep the newest minutes only
            }

            _pending.Add((layout, timestampUnixMs, picked));
        }
    }

    /// <summary>Writes the queued samples through to the disk. Runs on the timer; never throws.</summary>
    public void Flush()
    {
        // A slow disk must not pile up timer callbacks: a flush still running takes the next one's samples too.
        if (!_ioLock.TryEnter())
        {
            return;
        }

        try
        {
            FlushLocked();
        }
        finally
        {
            _ioLock.Exit();
        }
    }

    /// <summary>Writes what is still queued and closes the file.</summary>
    public void Dispose()
    {
        _timer?.Dispose();
        lock (_ioLock) // waits for a timer flush still running
        {
            FlushLocked();
            _disposed = true;
            CloseFile();
        }
    }

    /// <summary>Holding <see cref="_ioLock"/>: writes the queued samples.</summary>
    private void FlushLocked()
    {
        if (_disposed)
        {
            return;
        }

        List<(Layout Layout, long Time, float[] Values)> batch;
        lock (_pendingLock)
        {
            if (_pending.Count == 0)
            {
                return;
            }

            batch = [.. _pending];
            _pending.Clear();
        }

        var written = 0;
        try
        {
            foreach (var (layout, time, values) in batch)
            {
                if (!ReferenceEquals(layout, _fileLayout))
                {
                    StartFile(layout);
                }

                WriteSlot(layout, time, values);
                written++;
            }

            LastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException or NotSupportedException or ArgumentException)
        {
            // Disk full, folder gone…: close the file and start a new one with the next samples; what it holds is kept as
            // previous.sdr. (A timer callback that throws would end the service.)
            LastError = ex.Message;
            CloseFile();
            if (ex is IOException or UnauthorizedAccessException)
            {
                PutBack(batch, written);
            }
        }
    }

    /// <summary>What a disk problem kept from being written waits for the next flush, the newest <see cref="Slots"/> at most.</summary>
    private void PutBack(List<(Layout Layout, long Time, float[] Values)> batch, int written)
    {
        lock (_pendingLock)
        {
            _pending.InsertRange(0, batch.Skip(written));
            if (_pending.Count > Slots)
            {
                _pending.RemoveRange(0, _pending.Count - Slots);
            }
        }
    }

    /// <summary>File name endings of the kept runs before the last one, newest first.</summary>
    private static readonly string[] OlderRuns = ["-2", "-3"];

    private static string[] NamesOfRun(string run) => [$"last-run-previous{run}.sdr", $"last-run{run}.sdr"];

    private string[] FilesOfRun(string run) => [.. NamesOfRun(run).Select(n => Path.Combine(_directory, n)).Where(File.Exists)];

    /// <summary>Moves every kept run one place back; the oldest is replaced.</summary>
    private void AgeOlderRuns()
    {
        for (var i = OlderRuns.Length - 1; i >= 0; i--)
        {
            var from = NamesOfRun(i == 0 ? "" : OlderRuns[i - 1]);
            var to = NamesOfRun(OlderRuns[i]);
            for (var f = 0; f < from.Length; f++)
            {
                var source = Path.Combine(_directory, from[f]);
                var target = Path.Combine(_directory, to[f]);
                try
                {
                    if (File.Exists(source))
                    {
                        File.Move(source, target, overwrite: true);
                    }
                    else
                    {
                        File.Delete(target); // each run keeps its own two files only
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LastError = ex.Message;
                }
            }
        }
    }

    /// <summary>Moves the previous run's files aside for the crash report.</summary>
    private string[] RotateLastRun()
    {
        AgeOlderRuns();
        var moved = new List<string>();
        foreach (var (sourceName, targetName) in new[] { (PreviousName, "last-run-previous.sdr"), (CurrentName, "last-run.sdr") })
        {
            var source = Path.Combine(_directory, sourceName);
            var target = Path.Combine(_directory, targetName);
            try
            {
                if (File.Exists(source))
                {
                    File.Move(source, target, overwrite: true);
                    moved.Add(target);
                }
                else if (File.Exists(target))
                {
                    File.Delete(target); // couldn't be moved back: not what came before this start
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LastError = ex.Message;
            }
        }

        return [.. moved];
    }

    private void StartFile(Layout layout)
    {
        // A file of an earlier layout in this run, or one closed after a write error, becomes previous.sdr, unless it holds
        // next to nothing and would push out a fuller one.
        CloseFile();
        var current = Path.Combine(_directory, CurrentName);
        var previous = Path.Combine(_directory, PreviousName);
        if (_nextSlot > 0 && _moveTries < MaxMoveTries && File.Exists(current) && (_nextSlot >= MinSamplesToKeep || !File.Exists(previous)))
        {
            _moveTries++;
            File.Move(current, previous, overwrite: true); // held by another program: it stays as it is until the next flush
        }

        _moveTries = 0;
        _nextSlot = 0;

        // Written through, unbuffered: each slot reaches the disk when written, not when Windows' cache gets to it.
        _stream = new FileStream(current, FileMode.Create, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete, bufferSize: 0, FileOptions.WriteThrough);
        _stream.Write(layout.Header);
        _stream.SetLength(layout.Header.Length + ((long)Slots * layout.SlotSize)); // zeros: empty slots
        _stream.Flush(flushToDisk: true);
        _fileLayout = layout;
    }

    private void WriteSlot(Layout layout, long time, float[] values)
    {
        if (_stream is not { } stream)
        {
            return; // StartFile always opens one first
        }

        if (FailNextWrite)
        {
            FailNextWrite = false;
            throw new IOException("Test.");
        }

        var slot = new byte[layout.SlotSize];
        CrashRing.WriteSlot(slot, time, values);
        stream.Position = layout.Header.Length + ((_nextSlot % Slots) * layout.SlotSize);
        stream.Write(slot);
        _nextSlot++;
    }

    private void CloseFile()
    {
        try
        {
            _stream?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
        }

        _stream = null;
        _fileLayout = null;
    }

    /// <summary>One catalog's recorded sensors: where they are in a values frame and the file header for them.</summary>
    private sealed class Layout(int catalogCount, int[] indices, byte[] header)
    {
        public int CatalogCount { get; } = catalogCount;

        public int[] Indices { get; } = indices;

        public byte[] Header { get; } = header;

        public int SlotSize { get; } = CrashRing.SlotSize(indices.Length);

        public bool SameAs(Layout other) =>
            CatalogCount == other.CatalogCount && Indices.AsSpan().SequenceEqual(other.Indices) && Header.AsSpan().SequenceEqual(other.Header);
    }
}
