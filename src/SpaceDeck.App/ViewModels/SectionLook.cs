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

        var rows = tile.Rows.Select(r => new SectionLookRow(r, spec, store)).ToList();
        if (kind == Sections.Gpu && spec.RowOrder is null && Index("VRAM used") is >= 0 and var vram && Index("Load") is >= 0 and var load && load < vram)
        {
            // As agreed for the new look: temperatures, clocks, memory, then load, power and fan.
            var row = rows[vram];
            rows.RemoveAt(vram);
            rows.Insert(load, row);
        }

        Rows = rows;
        _cells.AddRange(rows.SelectMany(r => r.Cells));
        ReadingStates.FullLoadChanged += OnFullLoadChanged;
        store.PropertyChanged += OnStoreChanged;

        int Index(string key) => rows.FindIndex(r => r.Row.Key == key);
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

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Every row says "–" while all readings are stopped, and "No reading" when only its own is.
        if (e.PropertyName == nameof(SensorStore.IsStale))
        {
            foreach (var cell in _cells)
            {
                cell.Refresh();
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
        SectionCell? Cell(SectionValue? value) => value is null ? null : new SectionCell(value, row.Total, spec, store, isCore);
        Bar = Cell(row.WideBar);
        First = Cell(row.V1);
        Second = Cell(row.V2);
        Last = Bar ?? Cell(row.V3);
        Cells = [.. new[] { First, Second, Last }.OfType<SectionCell>()];
        _peakOf = spec.PeakRows?.Contains(row.Key) == true ? (isCore ? Cells.FirstOrDefault(c => c.Kind == SensorKind.Temperature) : null) ?? Cells.FirstOrDefault() : null;
        foreach (var cell in Cells)
        {
            cell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SectionCell.State))
                {
                    OnPropertyChanged(nameof(Mark));
                }
                else if (e.PropertyName == nameof(SectionCell.PeakText) && cell == _peakOf)
                {
                    OnPropertyChanged(nameof(PeakText));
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

    private readonly SectionCell? _peakOf;

    /// <summary>The peak is ticked for this row (<see cref="TileSpec.PeakRows"/>).</summary>
    public bool HasPeak => _peakOf is not null;

    /// <summary>"peak 57", of a core its temperature's; empty when it isn't ticked or not known.</summary>
    public string PeakText => _peakOf?.PeakText ?? "";

    /// <summary>The symbol: the worst state of the row's readings.</summary>
    public BarState Mark => Cells.Select(c => c.State.State).Where(s => s is BarState.Warning or BarState.Critical).DefaultIfEmpty(BarState.Normal).Max();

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
    private readonly SensorItem? _package;

    [ObservableProperty]
    private BarDecision _state;

    [ObservableProperty]
    private string _text = "";

    [ObservableProperty]
    private string _shortText = "";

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

    [ObservableProperty]
    private Brush? _line;

    /// <summary>"peak 57": the highest reading since the peaks were last reset.</summary>
    [ObservableProperty]
    private string _peakText = "";

    internal SectionCell(SectionValue value, IReadOnlyList<SensorItem>? total, TileSpec spec, SensorStore store, bool isCore)
    {
        _value = value;
        _total = total;
        _spec = spec;
        _colours = SectionColours.Of(spec);
        _store = store;
        _isCore = isCore;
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

    internal SensorKind Kind => Sensor.Kind;

    /// <summary>Holds the number's column, so nothing moves when a number gets longer.</summary>
    public string Widest { get; }

    /// <summary>The bar's fill, 0–1; NaN without a reading.</summary>
    public double Fraction => _value.Fraction;

    public string BarStyle => SectionBars.Of(_spec).Style;

    public int WarnPercent => _colours.NearMaxWarn;

    public int CriticalPercent => _colours.NearMaxCritical;

    /// <summary>The bar's own colour: the section's, or ink.</summary>
    public Brush BarBrush => _spec.Accent is { } a ? SkinManager.Brush($"Skin.Series.{SectionColours.NormalizeAccent(a)}") : SkinManager.Brush("Skin.Fill");

    /// <summary>The row's Number tick (a row without a bar always has its number).</summary>
    public bool ShowsNumber => _value.ShowNumber;

    /// <summary>The number, or words in its place. A bar without a number still says when it has no reading.</summary>
    public bool ShowsText => ShowsNumber || IsInWords;

    /// <summary>A bar says nothing about a fan that stands still, and words need its room when there is no column for a number.</summary>
    public bool HasBar => _value.IsBar && !IsStopped && (ShowsNumber || !IsInWords);

    public string ToolTip => _value.ToolTip;

    public void Dispose()
    {
        _value.PropertyChanged -= OnValueChanged;
        Sensor.PropertyChanged -= OnSensorChanged;
        if (_package is not null)
        {
            _package.PropertyChanged -= OnPackageChanged;
        }
    }

    internal void Refresh()
    {
        var facts = ReadingStates.FactsOf(Sensor, _spec, Total());
        State = ReadingStates.StateOf(Sensor, facts);
        var isMarked = State.State is BarState.Warning or BarState.Critical;
        var hasValue = Sensor.Value is { } v && float.IsFinite(v);
        IsStopped = hasValue && Sensor.State.Kind == ReadingStateKind.StoppedFan;
        IsInWords = !_store.IsStale && (IsStopped || (!hasValue && !Sensor.State.HasValue));
        Text = IsInWords ? Sensor.State.ShortText : !hasValue ? SectionText.Dash : NumberText();
        ShortText = !IsInWords && Sensor.Kind == SensorKind.Clock ? SectionText.ShortClock(Sensor.Value) : Text;
        IsStrong = hasValue && !IsInWords && (isMarked || !_isCore);
        TextBrush = SkinManager.Brush(!hasValue ? "Skin.TextFaint" : InkKey(isMarked));
        Line = isMarked && !_value.IsBar ? SkinManager.Brush(State.State == BarState.Critical ? "Skin.Critical" : "Skin.Warning") : null;
        PeakText = FindPeakText();
        OnPropertyChanged(nameof(Fraction));
        OnPropertyChanged(nameof(ToolTip));
    }

    private string FindPeakText()
    {
        if (Sensor.Max is not { } max || !float.IsFinite(max))
        {
            return "";
        }

        // Without the unit where the number beside it has the same one.
        var text = SectionText.Of(Sensor.Kind, max, null, null, _store.Display.TemperatureUnit);
        var keepsUnit = Sensor.Kind is SensorKind.Data or SensorKind.SmallData or SensorKind.Throughput || (Sensor.Kind == SensorKind.Fan && SectionBars.Of(_spec).FanPercent);
        return "peak " + (keepsUnit ? text : text.Split(' ')[0]);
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
            case nameof(SensorItem.DisplayMax): // also after a reset
                PeakText = FindPeakText();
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
