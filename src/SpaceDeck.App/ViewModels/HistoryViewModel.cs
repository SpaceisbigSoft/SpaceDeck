using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using System.Windows.Data;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.App.ViewModels;

/// <summary>A time window choice on the History page.</summary>
public sealed record HistoryWindow(int Seconds, string Label);

/// <summary>A plotted sensor with its line color, for the legend.</summary>
public sealed record HistoryLegendEntry(SensorItem Sensor, Brush Brush);

/// <summary>
/// History page: pick up to six sensors and a window and see them on one chart. Up to an hour comes from each
/// sensor's live <see cref="TimeSeries"/>; longer ranges (6 h – 7 d) are loaded from the collector's disk history,
/// averaged to a few hundred points (with each point's lowest and highest, drawn as a faint band), and refreshed every minute.
/// </summary>
public sealed partial class HistoryViewModel : ObservableObject
{
    public const int MaxSeries = 6;

    private const int LongPoints = 600;
    private const int LiveWindowLimit = 3600;

    private readonly SensorStore _store;
    private readonly AppSettings _settings;
    private readonly DialogService _dialogs;
    private readonly SensorLinker _linker;
    private readonly DispatcherTimer _longRefresh;
    private Dictionary<string, LongSeries> _longSeries = new(StringComparer.Ordinal);
    private int _loadedSeconds;
    private int _loadVersion;
    private CancellationTokenSource? _export;

    /// <summary>The user's sensors, in order: what is saved. <see cref="Legend"/> may show another one for a moment (<see cref="_guest"/>).</summary>
    private readonly List<SensorItem> _own = [];

    /// <summary>The sensor "Show graph" put on the chart: never saved, gone when the user leaves the page.</summary>
    private SensorItem? _guest;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _exportStatus;

    [ObservableProperty]
    private bool _isExporting;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private HistoryWindow? _selectedWindow;

    [ObservableProperty]
    private IReadOnlyList<ChartSeries> _series = [];

    [ObservableProperty]
    private string? _hint;

    /// <summary>The chart takes no more sensors (new look: the other boxes can't be ticked, and it says why).</summary>
    [ObservableProperty]
    private bool _isFull;

    /// <summary>"Not found: GPU Core, GPU Hot Spot", or "Switched off: …": chosen sensors that aren't there; null without any, or while they are waited for.</summary>
    [ObservableProperty]
    private string? _notFoundText;

    /// <summary>Some of them aren't just switched off, so another sensor can take their place.</summary>
    [ObservableProperty]
    private bool _canReplaceMissing;

    /// <summary>What the list of sensors says when the search finds none; null while there are rows.</summary>
    [ObservableProperty]
    private EmptyList? _emptyPicker;

    /// <param name="loader">For the new look's page only, as is <paramref name="marks"/>.</param>
    public HistoryViewModel(
        SensorStore store, AppSettings settings, SensorLinker linker, DialogService dialogs, RecordingsViewModel recordings,
        HistoryLoader? loader = null, HistoryMarks? marks = null)
    {
        Recordings = recordings;
        _range = new(() => new HistoryRangeViewModel(this, store, settings, dialogs, loader ?? new HistoryLoader(store), marks));
        _dialogs = dialogs;
        _longRefresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _longRefresh.Tick += (_, _) => _ = LoadLongAsync();
        ArgumentNullException.ThrowIfNull(linker);
        _linker = linker;
        linker.Relinked += _ => Restore(); // settings.HistorySensors was rewritten
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        _store = store;
        _settings = settings;
        SelectedWindow = Windows.FirstOrDefault(w => w.Seconds == settings.HistoryWindowSeconds) ?? Windows[1];

        var view = new ListCollectionView(store.Sensors);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorItem.GroupName)));
        view.Filter = Matches;
        Picker = view;

        store.CatalogApplied += Restore;
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SensorStore.SupportsLongHistory) && IsLongWindow)
            {
                _ = LoadLongAsync();
            }
            else if (e.PropertyName is nameof(SensorStore.IsSettling) or nameof(SensorStore.SwitchedOff))
            {
                UpdateNotFound();
            }
        };
        Themes.SkinManager.SkinChanged += RebuildSeries; // series colors come from the skin
        SkinManager.NewLookChanged += (_, _) =>
        {
            // The new look's page loads its own data: nothing was loaded for this one meanwhile.
            if (_guest is null)
            {
                Hint = null;
            }

            if (HasNoChoice)
            {
                Restore(); // the looks start with different sensors; loads too
            }
            else
            {
                _ = LoadLongAsync();
            }
        };
        store.CustomizationApplied += _ =>
        {
            RefreshPicker(); // renamed / hidden sensors
            RebuildSeries(); // legend names
        };
    }

    public IReadOnlyList<HistoryWindow> Windows { get; } =
    [
        new(60, "1 min"),
        new(300, "5 min"),
        new(900, "15 min"),
        new(3600, "1 hour"),
        new(6 * 3600, "6 hours"),
        new(24 * 3600, "24 hours"),
        new(7 * 24 * 3600, "7 days"),
    ];

    /// <summary>The range in seconds, for the segmented buttons.</summary>
    public int WindowSeconds
    {
        get => SelectedWindow?.Seconds ?? 0;
        set => SelectedWindow = Windows.FirstOrDefault(w => w.Seconds == value) ?? SelectedWindow;
    }

    private readonly Lazy<HistoryRangeViewModel> _range;

    /// <summary>What the new look's page adds to the sensors chosen here; made when that page is first opened.</summary>
    public HistoryRangeViewModel Range => _range.Value;

    /// <summary>The sensor "Show graph" was pressed for, until the user leaves the page. Announced each time.</summary>
    internal SensorItem? Focus { get; private set; }

    /// <summary>Starts and stops a recording from the chart too.</summary>
    public RecordingsViewModel Recordings { get; }

    /// <summary>Ranges longer than an hour come from the collector's disk history.</summary>
    public bool IsLongWindow => SelectedWindow?.Seconds > LiveWindowLimit;

    private bool _isPageVisible = true;

    /// <summary>Set by the main window: the long-range chart (a disk-history query each minute) refreshes only while shown.</summary>
    public bool IsPageVisible
    {
        get => _isPageVisible;
        set
        {
            _isPageVisible = value;
            if (!value)
            {
                _longRefresh.Stop();
                Focus = null;
                if (_guest is not null)
                {
                    _guest = null;
                    Hint = null;
                    ShowSensors();
                }
            }
            else if (IsLongWindow && !_longRefresh.IsEnabled)
            {
                _longRefresh.Start();
                _ = LoadLongAsync(); // catch up on what was skipped
            }
        }
    }

    /// <summary>Sensors available to add, filtered by <see cref="SearchText"/>.</summary>
    public ICollectionView Picker { get; }

    public ObservableCollection<HistoryLegendEntry> Legend { get; } = [];

    partial void OnSearchTextChanged(string value)
    {
        RefreshPicker();
        UpdateEmptyPicker();
    }

    /// <summary>A search for a kind ("power") lists the sensors of that kind first under each device, before others that only have the word in their name.</summary>
    private void RefreshPicker()
    {
        using (Picker.DeferRefresh())
        {
            ((ListCollectionView)Picker).CustomSort = string.IsNullOrWhiteSpace(SearchText) ? null : new SearchedKindFirst(_store.Sensors, SearchText);
        }
    }

    private sealed class SearchedKindFirst : IComparer
    {
        private readonly Dictionary<SensorItem, (int Group, int Rank, int Place)> _order = [];

        public SearchedKindFirst(IEnumerable<SensorItem> sensors, string search)
        {
            var groups = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var sensor in sensors)
            {
                if (!groups.TryGetValue(sensor.GroupName, out var group))
                {
                    groups[sensor.GroupName] = group = groups.Count;
                }

                _order[sensor] = (group, SensorNames.IsKindSearched(sensor.Kind, search) ? 0 : 1, _order.Count);
            }
        }

        public int Compare(object? x, object? y) => OrderOf(x).CompareTo(OrderOf(y));

        /// <summary>One that is added while the list is filled anew stands last until the next refresh.</summary>
        private (int Group, int Rank, int Place) OrderOf(object? item) =>
            item is SensorItem sensor && _order.TryGetValue(sensor, out var order) ? order : (int.MaxValue, 0, 0);
    }

    private void UpdateEmptyPicker() => EmptyPicker = Picker.IsEmpty ? SensorWords.Empty("sensor", SearchText, isFiltered: false) : null;

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    partial void OnSelectedWindowChanged(HistoryWindow? value)
    {
        if (value is null)
        {
            return;
        }

        _settings.HistoryWindowSeconds = value.Seconds;
        _settings.Save();
        OnPropertyChanged(nameof(IsLongWindow));
        OnPropertyChanged(nameof(WindowSeconds));
        if (IsLongWindow)
        {
            if (_isPageVisible)
            {
                _longRefresh.Start();
            }

            _ = LoadLongAsync();
        }
        else
        {
            _longRefresh.Stop();
            _longSeries = new(StringComparer.Ordinal);
            CancelLoad();
            Hint = null;
            RebuildSeries();
        }
    }

    /// <summary>Loads the chosen range for the charted sensors from the collector (averaged to ~600 points).</summary>
    private async Task LoadLongAsync()
    {
        if (!IsLongWindow || SkinManager.NewLook || SelectedWindow is not { } window)
        {
            return;
        }

        if (!_store.SupportsLongHistory)
        {
            Hint = _store.ConnectionState == ConnectionState.Connected
                ? "Ranges over an hour need the collector's disk history: update and restart the collector."
                : "Not connected to the collector.";
            _longSeries = new(StringComparer.Ordinal);
            RebuildSeries();
            return;
        }

        var sensors = Legend.Select(e => e.Sensor).ToList();
        if (sensors.Count == 0)
        {
            return;
        }

        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var from = to - (window.Seconds * 1000L);
            var sources = new HistorySources(HistoryLoader.SourcesOf(_store, sensors)); // calculated sensors by their inputs: the collector doesn't know them
            var response = await _store.Client.RequestHistoryAsync(new HistoryRequest(0, sources.Ids, window.Seconds, from, to, LongPoints));
            if (version != _loadVersion)
            {
                return; // a newer load started meanwhile
            }

            var series = new Dictionary<string, LongSeries>(StringComparer.Ordinal);
            foreach (var (sensor, points) in sensors.Zip(SeriesOf(sources, response)))
            {
                series[sensor.Id] = points;
            }

            _longSeries = series;
            _loadedSeconds = window.Seconds;
            Hint = response.TimestampsUnixMs.Length == 0 ? "No stored history for this range yet: the collector saves it from now on." : null;
            RebuildSeries();
        }
        // ArgumentException: a malformed answer (e.g. a missing value column). This runs fire-and-forget, so anything
        // not caught here would be lost silently instead of showing the hint.
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException or ObjectDisposedException or ArgumentException)
        {
            if (version == _loadVersion)
            {
                Hint = "Couldn't load history from the collector.";
                if (_loadedSeconds != window.Seconds)
                {
                    // Another range's lines, drawn as if they were this one's.
                    _longSeries = new(StringComparer.Ordinal);
                    RebuildSeries();
                }
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Saves every stored sample of the charted sensors in the selected range as CSV (click again to cancel).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ExportCsvAsync()
    {
        if (IsExporting)
        {
            _export?.Cancel();
            return;
        }

        var sensors = Legend.Select(e => e.Sensor).ToList();
        if (sensors.Count == 0 || SelectedWindow is not { } window)
        {
            ExportStatus = "Chart some sensors first.";
            return;
        }

        if (_store.CollectorProtocolVersion < ProtocolInfo.LongHistoryVersion)
        {
            ExportStatus = "Exporting needs the updated collector: rebuild and restart it.";
            return;
        }

        // Before the dialog: that is what the user saw, however long they take over the file's name.
        var to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var from = to - (window.Seconds * 1000L);
        var path = _dialogs.PickSaveFile("Export history", $"SpaceDeck history {DateTime.Now:yyyy-MM-dd HHmm}", "CSV file (*.csv)|*.csv");
        if (path is null)
        {
            return;
        }

        IsExporting = true;
        using var cancel = new CancellationTokenSource();
        _export = cancel;
        var progress = new Progress<long>(t => ExportStatus = $"Exporting… {Math.Clamp((t - from) * 100 / Math.Max(1, to - from), 0, 100)} %");
        try
        {
            var rows = await HistoryExport.ExportAsync(_store.Client, sensors, from, to, path, progress, cancel.Token, _store);
            ExportStatus = $"Saved {rows:N0} rows to {Path.GetFileName(path)}."
                + (window.Seconds > (_store.CollectorStatus?.HistorySeconds ?? 3600) && !_store.SupportsLongHistory ? " (Only the last hour is available without disk history.)" : "");
        }
        catch (OperationCanceledException)
        {
            ExportStatus = "Export canceled.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException or ObjectDisposedException or ArgumentException)
        {
            ExportStatus = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsExporting = false;
            _export = null;
        }
    }

    /// <summary>Adds the sensor to the chart, or removes it if it's already there.</summary>
    [RelayCommand]
    private void Toggle(SensorItem? sensor)
    {
        if (sensor is null)
        {
            return;
        }

        var isChange = true;
        if (sensor == _guest)
        {
            _guest = null; // it was never one of the user's
            isChange = false;
        }
        else if (Legend.Any(e => e.Sensor == sensor))
        {
            _own.Remove(sensor);
        }
        else if (_own.Contains(sensor))
        {
            _guest = null; // it only made room for the guest
            isChange = false;
        }
        else if (_own.Count >= MaxSeries)
        {
            Hint = $"Up to {MaxSeries} sensors per chart. Remove one first.";
            return;
        }
        else
        {
            _own.Add(sensor);
            if (_own.Count >= MaxSeries)
            {
                _guest = null; // the user's own go first
            }
        }

        Hint = null;
        ShowSensors();
        if (isChange)
        {
            Save();
        }

        if (IsLongWindow)
        {
            _ = LoadLongAsync();
        }
    }

    /// <summary>Adds the fans and pumps that turn, as many as still fit: for "why was it loud?". Those that turn fastest come first.</summary>
    [RelayCommand]
    private void AddFans()
    {
        var fans = _store.Sensors
            .Where(s => s is { Kind: SensorKind.Fan, IsHidden: false, IsAdvanced: false, Value: > 0 } && !_own.Contains(s))
            .OrderByDescending(s => s.Value).ToList();
        var room = MaxSeries - _own.Count;
        if (fans.Count == 0 || room <= 0)
        {
            Hint = room <= 0 ? $"Up to {MaxSeries} sensors per chart. Remove one first."
                : _own.Any(s => s.Kind == SensorKind.Fan) ? "Every fan that turns is on the charts already."
                : "No fan is turning right now.";
            return;
        }

        _own.AddRange(fans.Take(room));
        if (_guest is not null && (_own.Contains(_guest) || _own.Count >= MaxSeries))
        {
            _guest = null;
        }

        Hint = null;
        ShowSensors();
        Save();
        if (IsLongWindow)
        {
            _ = LoadLongAsync();
        }
    }

    /// <summary>
    /// "Show graph": the sensor is on the chart until the user leaves the page. The chosen sensors stay chosen and saved, also
    /// the one that makes room for it on a full chart.
    /// </summary>
    public void Show(SensorItem sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        _guest = _own.Contains(sensor) ? null : sensor;
        ShowSensors();
        Hint = _guest is null ? null
            : _own.Count >= MaxSeries ? $"{sensor.Name} is shown in place of {_own[^1].Name} until you leave this page."
            : $"{sensor.Name} is shown until you leave this page.";
        Focus = sensor;
        OnPropertyChanged(nameof(Focus));
        if (IsLongWindow)
        {
            _ = LoadLongAsync();
        }
    }

    /// <summary>Fills the legend from the user's sensors and the guest.</summary>
    private void ShowSensors()
    {
        Legend.Clear();
        foreach (var sensor in KeptOrder.WithGuest(_own, _guest, MaxSeries))
        {
            Legend.Add(new HistoryLegendEntry(sensor, Brushes.Transparent));
        }

        RebuildSeries();
    }

    [RelayCommand]
    private void Clear()
    {
        _own.Clear();
        _guest = null;
        Legend.Clear();
        CancelLoad();
        RebuildSeries();
        _settings.HistorySensors = []; // everything, also sensors that are missing right now
        _settings.HistoryIsEmpty = true;
        _settings.Save();
        UpdateNotFound();
    }

    /// <summary>The chosen sensors that aren't there. Not a calculated one: it is only gone when the user deleted it.</summary>
    private List<string> MissingIds(bool switchedOff = false) => (_store.IsSettling && !switchedOff) || _store.Sensors.Count == 0 ? []
        : [.. _settings.HistorySensors.Where(id => !_store.SensorsById.ContainsKey(id) && !CalculatedSensor.IsCalculated(id)
            && _store.IsSwitchedOff(ReadingState.KindOfId(id)) == switchedOff)];

    private void UpdateNotFound()
    {
        var (gone, off) = (MissingIds(), MissingIds(switchedOff: true));
        var parts = new[] { Say("Not found", gone), Say("Switched off", off) }.OfType<string>().ToList();
        NotFoundText = parts.Count == 0 ? null : string.Join(" · ", parts);
        CanReplaceMissing = gone.Count > 0;

        string? Say(string what, List<string> ids) => ids.Count == 0 ? null : $"{what}: " + string.Join(", ", ids.Select(id =>
            _store.Customizations.Get(id)?.Name ?? (_store.Customizations.Known(id) is { } known ? known.FirstName ?? known.Name : null) ?? "a sensor").Distinct());
    }

    /// <summary>Everything that used the first missing sensor takes another one, as "Replace sensor…" on a tile does it.</summary>
    [RelayCommand]
    private void ReplaceMissing()
    {
        if (MissingIds().FirstOrDefault() is { } missing && _dialogs.PickReplacement(missing) is { } id
            && _store.SensorsById.TryGetValue(id, out var sensor) && !_store.SensorsById.ContainsKey(missing))
        {
            _linker.Relink(missing, sensor);
        }
    }

    /// <summary>A load still under way no longer counts (its answer or error belongs to another chart).</summary>
    private void CancelLoad()
    {
        _loadVersion++;
        IsLoading = false;
    }

    private void RebuildSeries()
    {
        foreach (var sensor in _store.Sensors)
        {
            sensor.IsCharted = Legend.Any(e => e.Sensor == sensor);
        }

        // Among those that can be in the list: what it leaves out can't be mixed up there.
        var listed = _store.Sensors.Where(s => !s.IsAdvanced && (!s.IsHidden || s.IsCharted)).ToList();
        foreach (var (sensor, name) in listed.Zip(SensorNames.Distinct(listed.Select(s => (s.Name, s.Kind, s.GroupName)))))
        {
            sensor.PickerName = name;
        }

        IsFull = Legend.Count >= MaxSeries;

        // Re-color in order so the palette stays stable as sensors are added and removed.
        var entries = Legend.Select((e, i) => new HistoryLegendEntry(e.Sensor, SkinManager.Brush($"Skin.Series.{i % 6}"))).ToList();
        Legend.Clear();
        foreach (var entry in entries)
        {
            Legend.Add(entry);
        }

        Series = [.. entries.Select(e =>
        {
            var series = SeriesFor(e.Sensor);
            return new ChartSeries(e.Sensor.Name, series.Values, e.Brush, e.Sensor.Kind, _store.Display, series.Low, series.High);
        })];
    }

    /// <summary>Live history up to an hour; the loaded long-range data otherwise (empty until it arrives).</summary>
    private LongSeries SeriesFor(SensorItem sensor) =>
        !IsLongWindow ? new LongSeries(sensor.History, null, null)
        : _longSeries.TryGetValue(sensor.Id, out var series) ? series
        : EmptySeries;

    /// <summary>One per sensor of <paramref name="sources"/>, corrected.</summary>
    internal static IReadOnlyList<LongSeries> SeriesOf(HistorySources sources, HistoryResponse response)
    {
        var table = sources.Read(response);
        var times = table.Times.ToArray();
        TimeSeries[] Of(List<float[]> rows) =>
        [
            .. HistoryTable.ToColumns(rows, sources.Count).Select(column =>
            {
                var series = new TimeSeries(Math.Max(2, times.Length));
                series.Backfill(times, column);
                return series;
            }),
        ];

        var values = Of(table.Values);
        if (response.Min is null || response.Max is null)
        {
            return [.. values.Select(v => new LongSeries(v, null, null))];
        }

        var (lows, highs) = (Of(table.Min!), Of(table.Max!));
        return [.. values.Select((v, i) => new LongSeries(v, lows[i], highs[i]))];
    }

    private static readonly LongSeries EmptySeries = new(new TimeSeries(2), null, null);

    /// <summary>A charted sensor's points, with each point's lowest and highest reading when the points are averages.</summary>
    internal sealed record LongSeries(TimeSeries Values, TimeSeries? Low, TimeSeries? High);

    /// <summary>The user never chose sensors, nor took all off: the page shows <see cref="DefaultIds"/>.</summary>
    private bool HasNoChoice => _settings.HistorySensors.Count == 0 && !_settings.HistoryIsEmpty;

    private void Restore()
    {
        var ids = HasNoChoice ? DefaultIds() : _settings.HistorySensors;

        // A new sensor list has new items.
        _own.Clear();
        _own.AddRange(ids.Select(id => _store.SensorsById.GetValueOrDefault(id)).OfType<SensorItem>().Distinct().Take(MaxSeries));
        _guest = _guest is not null && _store.SensorsById.GetValueOrDefault(_guest.Id) is { } guest && !_own.Contains(guest) ? guest : null;
        ShowSensors();
        RefreshPicker();
        UpdateEmptyPicker();
        UpdateNotFound();
        if (IsLongWindow)
        {
            _ = LoadLongAsync();
        }
    }

    /// <summary>The CPU temperature and each GPU's (discrete first), found by the default dashboard's names (Intel and AMD). In the
    /// new look then their power in the same order: there the watts get a chart of their own, in the classic one they would be on
    /// the scale of the temperatures.</summary>
    private List<string> DefaultIds()
    {
        var gpus = DefaultDashboard.GpusByImportance(_store.Sensors).ToList();
        SensorItem?[] sensors =
        [
            DefaultDashboard.Pick(_store.Sensors, HardwareKind.Cpu, SensorKind.Temperature, DefaultDashboard.CpuTemperatureNames, anyFallback: false),
            .. gpus.Select(gpu => DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Temperature, DefaultDashboard.GpuTemperatureNames, anyFallback: false)),
        ];
        if (SkinManager.NewLook)
        {
            sensors =
            [
                .. sensors,
                DefaultDashboard.Pick(_store.Sensors, HardwareKind.Cpu, SensorKind.Power, ["CPU Package", "Package", "CPU PPT"], anyFallback: false),
                .. gpus.Select(gpu => DefaultDashboard.Pick(gpu, HardwareKind.Gpu, SensorKind.Power, ["GPU Package", "GPU Power", "GPU Core"], anyFallback: false)),
            ];
        }

        return [.. sensors.OfType<SensorItem>().Select(s => s.Id)];
    }

    private void Save()
    {
        // Charted sensors that are missing right now (a graphics card after a driver crash) stay for when they return.
        var before = _settings.HistorySensors;
        _settings.HistorySensors = KeptOrder.MergeKept(before, [.. _own.Select(s => s.Id)], _store.SensorsById.ContainsKey);
        foreach (var id in _settings.HistorySensors.Except(before))
        {
            _store.Customizations.Claim(id, SensorSettings.HistoryKey); // wanted for what it is now, whatever had its number before
        }

        _settings.HistoryIsEmpty = _settings.HistorySensors.Count == 0;
        _settings.Save();
    }

    private bool Matches(object obj)
    {
        if (obj is not SensorItem item || item.IsAdvanced || (item.IsHidden && !item.IsCharted))
        {
            return false;
        }

        return SensorsViewModel.MatchesSearch(item, SearchText);
    }
}
