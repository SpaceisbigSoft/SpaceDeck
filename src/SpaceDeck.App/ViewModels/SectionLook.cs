using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// A section as the new look shows it, over the same rows and sensors as the classic one (<see cref="SectionTile"/>): the
/// states come from <see cref="ReadingRules"/>, numbers are ink, and a value that is missing says so in words.
/// </summary>
public sealed class SectionLook : IDisposable
{
    private readonly SensorStore _store;
    private readonly List<SectionCell> _cells = [];

    internal SectionLook(SectionTile tile, SectionKind kind, TileSpec spec, SensorStore store)
    {
        _store = store;
        PartName = string.IsNullOrWhiteSpace(spec.Title) ? kind.Title : spec.Title;
        var device = tile.HardwareName is { } name ? DisplayNames.Short(name) : "";
        DeviceName = PartName.Contains(device, StringComparison.OrdinalIgnoreCase) || PartName == tile.HardwareName ? "" : device;

        Rows = InOrder(kind, spec, [.. tile.Rows.Select(r => new SectionLookRow(r, spec, store))], r => r.Row.Key, r => r.Row.IsHeading);
        _cells.AddRange(Rows.SelectMany(r => r.Cells));
        ReadingStates.FullLoadChanged += OnFullLoadChanged;
        store.PropertyChanged += OnStoreChanged;
        store.ValuesApplied += OnValuesApplied;
    }

    /// <summary>The section's rows in the new look's order, then in the user's (<see cref="TileSpec.RowOrder"/>).</summary>
    internal static IReadOnlyList<T> InOrder<T>(SectionKind kind, TileSpec spec, List<T> rows, Func<T, string> key, Func<T, bool> isHeading)
    {
        if (kind == Sections.Gpu && Index("VRAM used") is >= 0 and var vram && Index("Load") is >= 0 and var load && load < vram)
        {
            // As agreed for the new look: temperatures, clocks, memory, then load, power and fan.
            var row = rows[vram];
            rows.RemoveAt(vram);
            rows.Insert(load, row);
        }

        return SectionRowOrder.Sort(rows, key, isHeading, spec.RowOrder);

        int Index(string name) => rows.FindIndex(r => key(r) == name);
    }

    /// <summary>"CPU", or the user's own heading.</summary>
    public string PartName { get; }

    /// <summary>"Core i9-14900K"; empty when unknown, switched off, or already in the heading.</summary>
    public string DeviceName { get; }

    public IReadOnlyList<SectionLookRow> Rows { get; }

    public void Dispose()
    {
        ReadingStates.FullLoadChanged -= OnFullLoadChanged;
        _store.PropertyChanged -= OnStoreChanged;
        _store.ValuesApplied -= OnValuesApplied;
        foreach (var cell in _cells)
        {
            cell.Dispose();
        }
    }

    private void OnFullLoadChanged(string sensorId)
    {
        foreach (var cell in _cells)
        {
            if (cell.SensorId == sensorId)
            {
                cell.Refresh();
            }
        }
    }

    /// <summary>With every set of readings, changed or not: a bar moves on after its reading has settled.</summary>
    private void OnValuesApplied(long timestampUnixMs)
    {
        foreach (var cell in _cells)
        {
            cell.Settle(timestampUnixMs);
        }
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Every row says "–" while all readings are stopped, and "No reading" when only its own is.
        // Whether a silent cooler is a problem depends on what its source says.
        if (e.PropertyName is nameof(SensorStore.IsStale) or nameof(SensorStore.SourceStatuses))
        {
            foreach (var cell in _cells)
            {
                cell.Refresh();
            }
        }
        else if (e.PropertyName == nameof(SensorStore.TemperatureUnit))
        {
            foreach (var cell in _cells)
            {
                cell.ChangeUnit();
            }
        }
    }
}

/// <summary>What a section row is made of; the view picks its template by it.</summary>
public enum SectionRowKind
{
    /// <summary>A drive's or network adapter's name above its rows.</summary>
    Heading,

    /// <summary>One reading with a bar.</summary>
    Bar,

    /// <summary>One to three numbers.</summary>
    Numbers,
}

/// <summary>One row of a <see cref="SectionLook"/>.</summary>
public sealed class SectionLookRow : ObservableObject
{
    internal SectionLookRow(SectionRow row, TileSpec spec, SensorStore store)
    {
        Row = row;
        Kind = row.IsHeading ? SectionRowKind.Heading : row.HasWideBar ? SectionRowKind.Bar : SectionRowKind.Numbers;
        Margin = new Thickness(0, row.IsHeading ? 8 : row.Margin.Top > 0 ? 6 : 0, 0, 0);
        if (Kind == SectionRowKind.Heading)
        {
            return;
        }

        // The per-core rows (they have a column for each number switched on, so a clock is never alone with a "–").
        var isCore = row.Values.OfType<SectionValue>().Any(v => v.Reading.Sensor.HardwareKind == HardwareKind.Cpu) && Sections.IsCoreRow(row.Key);
        var hasPeak = spec.PeakRows?.Contains(row.Key) == true;
        var isInColumns = row.V1 is not null || row.V2 is not null;
        SectionCell? Cell(SectionValue? value) => value is null ? null : new SectionCell(value, row.Total, spec, store, isCore, hasPeak, isInColumns);
        Bar = Cell(row.WideBar);
        First = Cell(row.V1);
        Second = Cell(row.V2);
        Last = Bar ?? Cell(row.V3);
        Cells = [.. new[] { First, Second, Last }.OfType<SectionCell>()];
        foreach (var cell in Cells)
        {
            cell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(SectionCell.State) or nameof(SectionCell.IsLost))
                {
                    OnPropertyChanged(nameof(Mark));
                }
            };
        }
    }

    /// <summary>The row itself: hiding and renaming are keyed on it.</summary>
    public SectionRow Row { get; }

    public SectionRowKind Kind { get; }

    public string Label => Row.Label;

    /// <summary>Space above: a drive's name, and the first E-core.</summary>
    public Thickness Margin { get; }

    /// <summary>The reading with a bar, or null.</summary>
    public SectionCell? Bar { get; }

    /// <summary>The numbers' columns from the left; null keeps a column empty.</summary>
    public SectionCell? First { get; }

    public SectionCell? Second { get; }

    /// <summary>The number at the right edge (also a bar's).</summary>
    public SectionCell? Last { get; }

    /// <summary>The symbol: the worst state of the row's readings. One that stopped although its device is always there is a problem too.</summary>
    public BarState Mark => Cells.Select(c => c.IsLost && c.State.State < BarState.Warning ? BarState.Warning : c.State.State).Where(s => s is BarState.Warning or BarState.Critical).DefaultIfEmpty(BarState.Normal).Max();

    /// <summary>Its numbers stand in columns with other rows' (a processor's cores), not alone at the right edge.</summary>
    internal bool IsInColumns => First is not null || Second is not null;

    internal IReadOnlyList<SectionCell> Cells { get; } = [];
}

/// <summary>One number of a row, with its bar if it has one.</summary>
public sealed partial class SectionCell : ObservableObject, IDisposable
{
    private readonly SectionValue _value;
    private readonly IReadOnlyList<SensorItem>? _total;
    private readonly TileSpec _spec;
    private readonly SectionColours _colours;
    private readonly SensorStore _store;
    private readonly bool _isCore;
    private readonly bool _hasPeak;
    private readonly bool _isInColumns;
    private readonly SensorItem? _package;
    private readonly CalmShare _calm = new();

    [ObservableProperty]
    private BarDecision _state;

    [ObservableProperty]
    private string _text = "";

    [ObservableProperty]
    private string _shortText = "";

    /// <summary>Holds the number's column, so nothing moves when a number gets longer. It never gets shorter again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShortWidest), nameof(LeastWidest))]
    private string _widest = "";

    [ObservableProperty]
    private Brush _textBrush = Brushes.Transparent;

    [ObservableProperty]
    private bool _isStrong;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBar), nameof(ShowsText))]
    private bool _isInWords;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBar))]
    private bool _isStopped;

    /// <summary>The reading stopped, and not because the device may be asleep or away (a drive, a network adapter, a graphics card).</summary>
    [ObservableProperty]
    private bool _isLost;

    [ObservableProperty]
    private Brush? _line;

    internal SectionCell(SectionValue value, IReadOnlyList<SensorItem>? total, TileSpec spec, SensorStore store, bool isCore, bool hasPeak, bool isInColumns)
    {
        _value = value;
        _total = total;
        _spec = spec;
        _colours = SectionColours.Of(spec);
        _store = store;
        _isCore = isCore;
        _hasPeak = hasPeak && value.IsBar;
        _isInColumns = isInColumns;
        _package = ReadingStates.LimitsFrom(Sensor);
        Widest = WidestText();
        value.PropertyChanged += OnValueChanged;
        Sensor.PropertyChanged += OnSensorChanged;
        if (_package is not null)
        {
            _package.PropertyChanged += OnPackageChanged;
        }

        Refresh();
    }

    public string SensorId => Sensor.Id;

    /// <summary>The same for <see cref="ShortText"/>.</summary>
    public string ShortWidest => Sensor.Kind == SensorKind.Clock ? SectionText.ShortClock(8888) : Widest;

    /// <summary>
    /// The same in the narrow sidebar's columns. There 100 % and 100 °C, which are rare, reach into the space before them
    /// (<see cref="ShortGap"/>): a third digit kept free would cost a core's name its number.
    /// </summary>
    public string LeastWidest => HasRareThirdDigit ? ShortWidest.Replace("888 ", "88 ", StringComparison.Ordinal) : ShortWidest;

    /// <summary>The space before the number there.</summary>
    public Thickness ShortGap => new(IsClock || (Sensor.Kind == SensorKind.Temperature && !HasRareThirdDigit) ? 2 : 8, 0, 0, 0);

    /// <summary>A clock is bold only past a limit of the user's own: its column there is as wide as the usual one, and a bold one reaches into its space.</summary>
    public bool IsClock => Sensor.Kind == SensorKind.Clock;

    /// <summary>In °F a warm core always has three digits.</summary>
    private bool HasRareThirdDigit => Sensor.Kind == SensorKind.Load
        || (Sensor.Kind == SensorKind.Temperature && _store.Display.TemperatureUnit != TemperatureUnit.Fahrenheit);

    /// <summary>The bar's fill, 0–1; NaN without a reading. It follows the reading calmly; past a limit it is the reading itself.</summary>
    public double Fraction => _value.Fraction is var share && (!double.IsFinite(share) || !double.IsFinite(_calm.Value)
        || IsPastLimit) ? share : _calm.Value;

    private bool IsPastLimit => State.State is BarState.Warning or BarState.Critical;

    /// <summary>The highest reading's place on the bar; NaN unless the row's Peak is ticked (<see cref="TileSpec.PeakRows"/>).</summary>
    public double PeakFraction => _hasPeak ? _value.HighFraction : double.NaN;

    public string BarStyle => SectionBars.Of(_spec).Style;

    public int WarnPercent => _colours.NearMaxWarn;

    public int CriticalPercent => _colours.NearMaxCritical;

    /// <summary>The bar's own colour: the section's, or ink.</summary>
    public Brush BarBrush => SkinManager.Brush(_spec.Accent is { } a ? $"Skin.Series.{SectionColours.NormalizeAccent(a)}" : "Skin.Fill");

    /// <summary>The row's Number tick (a row without a bar always has its number).</summary>
    public bool ShowsNumber => _value.ShowNumber;

    /// <summary>The number, or words in its place. A bar without a number still says when it has no reading.</summary>
    public bool ShowsText => ShowsNumber || IsInWords;

    /// <summary>A bar says nothing about a fan that stands still, and words need its room when there is no column for a number.</summary>
    public bool HasBar => _value.IsBar && !IsStopped && (ShowsNumber || !IsInWords);

    /// <summary>With the highest reading since it was last reset; the row itself has no room for it.</summary>
    public string ToolTip => string.Join(Environment.NewLine, new[]
    {
        _value.ToolTip,

        // In a column there is only room for a dash, and in the narrow sidebar for "0 RPM".
        IsInWords && (_isInColumns || IsStopped) ? Sensor.State.ShortText : "",

        // The row shows full load by the bar's color alone.
        State.State == BarState.FullLoad ? ReadingStates.WordsOf(State.State, Sensor, ReadingStates.FactsOf(Sensor, _spec, Total())) : "",
        _isCore && Sensor.Kind == SensorKind.Clock ? "The clock at this moment. It changes many times a second." : "",
        Sensor.Max is { } max && float.IsFinite(max)
            ? $"Peak {ReadingText.Tile(Sensor.Kind, max, isRail: Sensor.HasNominal, temperatureUnit: _store.Display.TemperatureUnit)}" : "",
    }.Where(t => t.Length > 0));

    public void Dispose()
    {
        _value.PropertyChanged -= OnValueChanged;
        Sensor.PropertyChanged -= OnSensorChanged;
        if (_package is not null)
        {
            _package.PropertyChanged -= OnPackageChanged;
        }
    }

    internal void Settle(long timestampUnixMs)
    {
        if (!_value.IsBar)
        {
            return;
        }

        var shown = Fraction;
        if (IsPastLimit)
        {
            _calm.Update(double.NaN, timestampUnixMs); // it shows the reading itself, and goes on from there once it is normal again
        }

        _calm.Update(_value.Fraction, timestampUnixMs);
        if (!Fraction.Equals(shown))
        {
            OnPropertyChanged(nameof(Fraction));
        }
    }

    /// <summary>"888 °F" needs other room than "888 °C".</summary>
    internal void ChangeUnit()
    {
        if (Sensor.Kind == SensorKind.Temperature)
        {
            Widest = WidestText();
            OnPropertyChanged(nameof(ShortGap));
            Refresh();
        }
    }

    internal void Refresh()
    {
        var facts = ReadingStates.FactsOf(Sensor, _spec, Total());
        State = ReadingStates.StateOf(Sensor, facts);
        var isMarked = State.State is BarState.Warning or BarState.Critical;
        var hasValue = Sensor.Value is { } v && float.IsFinite(v);
        IsStopped = hasValue && Sensor.State.Kind == ReadingStateKind.StoppedFan;
        IsLost = !_store.IsStale && Sensor.State.Kind == ReadingStateKind.NoReading
            && LostReadings.IsProblem(Sensor.HardwareKind, Sensor.HardwareId, Sensor.Kind, _store.SourceStatuses, _store.CollectorStatus);
        IsInWords = !_store.IsStale && (IsStopped || (!hasValue && !Sensor.State.HasValue));
        Text = IsInWords && !_isInColumns ? Sensor.State.ShortText : !hasValue ? SectionText.Dash : NumberText();
        if (hasValue && !IsInWords && Text.Length > Widest.Length)
        {
            Widest = WidestText() is var usual && usual.Length >= Text.Length ? usual : Text; // more than was ever seen here
        }

        ShortText = !IsInWords && Sensor.Kind == SensorKind.Clock ? SectionText.ShortClock(Sensor.Value) : IsStopped ? NumberText() : Text;
        IsStrong = hasValue && !IsInWords && (isMarked || !_isCore);
        TextBrush = SkinManager.Brush(!hasValue ? "Skin.TextFaint" : InkKey(isMarked));
        Line = isMarked && !_value.IsBar ? SkinManager.Brush(State.State == BarState.Critical ? "Skin.Critical" : "Skin.Warning") : null;
        OnPropertyChanged(nameof(Fraction));
        OnPropertyChanged(nameof(PeakFraction));
        OnPropertyChanged(nameof(ToolTip));
    }

    /// <summary>The section's number colour. A number past a limit is always ink; the deep blue of full load is too dark for one.</summary>
    private string InkKey(bool isMarked) => (isMarked, _colours.TextColor) switch
    {
        (false, SectionColours.Own) => $"Skin.Series.{_colours.TextAccent}",
        (false, SectionColours.SameAsBar) when _spec.Accent is { } a => $"Skin.Series.{SectionColours.NormalizeAccent(a)}",
        (false, SectionColours.Ink) when _isCore && Sensor.Kind != SensorKind.Temperature => "Skin.TextMuted",
        _ => "Skin.Text",
    };

    private SensorItem Sensor => _value.Reading.Sensor;

    private string NumberText() => Sensor.Kind is SensorKind.Data or SensorKind.SmallData
        ? SectionText.Of(Sensor.Kind, Sensor.Value, CardTotal(), null, _store.Display.TemperatureUnit)
        : _value.DisplayValue;

    /// <summary>Only a graphics card's row says "of 8 GB"; RAM has "Used" and "Available" under each other.</summary>
    private double? CardTotal() => Sensor.HardwareKind == HardwareKind.Gpu ? Total() : null;

    private double? Total()
    {
        double sum = 0;
        foreach (var sensor in _total ?? [])
        {
            sum += sensor.Value ?? double.NaN;
        }

        return _total is null || double.IsNaN(sum) ? null : sum;
    }

    private string WidestText()
    {
        if (Sensor.Kind == SensorKind.Fan && SectionBars.Of(_spec).FanPercent)
        {
            return "888 %";
        }

        return SectionText.Widest(Sensor.Kind, (float?)Total() ?? Sensor.Max, CardTotal(), _store.Display.TemperatureUnit);
    }

    private void OnValueChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SectionValue.Fraction))
        {
            Refresh(); // the reading, or the bar's learned 100 %
        }
    }

    private void OnSensorChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SensorItem.State) or nameof(SensorItem.Rule):
                Refresh();
                break;
            case nameof(SensorItem.Level): // also raised for another skin
                Refresh();
                OnPropertyChanged(nameof(BarBrush));
                break;
        }
    }

    private void OnPackageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SensorItem.Rule))
        {
            Refresh();
        }
    }
}
