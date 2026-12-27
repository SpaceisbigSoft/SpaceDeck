using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Services;

/// <summary>
/// The UI-thread view of the collector: connection state, source health and every sensor as a bindable
/// <see cref="SensorItem"/>. Value frames are coalesced so the UI updates at most once per dispatcher pass.
/// </summary>
public sealed partial class SensorStore : ObservableObject
{
    private readonly Dispatcher _dispatcher;
    private readonly AppSettings _settings;
    private readonly CollectorClient _client;
    private readonly SensorCustomizationService _customizations;
    private SensorItem[] _ordered = [];
    private (SensorItem Core, SensorItem[] Threads)[] _coreLoads = [];
    private SensorItem[] _calcItems = [];
    private CalculatedSensor[] _calcDefs = [];
    private (float Min, float Max)[] _calcRange = [];
    private readonly List<double?> _calcInputs = [];
    private readonly List<bool> _calcRepeated = [];
    private Dictionary<string, SensorItem> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SensorItem> _seen = new(StringComparer.Ordinal);
    private readonly ReadingFreshness _freshness = new();
    private readonly DispatcherTimer _freshnessTimer;
    private int _catalogVersion = -1;
    private readonly ValuesMailbox _pendingValues = new();
    private int _valuesScheduled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveState))]
    private ConnectionState _connectionState = ConnectionState.Connecting;

    [ObservableProperty]
    private string? _serverVersion;

    /// <summary>Why the last connection was refused (another program answered on the pipe); null otherwise.</summary>
    [ObservableProperty]
    private string? _connectionProblem;

    [ObservableProperty]
    private int _pollIntervalMs = 1000;

    [ObservableProperty]
    private IReadOnlyList<SourceStatusEntry> _sourceStatuses = [];

    [ObservableProperty]
    private DateTime? _lastUpdate;

    /// <summary>
    /// The readings stopped (<see cref="ReadingFreshness"/>): every sensor's value is null until the next one arrives.
    /// Changes after the sensors did, and after <see cref="StaleSince"/> and <see cref="StaleText"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveState))]
    private bool _isStale;

    /// <summary>When the last reading came in, while <see cref="IsStale"/>; null otherwise.</summary>
    [ObservableProperty]
    private DateTimeOffset? _staleSince;

    /// <summary>"No readings since 9:14 PM" (classic: "No data since…") while <see cref="IsStale"/>; null otherwise.</summary>
    [ObservableProperty]
    private string? _staleText;

    /// <summary>
    /// The first half minute after SpaceDeck started, the collector restarted or the PC woke up (<see cref="DeviceWait"/>):
    /// what isn't there yet is waited for, not called missing. Changes after every sensor's <see cref="SensorItem.State"/>.
    /// </summary>
    [ObservableProperty]
    private bool _isSettling = true;

    private readonly DeviceWait _wait = new();
    private DateTime _statesDay = DateTime.Today;

    /// <summary>The connection as the status dot shows it: connected without readings isn't live.</summary>
    public ConnectionState LiveState => IsStale && ConnectionState == ConnectionState.Connected ? ConnectionState.Connecting : ConnectionState;

    [ObservableProperty]
    private int _hardwareCount;

    /// <summary>The collector's settings and run mode (null until a v2+ collector reports it).</summary>
    [ObservableProperty]
    private CollectorStatusMessage? _collectorStatus;

    /// <summary>The collector's stability logbook and crash reports; null until it sends them (an older collector never does).</summary>
    [ObservableProperty]
    private StabilityMessage? _stability;

    /// <summary>Whether the cooler's USB connection may be restarted; null until the collector says (an older one never does).</summary>
    [ObservableProperty]
    private CoolerRestartMessage? _coolerRestart;

    /// <summary>Protocol version the collector reported in Hello (0 before connecting).</summary>
    [ObservableProperty]
    private int _collectorProtocolVersion;

    /// <summary>Hardware with a screen SpaceDeck can draw on (cooler LCDs), from the latest catalog.</summary>
    [ObservableProperty]
    private IReadOnlyList<ScreenTarget> _screens = [];

    public SensorStore(CollectorClient client, AppSettings settings, SensorCustomizationService customizations)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(customizations);
        _customizations = customizations;
        customizations.Changed += OnCustomizationChanged;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _settings = settings;
        _client = client;
        Display = new DisplayOptions { TemperatureUnit = settings.TemperatureUnit };

        client.StateChanged += state => Post(() =>
        {
            ConnectionState = state;
            if (state != ConnectionState.Connected)
            {
                CollectorStatus = null; // stale once disconnected; a fresh one follows the next Hello
                CoolerRestart = null;
            }
        });
        client.ConnectionProblemChanged += problem => Post(() => ConnectionProblem = problem);
        client.CollectorStatusReceived += status => Post(() =>
        {
            CollectorStatus = status;
            PollIntervalMs = status.PollIntervalMs;
            // Raise even when equal to the last one, so the Settings switches resync after a rejected change.
            OnPropertyChanged(nameof(CollectorStatus));
            NotifyCollectorFeatures();
            QueueCalculated();
        });
        client.HelloReceived += hello => Post(() =>
        {
            CollectorProtocolVersion = hello.ProtocolVersion;
            CollectorStatus = null; // a newer one follows (or never, from an older collector)
            Stability = null; // likewise
            CoolerRestart = null; // likewise
            ServerVersion = hello.ServerVersion;
            PollIntervalMs = hello.PollIntervalMs;
            StartSettling();
        });
        client.StatusReceived += statuses => Post(() => SourceStatuses = statuses);
        client.StabilityReceived += stability => Post(() => Stability = stability);
        client.CoolerRestartReceived += state => Post(() =>
        {
            CoolerRestart = state;
            CoolerRestartReceived?.Invoke(); // also when nothing changed: it may be the answer to a press
        });
        client.CatalogReceived += catalog => Post(() => ApplyCatalog(catalog));
        client.ValuesReceived += OnValues;
        _freshnessTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
        _freshnessTimer.Tick += (_, _) => CheckFreshness();
        _freshnessTimer.Start();
        Appearance.Changed += RefreshStates; // 12- or 24-hour clock
        Themes.SkinManager.NewLookChanged += (_, _) => _ = NameSticksAsync();
        Themes.SkinManager.NewLookChanged += (_, _) => NameForPickers();
        Appearance.Changed += () => OnPropertyChanged(nameof(MinMaxSinceText));
        Themes.SkinManager.NewLookChanged += (_, _) => OnPropertyChanged(nameof(MinMaxSinceText));
        Themes.SkinManager.SkinChanged += () =>
        {
            foreach (var item in AllItems)
            {
                item.RefreshDisplay();
            }

            OnPropertyChanged(nameof(LiveState)); // re-color the connection dot
        };
    }

    /// <summary>The connection to the collector (history queries, exports).</summary>
    public CollectorClient Client => _client;

    /// <summary>The collector keeps history on disk (6 h – 7 d ranges, exports beyond the last hour).</summary>
    public bool SupportsLongHistory => CollectorProtocolVersion >= ProtocolInfo.LongHistoryVersion && CollectorStatus?.DiskHistory == true;

    /// <summary>The collector takes cooler screen frames (protocol 4) and is connected.</summary>
    public bool SupportsScreens => CollectorProtocolVersion >= ProtocolInfo.ScreenVersion && ConnectionState == ConnectionState.Connected;

    /// <summary>The collector can restart min/max (protocol 3).</summary>
    public bool SupportsMinMaxReset => CollectorProtocolVersion >= ProtocolInfo.LongHistoryVersion && ConnectionState == ConnectionState.Connected;

    /// <summary>The collector can reopen its hardware sources ("Restart sensors"; 0.2.3 and later say so in their status).</summary>
    public bool SupportsRestartSensors => CollectorStatus is { CanRestartSensors: true } && ConnectionState == ConnectionState.Connected;

    /// <summary>"Min/max since 10:42 PM (reset)" / "… since the collector started".</summary>
    public string MinMaxSinceText => CollectorStatus switch
    {
        { MinMaxResetUnixMs: { } reset } => $"Min/max since {Appearance.When(Local(reset))} (reset)",
        { StartedUnixMs: > 0 } s => $"Min/max since the collector started, {Appearance.When(Local(s.StartedUnixMs))}",
        _ => "",
    };

    /// <summary>The user's calculated sensors (definitions).</summary>
    public IReadOnlyList<CalculatedSensor> CalculatedSensors => _settings.CalculatedSensors;

    /// <summary>Adds or replaces a calculated sensor and shows it everywhere.</summary>
    public void SaveCalculated(CalculatedSensor sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var index = _settings.CalculatedSensors.FindIndex(c => c.Id == sensor.Id);
        foreach (var id in SensorSettings.ChangedInputs(index >= 0 ? _settings.CalculatedSensors[index] : null, sensor))
        {
            _customizations.Claim(id, SensorSettings.KeyOf(sensor)); // chosen by what these are now, whatever had their numbers before
        }

        if (index >= 0)
        {
            _settings.CalculatedSensors[index] = sensor;
        }
        else
        {
            _settings.CalculatedSensors.Add(sensor);
        }

        _settings.Save();
        RebuildCalculated();
    }

    /// <summary>With its limits: the id is never used again, so they could only say "Not found".</summary>
    public void DeleteCalculated(string id)
    {
        if (_settings.CalculatedSensors.Find(c => c.Id == id) is { } sensor)
        {
            _settings.CalculatedSensors.Remove(sensor);
            _settings.AlertRules.RemoveAll(r => r.SensorId == sensor.SensorId);
            _settings.Save();
            RebuildCalculated();
        }
    }

    /// <summary>Re-creates the calculated sensors and tells pages to re-resolve their sensors.</summary>
    private void RebuildCalculated()
    {
        BuildCalculated();
        NameForPickers();
        CatalogApplied?.Invoke();
        QueueCalculated();
    }

    /// <summary>What the collector records of a calculated sensor; null when it can't (an input that is itself calculated).</summary>
    internal CalculatedColumn? ColumnOf(CalculatedSensor sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        SensorOverride?[] corrections = [.. sensor.Inputs.Select(_customizations.Get)];
        var column = new CalculatedColumn(sensor.Operation, [.. sensor.Inputs], [.. corrections.Select(c => c?.Scale ?? 1)], [.. corrections.Select(c => c?.Offset ?? 0)]);
        return column.IsValid && !sensor.Inputs.Exists(CalculatedSensor.IsCalculated) ? column : null;
    }

    /// <summary>
    /// Sends once what is going on now is done: replacing a sensor changes its correction first and the inputs after it, and what is
    /// in between would only start history files nobody needs.
    /// </summary>
    private void QueueCalculated()
    {
        if (_isCalculatedQueued)
        {
            return;
        }

        _isCalculatedQueued = true;
        Post(() =>
        {
            _isCalculatedQueued = false;
            _ = SendCalculatedAsync();
        });
    }

    private bool _isCalculatedQueued;

    /// <summary>Has the collector record the calculated sensors as they are now. It ignores what it already knows.</summary>
    private async Task SendCalculatedAsync()
    {
        if (CollectorStatus is not { CalculatedHistory: true, ChangesRefused: null })
        {
            return;
        }

        try
        {
            await _client.SetCalculatedAsync([.. _settings.CalculatedSensors.Select(ColumnOf).OfType<CalculatedColumn>()]);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Sent again after the next connection's status.
        }
    }

    /// <summary>Adds a sensor item per calculated sensor (group "Calculated") after the collector's sensors.</summary>
    private void BuildCalculated()
    {
        // Unchanged definitions keep their item (history, min/max); edited or new ones start fresh.
        var previous = new Dictionary<string, (CalculatedSensor Def, SensorItem Item, (float, float) Range)>(StringComparer.Ordinal);
        for (var i = 0; i < _calcItems.Length; i++)
        {
            previous[_calcItems[i].Id] = (_calcDefs[i], _calcItems[i], _calcRange[i]);
            Sensors.Remove(_calcItems[i]);
            _byId.Remove(_calcItems[i].Id);
        }

        _calcDefs = [.. _settings.CalculatedSensors.Select(c => c.Clone())]; // copies: replacing a sensor changes the inputs in place
        var items = new SensorItem[_calcDefs.Length];
        var ranges = new (float, float)[_calcDefs.Length];
        for (var i = 0; i < _calcDefs.Length; i++)
        {
            var def = _calcDefs[i];
            if (previous.TryGetValue(def.SensorId, out var old) && Same(old.Def, def))
            {
                items[i] = old.Item;
                ranges[i] = old.Range;
            }
            else
            {
                items[i] = new SensorItem(new SensorInfo(def.SensorId, "calc", def.Name, def.Kind, def.Unit, "calc", null), "Calculated", HardwareKind.Other, Display);
                ranges[i] = (float.NaN, float.NaN);
            }
        }

        _calcItems = items;
        _calcRange = ranges;
        foreach (var item in _calcItems)
        {
            item.ApplyOverride(_customizations.Get(item.Id));
            item.SetSettling(IsSettling);
            _byId[item.Id] = item;
            Sensors.Add(item);
        }
    }

    /// <summary>An input was replaced (<see cref="SensorLinker"/>): the sum is of other sensors now, with its own lows and peaks.</summary>
    private bool HasCalculatedChanged()
    {
        var now = _settings.CalculatedSensors;
        if (now.Count != _calcDefs.Length)
        {
            return true;
        }

        for (var i = 0; i < _calcDefs.Length; i++)
        {
            if (now[i].Id != _calcDefs[i].Id || !Same(now[i], _calcDefs[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Same(CalculatedSensor a, CalculatedSensor b) =>
        a.Name == b.Name && a.Operation == b.Operation && a.Factor.Equals(b.Factor) && a.Offset.Equals(b.Offset)
        && a.Kind == b.Kind && a.Unit == b.Unit && a.Inputs.SequenceEqual(b.Inputs, StringComparer.Ordinal);

    /// <summary>Restarts min/max of calculated sensors (they're tracked in the app, not the collector).</summary>
    public void ResetCalculatedMinMax(IReadOnlyList<string>? sensorIds)
    {
        for (var i = 0; i < _calcItems.Length; i++)
        {
            if (sensorIds is null || sensorIds.Contains(_calcItems[i].Id))
            {
                _calcRange[i] = (float.NaN, float.NaN);
            }
        }
    }

    /// <summary>Computes every calculated sensor from the readings just applied (min/max tracked here).</summary>
    private void UpdateCalculated(long timestampUnixMs)
    {
        for (var i = 0; i < _calcItems.Length; i++)
        {
            var def = _calcDefs[i];

            // One reused buffer: this runs for every calculated sensor on every frame.
            _calcInputs.Clear();
            _calcRepeated.Clear();
            foreach (var id in def.Inputs)
            {
                _calcInputs.Add(_byId.TryGetValue(id, out var s) ? s.Value : null);
                _calcRepeated.Add(s?.IsRepeated == true);
            }

            var result = def.Evaluate(_calcInputs, _calcRepeated);
            float? value = result.Value is { } v && double.IsFinite(v) ? (float)v : null;
            var (min, max) = _calcRange[i];
            if (value is { } f && result.IsRead)
            {
                min = float.IsNaN(min) ? f : Math.Min(min, f);
                max = float.IsNaN(max) ? f : Math.Max(max, f);
                _calcRange[i] = (min, max);
            }

            _calcItems[i].Update(value, float.IsNaN(min) ? null : min, float.IsNaN(max) ? null : max, timestampUnixMs, result.IsRepeated);
        }
    }

    /// <summary>
    /// Restarts min/max for these sensors (null = all). Null when the request went out; otherwise why not, for the user:
    /// the collector can't be reached, or it takes no changes from this app (<see cref="CollectorChangesRefused"/>).
    /// </summary>
    public async Task<string?> ResetMinMaxAsync(IReadOnlyList<string>? sensorIds)
    {
        if (CollectorChangesRefused is { } refused)
        {
            return refused; // first: refused means that nothing was reset
        }

        sensorIds = WithThreads(sensorIds);
        try
        {
            await _client.ResetMinMaxAsync(sensorIds);
            ResetCalculatedMinMax(sensorIds);
            foreach (var item in AllItems.Where(i => sensorIds is null || sensorIds.Contains(i.Id)))
            {
                item.RestartExtremeTimes();
            }

            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
        {
            return "Couldn't reach the collector.";
        }
    }

    /// <summary>A core's load is the app's own: the collector only knows its threads', whose peaks it is made of.</summary>
    internal IReadOnlyList<string>? WithThreads(IReadOnlyList<string>? sensorIds) =>
        sensorIds is null ? null
        : [.. sensorIds.Concat(_coreLoads.Where(c => sensorIds.Contains(c.Core.Id)).SelectMany(c => c.Threads).Select(t => t.Id)).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Asks the collector to close and reopen its hardware sources. Null when the request went out; otherwise why not,
    /// for the user (an older collector, not connected, or it takes no changes from this app).
    /// </summary>
    public async Task<string?> RestartSensorsAsync()
    {
        if (!SupportsRestartSensors)
        {
            return "This collector can't restart its sensors; restart the collector service instead.";
        }

        if (CollectorChangesRefused is { } refused)
        {
            return refused;
        }

        try
        {
            await _client.RestartSensorsAsync();
            StartSettling();
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
        {
            return "Couldn't reach the collector.";
        }
    }

    /// <summary>Raised on the UI thread for every <see cref="CoolerRestart"/> from the collector.</summary>
    public event Action? CoolerRestartReceived;

    /// <summary>
    /// Asks the collector to restart the cooler's USB connection (only on the user's press). Null when the request went out;
    /// otherwise why not, for the user.
    /// </summary>
    public async Task<string?> RestartCoolerUsbAsync()
    {
        if (CoolerRestart is null)
        {
            return SpaceDeck.Core.Cooling.CoolerRestartText.OlderCollector;
        }

        if (CollectorChangesRefused is { } refused)
        {
            return refused;
        }

        try
        {
            await _client.RestartCoolerUsbAsync();
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
        {
            return "Couldn't reach SpaceDeck's background service.";
        }
    }

    /// <summary>
    /// Why the collector takes no changes from this app (settings, min/max resets, cooler screen pictures), or null when
    /// it does. The collector decides when the app connects: only the user at this PC's screen and programs run as
    /// administrator may change machine-wide state (docs/PROTOCOL.md, Permissions). Older collectors never refuse.
    /// </summary>
    public string? CollectorChangesRefused => CollectorStatus?.ChangesRefused;

    /// <summary>The last word on the switches. Kept while the connection is down, or every tile would ask for another card then.</summary>
    private CollectorStatusMessage? _switches;

    /// <summary>What isn't read because its switch is off.</summary>
    public IReadOnlyList<SwitchedOffGroup> SwitchedOff { get; private set; } = [];

    /// <param name="kind">Null for a sensor or device that isn't in the list.</param>
    public bool IsSwitchedOff(HardwareKind hardware, SensorKind? kind = null) => SwitchFor(hardware, kind) is not null;

    /// <summary>The switch that keeps it from being read, or null.</summary>
    /// <param name="kind">Null for a sensor or device that isn't in the list.</param>
    public SwitchedOffGroup? SwitchFor(HardwareKind hardware, SensorKind? kind = null) => SwitchedOffGroups.For(_switches, hardware, kind);

    /// <summary>What to say for a device or sensor that isn't in the list: switched off, still waited for, or not found.</summary>
    /// <param name="device">The device's short name, or null.</param>
    public ReadingState StateOfMissing(HardwareKind hardware, string? device) =>
        IsSwitchedOff(hardware) ? ReadingState.SwitchedOff(device)
        : IsSettling ? ReadingState.WaitingFor(hardware)
        : ReadingState.NotFound(device);

    partial void OnCollectorStatusChanged(CollectorStatusMessage? value)
    {
        NotifyCollectorFeatures();
        if (value is null)
        {
            return;
        }

        _switches = value;
        var off = SwitchedOffGroups.Of(value);
        if (!off.SequenceEqual(SwitchedOff))
        {
            var isOneOn = SwitchedOff.Except(off).Any();
            SwitchedOff = off;
            if (isOneOn)
            {
                StartSettling(); // the collector says so before it opens the hardware again: waited for, not missing
            }

            foreach (var item in AllItems)
            {
                item.SetSwitchedOff(IsSwitchedOff(item.HardwareKind, item.Kind));
            }

            OnPropertyChanged(nameof(SwitchedOff));
        }
    }

    partial void OnCollectorProtocolVersionChanged(int value) => NotifyCollectorFeatures();

    partial void OnConnectionStateChanged(ConnectionState value)
    {
        OnPropertyChanged(nameof(SupportsMinMaxReset));
        OnPropertyChanged(nameof(SupportsRestartSensors));
        OnPropertyChanged(nameof(SupportsScreens));
    }

    private void NotifyCollectorFeatures()
    {
        OnPropertyChanged(nameof(CollectorChangesRefused));
        OnPropertyChanged(nameof(SupportsScreens));
        OnPropertyChanged(nameof(SupportsLongHistory));
        OnPropertyChanged(nameof(SupportsMinMaxReset));
        OnPropertyChanged(nameof(SupportsRestartSensors));
        OnPropertyChanged(nameof(MinMaxSinceText));
    }

    private static DateTime Local(long unixMs) => DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime;

    /// <summary>
    /// The load of each processor core with several threads (<see cref="Core.Readings.CoreLoads"/>), for sections. Found by id
    /// too, but not among <see cref="Sensors"/>: the collector doesn't know them, so no list or picker offers them.
    /// </summary>
    internal IEnumerable<SensorItem> CoreLoadItems => _coreLoads.Select(c => c.Core);

    private IEnumerable<SensorItem> AllItems => _ordered.Concat(CoreLoadItems).Concat(_calcItems);

    /// <summary>All sensors in catalog order. Rebuilt when the collector sends a new catalog.</summary>
    public ObservableCollection<SensorItem> Sensors { get; } = [];

    public DisplayOptions Display { get; }

    /// <summary>The motherboard's name from the catalog (board profiles are keyed by it), or null.</summary>
    public string? MotherboardName { get; private set; }

    /// <summary>The hardware in the latest catalog, in catalog order (the network dashboard's /data.json tree).</summary>
    public IReadOnlyList<HardwareInfo> Hardware { get; private set; } = [];

    public SensorCustomizationService Customizations => _customizations;

    /// <summary>Sensors by their stable collector id (dashboards reference sensors this way).</summary>
    public IReadOnlyDictionary<string, SensorItem> SensorsById => _byId;

    /// <summary>What a sensor measures, also one that is gone; null when that can't be told.</summary>
    public SensorKind? KindOf(string id) =>
        _byId.TryGetValue(id, out var sensor) ? sensor.Kind : _customizations.Known(id)?.Kind ?? SensorMatcher.KindFromId(id);

    public TemperatureUnit TemperatureUnit
    {
        get => Display.TemperatureUnit;
        set
        {
            if (Display.TemperatureUnit == value)
            {
                return;
            }

            Display.TemperatureUnit = value;
            _settings.TemperatureUnit = value;
            _settings.Save();
            foreach (var item in AllItems)
            {
                item.RefreshDisplay();
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Raised on the UI thread after <see cref="Sensors"/> has been rebuilt.</summary>
    public event Action? CatalogApplied;

    /// <summary>Raised on the UI thread after a set of readings was applied, with its timestamp (Unix ms).</summary>
    public event Action<long>? ValuesApplied;

    /// <summary>Raised on the UI thread after a sensor's rename/hidden/correction changed (null id = several).</summary>
    public event Action<string?>? CustomizationApplied;

    private void OnCustomizationChanged(string? sensorId)
    {
        if (sensorId is null)
        {
            foreach (var item in AllItems)
            {
                item.ApplyOverride(_customizations.Get(item.Id));
            }
        }
        else if (_byId.TryGetValue(sensorId, out var item))
        {
            item.ApplyOverride(_customizations.Get(sensorId));
        }

        NameForPickers();
        CustomizationApplied?.Invoke(sensorId);
        if (sensorId is null || _settings.CalculatedSensors.Exists(c => c.Inputs.Contains(sensorId)))
        {
            QueueCalculated(); // an input's correction may be another one now
        }
    }

    /// <summary>Once a second: blanks every sensor when the readings stopped (the next frame brings them back).</summary>
    private void CheckFreshness()
    {
        var wasWaiting = _wait.IsWaiting;
        if (_wait.Check(Environment.TickCount64) != wasWaiting) // only a change: a test without a collector says itself when the start is over
        {
            ShowSettling(!wasWaiting);
        }

        if (_statesDay != DateTime.Today)
        {
            _statesDay = DateTime.Today;
            RefreshStates(); // "since 9:14 PM" was yesterday now
            OnPropertyChanged(nameof(MinMaxSinceText)); // so was this
        }

        // TickCount64 also counts time asleep, which is how the rule notices a wake.
        if (_freshness.Check(Environment.TickCount64, DateTimeOffset.Now, ConnectionState == ConnectionState.Connected, PollIntervalMs) && !IsStale)
        {
            foreach (var item in AllItems)
            {
                item.Blank();
            }
        }

        ShowFreshness();
    }

    private void ShowFreshness()
    {
        StaleSince = _freshness.StaleSince;
        StaleText = StaleSince?.LocalDateTime is { } since ? StaleWords(since) : null;
        IsStale = _freshness.IsStale;
    }

    /// <summary>The classic look keeps its words from 0.2.3; the date reads the same in both.</summary>
    internal static string StaleWords(DateTime since) =>
        Themes.SkinManager.NewLook ? ReadingState.NoReadingsSince(since, DateTime.Now, t => Appearance.Time(t))
        : $"No data since {Core.Status.StatusNames.When(since, DateTime.Now, t => Appearance.Time(t))}";

    private void StartSettling()
    {
        _wait.Begin(Environment.TickCount64);
        ShowSettling(true);
    }

    internal void ShowSettling(bool settling)
    {
        if (settling == IsSettling)
        {
            return;
        }

        foreach (var item in AllItems)
        {
            item.SetSettling(settling);
        }

        IsSettling = settling;
    }

    private void RefreshStates()
    {
        foreach (var item in AllItems)
        {
            item.RefreshState();
        }
    }

    private void Post(Action action) => _dispatcher.InvokeAsync(action);

    internal void OnValues(ValuesMessage values)
    {
        _pendingValues.Put(values);
        if (Interlocked.Exchange(ref _valuesScheduled, 1) == 0)
        {
            _dispatcher.InvokeAsync(ApplyPendingValues, DispatcherPriority.Background);
        }
    }

    private void ApplyPendingValues()
    {
        Interlocked.Exchange(ref _valuesScheduled, 0);
        var values = _pendingValues.Take();
        if (values is null || values.CatalogVersion != _catalogVersion)
        {
            return;
        }

        if (HasCalculatedChanged())
        {
            RebuildCalculated();
        }

        var count = Math.Min(_ordered.Length, values.Values.Length);
        for (var i = 0; i < count; i++)
        {
            _ordered[i].Update(values.Shown(i), At(values.Min, i), At(values.Max, i), values.TimestampUnixMs, values.IsRepeated(i));
        }

        UpdateCoreLoads(values.TimestampUnixMs);
        UpdateCalculated(values.TimestampUnixMs);
        _freshness.DataArrived(Environment.TickCount64, DateTimeOffset.FromUnixTimeMilliseconds(values.TimestampUnixMs));
        ShowFreshness();
        LastUpdate = DateTimeOffset.FromUnixTimeMilliseconds(values.TimestampUnixMs).LocalDateTime;
        ValuesApplied?.Invoke(values.TimestampUnixMs);
    }

    /// <summary>After the threads: each core's load is that of its busiest one. No lowest value: the threads' own don't tell it.</summary>
    internal void UpdateCoreLoads(long timestampUnixMs)
    {
        foreach (var (core, threads) in _coreLoads)
        {
            var shown = threads.Where(t => !t.IsHidden);
            core.Update(CoreLoads.Busiest(shown.Select(t => t.Value)), null, CoreLoads.Busiest(shown.Select(t => t.Max)), timestampUnixMs, threads.Any(t => t.IsRepeated));
        }
    }

    private static float? At(float?[] array, int index) => index < array.Length ? array[index] : null;

    internal void ApplyCatalog(SensorCatalog catalog)
    {
        if (catalog.Sensors.Count == 0 && _ordered.Length > 0)
        {
            // A collector that just started hasn't opened its sources yet. Keep the sensors (they go blank by themselves
            // if this lasts) instead of emptying every dashboard for a moment; no frame can match until the real catalog.
            _catalogVersion = -1;
            return;
        }

        var hardware = catalog.Hardware.GroupBy(h => h.Id).ToDictionary(g => g.Key, g => g.First());
        string GroupName(string hardwareId)
        {
            if (!hardware.TryGetValue(hardwareId, out var hw))
            {
                return hardwareId;
            }

            return hw.ParentId is { } parentId && hardware.TryGetValue(parentId, out var parent)
                ? $"{parent.Name} · {hw.Name}"
                : hw.Name;
        }

        var items = catalog.Sensors
            .Select(s => new SensorItem(
                s,
                GroupName(s.HardwareId),
                hardware.TryGetValue(s.HardwareId, out var hw) ? hw.Kind : HardwareKind.Other,
                Display))
            .ToArray();

        // Same sensor as before a reconnect or hardware change: its value, min/max and history go on.
        void Continue(SensorItem item)
        {
            if (_seen.TryGetValue(item.Id, out var earlier))
            {
                item.ContinueFrom(earlier, keepValue: !IsStale && _byId.TryGetValue(item.Id, out var shown) && ReferenceEquals(shown, earlier));
            }

            _seen[item.Id] = item;
            item.SetSwitchedOff(IsSwitchedOff(item.HardwareKind, item.Kind));
            item.SetSettling(IsSettling);
        }

        foreach (var item in items)
        {
            item.ApplyOverride(_customizations.Get(item.Id));
            Continue(item);
        }

        _coreLoads = [.. CoreLoads.Group(catalog.Sensors).Select(g =>
        {
            SensorItem[] threads = [.. g.Threads.Select(i => items[i])];
            var first = threads[0];
            var core = new SensorItem(new SensorInfo(first.Id + "#core", first.HardwareId, g.Name, SensorKind.Load, first.Unit, "calc", null), first.GroupName, first.HardwareKind, Display);
            Continue(core);
            foreach (var thread in threads)
            {
                thread.CoreLoad = core;
            }

            return (core, threads);
        })];

        foreach (var row in ViewModels.FanRow.Build(items))
        {
            row.Fan.Duty = row.Duty;
        }

        _customizations.RecordHardware(items); // first: it takes the names from before this list
        if (!AppMode.IsReplay) // each replay is of another PC
        {
            _customizations.RecordSwapped(items, _settings);
        }

        _customizations.RecordKnown(items);
        MotherboardName = catalog.Hardware.FirstOrDefault(h => h.Kind == HardwareKind.Motherboard)?.Name;

        _catalogVersion = catalog.Version;
        _ordered = items;
        _byId = items.GroupBy(i => i.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var core in CoreLoadItems)
        {
            _byId.TryAdd(core.Id, core);
        }

        Sensors.Clear();
        foreach (var item in items)
        {
            Sensors.Add(item);
        }

        _ = NameSticksAsync();
        BuildCalculated(); // keeps the items of unchanged definitions, with their history and min/max
        Hardware = catalog.Hardware;
        HardwareCount = catalog.Hardware.Count;
        Screens = [.. catalog.Hardware
            .Where(h => h.Screen is { IsValid: true })
            .GroupBy(h => h.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .Select(h => new ScreenTarget(h.Id, h.Name, h.Screen!.Width, h.Screen.Height))];
        NameForPickers();
        CatalogApplied?.Invoke();
        _ = BackfillHistoryAsync(catalog.Version, items);
    }

    /// <summary>
    /// The new look calls memory sticks by their slot, as the sidebar does. LibreHardwareMonitor counts from 0, so its
    /// "DIMM #1" is the stick in slot 2. The classic look keeps the names it had.
    /// </summary>
    private async Task NameSticksAsync()
    {
        if (!Themes.SkinManager.NewLook)
        {
            NameSticks([]);
            return;
        }

        if (MemoryModules.IsRead)
        {
            NameSticks(MemoryModules.All);
            return;
        }

        // Windows can take seconds to answer: never on the UI thread. It answers with an empty list when it can't.
        var installed = await Task.Run(() => MemoryModules.All);
        if (Themes.SkinManager.NewLook && NameSticks(installed))
        {
            NameForPickers();
            CustomizationApplied?.Invoke(null); // tiles and lists took the names over already
        }
    }

    /// <summary>
    /// The names in the lists to choose from (<see cref="SensorItem.PickerName"/>). Hidden sensors aren't in them, so none is told
    /// apart from those. The classic look keeps the plain names.
    /// </summary>
    private void NameForPickers()
    {
        var shown = Sensors.Where(s => !s.IsHidden).ToList();
        var names = Themes.SkinManager.NewLook
            ? SensorNames.Distinct(shown.Select(s => (s.ListName, s.Kind, s.HardwareId)))
            : [.. shown.Select(s => s.Name)];
        foreach (var (sensor, name) in shown.Zip(names))
        {
            sensor.PickerName = name;
        }

        foreach (var sensor in Sensors.Where(s => s.IsHidden))
        {
            sensor.PickerName = sensor.ListName;
        }
    }

    /// <summary>True when a shown name or heading changed.</summary>
    internal bool NameSticks(IReadOnlyList<MemoryModule> installed)
    {
        var sticks = _ordered.Where(s => s is { HardwareKind: HardwareKind.Memory, Kind: SensorKind.Temperature } && MemorySlots.IsStickName(s.OriginalName)).ToList();
        var names = MemorySlots.StickNames([.. sticks.Select(s => s.OriginalName)], [.. installed.Select(m => m.Slot)]);
        var changed = false;
        for (var i = 0; i < sticks.Count; i++)
        {
            changed |= sticks[i].SetSlotName(names[i]);
            var heading = names[i] is { } slot ? MemorySlots.GroupHeading(sticks[i].GroupName, slot) : null;
            foreach (var sensor in _ordered.Where(s => s.HardwareId == sticks[i].HardwareId))
            {
                changed |= sensor.SetSlotHeading(heading);
            }
        }

        return changed;
    }

    /// <summary>
    /// Loads the collector's recorded history (up to an hour) into every sensor, so sparklines and charts are
    /// full as soon as the app opens. Requested in batches to keep each reply small.
    /// </summary>
    private async Task BackfillHistoryAsync(int catalogVersion, SensorItem[] items)
    {
        const int BatchSize = 64;
        for (var start = 0; start < items.Length; start += BatchSize)
        {
            var batch = items.Skip(start).Take(BatchSize).ToArray();
            HistoryResponse response;
            try
            {
                response = await _client.RequestHistoryAsync([.. batch.Select(i => i.Id)], SensorItem.HistoryCapacity);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or OperationCanceledException)
            {
                return; // Disconnected; the next catalog triggers a fresh backfill.
            }

            // Continuations run on the UI thread (no ConfigureAwait(false)); bail if the catalog moved on meanwhile.
            if (catalogVersion != _catalogVersion)
            {
                return;
            }

            for (var i = 0; i < batch.Length && i < response.Values.Length; i++)
            {
                var (times, raw) = Core.History.HistoryGaps.WithoutShortMisses(response.TimestampsUnixMs, response.Values[i]);
                batch[i].History.Backfill(times, batch[i].CorrectRaw(raw));
                batch[i].FindTimes();
            }
        }
    }
}

/// <summary>A screen the collector reported on a piece of hardware (a cooler's LCD), in pixels.</summary>
/// <param name="HardwareId">Catalog hardware id, e.g. <c>lianli:/LianLi/0</c>.</param>
public sealed record ScreenTarget(string HardwareId, string Name, int Width, int Height);
