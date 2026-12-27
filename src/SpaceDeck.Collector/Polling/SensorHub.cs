using SpaceDeck.Collector.Stability;
using SpaceDeck.Collector.Storage;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Polling;

/// <summary>
/// The collector's shared state: the current catalog, the latest values, source health and history.
/// The poll thread publishes; pipe clients subscribe and take snapshots.
/// </summary>
/// <remarks>Events are raised on the poll thread. Handlers must be quick and must not throw.</remarks>
public sealed class SensorHub
{
    private readonly Lock _lock = new();
    private SensorCatalog _catalog = SensorCatalog.Empty;
    private ValuesMessage? _latestValues;
    private SourceStatusEntry[] _statuses = [];
    private readonly Lock _configLock = new();

    /// <summary>Settings changes waiting for the poll thread, merged: those to be saved, and those for now only (none of them
    /// changed again by a later one to be saved), which are applied after them.</summary>
    private SetConfigRequest? _pendingSaved;
    private SetConfigRequest? _pendingForNow;
    private bool _pendingRestartSensors;
    private CollectorStatusMessage? _collectorStatus;
    private StabilityMessage? _stability;
    private CoolerRestartMessage? _coolerRestart;
    private int _pollIntervalMs;

    // Min/max resets waiting for the poll thread, merged: "all sensors", or a set of ids (bounded, so a client
    // sending resets faster than the poll thread takes them can't grow memory).
    private const int MaxPendingResetIds = 10_000;
    private readonly HashSet<string> _pendingResetIds = new(StringComparer.Ordinal);
    private bool _pendingResetAll;

    /// <param name="crashRing">The crash recorder (null when off): fed the catalog and values like the disk history.</param>
    public SensorHub(int historyCapacity, int pollIntervalMs, DiskHistory? disk = null, CrashRingRecorder? crashRing = null)
    {
        History = new HistoryStore(historyCapacity);
        Disk = disk;
        _calculated = disk is null ? null : new CalculatedColumns(disk.Folder);
        CrashRing = crashRing;
        _pollIntervalMs = CollectorOptions.ClampInterval(pollIntervalMs);
    }

    public HistoryStore History { get; }

    /// <summary>Kept with the history only; null without one on disk (samples in memory give the same results from the inputs).</summary>
    private readonly CalculatedColumns? _calculated;

    /// <summary>What to work out and keep from the next reading on (<see cref="SetCalculatedRequest"/>).</summary>
    internal void RequestCalculated(CalculatedColumn[]? columns) => _calculated?.Request(columns);

    /// <summary>Long history on disk (null when disabled or unavailable).</summary>
    public DiskHistory? Disk { get; }

    /// <summary>Why long history isn't being saved right now, or null while it is (or is switched off).</summary>
    internal string? DiskProblem { get; set; }

    /// <summary>
    /// The values being published now repeat an earlier poll's, because a hardware read is late (<see cref="ISensorSource.IsRepeating"/>).
    /// For the check of the pump header, which must not rest on old numbers; asked from <see cref="ValuesPublished"/>. The
    /// plugin's repeats don't count here: it doesn't read that header, and goes quiet just when a cooler restarts.
    /// </summary>
    internal bool IsRepeating { get; set; }

    /// <summary>
    /// When the values being published now were read (<see cref="ISensorSource.ReadAt"/>, the oldest of the sources); null = now.
    /// Asked from <see cref="ValuesPublished"/>, like <see cref="IsRepeating"/> and <see cref="IsHeldBack"/>.
    /// </summary>
    internal long? ReadAt { get; set; }

    /// <summary>Whether the value at this place in the catalog is an older one, shown while a jump waits to be confirmed.</summary>
    internal Func<int, bool> IsHeldBack { get; set; } = _ => false;

    /// <summary>The sources are about to be closed (and mostly opened again): no readings until then. On the poll thread.</summary>
    internal event Action? SourcesClosing;

    internal void AnnounceSourcesClosing() => SourcesClosing?.Invoke();

    /// <summary>The last minutes of readings, kept so they survive a crash (null when off).</summary>
    public CrashRingRecorder? CrashRing { get; }

    /// <summary>Queues a min/max reset (null = all sensors); the poll thread applies it on its next read.</summary>
    public void RequestResetMinMax(string[]? sensorIds)
    {
        lock (_configLock)
        {
            if (sensorIds is null)
            {
                _pendingResetAll = true;
                _pendingResetIds.Clear();
                return;
            }

            if (_pendingResetAll)
            {
                return; // already covered
            }

            foreach (var id in sensorIds)
            {
                if (_pendingResetIds.Count >= MaxPendingResetIds)
                {
                    break; // more ids than any catalog has: the rest can't be real sensors
                }

                if (id is not null)
                {
                    _pendingResetIds.Add(id);
                }
            }
        }
    }

    /// <summary>Takes the queued resets: all sensors, or these ids (false and empty when nothing is queued).</summary>
    internal (bool All, string[] Ids) TakeResetRequests()
    {
        lock (_configLock)
        {
            var taken = (_pendingResetAll, _pendingResetIds.ToArray());
            _pendingResetAll = false;
            _pendingResetIds.Clear();
            return taken;
        }
    }

    public int PollIntervalMs => Volatile.Read(ref _pollIntervalMs);

    public event Action<SensorCatalog>? CatalogChanged;

    public event Action<ValuesMessage>? ValuesPublished;

    public event Action<SourceStatusEntry[]>? StatusChanged;

    /// <summary>The collector's settings changed (or were first published).</summary>
    public event Action<CollectorStatusMessage>? CollectorStatusChanged;

    /// <summary>The stability logbook or the crash reports changed. Raised on the stability monitor's thread.</summary>
    public event Action<StabilityMessage>? StabilityChanged;

    /// <summary>The latest stability logbook and crash reports, or null before the first (and in a replay).</summary>
    public StabilityMessage? Stability
    {
        get
        {
            lock (_lock)
            {
                return _stability;
            }
        }
    }

    /// <summary>Whether the cooler's USB connection may be restarted changed. Raised on the restarter's threads.</summary>
    public event Action<CoolerRestartMessage>? CoolerRestartChanged;

    /// <summary>A client that may change things pressed "Restart cooler USB". Handled at once or refused, never kept for later.</summary>
    internal event Action<CoolerRestartPress>? CoolerUsbRestartRequested;

    /// <summary>The latest state of the cooler's USB restart, or null when this collector offers none (a replay).</summary>
    public CoolerRestartMessage? CoolerRestart
    {
        get
        {
            lock (_lock)
            {
                return _coolerRestart;
            }
        }
    }

    internal void RequestCoolerUsbRestart(CoolerRestartPress press) => CoolerUsbRestartRequested?.Invoke(press);

    internal void PublishCoolerRestart(CoolerRestartMessage message)
    {
        lock (_lock)
        {
            _coolerRestart = message;
        }

        Raise(CoolerRestartChanged, message);
    }

    /// <summary>Current settings/run mode, or null before the poll thread has started.</summary>
    public CollectorStatusMessage? CollectorStatus
    {
        get
        {
            lock (_lock)
            {
                return _collectorStatus;
            }
        }
    }

    /// <summary>Consistent view of the current state, for a newly connected client.</summary>
    public (SensorCatalog Catalog, ValuesMessage? Values, SourceStatusEntry[] Statuses) Snapshot()
    {
        lock (_lock)
        {
            return (_catalog, _latestValues, _statuses);
        }
    }

    /// <summary>Queues a settings change; the poll thread applies it before its next read.</summary>
    /// <remarks>Requests that arrive before the poll thread picks them up are merged (later fields win), so two quick
    /// partial changes (e.g. two switches) are both applied.</remarks>
    public void RequestConfig(SetConfigRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_configLock)
        {
            if (!request.Persist)
            {
                _pendingForNow = Merge(_pendingForNow, request);
                return;
            }

            _pendingSaved = Merge(_pendingSaved, request);
            if (_pendingForNow is { } n)
            {
                n = new SetConfigRequest(
                    request.PollIntervalMs is null ? n.PollIntervalMs : null,
                    request.StorageEnabled is null ? n.StorageEnabled : null,
                    request.NetworkEnabled is null ? n.NetworkEnabled : null,
                    request.ControllersEnabled is null ? n.ControllersEnabled : null,
                    MemoryTemperaturesEnabled: request.MemoryTemperaturesEnabled is null ? n.MemoryTemperaturesEnabled : null,
                    GpuEnabled: request.GpuEnabled is null ? n.GpuEnabled : null);
                _pendingForNow = n == new SetConfigRequest(null, null, null) ? null : n;
            }
        }
    }

    /// <summary>Both changes as one; <paramref name="later"/>'s fields win.</summary>
    private static SetConfigRequest Merge(SetConfigRequest? earlier, SetConfigRequest later) => earlier is not { } e ? later : new SetConfigRequest(
        later.PollIntervalMs ?? e.PollIntervalMs,
        later.StorageEnabled ?? e.StorageEnabled,
        later.NetworkEnabled ?? e.NetworkEnabled,
        later.ControllersEnabled ?? e.ControllersEnabled,
        later.Persist,
        later.MemoryTemperaturesEnabled ?? e.MemoryTemperaturesEnabled,
        later.GpuEnabled ?? e.GpuEnabled);

    /// <summary>Asks the poll thread to close and reopen the hardware sources ("Restart sensors"); several asks count once.</summary>
    public void RequestRestartSensors()
    {
        lock (_configLock)
        {
            _pendingRestartSensors = true;
        }
    }

    /// <summary>True (once) when sensors were asked to restart since the last call.</summary>
    internal bool TakeRestartSensorsRequest()
    {
        lock (_configLock)
        {
            var taken = _pendingRestartSensors;
            _pendingRestartSensors = false;
            return taken;
        }
    }

    /// <summary>True while a settings change or a sensor restart is waiting (the poll loop wakes early for it).</summary>
    internal bool HasPendingConfig
    {
        get
        {
            lock (_configLock)
            {
                return _pendingSaved is not null || _pendingForNow is not null || _pendingRestartSensors;
            }
        }
    }

    /// <summary>The next settings change to apply, or null.</summary>
    internal SetConfigRequest? TakeConfigRequest()
    {
        lock (_configLock)
        {
            var request = _pendingSaved ?? _pendingForNow;
            if (_pendingSaved is not null)
            {
                _pendingSaved = null;
            }
            else
            {
                _pendingForNow = null;
            }

            return request;
        }
    }

    internal void SetPollInterval(int ms) => Volatile.Write(ref _pollIntervalMs, CollectorOptions.ClampInterval(ms));

    internal void PublishCatalog(SensorCatalog catalog)
    {
        lock (_lock)
        {
            _catalog = catalog;
            _latestValues = null;
        }

        SetHistorySensors(catalog);

        CrashRing?.SetSensors(catalog); // queues only; the recorder's timer writes
        Raise(CatalogChanged, catalog);
    }

    private void SetHistorySensors(SensorCatalog catalog)
    {
        string[] ids = [.. catalog.Sensors.Select(s => s.Id)];
        ids = _calculated?.SetSensors(ids) ?? ids;
        History.SetSensors(ids);
        SaveToDisk(disk => disk.SetSensors(ids));
    }

    /// <param name="trace">Told which step runs, for the log lines about slow polls.</param>
    internal void PublishValues(ValuesMessage values, PollTrace? trace = null)
    {
        SensorCatalog catalog;
        lock (_lock)
        {
            if (values.CatalogVersion != _catalog.Version)
            {
                return;
            }

            _latestValues = values;
            catalog = _catalog;
        }

        trace?.Begin("history");
        if (_calculated?.TakeChange() == true)
        {
            SetHistorySensors(catalog);
        }

        // A value shown again while a read is late is no reading: the history has a gap there.
        var read = values.ReadValues();
        var row = _calculated?.With(read, values) ?? read;
        History.Append(values.TimestampUnixMs, row);
        trace?.Begin("disk");
        SaveToDisk(disk => disk.Append(values.TimestampUnixMs, row));
        trace?.Begin("ring");
        CrashRing?.Append(values.TimestampUnixMs, read);
        trace?.Begin("clients");
        Raise(ValuesPublished, values);
    }

    /// <summary>Disk history is best effort (a damaged file included): polling goes on, and <see cref="DiskProblem"/> says why it failed.</summary>
    private void SaveToDisk(Action<DiskHistory> save)
    {
        if (Disk is not { } disk)
        {
            return;
        }

        try
        {
            save(disk);
            DiskProblem = disk.LastError;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or ArgumentException)
        {
            DiskProblem = ex.Message;
        }
    }

    internal void PublishCollectorStatus(CollectorStatusMessage status)
    {
        lock (_lock)
        {
            _collectorStatus = status;
        }

        Raise(CollectorStatusChanged, status);
    }

    internal void PublishStability(StabilityMessage stability)
    {
        lock (_lock)
        {
            _stability = stability;
        }

        Raise(StabilityChanged, stability);
    }

    internal void PublishStatus(SourceStatusEntry[] statuses)
    {
        lock (_lock)
        {
            if (_statuses.SequenceEqual(statuses))
            {
                return;
            }

            _statuses = statuses;
        }

        Raise(StatusChanged, statuses);
    }

    private static void Raise<T>(Action<T>? handlers, T arg)
    {
        if (handlers is null)
        {
            return;
        }

        // Invoke one by one so a failing subscriber can't stop the others (or the poll loop).
        foreach (var handler in handlers.GetInvocationList().Cast<Action<T>>())
        {
            try
            {
                handler(arg);
            }
            catch
            {
                // Subscribers are pipe sessions; a broken one is cleaned up by its own read/write loop.
            }
        }
    }
}

/// <summary>One press of "Restart cooler USB".</summary>
/// <param name="SentUnixMs">When it was pressed, by the client; null when the client didn't say.</param>
/// <param name="Client">Who, for the log.</param>
/// <param name="MayChange">Whether that client may change things at this moment (asked again before every further try).</param>
internal sealed record CoolerRestartPress(long? SentUnixMs, string Client, Func<bool> MayChange);
