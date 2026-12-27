using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.App.Services;

/// <summary>
/// One reading as the new look shows it on a tile: the bar's place, state and limit (<see cref="ReadingStates"/>), and the
/// texts around it. Follows its sensor until disposed. The classic look uses <see cref="TileReading"/>'s own properties.
/// </summary>
public sealed partial class ReadingBar : ObservableObject, IDisposable
{
    private readonly SensorItem _sensor;
    private readonly TileSpec? _tile;
    private readonly DisplayOptions _display;
    private readonly SensorItem? _limitsFrom;
    private readonly SensorItem? _duty;
    private readonly SensorItem? _otherPart;
    private ReadingScale? _scale;

    /// <summary>With its last value the fan stood still; without a value that stays.</summary>
    private bool _stoodStill;

    [ObservableProperty]
    private BarState _state;

    /// <summary>"Critical", "Warning", "Full load", "Full speed", "Full duty", "Stopped", or empty.</summary>
    [ObservableProperty]
    private string _stateText = "";

    /// <summary>The reading's share of the scale; NaN without one.</summary>
    [ObservableProperty]
    private double _position = double.NaN;

    /// <summary>The limit's share of the scale; NaN without one.</summary>
    [ObservableProperty]
    private double _mark = double.NaN;

    /// <summary>The marks on the bar, one for each limit its words name; <see cref="Mark"/> is for a graph and a gauge.</summary>
    [ObservableProperty]
    private RulerMarks _marks;

    /// <summary>Where the words for the limits end: at the last mark.</summary>
    [ObservableProperty]
    private double _wordsMark = double.NaN;

    /// <summary>Where <see cref="FirstLimitText"/> ends: at its own mark.</summary>
    [ObservableProperty]
    private double _firstLimitMark = double.NaN;

    /// <summary>The highest reading's share of the scale since it was last reset; NaN without one.</summary>
    [ObservableProperty]
    private double _peakPosition = double.NaN;

    [ObservableProperty]
    private bool _hasRuler;

    /// <summary>The scale is a voltage's deviation from its nominal value.</summary>
    [ObservableProperty]
    private bool _isDeviation;

    /// <summary>The scale's ends in the sensor's base unit; NaN without a scale.</summary>
    [ObservableProperty]
    private double _minimum = double.NaN;

    [ObservableProperty]
    private double _maximum = double.NaN;

    [ObservableProperty]
    private string _minimumText = "";

    [ObservableProperty]
    private string _halfText = "";

    /// <summary>The text under the middle of a voltage's scale; empty for other scales.</summary>
    [ObservableProperty]
    private string _middleText = "";

    [ObservableProperty]
    private string _maximumText = "";

    /// <summary>The limits in words, "warns at 85, critical from 95": the same whatever the state.</summary>
    [ObservableProperty]
    private string _limitText = "";

    /// <summary>The longest <see cref="StateText"/> this reading can have, except a warning's: "Full load", "Stopped" or empty.</summary>
    [ObservableProperty]
    private string _calmWord = "";

    /// <summary>The same with a warning's words, one per line.</summary>
    [ObservableProperty]
    private string _stateWords = "";

    /// <summary>The limits where <see cref="LimitText"/> doesn't fit: "limits 85 and 95".</summary>
    [ObservableProperty]
    private string _shortLimitText = "";

    /// <summary>Shorter still: "85 and 95".</summary>
    [ObservableProperty]
    private string _shortestLimitText = "";

    /// <summary>Only the first limit, "warns at 85", where nothing with both fits.</summary>
    [ObservableProperty]
    private string _firstLimitText = "";

    /// <summary>The limit at <see cref="Mark"/>, for a graph's line.</summary>
    [ObservableProperty]
    private string _markText = "";

    /// <summary>"96", without its unit; "—" without a reading.</summary>
    [ObservableProperty]
    private string _number = "";

    /// <summary>" °C", with the space before it; empty when there is none.</summary>
    [ObservableProperty]
    private string _unit = "";

    /// <summary>"96 °C".</summary>
    [ObservableProperty]
    private string _text = "";

    /// <summary>The value column of a row: "96 °C", "95 of 172 W", or what there is instead ("No reading", "0 RPM, stopped").</summary>
    [ObservableProperty]
    private string _rowText = "";

    /// <summary>The widest text the row can get, so the bars beside it keep their place.</summary>
    [ObservableProperty]
    private string _widestText = "";

    /// <summary>A big number tile keeps room for this number, unit and peak (<see cref="ReadingText.WidestTile"/>), so its size never changes with the reading. Empty for other tiles.</summary>
    [ObservableProperty]
    private string _roomNumber = "";

    [ObservableProperty]
    private string _roomUnit = "";

    [ObservableProperty]
    private string _roomPeak = "";

    /// <summary>The row shows a value (not words instead of one).</summary>
    [ObservableProperty]
    private bool _isLive = true;

    [ObservableProperty]
    private string _peakText = "";

    [ObservableProperty]
    private string _lowText = "";

    /// <summary>When the peak and the low were reached, as far as known.</summary>
    [ObservableProperty]
    private string? _extremesToolTip;

    /// <summary>Everything a narrow tile leaves out; null when there is nothing to add.</summary>
    [ObservableProperty]
    private string? _toolTip;

    /// <summary>A fan at 0 RPM while it is driven: no limit is passed, but it may be stalled or unplugged.</summary>
    [ObservableProperty]
    private bool _hasNotice;

    /// <param name="tile">The tile showing it (its limits, scale and decimals); null = defaults.</param>
    public ReadingBar(SensorItem sensor, TileSpec? tile, DisplayOptions display)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        ArgumentNullException.ThrowIfNull(display);
        _sensor = sensor;
        _tile = tile;
        _display = display;
        _limitsFrom = ReadingStates.LimitsFrom(sensor);
        sensor.PropertyChanged += OnSensorChanged;
        _duty = sensor.Duty;
        if (_duty is not null)
        {
            _duty.PropertyChanged += OnPartChanged;
        }

        if (_limitsFrom is not null)
        {
            _limitsFrom.PropertyChanged += OnLimitsChanged;
        }

        // The scale of used memory ends at the total, or at used and free together.
        var memory = ReadingStates.MemoryPartsOf(sensor);
        if ((memory.Total ?? memory.Other) is { } part)
        {
            _otherPart = part;
            part.PropertyChanged += OnPartChanged;
        }

        ReadingStates.FullLoadChanged += OnFullLoadChanged;
        ReadingStates.LostChanged += Refresh;
        Refresh();
    }

    /// <summary>The scale it was last drawn with.</summary>
    internal ReadingScale Scale => _scale!;

    /// <summary>The sensor it follows.</summary>
    internal SensorItem Sensor => _sensor;

    /// <summary>The bar's normal colour: the tile's own, or the skin's ink.</summary>
    public Brush Fill => SkinManager.Brush(_tile?.Accent is { } accent ? $"Skin.Series.{SectionColours.NormalizeAccent(accent)}" : "Skin.Fill");

    /// <summary>For <see cref="Controls.DeviationRuler.Nominal"/>.</summary>
    public double Nominal => _sensor.Nominal ?? 12;

    /// <summary>A value of this sensor written as the tile writes it.</summary>
    public string Format(float? value) =>
        // A group writes "7.1 of 8 GB", so its peak is in GB too, not "7,270" MB.
        _tile?.Type == WidgetType.Section && _sensor.Kind == SensorKind.SmallData ? UnitFormatter.Format(SensorKind.Data, value / 1024, 1, _display.TemperatureUnit)
        : ReadingText.Tile(_sensor.Kind, value, _tile?.Decimals, _sensor.HasNominal, _display.TemperatureUnit);

    public void Dispose()
    {
        _sensor.PropertyChanged -= OnSensorChanged;
        if (_duty is not null)
        {
            _duty.PropertyChanged -= OnPartChanged;
        }

        if (_limitsFrom is not null)
        {
            _limitsFrom.PropertyChanged -= OnLimitsChanged;
        }

        if (_otherPart is not null)
        {
            _otherPart.PropertyChanged -= OnPartChanged;
        }

        ReadingStates.FullLoadChanged -= OnFullLoadChanged;
        ReadingStates.LostChanged -= Refresh;
    }

    private void OnSensorChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SensorItem.Value):
            case nameof(SensorItem.State):
            case nameof(SensorItem.Rule):
            case nameof(SensorItem.DisplayMin):
            case nameof(SensorItem.DisplayMax):
            case nameof(SensorItem.MinAt):
            case nameof(SensorItem.MaxAt):
            case nameof(SensorItem.Level): // also raised for a new unit
                Refresh();
                break;
        }
    }

    private void OnPartChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SensorItem.Value))
        {
            Refresh();
        }
    }

    private void OnLimitsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SensorItem.Rule))
        {
            Refresh();
        }
    }

    private void OnFullLoadChanged(string id)
    {
        if (id == _sensor.Id)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var facts = ReadingStates.FactsOf(_sensor, _tile);
        var value = _sensor.Value;
        var state = _sensor.State;
        var bar = ReadingStates.StateOf(_sensor, facts).State;
        var scale = ReadingStates.ScaleOf(facts, _display);

        State = bar;
        CalmWord = ReadingRules.FullLoadPercentOf(facts) is not null ? ReadingRules.TextOf(BarState.FullLoad, _sensor.Kind) : _sensor.Kind == SensorKind.Fan ? "Stopped" : "";
        StateWords = ReadingRules.LimitsOf(facts) is null ? CalmWord
            : string.Join('\n', ReadingRules.TextOf(BarState.Warning, _sensor.Kind), ReadingRules.TextOf(BarState.Critical, _sensor.Kind), CalmWord);
        StateText = state.Kind == ReadingStateKind.StoppedFan ? "Stopped" : ReadingStates.WordsOf(bar, _sensor, facts);
        var position = scale.PositionOf(value) ?? double.NaN;
        Position = _sensor.Kind == SensorKind.Fan && _tile?.ScaleMax is null ? FanScale.ShownShare(_sensor, position) : position;
        LimitText = scale.Words.Full;
        Text = _sensor.Kind == SensorKind.Throughput ? _sensor.DisplayValue : Format(value); // a rate keeps its unit
        (Number, Unit) = Split(Text);
        if (scale != _scale)
        {
            _scale = scale;
            IsDeviation = scale is { HasScale: true, MiddleText: not null };
            Minimum = scale.HasScale ? scale.Minimum : double.NaN;
            Maximum = scale.HasScale ? scale.Maximum : double.NaN;
            Mark = scale.LineMark ?? double.NaN;
            Marks = scale.Marks;
            WordsMark = (scale.Marks.Second ?? scale.Marks.First)?.At ?? double.NaN;
            FirstLimitMark = scale.SingleMark ?? double.NaN;
            MinimumText = scale.MinimumText;
            HalfText = scale.HalfText;
            MiddleText = scale.MiddleText ?? "";
            MaximumText = scale.MaximumText;
        }

        // Among the rails' scales around their nominal value a bar that ends at the highest seen says nothing, nor does any of a
        // fan that stands still, also once its readings stop: an empty bar would come from nowhere.
        if (value is { } reading && float.IsFinite(reading))
        {
            _stoodStill = state.Kind == ReadingStateKind.StoppedFan;
        }

        HasRuler = scale.HasScale && !IsDeviation && _tile?.Type != WidgetType.Rails && !_stoodStill;
        ShortLimitText = scale.Words.Narrow;
        ShortestLimitText = scale.Words.Shortest;
        FirstLimitText = scale.Words.Single;
        MarkText = scale.LineText;

        PeakPosition = scale.PositionOf(_sensor.Max) ?? double.NaN;

        IsLive = state.Kind == ReadingStateKind.Live;
        RowText = IsLive ? _sensor.Kind == SensorKind.Throughput ? Text : RowOf(facts, value) : state.ShortText;
        WidestText = _sensor.Kind == SensorKind.Fan ? ReadingState.StoppedFan.Text
            : _sensor.Kind == SensorKind.TimeSpan ? UnitFormatter.WidestDuration
            : RowOf(facts, scale.HasScale ? (float)scale.Maximum : _sensor.Max ?? value);
        if (_tile?.Type == WidgetType.BigNumber)
        {
            RefreshRoom(scale);
        }

        PeakText = _sensor.Max is { } max && float.IsFinite(max) ? "Peak " + Bare(max) : "";
        LowText = _sensor.Min is { } min && float.IsFinite(min) ? "Low " + Bare(min) : "";
        ExtremesToolTip = Lines(ReachedText("Highest", _sensor.Max, _sensor.MaxAt), ReachedText("Lowest", _sensor.Min, _sensor.MinAt));

        HasNotice = bar < BarState.Warning && SensorAdvisories.IsStalled(value, _duty?.Value);
        ToolTip = Lines(
            IsLive ? null : state.Text,
            HasNotice ? $"0 RPM while driven at {ReadingText.Tile(SensorKind.Control, _duty?.Value)}: the fan may be stalled or unplugged."
                : _duty?.Value is { } driven ? $"Driven at {ReadingText.Tile(SensorKind.Control, driven)}" : null,
            scale.FullLimitText.Length > 0 ? char.ToUpper(scale.FullLimitText[0], CultureInfo.CurrentCulture) + scale.FullLimitText[1..] : null,
            ExtremesToolTip);
        RefreshRow(facts, scale, value, state);
    }

    /// <summary>What the room was last worked out from: a reading within its peaks changes none of it.</summary>
    private (double Start, double End, float? Min, float? Max, int? Decimals, TemperatureUnit Unit)? _roomFor;

    private void RefreshRoom(ReadingScale scale)
    {
        var from = (scale.HasScale ? scale.Minimum : double.NaN, scale.HasScale ? scale.Maximum : double.NaN,
            _sensor.Min, _sensor.Max, _tile?.Decimals, _display.TemperatureUnit);
        if (_roomFor is { } last && last.Equals(from))
        {
            return;
        }

        _roomFor = from;
        var room = ReadingText.WidestTile(_sensor.Kind, from.Item1, from.Item2, _sensor.Min, _sensor.Max, _tile?.Decimals, _sensor.HasNominal, _display.TemperatureUnit);
        (RoomNumber, RoomUnit) = Split(room);
        RoomPeak = "Peak " + (_sensor.Kind is SensorKind.Throughput or SensorKind.TimeSpan ? room : RoomNumber);
    }

    /// <summary>"95 of 172 W" and "6.8 of 8 GB" where the maximum means something; else just the value.</summary>
    private string RowOf(ReadingFacts facts, float? value)
    {
        if (value is not { } v || !float.IsFinite(v) || _tile?.Decimals is not null)
        {
            return Format(value);
        }

        switch (ReadingRules.NearMaximumOf(facts))
        {
            case NearMaximum.FullLoad when facts is { Kind: SensorKind.Power, Maximum: { } max }:
                return ReadingText.Power(v, max);
            case NearMaximum.FillingUp when facts.Kind is SensorKind.Data or SensorKind.SmallData:
                return ReadingText.Memory(facts.Kind, v, facts.Maximum);
            default:
                return Format(v);
        }
    }

    /// <summary>Without its unit, which stands beside the large number; transfer rates and times change theirs, so they keep it.</summary>
    private string Bare(float value) => _sensor.Kind is SensorKind.Throughput or SensorKind.TimeSpan ? Format(value) : Split(Format(value)).Number;

    private string? ReachedText(string word, float? value, DateTimeOffset? at)
    {
        if (value is not { } v || !float.IsFinite(v))
        {
            return null;
        }

        var time = at is not { } reached ? ""
            : reached.LocalDateTime.Date == DateTime.Now.Date ? $" at {Appearance.Time(reached.LocalDateTime)}"
            : $" on {DateWords.Short(reached.LocalDateTime, DateTime.Now, CultureInfo.CurrentCulture)} at {Appearance.Time(reached.LocalDateTime)}";
        return $"{word} {Format(v)}{time}";
    }

    private static string? Lines(params string?[] lines)
    {
        var text = string.Join(Environment.NewLine, lines.Where(l => !string.IsNullOrEmpty(l)));
        return text.Length == 0 ? null : text;
    }

    private static (string Number, string Unit) Split(string text)
    {
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? (text, "") : (text[..space], text[space..]);
    }
}
