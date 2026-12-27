using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Status;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.Services;

/// <summary>One "Active now" row that stays in place while its text follows the reading.</summary>
public sealed partial class StatusAlertItem : ObservableObject
{
    [ObservableProperty]
    private StatusAlertRow _row;

    public StatusAlertItem(StatusAlertRow row)
    {
        Row = row;
    }

    public string SensorId => Row.SensorId;

    /// <summary>The hardware the sensor belongs to: two cards have a "GPU core" each.</summary>
    public string? Hardware { get; init; }
}

/// <summary>
/// Feeds <see cref="StatusPicker"/> from the app's live state, for the status line, the sidebar's header, the menu's badge
/// and the Alerts page. It counts what has a mark on screen (<see cref="LimitWatch"/>), so also memory, drives and single
/// cores, which have no alert. It only shows: it never notifies and never changes an alert. The classic look shows nothing of it
/// except on a Warnings tile, so there it rests without one.
/// </summary>
public sealed partial class StatusLineService : ObservableObject
{
    /// <summary>Asking Windows about the service every second would be waste.</summary>
    private const long ServiceQueryGapMs = 5_000;

    private readonly SensorStore _store;
    private readonly AlertService _alerts;
    private readonly AutomationService _automation;
    private readonly RecordingService _recorder;
    private readonly DashboardViewModel _dashboards;
    private LimitWatch _watch = new();
    private long _refreshedMs;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly long _startedMs = Environment.TickCount64;
    private long? _serviceAskedMs;
    private StatusService _service;
    private string? _startProblem;
    private bool _refreshScheduled;
    private int _viewers;

    [ObservableProperty]
    private StatusLine _line = new(StatusSeverity.Waiting, "");

    /// <summary>The sidebar's first line.</summary>
    [ObservableProperty]
    private StatusLine _header = new(StatusSeverity.Waiting, "");

    /// <summary>The mark on Alerts in the menu; null without alerts.</summary>
    [ObservableProperty]
    private StatusBadge? _badge;

    /// <summary>How many sensors the line speaks of ("All 156 sensors reading"), for pages that count others too.</summary>
    [ObservableProperty]
    private int _sensorCount;

    public StatusLineService(SensorStore store, AlertService alerts, AutomationService automation, RecordingService recorder, DashboardViewModel dashboards)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(automation);
        ArgumentNullException.ThrowIfNull(recorder);
        _store = store;
        _alerts = alerts;
        _automation = automation;
        _recorder = recorder;
        _dashboards = dashboards;

        // With the readings, so the line and the tiles agree; the timer is for what changes without them.
        store.ValuesApplied += _ => Refresh();
        store.CatalogApplied += NoteCards;
        NoteCards();
        _timer.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - _refreshedMs >= 900) // not a second time for the same second
            {
                Refresh();
            }
        };

        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStore.IsStale) or nameof(SensorStore.ConnectionState))
            {
                _serviceAskedMs = null;
                ScheduleRefresh();
            }
        };
        alerts.Active.CollectionChanged += (_, _) => ScheduleRefresh();
        alerts.NewLimitsChanged += ScheduleRefresh;
        automation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AutomationService.IsHolding))
            {
                ScheduleRefresh();
            }
        };
        recorder.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RecordingService.IsRecording))
            {
                ScheduleRefresh();
            }
        };
        StorageNotices.Shared.Changed += () => _timer.Dispatcher.BeginInvoke(Refresh); // a save can fail anywhere

        // Colours come from converters reading the skin: re-run them.
        Themes.SkinManager.SkinChanged += () =>
        {
            OnPropertyChanged(nameof(Line));
            OnPropertyChanged(nameof(Header));
            OnPropertyChanged(nameof(Badge));
        };
        Themes.SkinManager.NewLookChanged += (_, _) => FollowLook();
        FollowLook();
    }

    /// <summary>The Alerts page's "Active now", worst first.</summary>
    public ObservableCollection<StatusAlertItem> Alerts { get; } = [];

    private string? _openDashboardId;

    /// <summary>The dashboard the main window shows, set by its view model; null on another page.</summary>
    public string? OpenDashboardId
    {
        get => _openDashboardId;
        set
        {
            if (value != _openDashboardId)
            {
                _openDashboardId = value;
                ScheduleRefresh();
            }
        }
    }

    /// <summary>Everything above is up to date again.</summary>
    public event Action? Refreshed;

    private bool IsNeeded => Themes.SkinManager.NewLook || _viewers > 0;

    /// <summary>A Warnings tile shows it, which there is in the classic look too.</summary>
    internal void AddViewer()
    {
        _viewers++;
        if (!_timer.IsEnabled)
        {
            _watch = new LimitWatch();
            _timer.Start();
            ScheduleRefresh(); // the dashboard with the tile is just being made
        }
    }

    internal void RemoveViewer()
    {
        _viewers--;
        if (!IsNeeded)
        {
            _timer.Stop();
        }
    }

    /// <summary>Starts the collector's service (Windows asks for permission); a failure is said in the line.</summary>
    public void StartService()
    {
        _startProblem = CollectorServiceStatus.TryStart(out var error) ? null : error;
        _serviceAskedMs = null;
        Refresh();
    }

    private void FollowLook()
    {
        if (IsNeeded)
        {
            _watch = new LimitWatch(); // nothing was followed meanwhile
            _timer.Start();
            Refresh();
        }
        else
        {
            _timer.Stop();
        }
    }

    /// <summary>Several alerts can change in one pass, and the list is half changed in between.</summary>
    private void ScheduleRefresh()
    {
        if (_refreshScheduled)
        {
            return;
        }

        _refreshScheduled = true;
        _timer.Dispatcher.BeginInvoke(() =>
        {
            _refreshScheduled = false;
            Refresh();
        });
    }

    private void Refresh()
    {
        if (!IsNeeded)
        {
            return;
        }

        _refreshedMs = Environment.TickCount64;
        var input = Input(DateTime.Now);
        SensorCount = input.Sensors.Count;
        var report = StatusPicker.Pick(input);
        Line = report.Line;
        Header = report.Header;
        Badge = report.Badge;
        for (var i = 0; i < report.Alerts.Count; i++)
        {
            // Rows are matched by sensor, so a button keeps its keyboard focus while the text changes.
            var row = report.Alerts[i];
            var at = i;
            while (at < Alerts.Count && Alerts[at].SensorId != row.SensorId)
            {
                at++;
            }

            if (at == Alerts.Count)
            {
                Alerts.Insert(i, new StatusAlertItem(row) { Hardware = _store.SensorsById.GetValueOrDefault(row.SensorId)?.GroupName });
                continue;
            }

            if (at != i)
            {
                Alerts.Move(at, i);
            }

            Alerts[i].Row = row;
        }

        while (Alerts.Count > report.Alerts.Count)
        {
            Alerts.RemoveAt(Alerts.Count - 1);
        }

        Refreshed?.Invoke();
    }

    private StatusInput Input(DateTime now)
    {
        var connected = _store.ConnectionState == ConnectionState.Connected;
        var hasReadings = _store.LastUpdate is not null;
        if (hasReadings && !_store.IsStale)
        {
            _startProblem = null;
        }

        var automation = _automation.Settings;
        var alerts = PastLimits(now);
        return new StatusInput
        {
            Now = now,
            Time = time => Appearance.Time(time),
            TemperatureUnit = _store.TemperatureUnit,
            HasReadings = hasReadings,
            IsStale = _store.IsStale,
            StaleSince = _store.StaleSince?.LocalDateTime,
            IsConnected = connected,
            Service = !connected && !AppMode.IsReplay && (_store.IsStale || !hasReadings) ? Service() : StatusService.Unknown,
            Refused = AppMode.IsReplay
                ? _store.SourceStatuses.FirstOrDefault(s => s.Status == SourceStatus.Error) is { } failed ? PlainWords.Of(failed.Message) ?? "The replay couldn’t be loaded." : null
                : PlainWords.Of(_store.ConnectionProblem),
            StartProblem = _startProblem,
            WaitingFor = TimeSpan.FromMilliseconds(Environment.TickCount64 - _startedMs),
            Replay = AppMode.IsReplay ? AppMode.ReplayName : null,
            Sensors = Sensors(),
            Alerts = alerts,
            HasUncountedMarks = _watch.HasUncounted,
            HasFreshMarks = _watch.HasUncountedNow,
            CoolerRestart = _store.CoolerRestart,
            Missing = Missing(),
            Blocked = BlockedSensors.InUse(_store, automation, _dashboards.Dashboards.SelectMany(d => d.Document.Tiles)),
            NewLimits = _alerts.NewLimitsText,
            OpenDashboardId = OpenDashboardId,
            IsSettling = _store.IsSettling,
            Sources = AppNotices.SourceProblems(_store.SourceStatuses, _store.Hardware),
            Storage = StorageNotices.Shared.Current,
            Swapped = _dashboards.SwapNotice,
            ServiceAge = _store.CollectorProtocolVersion is > 0 and var version ? version.CompareTo(ProtocolInfo.Version) : 0,
            RulesPaused = _automation.IsHolding && automation.Enabled && automation.Rules.Any(r => r.Enabled),
            PausedUntil = _automation.HoldUntil is { } hold && hold != DateTimeOffset.MaxValue ? hold.LocalDateTime : null,
            Recording = _recorder.Running is { } recording ? (recording.Name, recording.Since.LocalDateTime) : null,
        };
    }

    private StatusService Service()
    {
        var now = Environment.TickCount64;
        if (_serviceAskedMs is not { } asked || now - asked >= ServiceQueryGapMs)
        {
            _serviceAskedMs = now;
            _service = CollectorServiceStatus.Query() switch
            {
                CollectorInstallState.NotInstalled => StatusService.NotInstalled,
                CollectorInstallState.Stopped => StatusService.Stopped,
                CollectorInstallState.Running => StatusService.Running,
                _ => StatusService.Unknown,
            };
        }

        return _service;
    }

    /// <summary>
    /// The sensors that must deliver: those in the lists, and any on a dashboard. Hidden ones and engine counters
    /// (<see cref="SensorItem.IsAdvanced"/>) come and go unseen; one that never delivered has nothing to lose. One that is
    /// switched off isn't lost.
    /// </summary>
    private List<StatusSensor> Sensors()
    {
        var onDashboards = _dashboards.Dashboards.SelectMany(d => d.Document.Tiles).SelectMany(t => t.Sensors).ToHashSet(StringComparer.Ordinal);
        return [.. _store.Sensors
            .Where(s => s.HasDelivered && s.HardwareId != "calc" && !IsSwitchedOff(s) && ((!s.IsHidden && !s.IsAdvanced) || onDashboards.Contains(s.Id)))
            .Select(s => new StatusSensor(s.Id, s.HardwareId, s.GroupName, s.HardwareKind, s.Kind, s.OriginalName, NameOf(s), s.Value, s.IsLost,
                s.IsLost ? s.LastReading : null, _watch.Limited.Contains(s.Id)))];
    }

    /// <summary>The graphics cards in the sensor list, and when those that dropped out of it did.</summary>
    private HashSet<(string Id, string Name)> _cards = [];
    private readonly Dictionary<(string Id, string Name), long> _cardGoneMs = [];

    /// <summary>The clock for <see cref="_cardGoneMs"/>; tests move it.</summary>
    internal Func<long> ClockMs { get; set; } = () => Environment.TickCount64;

    /// <summary>With every new sensor list: nothing else takes a card away.</summary>
    private void NoteCards()
    {
        var now = ClockMs();
        foreach (var old in _cardGoneMs.Where(c => now - c.Value >= DeviceWait.DurationMs).Select(c => c.Key).ToList())
        {
            _cardGoneMs.Remove(old);
        }

        var cards = _store.Sensors.Where(s => s.HardwareKind == HardwareKind.Gpu).Select(s => (s.HardwareId, s.GroupName)).ToHashSet();
        foreach (var gone in _cards.Except(cards))
        {
            _cardGoneMs[gone] = now;
        }

        _cards = cards;
    }

    /// <summary>As long as after a start (<see cref="DeviceWait"/>), which the store itself waits out.</summary>
    private bool IsJustGone(TileDevice card) =>
        TiedHardware.Resolve(card.Id, card.Name, _cards.Concat(_cardGoneMs.Where(c => ClockMs() - c.Value < DeviceWait.DurationMs).Select(c => c.Key)), _store.Customizations.FirstHardware) is not null;

    /// <summary>What tiles show without a reading: what isn't there, and what is there but switched off (a memory stick's temperature).</summary>
    private List<StatusMissing> Missing() => [.. _dashboards.Dashboards.SelectMany(d => d.Tiles.SelectMany(t => MissingIn(t, d.Id)
        .Concat(t.ShownReadings().Select(r => r.Sensor).Where(IsSwitchedOff)
            .Select(s => new StatusMissing(NameOf(s), d.Id) { SwitchedOff = _store.SwitchFor(s.HardwareKind, s.Kind)?.Name }))))];

    private IEnumerable<StatusMissing> MissingIn(TileViewModel tile, string dashboardId)
    {
        var whole = tile.GoneCard;
        foreach (var (name, hardware, card) in tile.MissingHardware)
        {
            var missing = new StatusMissing(name, dashboardId, tile.ReplaceableDevice) { SwitchedOff = _store.SwitchFor(hardware)?.Name, TileId = tile.Id };
            yield return card is null || !Themes.SkinManager.NewLook ? missing // the classic look's Warnings tile says it as before
                : missing with
                {
                    Device = card.HasOther ? HardwareKind.Gpu : null, CardId = card.Device.Key, IsWholeTile = whole?.Key == card.Device.Key, IsJustGone = IsJustGone(card.Device),
                };
        }
    }

    /// <summary>Not only one that is lost: after a restart of the service it hasn't delivered yet.</summary>
    private bool IsSwitchedOff(SensorItem sensor) => !RealReading.Is(sensor.Value) && _store.IsSwitchedOff(sensor.HardwareKind, sensor.Kind);

    /// <summary>
    /// The alerts and every reading that has a mark: on a dashboard (also the sidebar's and a cooler screen's) by the tile's
    /// own limits, and in the lists of the other pages. Hidden sensors only count where a tile shows them, or with an alert.
    /// </summary>
    private IReadOnlyList<StatusAlert> PastLimits(DateTime now)
    {
        var active = _alerts.Active.DistinctBy(a => a.Sensor.Id, StringComparer.Ordinal).ToList();
        var alerts = active.Select(a => new RaisedAlert(a.Sensor.Id, a.Level, a.Since, a.IsSilenced, a.Sensor.Id == AlertService.MonitoringId)).ToList();
        var ofAlerts = active.ToDictionary(a => a.Sensor.Id, a => a.Sensor, StringComparer.Ordinal);
        var readings = new List<ShownReading>();
        foreach (var (sensor, tile, total) in _dashboards.Dashboards.SelectMany(d => d.Tiles).SelectMany(t => t.ShownReadings()))
        {
            readings.Add(new(ReadingStates.FactsOf(sensor, tile, total), sensor.HardwareId, sensor.Value) { IsRepeated = sensor.IsRepeated });
        }

        // One reading must not count as lasting only because the next one takes long.
        var polls = TimeSpan.FromMilliseconds(_store.PollIntervalMs * 1.5);
        _watch.Stays = polls > LimitWatch.ShortestStay ? polls : LimitWatch.ShortestStay;
        ReadingStates.TakeListColours(readings);
        foreach (var sensor in _store.Sensors)
        {
            if (sensor.HasDelivered && (!sensor.IsHidden || ofAlerts.ContainsKey(sensor.Id)))
            {
                readings.Add(new(ReadingStates.FactsOf(sensor), sensor.HardwareId, sensor.Value) { IsRepeated = sensor.IsRepeated });
            }
        }

        return _watch.Update(readings, alerts, now, id => (_store.SensorsById.GetValueOrDefault(id) ?? ofAlerts.GetValueOrDefault(id)) is { } sensor
            ? new(NameOf(sensor), sensor.Kind, ShownValue(sensor), id != AlertService.MonitoringId && sensor.IsLost, sensor.LastReading)
            : null);
    }

    /// <summary>One or two missed readings change nothing on screen: the last one stands in.</summary>
    private static double? ShownValue(SensorItem sensor) => sensor.Value is { } value && float.IsFinite(value) ? value : sensor.History.LastReading()?.Value;

    private static string NameOf(SensorItem sensor) =>
        sensor.IsRenamed ? sensor.Name : StatusNames.For(sensor.AutomaticName, sensor.Kind, sensor.HardwareKind, sensor.GroupName);
}
