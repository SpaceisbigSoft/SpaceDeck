using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>One chart of the page: the sensors of one unit.</summary>
public sealed partial class HistoryChartRow(HistoryGroup group, double height) : ObservableObject
{
    [ObservableProperty]
    private IReadOnlyList<RangeChartLine> _lines = [];

    [ObservableProperty]
    private IReadOnlyList<RangeChartLimit> _limits = [];

    /// <summary>Null while they are hidden: then the chart keeps no room for them.</summary>
    [ObservableProperty]
    private IReadOnlyList<HistoryMark>? _marks;

    public string Title => group.Title;

    public SensorKind Kind => group.Kind;

    public bool ZoomsScale => group.ZoomsScale;

    public double Height => height;
}

/// <summary>One sensor in the table under the charts.</summary>
public sealed partial class HistorySensorRow(SensorItem sensor) : ObservableObject
{
    [ObservableProperty]
    private Brush _brush = Brushes.Transparent;

    [ObservableProperty]
    private DoubleCollection _dash = [];

    [ObservableProperty]
    private string _lowest = UnitFormatter.Missing;

    [ObservableProperty]
    private string _average = UnitFormatter.Missing;

    [ObservableProperty]
    private string _highest = UnitFormatter.Missing;

    /// <summary>When the highest reading came.</summary>
    [ObservableProperty]
    private string _when = "";

    /// <summary>The same as a line under the name, where there is no room for a column.</summary>
    [ObservableProperty]
    private string _whenLine = "";

    /// <summary>With the kind where the list has another sensor of that name (<see cref="SensorNames"/>).</summary>
    [ObservableProperty]
    private string _name = sensor.ListName;

    [ObservableProperty]
    private string _spokenName = sensor.ListName;

    /// <summary>Its line, lowest to highest and limits stand out on its chart.</summary>
    [ObservableProperty]
    private bool _isPinned;

    /// <summary>Said of a sensor whose lowest and highest are only known as averages; null otherwise.</summary>
    [ObservableProperty]
    private string? _note;

    public SensorItem Sensor => sensor;
}

/// <summary>A recording in the lane above the charts.</summary>
public sealed record HistoryRecordingSpan(HistoryMark Mark, long Start, long End, string Name, string Tip);

/// <summary>A crash or an alert in the line of text under the charts.</summary>
public sealed record HistoryMarkEntry(HistoryMark Mark, string When, string Text, string SpokenName);

/// <summary>
/// The new look's History page: which time is shown and what was read then, one chart per unit. The sensors are the ones of
/// <see cref="HistoryViewModel"/>, so both looks show the same choice.
/// </summary>
public sealed partial class HistoryRangeViewModel : ObservableObject
{
    private const double FirstHeight = 220;
    private const double OtherHeight = 100;

    /// <summary>So many crashes and alerts are listed; the button shows the rest, up to <see cref="MostEntries"/>.</summary>
    private const int FewEntries = 6;

    /// <summary>One or two more are listed at once: the button would take as much room as they do.</summary>
    private const int HardlyMore = 2;
    private const int MostEntries = 100;

    /// <summary>Quicker than this nobody has to be told that something is loading.</summary>
    private static readonly TimeSpan LoadingAfter = TimeSpan.FromMilliseconds(400);

    private static readonly TimeSpan MarksEvery = TimeSpan.FromSeconds(30);

    private readonly SensorStore _store;
    private readonly AppSettings _settings;
    private readonly DialogService _dialogs;
    private readonly HistoryLoader _loader;
    private readonly HistoryMarks? _markSource;
    private readonly DispatcherTimer _live = new();
    private readonly Stack<View> _earlierViews = new();
    private View _view;
    private List<SensorItem> _sensors = [];
    private Dictionary<string, HistoryLine> _lines = new(StringComparer.Ordinal);
    private IReadOnlyList<HistoryGroup> _groups = [];
    private IReadOnlyList<HistoryMark> _marks = [];
    private bool _isShown;
    private bool _isLoaded;
    private bool _isBusy;
    private int _version;
    private int _marksVersion;
    private DateTime _marksAt;
    private string? _since;

    /// <summary><see cref="_since"/> says that there is nothing at all, which the next reading makes wrong.</summary>
    private bool _isNothingStored;
    private string? _pinned;
    private CancellationTokenSource? _export;

    /// <summary>What is on screen: the last <paramref name="Seconds"/>, or a fixed piece of time.</summary>
    private readonly record struct View(int Seconds, HistorySpan? Fixed);

    [ObservableProperty]
    private long _fromUnixMs;

    [ObservableProperty]
    private long _toUnixMs;

    [ObservableProperty]
    private long _pointMs;

    /// <summary>The time under the mouse in every chart; nothing moves meanwhile.</summary>
    [ObservableProperty]
    private long? _hoverUnixMs;

    /// <summary>The line that shows its lowest to highest and its limits.</summary>
    [ObservableProperty]
    private string? _activeSensorId;

    /// <summary>The words of all limits on the page, for the room beside the charts: it follows the sensors and their limits, never the readings.</summary>
    [ObservableProperty]
    private IReadOnlyList<RangeLimitText> _pageLimits = [];

    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Which time that is, in words.</summary>
    [ObservableProperty]
    private string _rangeText = "";

    /// <summary>Why there are no lines; null while there are.</summary>
    [ObservableProperty]
    private string? _emptyText;

    /// <summary>What the background service can't give, or that it doesn't answer.</summary>
    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    private IReadOnlyList<HistoryRecordingSpan> _recordingSpans = [];

    [ObservableProperty]
    private bool _hasRecordings;

    [ObservableProperty]
    private IReadOnlyList<HistoryMarkEntry> _markEntries = [];

    [ObservableProperty]
    private bool _hasMarks;

    /// <summary>"Show all 23", or null when all are listed.</summary>
    [ObservableProperty]
    private string? _moreMarksText;

    private bool _listsAllMarks;

    [ObservableProperty]
    private string? _exportStatus;

    [ObservableProperty]
    private bool _isExporting;

    [ObservableProperty]
    private bool _isAdding;

    [ObservableProperty]
    private bool _isPicking;

    [ObservableProperty]
    private string _pickFromDate = "";

    [ObservableProperty]
    private string _pickFromTime = "";

    [ObservableProperty]
    private string _pickToDate = "";

    [ObservableProperty]
    private string _pickToTime = "";

    [ObservableProperty]
    private string? _pickProblem;

    public HistoryRangeViewModel(
        HistoryViewModel history, SensorStore store, AppSettings settings, DialogService dialogs, HistoryLoader loader, HistoryMarks? marks)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        History = history;
        _store = store;
        _settings = settings;
        _dialogs = dialogs;
        _loader = loader;
        _markSource = marks;
        _view = new(SavedSeconds(), null);
        _live.Tick += (_, _) =>
        {
            // A chart that moves away under the mouse can't be read.
            if (HoverUnixMs is null && !_isBusy)
            {
                _ = LoadAsync(quiet: true);
            }
        };

        // Its list of lines is renewed after every change of the sensors, their names, their corrections and the skin.
        history.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(HistoryViewModel.Series):
                    TakeSensors();
                    break;
                case nameof(HistoryViewModel.Focus):
                    TakeFocus();
                    break;
            }
        };
        store.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(SensorStore.TemperatureUnit):
                    OnPropertyChanged(nameof(TemperatureUnit));
                    ShowLines();
                    break;
                case nameof(SensorStore.IsStale):
                    ShowLines(); // faint while all readings are stopped, also when nothing can be loaded
                    break;
                case nameof(SensorStore.ConnectionState) or nameof(SensorStore.SupportsLongHistory):
                    _ = LoadAsync(quiet: true);
                    break;
            }
        };
        store.CatalogApplied += () =>
        {
            if (_sensors.Count == 0)
            {
                EmptyText = NoSensorText; // now there is one to add
            }
        };
        Appearance.Changed += () => // 12- or 24-hour clock
        {
            ShowTimes();
            ShowLines();
            ShowMarks();
        };
        if (marks is not null)
        {
            marks.Changed += () => _ = LoadMarksAsync();
        }

        ShowTimes();
        TakeSensors();
        TakeFocus(); // "Show graph" may be what opens the page for the first time
    }

    /// <summary>The chosen sensors, the list to choose from, and recording.</summary>
    public HistoryViewModel History { get; }

    public ObservableCollection<HistoryChartRow> Charts { get; } = [];

    public ObservableCollection<HistorySensorRow> Rows { get; } = [];

    public TemperatureUnit TemperatureUnit => _store.TemperatureUnit;

    public IReadOnlyList<HistoryWindow> Ranges { get; } =
    [
        new(60, "1 min"),
        new(300, "5 min"),
        new(900, "15 min"),
        new(3600, "1 hour"),
        new(6 * 3600, "6 hours"),
        new(24 * 3600, "24 hours"),
        new(7 * 24 * 3600, "7 days"),
        new(30 * 24 * 3600, "30 days"),
        new(365 * 24 * 3600, "1 year"),
    ];

    /// <summary>For the range buttons: the one that is shown, 0 while another time is.</summary>
    public int ChosenSeconds
    {
        get => _view.Seconds;
        set
        {
            if (value != _view.Seconds && Ranges.Any(r => r.Seconds == value))
            {
                _settings.HistoryRangeSeconds = value;
                _settings.Save();
                Go(new(value, null));
            }
        }
    }

    public bool ShowsMarks
    {
        get => !_settings.HistoryHidesMarks;
        set
        {
            if (value != ShowsMarks)
            {
                _settings.HistoryHidesMarks = !value;
                _settings.Save();
                OnPropertyChanged();
                ShowMarks();
            }
        }
    }

    /// <summary>Whether the page is on screen: loads and refreshes only then.</summary>
    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (_isShown == value)
            {
                return;
            }

            _isShown = value;
            if (value)
            {
                _ = LoadAsync(quiet: _isLoaded);
                return;
            }

            _version++;
            _marksVersion++;
            _isBusy = false;
            IsLoading = false;
            HoverUnixMs = null;
            Pin(null);
            _loader.Cancel();
            _live.Stop();
        }
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private HistorySpan Span => _view.Fixed ?? Until(Now);

    private HistorySpan Until(long now) => new(now - (_view.Seconds * 1000L), now);

    /// <summary>What is on screen, which may be behind <see cref="Span"/> while a new range loads.</summary>
    private HistorySpan OnScreen => ToUnixMs > FromUnixMs ? new(FromUnixMs, ToUnixMs) : Span;

    private int SavedSeconds()
    {
        var saved = _settings.HistoryRangeSeconds > 0 ? _settings.HistoryRangeSeconds : _settings.HistoryWindowSeconds;
        return Ranges.Any(r => r.Seconds == saved) ? saved : 300;
    }

    /// <param name="closer">A closer look at what is shown: "Zoom out" returns from it.</param>
    private void Go(View view, bool closer = false)
    {
        if (closer)
        {
            _earlierViews.Push(_view);
        }
        else
        {
            _earlierViews.Clear();
        }

        Show(view);
    }

    private void Show(View view)
    {
        _view = view;
        _isLoaded = false;
        _listsAllMarks = false;
        HoverUnixMs = null;
        OnPropertyChanged(nameof(ChosenSeconds));
        BackCommand.NotifyCanExecuteChanged();
        LaterCommand.NotifyCanExecuteChanged();
        EarlierCommand.NotifyCanExecuteChanged();
        _live.Stop();
        ShowTimes();
        _ = LoadAsync();
    }

    [RelayCommand]
    private void Zoom(RangeSelection? selection)
    {
        if (selection is not null)
        {
            Go(new(0, new HistorySpan(selection.FromUnixMs, selection.ToUnixMs).AtLeastShortest(Now)), closer: true);
        }
    }

    private bool CanGoBack => _earlierViews.Count > 0;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        if (_earlierViews.TryPop(out var view))
        {
            Show(view);
        }
    }

    /// <summary>The page goes back a year at most, so the time before the first shown one ends there.</summary>
    private bool CanGoEarlier => Span.FromUnixMs > Now - HistorySpan.LongestMs + (24 * 3600 * 1000L);

    [RelayCommand(CanExecute = nameof(CanGoEarlier))]
    private void Earlier() => Show(new(0, Span.Earlier()));

    /// <summary>Also when it ended a moment ago: time goes on while the user looks at it.</summary>
    private bool CanGoLater => _view.Fixed is not null;

    [RelayCommand(CanExecute = nameof(CanGoLater))]
    private void Later()
    {
        var next = Span.Later(Now);

        // Back at the present: with a range's length it goes on with the readings again.
        var live = next.EndsAt(Now) ? Ranges.FirstOrDefault(r => r.Seconds * 1000L == next.LengthMs) : null;
        Show(live is null ? new(0, next) : new(live.Seconds, null));
    }

    [RelayCommand]
    private void LastNight()
    {
        if (_markSource?.Presets().FirstOrDefault(p => p.Kind is null) is { } night)
        {
            Go(new(0, new(night.FromUnixMs, night.ToUnixMs)));
        }
    }

    [RelayCommand]
    private void ShowRecording(HistoryRecordingSpan? recording)
    {
        if (recording is not null)
        {
            Go(new(0, new HistorySpan(recording.Start, recording.End).AtLeastShortest(Now)), closer: true);
        }
    }

    /// <summary>From a symbol on a chart, which may stand for several.</summary>
    [RelayCommand]
    private void ShowMark(IReadOnlyList<HistoryMark>? marks)
    {
        if (marks is { Count: > 0 })
        {
            Go(new(0, OnScreen.Around(marks.Min(m => m.FromUnixMs), marks.Max(m => m.ToUnixMs ?? m.FromUnixMs), Now)), closer: true);
        }
    }

    [RelayCommand]
    private void ShowEntry(HistoryMarkEntry? entry) => ShowMark(entry is null ? null : [entry.Mark]);

    [RelayCommand]
    private void ShowAllMarks()
    {
        _listsAllMarks = true;
        ShowMarks();
    }

    /// <summary>Fills the boxes with what is shown now, so that only the difference has to be typed.</summary>
    partial void OnIsPickingChanged(bool value)
    {
        if (!value)
        {
            return;
        }

        var (from, to) = (Local(OnScreen.FromUnixMs), Local(OnScreen.ToUnixMs));
        PickFromDate = from.ToString("d", CultureInfo.CurrentCulture);
        PickFromTime = Appearance.Time(from);
        PickToDate = to.ToString("d", CultureInfo.CurrentCulture);
        PickToTime = Appearance.Time(to);
        PickProblem = null;
    }

    [RelayCommand]
    private void ShowPicked()
    {
        var (span, problem) = HistorySpan.Parse(
            PickFromDate, PickFromTime, PickToDate, PickToTime, DateTimeOffset.UtcNow, TimeZoneInfo.Local, CultureInfo.CurrentCulture);
        PickProblem = problem;
        if (span is { } picked)
        {
            IsPicking = false;
            Go(new(0, picked));
        }
    }

    /// <summary>The line and limits of this sensor stand out until it is pressed again.</summary>
    [RelayCommand]
    private void Highlight(HistorySensorRow? row) => Pin(row is null || row.IsPinned ? null : row.Sensor.Id);

    private void Pin(string? sensorId)
    {
        _pinned = sensorId;
        ActiveSensorId = sensorId;
        foreach (var row in Rows)
        {
            row.IsPinned = row.Sensor.Id == sensorId;
        }
    }

    /// <summary>A chart makes the line under the mouse the active one, and none when the mouse leaves: back to the chosen one.</summary>
    partial void OnActiveSensorIdChanged(string? value)
    {
        if (value is null && _pinned is not null)
        {
            ActiveSensorId = _pinned;
        }
    }

    /// <summary>The sensors, their names or the skin changed.</summary>
    private void TakeSensors()
    {
        List<SensorItem> now = [.. History.Legend.Select(e => e.Sensor)];
        var isSame = now.SequenceEqual(_sensors);
        _sensors = now;
        if (!isSame)
        {
            _since = null;
            _isLoaded = false;
            EmptyText = null;
        }

        ShowSensors();
        Pin(now.Any(s => s.Id == _pinned) ? _pinned : null); // also marks a new row
        _ = LoadAsync(quiet: isSame);
    }

    /// <summary>"Show graph": the sensor and its limit stand out, in the user's own range.</summary>
    private void TakeFocus()
    {
        if (History.Focus is not { } sensor)
        {
            return;
        }

        Pin(sensor.Id);
        ShowLines();
        if (_view.Fixed is not null)
        {
            Go(new(SavedSeconds(), null)); // it is about a reading of now, not where the user was looking before
        }
    }

    /// <summary>Rows and charts for the sensors, with the lines that are there already. Those that stay keep their controls.</summary>
    private void ShowSensors()
    {
        for (var i = 0; i < _sensors.Count; i++)
        {
            var at = i;
            while (at < Rows.Count && Rows[at].Sensor != _sensors[i])
            {
                at++;
            }

            if (at == Rows.Count)
            {
                Rows.Insert(i, new HistorySensorRow(_sensors[i]));
            }
            else if (at != i)
            {
                Rows.Move(at, i);
            }

            Rows[i].Brush = SkinManager.Brush(RangeChart.ColourKeyFor(i));
            Rows[i].Dash = RangeChart.DashFor(i);
        }

        while (Rows.Count > _sensors.Count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        foreach (var (row, name) in Rows.Zip(NamesOf(_sensors)))
        {
            row.Name = name;
        }

        var groups = HistoryGroups.Of([.. _sensors.Select(s => new HistoryGroupMember(s.Kind, s.Unit, IsCoolant(s)))]);
        var sameCharts = groups.Select(g => (g.Title, g.Kind, g.ZoomsScale)).SequenceEqual(_groups.Select(g => (g.Title, g.Kind, g.ZoomsScale)));
        _groups = groups;
        if (!sameCharts)
        {
            Charts.Clear();
            foreach (var group in groups)
            {
                Charts.Add(new HistoryChartRow(group, Charts.Count == 0 ? FirstHeight : OtherHeight));
            }
        }

        ShowLines();
        ShowMarks();
        if (_sensors.Count == 0)
        {
            EmptyText = NoSensorText;
        }
    }

    /// <summary>At a start there is no sensor to add yet.</summary>
    private string NoSensorText => _store.Sensors.Count == 0 ? "No sensor yet." : "Add a sensor to see its history.";

    /// <summary>It moves a few degrees in a whole evening: from 0 to 100 it would be a straight line.</summary>
    private static bool IsCoolant(SensorItem sensor) => sensor.Kind == SensorKind.Temperature
        && (sensor.HardwareKind == HardwareKind.Cooler || sensor.OriginalName.Contains("Coolant", StringComparison.OrdinalIgnoreCase));

    /// <summary>Two graphics cards have a "GPU core" each: those say which card, two of one model with a number.</summary>
    internal static IReadOnlyList<string> NamesOf(IEnumerable<SensorItem> sensors)
    {
        var list = sensors.ToList();
        var names = SensorNames.Distinct(list.Select(s => (s.ListName, s.Kind)));
        var shared = list.Zip(names, (s, name) => (s, name)).Where(x => x.s.HardwareKind == HardwareKind.Gpu)
            .GroupBy(x => (x.name, x.s.Kind)).Where(g => g.Select(x => x.s.HardwareId).Distinct().Skip(1).Any()).SelectMany(g => g.Select(x => x.s)).ToHashSet();
        var ids = shared.Select(s => (s.HardwareId, Card: DisplayNames.Short(s.GroupName))).Distinct().OrderBy(c => c.HardwareId, StringComparer.Ordinal).ToList();
        string CardOf(SensorItem s)
        {
            var twins = ids.FindAll(c => c.Card == DisplayNames.Short(s.GroupName));
            return twins.Count == 1 ? twins[0].Card : $"{twins[0].Card} #{twins.FindIndex(c => c.HardwareId == s.HardwareId) + 1}";
        }

        return shared.Count == 0 ? names : [.. list.Zip(names, (s, name) => shared.Contains(s) ? $"{name} ({CardOf(s)})" : name)];
    }

    private void ShowLines()
    {
        var endsNow = _view.Fixed?.EndsAt(Now) != false; // a line that ends in the past doesn't look live anyway
        for (var i = 0; i < _groups.Count; i++)
        {
            var sensors = _groups[i].Places.Select(p => (Place: p, Sensor: _sensors[p])).ToList();
            var names = NamesOf(sensors.Select(s => s.Sensor)); // its heading says the kind: added only where one chart has two of a name
            Charts[i].Lines = [.. sensors.Zip(names, (s, name) => new RangeChartLine(LineOf(s.Sensor), name, s.Place, IsStopped: endsNow && s.Sensor.History.IsStopped))];
            List<RangeChartLimit> limits = [.. LimitsOf([.. sensors.Select(s => s.Sensor)])];
            if (!limits.SequenceEqual(Charts[i].Limits))
            {
                Charts[i].Limits = limits; // only then: the chart is measured again
            }
        }

        List<RangeLimitText> words = [.. Charts.SelectMany(c => c.Limits.Select(l => RangeLimitText.Of(l, c.Kind, _store.TemperatureUnit))).Distinct()];
        if (!words.SequenceEqual(PageLimits))
        {
            PageLimits = words;
        }

        foreach (var row in Rows)
        {
            var line = LineOf(row.Sensor);
            row.Lowest = Text(row.Sensor, line.Lowest?.Low);
            row.Average = Text(row.Sensor, line.Average);
            row.Highest = Text(row.Sensor, line.Highest?.High);
            row.When = line.Highest is { } highest ? Moment(highest.AtUnixMs, HourRollup.IsOfAnHour(highest)) : "";
            row.WhenLine = row.When.Length > 0 ? $"Highest: {row.When}" : "";
            row.SpokenName = row.When.Length > 0 ? $"{row.Name}, highest {row.Highest}, {row.When}" : $"{row.Name}, nothing stored";
            row.Note = line.FromAverages ? "Where its own values weren’t recorded, this is worked out from the averages of its sensors, so short moments can differ." : null;
        }
    }

    private HistoryLine LineOf(SensorItem sensor) => _lines.GetValueOrDefault(sensor.Id) ?? new HistoryLine(sensor.Id, []);

    private string Text(SensorItem sensor, float? value) =>
        SensorWords.WithoutUnit(sensor.Kind, UnitFormatter.Format(sensor.Kind, value, _store.TemperatureUnit));

    /// <summary>
    /// The limits their bars would have. Only the line that stands out shows its own, or six sensors would fill the chart with
    /// them; the one of "Show graph" always does. The tooltip of a limit that isn't every line's says whose it is.
    /// </summary>
    private IEnumerable<RangeChartLimit> LimitsOf(IReadOnlyList<SensorItem> sensors)
    {
        var limits = sensors.SelectMany(LimitsOf).ToList();
        foreach (var (sensor, value, isCritical, isBelow) in limits)
        {
            var owners = limits.Where(l => (l.Value, l.IsCritical, l.IsBelow) == (value, isCritical, isBelow)).Select(l => l.Sensor).ToList();
            yield return new RangeChartLimit(
                value,
                isCritical,
                isBelow,
                sensor.Id == History.Focus?.Id ? null : sensor.Id,
                owners.Count == sensors.Count ? null : string.Join(", ", owners.Select(s => s.ListName)));
        }
    }

    internal static IEnumerable<(SensorItem Sensor, double Value, bool IsCritical, bool IsBelow)> LimitsOf(SensorItem sensor)
    {
        if (ReadingRules.LimitsOf(ReadingStates.FactsOf(sensor)) is not { Rule: var rule })
        {
            yield break;
        }

        foreach (var (limit, isCritical, isBelow) in new[]
        {
            (rule.WarningAbove, false, false), (rule.CriticalAbove, true, false), (rule.WarningBelow, false, true), (rule.CriticalBelow, true, true),
        })
        {
            if (limit is { } value)
            {
                yield return (sensor, value, isCritical, isBelow);
            }
        }
    }

    /// <param name="quiet">The same again with the newest readings: says nothing while it loads, and keeps the lines if it can't.</param>
    private async Task LoadAsync(bool quiet = false)
    {
        if (!_isShown)
        {
            return;
        }

        var sensors = _sensors;
        var version = ++_version;
        if (sensors.Count == 0)
        {
            _loader.Cancel();
            _live.Stop(); // nothing to follow
            _isBusy = false;
            IsLoading = false;
            Notice = null;
            (FromUnixMs, ToUnixMs) = (Span.FromUnixMs, Span.ToUnixMs);
            _ = LoadMarksAsync();
            return;
        }

        _isBusy = true;
        _live.Stop();
        if (!quiet)
        {
            _ = SayLoadingAsync(version);
        }

        try
        {
            var span = Span;
            if (await _loader.LoadAsync(sensors, span.FromUnixMs, span.ToUnixMs) is not { } load || version != _version)
            {
                return;
            }

            Take(load, quiet);
            if (!quiet || DateTime.UtcNow - _marksAt > MarksEvery)
            {
                _ = LoadMarksAsync();
            }

            if (load.Problem is null && EmptyText is not null)
            {
                IsLoading = false;
                await FindSinceAsync(sensors, version);
            }
        }
        finally
        {
            if (version == _version)
            {
                _isBusy = false;
                IsLoading = false;
                Follow();
            }
        }
    }

    /// <summary>Shows what was loaded.</summary>
    internal void Take(HistoryLoad load, bool quiet = false)
    {
        Notice = (load.Problem ?? load.Limit) is { } notice ? LookWords.Of(notice) : null;
        if (load.Problem is not null && quiet && _isLoaded)
        {
            return; // what was drawn is still true
        }

        _isLoaded = load.Problem is null;
        var data = load.Data;
        (FromUnixMs, ToUnixMs, PointMs) = (data.FromUnixMs, data.ToUnixMs, data.PointMs);
        _lines = data.Lines.ToDictionary(l => l.SensorId, StringComparer.Ordinal);
        var hasReading = data.Lines.Any(HasReading);
        if (hasReading && _isNothingStored)
        {
            (_since, _isNothingStored) = (null, false);
        }

        EmptyText = load.Problem is not null || hasReading ? null : _since ?? "Nothing was stored for this time.";
        ShowLines();
        ShowTimes();
    }

    private static bool HasReading(HistoryLine line) => line.Points.Any(p => !p.IsGap);

    /// <summary>Nothing at that time: says since when there is something. Asked once for the same sensors.</summary>
    private async Task FindSinceAsync(List<SensorItem> sensors, int version)
    {
        if (_since is not null)
        {
            return;
        }

        var now = Now;
        if (await _loader.LoadAsync(sensors, now - HistorySpan.LongestMs, now) is not { Problem: null } all || version != _version)
        {
            return;
        }

        var first = FirstReading(all.Data);
        _isNothingStored = first is null;
        _since = Since(all.Data, now, first);
        EmptyText = _since;
    }

    internal static long? FirstReading(HistoryRangeData data) =>
        data.Lines.SelectMany(l => l.Points).Where(p => !p.IsGap).Select(p => (long?)p.AtUnixMs).Min();

    private static string Since(HistoryRangeData data, long now, long? first) => first is not { } at
        ? "Nothing is stored for these sensors yet. SpaceDeck keeps their readings from now on."
        : $"Nothing was stored for this time. There are readings since {(now - at > 2 * 24 * 3600 * 1000L ? DateWords.Short(Local(at), CultureInfo.CurrentCulture, year: true) : Moment(Math.Max(data.FromUnixMs, at)))}.";

    private async Task SayLoadingAsync(int version)
    {
        await Task.Delay(LoadingAfter);
        IsLoading = version == _version && _isBusy;
    }

    /// <summary>
    /// Goes on with the readings while the range ends now: as often as a chart can show, from once a second to every five
    /// minutes (a week or more is some 30 MB of files for the collector each time); once a minute while something is missing.
    /// </summary>
    private void Follow()
    {
        if (!_isShown || _view.Fixed is not null || _sensors.Count == 0)
        {
            _live.Stop();
            return;
        }

        _live.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_view.Seconds * 1000L / 300, Math.Clamp(_store.PollIntervalMs, 1000, 60_000), _isLoaded && Notice is null ? 300_000 : 60_000));
        _live.Start();
    }

    private async Task LoadMarksAsync()
    {
        if (!_isShown || _markSource is null)
        {
            return;
        }

        var version = ++_marksVersion;
        _marksAt = DateTime.UtcNow;
        var span = OnScreen;
        var marks = await _markSource.LoadAsync(span.FromUnixMs, span.ToUnixMs);
        if (version == _marksVersion)
        {
            TakeMarks(marks);
        }
    }

    internal void TakeMarks(IReadOnlyList<HistoryMark> marks)
    {
        if (!marks.SequenceEqual(_marks))
        {
            _marks = marks;
            ShowMarks();
        }
    }

    private void ShowMarks()
    {
        RecordingSpans =
        [
            .. _marks.Where(m => m.Kind == HistoryMarkKind.Recording)
                .Select(m => (Mark: m, End: m.ToUnixMs ?? m.FromUnixMs))
                .Select(r => new HistoryRecordingSpan(r.Mark, r.Mark.FromUnixMs, r.End, r.Mark.Text, $"{r.Mark.Text}, {Period(r.Mark.FromUnixMs, r.End)}")),
        ];

        HasRecordings = RecordingSpans.Count > 0;

        var events = _marks.Where(m => m.Kind != HistoryMarkKind.Recording).ToList();
        for (var i = 0; i < Charts.Count; i++)
        {
            // The first chart has them all; the others what is about them, as an empty list too: that keeps the place.
            var ids = _groups[i].Places.Select(p => _sensors[p].Id).ToHashSet(StringComparer.Ordinal);
            Charts[i].Marks = !ShowsMarks ? null
                : i == 0 ? events
                : [.. events.Where(m => m.Kind == HistoryMarkKind.Crash
                    || (m.Kind == HistoryMarkKind.FanProfile && Charts[i].Kind is SensorKind.Fan or SensorKind.Control)
                    || (m.SensorId is { } id && ids.Contains(id)))];
        }

        HasMarks = events.Count > 0;

        // In words only what may need a look; a profile that changes all day would leave no room for it.
        events = [.. events.Where(m => m.Kind != HistoryMarkKind.FanProfile)];
        var most = _listsAllMarks ? MostEntries : events.Count <= FewEntries + HardlyMore ? events.Count : FewEntries;
        MarkEntries = !ShowsMarks ? [] : [.. events.AsEnumerable().Reverse().Take(most).Select(EntryOf)]; // the newest first
        MoreMarksText = ShowsMarks && !_listsAllMarks && events.Count > most
            ? events.Count > MostEntries ? $"Show the last {MostEntries} of {events.Count}" : $"Show all {events.Count}"
            : null;
    }

    private static HistoryMarkEntry EntryOf(HistoryMark mark)
    {
        var when = Moment(mark.FromUnixMs);
        return new(mark, when, mark.Text, $"{when}, {mark.Text}. Shows it on the charts");
    }

    /// <summary>Every text with a time in it.</summary>
    private void ShowTimes()
    {
        RangeText = _view.Fixed is { } span
            ? Period(span.FromUnixMs, span.ToUnixMs)
            : _view.Seconds switch
            {
                60 => "The last minute",
                3600 => "The last hour",
                365 * 24 * 3600 => "The last year",
                < 3600 => $"The last {_view.Seconds / 60} minutes",
                <= 24 * 3600 => $"The last {_view.Seconds / 3600} hours",
                _ => $"The last {_view.Seconds / (24 * 3600)} days",
            };
    }

    private static DateTime Local(long unixMs) => DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime;

    /// <summary>"9:14 PM", with the date when it wasn't today: "Dec 12, 9:14 PM".</summary>
    /// <param name="isAbout">"Dec 12, about 9:30 PM".</param>
    private static string Moment(long unixMs, bool isAbout = false) =>
        StatusNames.When(Local(unixMs), DateTime.Now, t => isAbout ? $"about {Appearance.TimeInText(t)}" : Appearance.TimeInText(t));

    private static string Period(long from, long to)
    {
        var seconds = to - from < 10 * 60_000; // "9:14 to 9:14 PM" says nothing
        return SensorWords.Period(Local(from), Local(to), DateTime.Now, t => Appearance.TimeInText(t, seconds));
    }

    /// <summary>Saves what is stored of the sensors in the shown time as CSV (again: cancels).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ExportAsync()
    {
        if (IsExporting)
        {
            _export?.Cancel();
            return;
        }

        var sensors = _sensors.ToList();
        if (sensors.Count == 0)
        {
            ExportStatus = "Add a sensor first.";
            return;
        }

        if (_store.CollectorProtocolVersion < ProtocolInfo.LongHistoryVersion)
        {
            ExportStatus = LookWords.Of("Exporting needs the updated collector: rebuild and restart it.");
            return;
        }

        var span = _isLoaded ? OnScreen : Span; // before the dialog: that is what the user saw
        var path = _dialogs.PickSaveFile("Export history", $"SpaceDeck history {Local(span.FromUnixMs):yyyy-MM-dd HHmm}", "CSV file (*.csv)|*.csv");
        if (path is null)
        {
            return;
        }

        await ExportToAsync(sensors, span, path);
    }

    internal async Task ExportToAsync(IReadOnlyList<SensorItem> sensors, HistorySpan span, string path)
    {
        IsExporting = true;
        using var cancel = new CancellationTokenSource();
        _export = cancel;
        var progress = new Progress<long>(t =>
        {
            if (IsExporting) // the last report may come after the result
            {
                ExportStatus = $"Exporting… {Math.Clamp((t - span.FromUnixMs) * 100 / Math.Max(1, span.LengthMs), 0, 100)} %";
            }
        });
        string? result = null;
        try
        {
            var rows = await HistoryExport.ExportAsync(_store.Client, sensors, span.FromUnixMs, span.ToUnixMs, path, progress, cancel.Token, _store);
            result = $"Saved {rows:N0} rows to {Path.GetFileName(path)}.";
        }
        catch (OperationCanceledException)
        {
            result = "Export canceled.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException or ObjectDisposedException or ArgumentException)
        {
            result = LookWords.Of($"Export failed: {ex.Message}");
        }
        finally
        {
            IsExporting = false; // whatever happened: while it is set, the button only cancels
            _export = null;
            ExportStatus = result ?? "Export failed.";
        }
    }
}
