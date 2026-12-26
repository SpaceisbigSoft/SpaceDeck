using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.GpuHost;

/// <summary>
/// What the GPU reader process sent, as a sensor source shows it: a catalog that outlives the process, and the values of
/// the run (one start of the process) that is feeding it.
/// </summary>
/// <remarks>
/// <para>The catalog only grows: a restarted reader sends the same ids (<c>lhm:</c> + LHM's identifier), so dashboards,
/// history and min/max carry on, and while no reader runs its sensors stay listed and read blank. The first definition
/// of an id is kept, unless its number belongs to another card now: AMD's driver numbers its chips itself, and a card and
/// the processor's own graphics can change places. Then that id gets the new card's name and sensors, and starts over.</para>
/// <para>Two threads: the frame reader calls <see cref="ApplyCatalog"/>, <see cref="ApplyValues"/>,
/// <see cref="ApplyStatus"/> and <see cref="EndRun"/>; the poll thread calls <see cref="StartRun"/>, <see cref="EndRun"/>,
/// <see cref="TryRefreshCatalog"/>, <see cref="Catalog"/> and <see cref="Read"/>. Feeding builds a new immutable snapshot
/// under a short lock and publishes it with one volatile write, so the poll thread never waits and never sees half an
/// update. Pure otherwise: the caller passes the time.</para>
/// </remarks>
public sealed class GpuHostFeed
{
    /// <summary>Values older than this read blank (a reader that stopped answering, before it is ended).</summary>
    public static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromSeconds(12);

    /// <summary>
    /// A request unanswered this long blanks the values, as other sources do: a reader that hangs must not leave its last
    /// numbers standing as new ones until it is ended.
    /// </summary>
    public static readonly TimeSpan UnansweredAfter = TimeSpan.FromSeconds(3);

    private readonly TimeSpan _staleAfter;

    // Feeding side, guarded by _gate.
    private readonly Lock _gate = new();
    private readonly List<HardwareInfo> _hardware = [];
    private readonly HashSet<string> _hardwareIds = new(StringComparer.Ordinal);
    private readonly List<SensorInfo> _sensors = [];
    private readonly Dictionary<string, int> _sensorIndex = new(StringComparer.Ordinal);

    /// <summary>For each sensor of the run's catalog, its index in <see cref="_sensors"/>, or -1 if over the cap.</summary>
    private int[] _map = [];

    /// <summary>Version of the run's last catalog; values for any other version are dropped. -1 = none yet.</summary>
    private int _runCatalogVersion = -1;

    private volatile Snapshot _snapshot = new(SensorCatalog.Empty, Run: 0, HasCatalog: false, Values: [], ValuesAt: TimeSpan.Zero, Answers: 0, Status: null,
        RunHardware: 0, Missing: [], OnlyBuiltIn: false, Order: 0);

    // Poll-thread side.
    private SensorCatalog _published = SensorCatalog.Empty;
    private int _publishedOrder;
    private float?[] _min = [];
    private float?[] _max = [];

    /// <summary><see cref="Answers"/> when a request went unanswered: those values stay blank until newer ones arrive.</summary>
    private long _timedOutAt = -1;

    /// <param name="staleAfter">Values older than this read blank; null for <see cref="DefaultStaleAfter"/>.</param>
    public GpuHostFeed(TimeSpan? staleAfter = null)
    {
        _staleAfter = staleAfter ?? DefaultStaleAfter;
    }

    /// <summary>What the poll thread sees. Values are in kept-catalog order; a shorter array means "the rest are blank".</summary>
    private sealed record Snapshot(SensorCatalog Catalog, long Run, bool HasCatalog, float?[] Values, TimeSpan ValuesAt, long Answers,
        SourceStatusEntry? Status, int RunHardware, IReadOnlyList<string> Missing, bool OnlyBuiltIn, int Order);

    /// <summary>The catalog the poll loop works with; changes only in <see cref="TryRefreshCatalog"/>.</summary>
    public SensorCatalog Catalog => _published;

    /// <summary>The run being fed, or 0 when none (any thread).</summary>
    public long Run => _snapshot.Run;

    /// <summary>True once the current run sent its first catalog (any thread).</summary>
    public bool HasCatalog => _snapshot.HasCatalog;

    /// <summary>Values frames accepted so far, over every run (any thread): one per answered request.</summary>
    public long Answers => _snapshot.Answers;

    /// <summary>Devices (GPUs) in the current run's last catalog; 0 when it found none or sent none yet (any thread).</summary>
    public int RunHardware => _snapshot.RunHardware;

    /// <summary>Names of the GPUs seen in earlier catalogs that the current run's last one doesn't list; empty before it (any thread).</summary>
    public IReadOnlyList<string> Missing => _snapshot.Missing;

    /// <summary>The current run found GPUs, and every one of them is built into a processor (any thread).</summary>
    public bool OnlyBuiltIn => _snapshot.OnlyBuiltIn;

    /// <summary>The status the current run's reader last reported, or null (any thread).</summary>
    public SourceStatusEntry? Status => _snapshot.Status;

    /// <summary>Starts feeding from run <paramref name="run"/> (greater than 0, new for each process start).</summary>
    public void StartRun(long run)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(run, 0);
        lock (_gate)
        {
            _map = [];
            _runCatalogVersion = -1;
            _snapshot = Blank(run);
        }
    }

    /// <summary>Run <paramref name="run"/> ended (the process exited or was ended): values go blank. Ignored for another run.</summary>
    public void EndRun(long run)
    {
        lock (_gate)
        {
            if (run != _snapshot.Run)
            {
                return;
            }

            _map = [];
            _runCatalogVersion = -1;
            _snapshot = Blank(0);
        }
    }

    /// <summary>The kept catalog without anything a run sent.</summary>
    private Snapshot Blank(long run) => _snapshot with
    {
        Run = run, HasCatalog = false, Values = [], ValuesAt = TimeSpan.Zero, Status = null, RunHardware = 0, Missing = [], OnlyBuiltIn = false,
    };

    /// <summary>
    /// The run's catalog (sent after opening and whenever it changes). New ids are added to the kept catalog; values
    /// blank until the next values frame, which follows this catalog's order. False when ignored (another run).
    /// </summary>
    public bool ApplyCatalog(long run, SensorCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        lock (_gate)
        {
            var current = _snapshot;
            if (run != current.Run || run == 0)
            {
                return false;
            }

            var grew = false;
            var order = current.Order;
            foreach (var hardware in catalog.Hardware)
            {
                if (hardware is not null && _hardware.FindIndex(h => h.Id == hardware.Id) is >= 0 and var known
                    && TiedHardware.IsAnother(_hardware[known].Name, hardware.Name))
                {
                    _hardware[known] = hardware;
                    Forget(hardware.Id);
                    order++;
                    grew = true;
                    continue;
                }

                if (hardware is not null && !TiedHardware.IsBareName(hardware.Name)
                    && _hardware.FindIndex(h => h.Id == hardware.Id) is >= 0 and var nameless && TiedHardware.IsBareName(_hardware[nameless].Name))
                {
                    _hardware[nameless] = hardware; // its driver wasn't ready the last time and said only "NVIDIA": the same card
                    grew = true;
                    continue;
                }

                if (hardware is not null && !_hardwareIds.Contains(hardware.Id) && _hardwareIds.Count < GpuHostProtocol.MaxHardware)
                {
                    _hardwareIds.Add(hardware.Id);
                    _hardware.Add(hardware);
                    grew = true;
                }
            }

            var map = new int[catalog.Sensors.Count];
            for (var i = 0; i < map.Length; i++)
            {
                var sensor = catalog.Sensors[i];
                if (sensor is null)
                {
                    map[i] = -1;
                    continue;
                }

                if (_sensorIndex.TryGetValue(sensor.Id, out var index))
                {
                    map[i] = index;
                    continue;
                }

                if (_sensors.Count >= GpuHostProtocol.MaxSensors || !_hardwareIds.Contains(sensor.HardwareId))
                {
                    map[i] = -1; // over a cap (or its hardware was): not shown
                    continue;
                }

                map[i] = _sensors.Count;
                _sensorIndex[sensor.Id] = _sensors.Count;
                _sensors.Add(sensor);
                grew = true;
            }

            _map = map;
            _runCatalogVersion = catalog.Version;
            var kept = grew ? new SensorCatalog(current.Catalog.Version + 1, [.. _hardware], [.. _sensors]) : current.Catalog;
            var found = catalog.Hardware.Where(h => h is not null).ToList();
            var foundIds = found.Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
            _snapshot = current with
            {
                Catalog = kept, HasCatalog = true, Values = [], ValuesAt = TimeSpan.Zero, RunHardware = found.Count,
                Missing = [.. _hardware.Where(h => !foundIds.Contains(h.Id)).Select(h => h.Name)],
                OnlyBuiltIn = found.Count > 0 && found.TrueForAll(MissingGpuWatch.IsBuiltIn), Order = order,
            };
            return true;
        }
    }

    /// <summary>Takes out a card's sensors: its id is another card's now, whose own ones follow. Holding <see cref="_gate"/>.</summary>
    private void Forget(string hardwareId)
    {
        _sensors.RemoveAll(s => s.HardwareId == hardwareId);
        _sensorIndex.Clear();
        for (var i = 0; i < _sensors.Count; i++)
        {
            _sensorIndex[_sensors[i].Id] = i;
        }
    }

    /// <summary>
    /// One values frame of the run, received at <paramref name="now"/>. False when ignored: another run, or not in the
    /// order of the run's last catalog (version or count differ).
    /// </summary>
    public bool ApplyValues(long run, ValuesMessage values, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(values);
        lock (_gate)
        {
            var current = _snapshot;
            if (run != current.Run || run == 0 || values.CatalogVersion != _runCatalogVersion
                || values.Values is null || values.Values.Length != _map.Length)
            {
                return false;
            }

            var into = new float?[current.Catalog.Sensors.Count];
            for (var i = 0; i < _map.Length; i++)
            {
                if (_map[i] >= 0)
                {
                    into[_map[i]] = values.Values[i];
                }
            }

            _snapshot = current with { Values = into, ValuesAt = now, Answers = current.Answers + 1 };
            return true;
        }
    }

    /// <summary>The run's reader reported its status (LibreHardwareMonitor's, such as a failed open). Ignored for another run.</summary>
    public void ApplyStatus(long run, SourceStatusEntry status)
    {
        ArgumentNullException.ThrowIfNull(status);
        lock (_gate)
        {
            if (run == _snapshot.Run && run != 0)
            {
                _snapshot = _snapshot with { Status = status };
            }
        }
    }

    /// <summary>True when the kept catalog grew since the last call (poll thread).</summary>
    public bool TryRefreshCatalog()
    {
        var snapshot = _snapshot;
        var latest = snapshot.Catalog;
        if (latest.Version == _published.Version)
        {
            return false;
        }

        if (snapshot.Order != _publishedOrder)
        {
            KeepExtremes(latest);
        }

        _published = latest;
        _publishedOrder = snapshot.Order;
        // Else the kept catalog only appended, so existing min/max stay with their sensors.
        Array.Resize(ref _min, latest.Sensors.Count);
        Array.Resize(ref _max, latest.Sensors.Count);
        return true;
    }

    /// <summary>Sensors have other places in the list now: each takes its lowest and highest along, but not another card's.</summary>
    private void KeepExtremes(SensorCatalog latest)
    {
        var names = _published.Hardware.ToDictionary(h => h.Id, h => h.Name, StringComparer.Ordinal);
        var gone = latest.Hardware.Where(h => names.TryGetValue(h.Id, out var before) && TiedHardware.IsAnother(before, h.Name)).Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
        var places = _published.Sensors.Select((s, i) => (s.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);
        float?[] Moved(float?[] old) =>
            [.. latest.Sensors.Select(s => !gone.Contains(s.HardwareId) && places.TryGetValue(s.Id, out var i) ? old[i] : null)];
        _min = Moved(_min);
        _max = Moved(_max);
    }

    /// <summary>
    /// Copies the values into <paramref name="into"/> (length = <see cref="Catalog"/>'s sensor count), blank when no run
    /// feeds, the last values are older than the stale limit at <paramref name="now"/>, or a request made at
    /// <paramref name="askedAt"/> (null: none is open) has had no answer for <see cref="UnansweredAfter"/>. Min/max are kept
    /// here, across runs (poll thread).
    /// </summary>
    public void Read(Span<SensorReading> into, TimeSpan now, TimeSpan? askedAt = null)
    {
        if (into.Length != _published.Sensors.Count)
        {
            throw new ArgumentException($"Expected a span of {_published.Sensors.Count} readings, got {into.Length}.", nameof(into));
        }

        var snapshot = _snapshot;
        if (askedAt is { } asked && now - asked >= UnansweredAfter)
        {
            _timedOutAt = snapshot.Answers;
        }

        // In another order than the published catalog (a card changed since): blank until the poll thread has taken that one.
        var fresh = snapshot.Order == _publishedOrder && snapshot.Run != 0 && snapshot.Values.Length > 0 && now - snapshot.ValuesAt <= _staleAfter
            && snapshot.Answers != _timedOutAt;
        for (var i = 0; i < into.Length; i++)
        {
            float? value = fresh && i < snapshot.Values.Length ? snapshot.Values[i] : null;
            if (value is { } v && float.IsFinite(v))
            {
                _min[i] = _min[i] is { } min ? Math.Min(min, v) : v;
                _max[i] = _max[i] is { } max ? Math.Max(max, v) : v;
            }

            into[i] = new SensorReading(value, _min[i], _max[i]);
        }
    }
}
