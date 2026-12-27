using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>A number tile on a cooler screen in the new look: its sizes, texts, bar and state.</summary>
public sealed partial class ScreenLook : ObservableObject, IDisposable
{
    private readonly TileViewModel _tile;
    private readonly SensorStore _store;
    private readonly SensorItem? _sensor;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLine), nameof(HasBar), nameof(NumberMargin))]
    private CoolerTileSizes _sizes = null!;

    [ObservableProperty]
    private string _number = "";

    [ObservableProperty]
    private string _unit = "";

    /// <summary>Words in place of the number: "No reading", "Not found: RTX 3060 Ti"; empty while there is one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNumber))]
    private string _message = "";

    [ObservableProperty]
    private BarState _state;

    /// <summary>The symbol beside the name: the state, or a warning for a lost reading that is a problem, as in the sidebar.</summary>
    [ObservableProperty]
    private BarState _sign;

    /// <summary>The reading's place on the bar, 0–1; NaN without one.</summary>
    [ObservableProperty]
    private double _position = double.NaN;

    /// <summary>The limit's place; NaN when there is none. Only the main reading shows it.</summary>
    [ObservableProperty]
    private double _mark = double.NaN;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBar))]
    private bool _hasScale;

    [ObservableProperty]
    private Brush _barBrush = Brushes.Transparent;

    /// <summary>In a line: the 2 px line under a value past its limit, as there is no bar to show it; null = none.</summary>
    [ObservableProperty]
    private Brush? _line;

    internal ScreenLook(TileViewModel tile, SensorStore store)
    {
        _tile = tile;
        _store = store;
        _sensor = tile.Reading?.Sensor;
        ReadingStates.FullLoadChanged += OnFullLoadChanged;
        store.PropertyChanged += OnStoreChanged;
        tile.PropertyChanged += OnTileChanged;
        if (_sensor is not null)
        {
            _sensor.PropertyChanged += OnSensorChanged;
        }

        Resize();
    }

    public bool IsLine => Sizes.Layout == CoolerTileLayout.Line;

    public bool HasNumber => Message.Length == 0;

    public bool HasBar => HasScale && !IsLine;

    /// <summary>Takes the empty space above and below the digits off the number's line.</summary>
    public Thickness NumberMargin => new(0, -Sizes.Number * CoolerTileSizes.TrimTop, 0, -Sizes.Number * CoolerTileSizes.TrimBottom);

    public void Dispose()
    {
        ReadingStates.FullLoadChanged -= OnFullLoadChanged;
        _store.PropertyChanged -= OnStoreChanged;
        _tile.PropertyChanged -= OnTileChanged;
        if (_sensor is not null)
        {
            _sensor.PropertyChanged -= OnSensorChanged;
        }
    }

    internal void Resize()
    {
        Sizes = CoolerTileSizes.For(_tile.ColSpan, _tile.RowSpan, _tile.HasTitle, _tile.ShowMinMax && _tile.Reading is not null);
        Refresh();
    }

    private void Refresh()
    {
        if (_sensor is null)
        {
            Message = _tile.State.TextWithDevice;
            Sign = BarState.Normal;
            return;
        }

        var hasValue = _sensor.Value is { } v && float.IsFinite(v);
        Message = !hasValue && !_store.IsStale && !_sensor.State.HasValue ? _sensor.State.ShortText : "";
        var facts = ReadingStates.FactsOf(_sensor, _tile.Spec);
        var text = hasValue && _sensor.State.Kind == ReadingStateKind.StoppedFan ? _sensor.State.Text
            : hasValue && _sensor.Kind == SensorKind.Throughput ? _sensor.DisplayValue
            : SectionText.Of(_sensor.Kind, _sensor.Value, _sensor.HardwareKind == HardwareKind.Gpu && facts.MaximumIsReal ? facts.Maximum : null,
                _tile.Spec.Decimals, _store.Display.TemperatureUnit);
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        (Number, Unit) = space < 0 ? (text, "") : (text[..space], text[(space + 1)..]);
        State = ReadingStates.StateOf(_sensor, facts).State;
        var isLost = !_store.IsStale && _sensor.State.Kind == ReadingStateKind.NoReading
            && LostReadings.IsProblem(_sensor.HardwareKind, _sensor.HardwareId, _sensor.Kind, _store.SourceStatuses, _store.CollectorStatus);
        Sign = isLost && State < BarState.Warning ? BarState.Warning : State;
        var scale = ReadingStates.ScaleOf(facts, _store.Display);
        HasScale = scale.HasScale;
        Position = scale.PositionOf(_sensor.Value) ?? double.NaN;
        Mark = Sizes.Layout == CoolerTileLayout.Main ? scale.Mark ?? double.NaN : double.NaN;
        BarBrush = SkinManager.Brush(_tile.Spec.Accent is { } a ? $"Skin.Series.{SectionColours.NormalizeAccent(a)}" : "Skin.Fill");
        Line = !IsLine ? null : State switch
        {
            BarState.Critical => SkinManager.Brush("Skin.Critical"),
            BarState.Warning => SkinManager.Brush("Skin.Warning"),
            _ => null,
        };
    }

    private void OnSensorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorItem.DisplayValue) or nameof(SensorItem.State) or nameof(SensorItem.Rule) or nameof(SensorItem.Level))
        {
            Refresh();
        }
    }

    private void OnFullLoadChanged(string sensorId)
    {
        if (sensorId == _sensor?.Id)
        {
            Refresh();
        }
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.IsStale) or nameof(SensorStore.SourceStatuses))
        {
            Refresh();
        }
    }

    private void OnTileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TileViewModel.State))
        {
            Refresh(); // a missing device: "Waiting…" became "Not found" or "Switched off"
        }
    }
}
