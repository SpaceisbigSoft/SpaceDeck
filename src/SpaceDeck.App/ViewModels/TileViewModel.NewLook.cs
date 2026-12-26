using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>What only the new look's tile templates (Views/NewTiles.xaml) ask for. Worked out when asked.</summary>
public sealed partial class TileViewModel
{
    private static readonly int[] ChartColours = [0, 1, 3, 1, 5, 4];

    /// <summary>A tile of two columns: no room for both a symbol and its word, or for a button beside a text.</summary>
    public bool IsNarrow => ColSpan <= 2;

    /// <summary>Three rows or less: the tile leaves out what its tooltip says too.</summary>
    public bool IsShort => RowSpan <= 3;

    /// <summary>One or two rows.</summary>
    public bool IsVeryShort => RowSpan <= 2;

    /// <summary>In the dashboard's first row: while editing, its buttons go below it, as there is nothing above.</summary>
    public bool IsTopRow => Row == 0;

    /// <summary>In the right half: while editing, its buttons line up with its right edge, so they stay in view.</summary>
    public bool IsRightHalf => Col >= GridLayout.Columns / 2;

    /// <summary>The title in full, for its tooltip: "Motherboard pump" where the tile says "Board pump".</summary>
    public string FullTitle =>
        Reading?.Sensor is { } sensor && StatusNames.IsPumpHeader(sensor.Kind, sensor.HardwareKind, sensor.OriginalName)
            && Title == StatusNames.Pump(sensor.HardwareKind) ? StatusNames.ClassicPump(sensor.HardwareKind)! : Title;

    /// <summary>A Cooling group: how many fans a PC has isn't known when a dashboard is made, so it is shown as high as its rows.</summary>
    public bool GrowsWithRows => SkinManager.NewLook && Type == WidgetType.Section && Spec.Section == "cooling" && SectionLayouts.IsPart(Spec.Layout);

    /// <summary>The user's own choices that decide how high it must be: after a change of these it takes its new height at once.</summary>
    internal string RowsSetup => $"{RowSpan}/{ColSpan}/{Spec.Rows?.Count}/{Spec.HiddenRows?.Count}/{Spec.BigRows?.Count}";

    /// <summary>The unit beside the large number.</summary>
    public double UnitSize => Math.Max(SkinManager.Double("Skin.Size.Small", 12), Math.Round(HeroSize * 0.4));

    private bool IsNewNumber => Type == WidgetType.BigNumber && SkinManager.NewLook;

    /// <summary>Around the large number, inside its Viewbox: in three rows the digits' own empty space may lie over the lines above and below.</summary>
    public Thickness HeroMargin => RowSpan == 3 && IsNewNumber ? ThreeRowNumber.Margin : default;

    /// <summary>Around a big number tile's content: with High contrast's large text three rows need a part of the frame's padding.</summary>
    public Thickness ContentMargin => RowSpan == 3 && IsNewNumber ? ThreeRowNumber.Content : default;

    /// <summary>
    /// The large number of a tile with three rows: as large as with four. Where the skin leaves too little room, the lines move
    /// into the digits' empty space first, then into the frame's padding; only then does the number get smaller.
    /// </summary>
    private static (double Size, Thickness Margin, Thickness Content) ThreeRowNumber
    {
        get
        {
            const double above = 8, below = 9, padding = 6; // what there is to spare besides the 8 px of the template
            static double Spacing(string font) => (Application.Current?.TryFindResource(font) as FontFamily)?.LineSpacing ?? 1.33;
            var text = Spacing("Skin.Font.Body");
            var title = Math.Max(19, Math.Ceiling(SkinManager.Double("Skin.Size.Body", 14) * text));
            var scale = 20 + Math.Ceiling(SkinManager.Double("Skin.Size.Small", 12) * text);
            var room = (3 * GridLayout.RowPitchPx) - GridLayout.GapPx - FrameHeight - title - scale + 8;

            var line = Spacing("Skin.Font.Display");
            var size = Math.Min(SkinManager.Double("Skin.Size.Hero", 52), Math.Floor((room + above + below + (2 * padding)) / line));
            var missing = Math.Max(0, Math.Ceiling(size * line) - room);
            var share = Math.Min(1, missing / (above + below));
            var trim = Math.Clamp((missing - above - below) / 2, 0, padding);
            return (size, new Thickness(0, -above * share, 0, -below * share), new Thickness(0, -trim, 0, -trim));
        }
    }

    /// <summary>Words stand in place of the number (<see cref="StateWord"/>, <see cref="StateLine"/>).</summary>
    public bool HasNoValue => IsMissing || !State.HasValue;

    /// <summary>A graph or a list that waits says so in one line, as the groups do; a single reading keeps the place of its number and ruler.</summary>
    public bool WaitsInOneLine => State.Kind == ReadingStateKind.Waiting && Type is not (WidgetType.BigNumber or WidgetType.Gauge or WidgetType.Bar);

    /// <summary>All readings stopped: the status line says so once, and the tile only shows dashes.</summary>
    public bool HasStopped => _store.IsStale;

    /// <summary>
    /// Some, not all, of the tile's sensors are gone, and not just switched off. Not for a graphics card's: the status line has
    /// the buttons for the whole card.
    /// </summary>
    public bool NeedsRepair => !IsMissing && !IsWaiting && _missing.Exists(m => !IsCard(m) && !_store.IsSwitchedOff(m.Hardware));

    /// <summary>The missing sensor is a graphics card's, and it is known which one's.</summary>
    private static bool IsCard((string Name, string? Device, string StatusName, HardwareKind Hardware) missing) =>
        missing.Hardware == HardwareKind.Gpu && missing.Device is not null && missing.StatusName == missing.Device;

    /// <summary>
    /// New look: the graphics card that isn't found (nor switched off, nor waited for) and that everything in this tile comes from,
    /// by its short name; else null. The status line counts and removes these tiles.
    /// </summary>
    internal string? GoneCard => !SkinManager.NewLook || State is not { Kind: ReadingStateKind.NotFound } state ? null
        : Section is not null ? Sections.DeviceKind(Spec.Section) == HardwareKind.Gpu ? state.Device : null
        : _missing.Count > 0 && _missing.TrueForAll(m => IsCard(m) && m.Device == _missing[0].Device) ? _missing[0].Device
        : null;

    /// <summary>The status line speaks for this tile: "Not found" and the card's name, quiet and without a button.</summary>
    public bool IsQuiet => GoneCard is not null;

    /// <summary>A section's button for a device that is gone.</summary>
    public bool OffersDevice => State.CanChooseAnother && !IsQuiet;

    /// <summary>In place of the number: "–", "Waiting", "Not found", "Switched off".</summary>
    public string StateWord => State.Kind switch
    {
        ReadingStateKind.Live or ReadingStateKind.StoppedFan => "",
        ReadingStateKind.NoReading => "–",
        _ => State.ShortText,
    };

    /// <summary>The line below it: since when, what it waits for, or which device is gone or switched off.</summary>
    public string StateLine => State.Kind switch
    {
        ReadingStateKind.NoReading or ReadingStateKind.Waiting => State.Text,
        ReadingStateKind.NotFound or ReadingStateKind.SwitchedOff => State.Device ?? "",
        _ => "",
    };

    /// <summary>The same where "No reading" already stands above it: "Since 9:14 PM" fits a small tile.</summary>
    public string SinceLine => State.Kind == ReadingStateKind.NoReading ? State.SinceText : StateLine;

    /// <summary>The button that finds a replacement for a device that is gone.</summary>
    public string ChooseText => (MissingDevice?.Kind ?? ((Spec.Hardware ?? Spec.Sensors.FirstOrDefault()) is { } id ? ReadingState.KindOfId(id) : null)) switch
    {
        HardwareKind.Gpu => "Choose card…",
        HardwareKind.Cpu => "Choose processor…",
        _ => "Choose another…",
    };

    /// <summary>With <see cref="NeedsRepair"/>: a card is gone and there is another, so the button is the one a tile without any reading has.</summary>
    public bool RepairsDevice => _hasOtherDevice && !_missing.Exists(IsCard);

    /// <summary>The graphics card or processor that is gone, when this PC has another one to choose; else null.</summary>
    internal HardwareKind? ReplaceableDevice =>
        (Section is { } section ? section.MissingName is null ? null : Sections.DeviceKind(Spec.Section) : MissingDevice?.Kind) is (HardwareKind.Cpu or HardwareKind.Gpu) and var kind
            && (Section is null ? _hasOtherDevice : _store.Sensors.Any(s => s.HardwareKind == kind)) ? kind : null;

    /// <summary><see cref="MissingNames"/>, each with its kind of hardware: that may be switched off.</summary>
    internal IEnumerable<(string Name, HardwareKind Hardware, bool IsCard)> MissingHardware =>
        Section is not null ? MissingNames.Select(name => (name, Sections.DeviceKind(Spec.Section) ?? HardwareKind.Other, GoneCard == name))
            : _missing.Select(m => (m.StatusName, m.Hardware, IsCard(m)));

    /// <summary>The rails with a scale around their nominal value.</summary>
    public IReadOnlyList<TileReading> RailRows => [.. Readings.Where(r => r.Bar.IsDeviation)];

    /// <summary>The voltages without one: the CMOS battery, a Vcore.</summary>
    public IReadOnlyList<TileReading> OtherRailRows => [.. Readings.Where(r => !r.Bar.IsDeviation)];

    public bool HasRailRows => RailScale is not null;

    /// <summary>The scale printed below the rails; they all have the same one.</summary>
    public ReadingBar? RailScale => Readings.FirstOrDefault(r => r.Bar.IsDeviation)?.Bar;

    /// <summary>A list's rows in the order the sensors were chosen: <see cref="TileReading"/>s, and a <see cref="MissingRow"/> for each that isn't there.</summary>
    public IReadOnlyList<object> ListRows =>
        [.. Slots().Select(s => s.Missing ?? (object?)Readings.FirstOrDefault(r => r.Sensor == s.Sensor)).OfType<object>()];

    /// <summary>Every reading this tile may mark, with what decides its mark: the tile's settings (a core map has none) and a memory's total.</summary>
    internal IEnumerable<(SensorItem Sensor, TileSpec? Tile, double? Total)> ShownReadings() => Type switch
    {
        WidgetType.Section => Section!.Plan.Rows.SelectMany(row => row.Values.OfType<SensorItem>()
            .Select(s => (s, (TileSpec?)Spec, row.Total is { } parts && parts.All(p => p.Value is not null) ? parts.Sum(p => (double)p.Value!.Value) : (double?)null))),
        WidgetType.CoreMap => CoreGroups.SelectMany(g => g.Cells).Select(c => (c.Sensor, (TileSpec?)null, (double?)null)),
        WidgetType.Text => [], // words without marks
        _ => Readings.Select(r => (r.Sensor, (TileSpec?)Spec, (double?)null)),
    };

    /// <summary>A row's height: 28, or a little less where the tile was sized for the classic look's rows.</summary>
    public double ListRowHeight
    {
        get
        {
            var scaleTexts = Type == WidgetType.Rails && HasRailRows ? 20 : 0;
            var room = (RowSpan * GridLayout.RowPitchPx) - GridLayout.GapPx - FrameHeight - (HasTitle ? 24 : 0) - scaleTexts - (NeedsRepair ? 34 : 0);
            var rows = Readings.Count + _missing.Count;
            return rows == 0 ? 28 : Math.Clamp(Math.Floor(room / rows), 24, 28);
        }
    }

    /// <summary>The widest a row's name gets; the bar keeps the rest. Where the columns stretch, the view takes as much more (<see cref="StretchedConverter"/>).</summary>
    public double RowLabelWidth => Math.Round(((ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx) * 0.36);

    /// <summary>The graph's lines: ink, then dashed grey; more than two get the skin's colours. The tile's own colour comes first.</summary>
    public IReadOnlyList<TrendLine> TrendLines => _trendLines ??= [.. Readings.Select((r, i) => new TrendLine(
        r.History,
        SkinManager.Brush(Spec.Accent is { } accent && i == 0 ? $"Skin.Series.{SectionColours.NormalizeAccent(accent)}"
            : i == 0 ? "Skin.Line"
            : i == 1 ? "Skin.Line.Second"
            : $"Skin.Series.{ChartColours[i % ChartColours.Length]}"),
        IsDashed: i % 2 == 1,
        r.Name,
        v => r.Bar.Format(v)))];

    private IReadOnlyList<TrendLine>? _trendLines;

    /// <summary>One line needs no name beside the tile's title, unless others are gone: then it isn't plain which one is left.</summary>
    public bool HasLegend => Readings.Count > 1 || !HasTitle || (MissingCount > 0 && Readings.Count > 0);

    /// <summary>The scale of a chart with several readings: the one that reaches highest (<see cref="ReadingScale.Together"/>); null while one has none.</summary>
    public ReadingScale? ChartScale
    {
        get
        {
            if (!_followsScales)
            {
                _followsScales = true;
                foreach (var reading in Readings)
                {
                    reading.Bar.PropertyChanged += OnScaleChanged; // it goes with the tile
                }
            }

            return _chartScale ??= ReadingScale.Together([.. Readings.Select(r => r.Bar.Scale)]);
        }
    }

    private bool _followsScales;

    /// <summary>A clock's or transfer rate's 100 % was learned: another reading may reach highest now.</summary>
    private void OnScaleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReadingBar.Minimum) or nameof(ReadingBar.Maximum)
            or nameof(ReadingBar.MinimumText) or nameof(ReadingBar.MaximumText)) // the texts also for a new unit
        {
            _chartScale = null;
            OnPropertyChanged(nameof(ChartScale));
        }
    }

    private ReadingScale? _chartScale;

    /// <summary>" °C" after a chart's title, when all its readings share it.</summary>
    public string ChartUnit
    {
        get
        {
            var units = Readings.Where(r => r.Sensor.Kind != SensorKind.Throughput)
                .Select(r => r.Bar.Format(0)).Select(t => t.IndexOf(' ', StringComparison.Ordinal) is >= 0 and var at ? t[at..] : "").Distinct().ToList();
            return units.Count == 1 && Readings.All(r => r.Sensor.Kind != SensorKind.Throughput) ? units[0] : "";
        }
    }

    /// <summary>The tile's frame around its content, from the skin's card.</summary>
    private static double FrameHeight
    {
        get
        {
            static Thickness Of(string key) => Application.Current?.TryFindResource(key) is Thickness t ? t : default;
            var (padding, border) = (Of("Skin.Card.Padding"), Of("Skin.Card.BorderThickness"));
            return padding.Top + padding.Bottom + border.Top + border.Bottom;
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        switch (e.PropertyName)
        {
            case nameof(IsWaiting):
                OnPropertyChanged(nameof(NeedsRepair));
                OnPropertyChanged(nameof(ListRowHeight));
                break;
            case nameof(MissingRows):
                OnPropertyChanged(nameof(ListRows));
                break;
            case nameof(State):
                OnPropertyChanged(nameof(HasNoValue));
                OnPropertyChanged(nameof(WaitsInOneLine));
                OnPropertyChanged(nameof(StateWord));
                OnPropertyChanged(nameof(StateLine));
                OnPropertyChanged(nameof(SinceLine));
                OnPropertyChanged(nameof(IsQuiet));
                OnPropertyChanged(nameof(OffersDevice));
                break;
            case nameof(ColSpan):
                OnPropertyChanged(nameof(IsNarrow));
                OnPropertyChanged(nameof(RowLabelWidth));
                break;
            case nameof(RowSpan):
                OnPropertyChanged(nameof(IsShort));
                OnPropertyChanged(nameof(IsVeryShort));
                OnPropertyChanged(nameof(ListRowHeight));
                break;
            case nameof(HeroSize):
                OnPropertyChanged(nameof(UnitSize));
                OnPropertyChanged(nameof(HeroMargin));
                OnPropertyChanged(nameof(ContentMargin));
                break;
            case nameof(Row):
                OnPropertyChanged(nameof(IsTopRow));
                break;
            case nameof(Col):
                OnPropertyChanged(nameof(IsRightHalf));
                break;
        }
    }
}
