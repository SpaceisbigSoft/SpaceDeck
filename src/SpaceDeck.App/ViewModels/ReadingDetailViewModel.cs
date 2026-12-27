using System.ComponentModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.History;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// One reading of the Devices dashboard, large: a graph of the last five minutes or the last hour from the live history, which
/// goes on while the window is open. A sensor that disappears leaves its graph; when it comes back, the graph goes on.
/// </summary>
public sealed partial class ReadingDetailViewModel : ObservableObject, IDisposable
{
    /// <summary>About how many points the line gets.</summary>
    private const int MostPoints = 600;

    private readonly SensorStore _store;
    private readonly Brush _ink;
    private readonly string _id;
    private SensorItem _last;
    private ReadingBar _bar;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PicksFiveMinutes), nameof(PicksAnHour))]
    private bool _isAnHour;

    [ObservableProperty]
    private IReadOnlyList<RangeChartLine> _lines = [];

    [ObservableProperty]
    private IReadOnlyList<RangeChartLimit> _limits = [];

    [ObservableProperty]
    private long _fromUnixMs;

    [ObservableProperty]
    private long _toUnixMs;

    [ObservableProperty]
    private long _pointMs = 1;

    [ObservableProperty]
    private Brush _lineBrush;

    [ObservableProperty]
    private string _limitText = "";

    [ObservableProperty]
    private string _low = "";

    [ObservableProperty]
    private string _peak = "";

    /// <summary>In place of the number, or beside it: "No reading since 9:14 PM", "Not found"; empty while all is well.</summary>
    [ObservableProperty]
    private string _stateText = "";

    public ReadingDetailViewModel(SensorStore store, SensorItem sensor, Brush ink)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(sensor);
        _store = store;
        _last = sensor;
        _id = sensor.Id;
        _ink = ink ?? SkinManager.Brush("Skin.Line");
        _lineBrush = _ink;
        _bar = new ReadingBar(sensor, null, sensor.Display);
        Name = sensor.ListName;
        Device = DisplayNames.Short(sensor.GroupName);
        Follow();
        store.CatalogApplied += FindSensor;
        store.PropertyChanged += OnStoreChanged;
        FindSensor();
    }

    /// <summary>The live sensor; null while it is gone.</summary>
    public SensorItem? Sensor => _store.SensorsById.GetValueOrDefault(_id);

    public string Name { get; }

    public string Device { get; }

    public SensorKind Kind => _last.Kind;

    public TemperatureUnit TemperatureUnit => _last.Display.TemperatureUnit;

    /// <summary>The number, its unit and its state.</summary>
    public ReadingBar Bar => _bar;

    public bool HasNumber => Sensor is not null && _last.State.HasValue;

    // For the two radio buttons: one that is unchecked says nothing, the other one does.
    public bool PicksFiveMinutes
    {
        get => !IsAnHour;
        set => IsAnHour &= !value;
    }

    public bool PicksAnHour
    {
        get => IsAnHour;
        set => IsAnHour |= value;
    }

    /// <summary>Since when the low and the peak count.</summary>
    public string Since => LookWords.Of(_store.MinMaxSinceText);

    /// <summary>Opens the window with the sensor's limits; null = there is none, and no button.</summary>
    public Action<SensorItem>? EditLimits { get; init; }

    public bool HasLimitsButton => EditLimits is not null;

    [RelayCommand(CanExecute = nameof(IsThere))]
    private void OpenLimits()
    {
        if (Sensor is { } sensor)
        {
            EditLimits?.Invoke(sensor);
            Refresh();
        }
    }

    public bool IsThere => Sensor is not null;

    public void Dispose()
    {
        _store.CatalogApplied -= FindSensor;
        _store.PropertyChanged -= OnStoreChanged;
        Leave();
    }

    private void Follow()
    {
        _last.History.Changed += Draw;
        _bar.PropertyChanged += OnBarChanged;
        _last.PropertyChanged += OnSensorChanged;
    }

    private void Leave()
    {
        _last.History.Changed -= Draw;
        _bar.PropertyChanged -= OnBarChanged;
        _last.PropertyChanged -= OnSensorChanged;
        _bar.Dispose();
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SensorStore.MinMaxSinceText))
        {
            OnPropertyChanged(nameof(Since));
        }
    }

    /// <summary>A new sensor list: the same reading has a new object, or is gone.</summary>
    private void FindSensor()
    {
        if (Sensor is { } sensor && !ReferenceEquals(sensor, _last))
        {
            Leave();
            _last = sensor;
            _bar = new ReadingBar(sensor, null, sensor.Display);
            Follow();
            OnPropertyChanged(nameof(Bar));
        }

        OnPropertyChanged(nameof(Sensor));
        OnPropertyChanged(nameof(IsThere));
        OpenLimitsCommand.NotifyCanExecuteChanged();
        Refresh();
        Draw();
    }

    private void OnSensorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorItem.Level) or nameof(SensorItem.State) or nameof(SensorItem.Rule) or nameof(SensorItem.DisplayMin) or nameof(SensorItem.DisplayMax))
        {
            Refresh();
        }
    }

    private void OnBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReadingBar.State) or nameof(ReadingBar.StateText) or nameof(ReadingBar.LimitText))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        LineBrush = _bar.State switch
        {
            BarState.Critical when IsThere => SkinManager.Brush("Skin.Critical"),
            BarState.Warning when IsThere => SkinManager.Brush("Skin.Warning"),
            _ => _ink,
        };
        LimitText = _bar.LimitText.Length == 0 ? "No limits" : char.ToUpper(_bar.LimitText[0], System.Globalization.CultureInfo.CurrentCulture) + _bar.LimitText[1..];
        Low = _last.DisplayMin;
        Peak = _last.DisplayMax;
        StateText = !IsThere ? "Not found. The graph goes on when the sensor is back." : _last.State.HasValue ? _bar.StateText : _last.State.Text;
        OnPropertyChanged(nameof(HasNumber));
        OnPropertyChanged(nameof(TemperatureUnit));
        List<RangeChartLimit> limits = [.. HistoryRangeViewModel.LimitsOf(_last).Select(l => new RangeChartLimit(l.Value, l.IsCritical, l.IsBelow))];
        if (!limits.SequenceEqual(Limits))
        {
            Limits = limits; // only then: the chart is measured again
        }
    }

    partial void OnIsAnHourChanged(bool value) => Draw();

    private void Draw()
    {
        var to = _last.History.LastTime is > 0 and var last ? last : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var from = to - (IsAnHour ? 3_600_000 : 300_000);
        var table = new HistoryTable(1);
        _last.History.ForEach((time, value) =>
        {
            if (time >= from)
            {
                table.Add(time, [value]);
            }
        });
        var lines = new HistoryLines();
        lines.Add(table, stepMs: 0, isCombined: false);
        var data = lines.Build(new HistorySources([new HistorySource(_id)]), [_id], from, to, MostPoints);
        (FromUnixMs, ToUnixMs, PointMs) = (from, to, data.PointMs);
        Lines = [new RangeChartLine(data.Lines[0], Name, 0, IsStopped: !IsThere || _last.History.IsStopped)];
    }
}
