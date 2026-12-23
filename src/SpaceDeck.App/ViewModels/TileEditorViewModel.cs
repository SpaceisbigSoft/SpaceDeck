using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Services.Media;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.ViewModels;

/// <summary>A widget the user can pick in the tile editor.</summary>
public sealed record WidgetChoice(WidgetType Type, string Name, string Description);

/// <summary>A labelled option for combo boxes (null value = "automatic").</summary>
public sealed record Option<T>(string Label, T Value);

/// <summary>
/// A section row in the tile editor: shown or hidden, the automatic name and the user's (blank = automatic), and
/// whether it shows as a bar with or without its number after it.
/// </summary>
public sealed partial class RowNameChoice : ObservableObject
{
    [ObservableProperty]
    private string _custom = "";

    [ObservableProperty]
    private bool _isShown = true;

    [ObservableProperty]
    private bool _isBar;

    [ObservableProperty]
    private bool _showNumber;

    /// <param name="barHint">Why the row can't be a bar (the tooltip of its disabled Bar tick); null when it can.</param>
    public RowNameChoice(string automatic, string custom, bool isShown, string? barHint = null, bool isBar = false, bool showNumber = false)
    {
        Automatic = automatic;
        BarHint = barHint;
        Custom = custom;
        IsShown = isShown;
        IsBar = barHint is null && isBar;
        ShowNumber = showNumber; // after IsBar, whose tick also ticks the number
    }

    public string Automatic { get; }

    /// <summary>Why the row can't be a bar (more than one value, or a heading); null when it can.</summary>
    public string? BarHint { get; }

    public bool CanBeBar => BarHint is null;

    // A row whose bar is newly ticked starts with its number after the bar.
    partial void OnIsBarChanged(bool value)
    {
        if (value)
        {
            ShowNumber = true;
        }
    }
}

/// <summary>A sensor row in the tile editor's picker.</summary>
public sealed partial class SensorPickRow : ObservableObject
{
    [ObservableProperty]
    private bool _isChosen;

    public SensorPickRow(SensorItem sensor) => Sensor = sensor;

    public SensorItem Sensor { get; }
}

/// <summary>
/// Backs the add/edit tile dialog: choose a widget, choose its sensor(s), then optional settings
/// (title, scale, decimals, thresholds, color, time window).
/// </summary>
public sealed partial class TileEditorViewModel : ObservableObject
{
    private readonly SensorStore _store;
    private readonly TileSpec? _existing;
    private readonly Dictionary<string, SensorPickRow> _rows;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMultiSensor), nameof(NeedsSensors), nameof(IsLabel), nameof(HasTimeWindow), nameof(HasScale), nameof(HasNumberSettings), nameof(SensorHint), nameof(HasTemplate), nameof(HasMetric), nameof(HasSection), nameof(IsImage), nameof(ColorCaption))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private WidgetChoice _widget = null!;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _category = "All";

    [ObservableProperty]
    private bool _showTitle = true;

    [ObservableProperty]
    private string _titleText = "";

    [ObservableProperty]
    private string _labelText = "";

    [ObservableProperty]
    private Option<int> _window = null!;

    [ObservableProperty]
    private string _scaleMinText = "";

    [ObservableProperty]
    private string _scaleMaxText = "";

    [ObservableProperty]
    private Option<int?> _decimals = null!;

    [ObservableProperty]
    private string _warningText = "";

    [ObservableProperty]
    private string _criticalText = "";

    [ObservableProperty]
    private Option<int?> _accent = null!;

    [ObservableProperty]
    private bool _showMinMax = true;

    [ObservableProperty]
    private Option<string> _metric = null!;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private Option<string> _sectionKind = null!;

    [ObservableProperty]
    private IReadOnlyList<Option<string?>> _sectionHardwareOptions = [];

    [ObservableProperty]
    private Option<string?>? _sectionHardware;

    [ObservableProperty]
    private ObservableCollection<SectionOptionChoice> _sectionOptions = [];

    [ObservableProperty]
    private IReadOnlyList<RowNameChoice> _rowNames = [];

    [ObservableProperty]
    private Option<string> _barStyle = SectionBarChoices.Style(SectionBars.Steps5);

    [ObservableProperty]
    private Option<string> _fanNumbers = SectionBarChoices.FanNumber(SectionBars.Rpm);

    /// <summary>How a section's bars show they are near their maximum (<see cref="SectionColours.NearMax"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNearMaxThresholds))]
    private Option<string> _nearMax = SectionBarChoices.NearMax(null);

    /// <summary>The percent of a bar from which it turns amber (<see cref="SectionColours.NearMaxWarn"/>); blank = 80.</summary>
    [ObservableProperty]
    private string _nearMaxWarnText = SectionColours.DefaultWarnPercent.ToString(CultureInfo.CurrentCulture);

    /// <summary>The percent of a bar from which it turns red (<see cref="SectionColours.NearMaxCritical"/>); blank = 90.</summary>
    [ObservableProperty]
    private string _nearMaxCriticalText = SectionColours.DefaultCriticalPercent.ToString(CultureInfo.CurrentCulture);

    /// <summary>The colour of a section's numbers (<see cref="SectionColours.TextColor"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnTextColor))]
    private Option<string> _textColor = SectionBarChoices.TextColor(null);

    /// <summary>With "a colour of its own": which one (<see cref="SectionColours.TextAccent"/>).</summary>
    [ObservableProperty]
    private Option<int?> _textAccent = null!;

    /// <summary>A picture tile's file (SpaceDeck's own copy), or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MediaText))]
    private string? _mediaPath;

    [ObservableProperty]
    private Option<ImageFit> _mediaFit = null!;

    [ObservableProperty]
    private Option<double> _mediaOpacity = null!;

    private readonly Func<string?>? _pickPicture;

    /// <summary>A chosen picture is being copied (off the UI thread): the tile can't be saved until it is.</summary>
    private bool _importing;

    /// <summary>A section's bar styles (one for every bar in the section).</summary>
    public IReadOnlyList<Option<string>> BarStyles => SectionBarChoices.Styles;

    /// <summary>A section's fan numbers: RPM or percent of the fan's maximum (with or without bars).</summary>
    public IReadOnlyList<Option<string>> FanNumberChoices => SectionBarChoices.FanNumbers;

    public IReadOnlyList<Option<string>> NearMaxChoices => SectionBarChoices.NearMaxModes;

    public IReadOnlyList<Option<string>> TextColorChoices => SectionBarChoices.TextColors;

    /// <summary>The colours a section's numbers can have of their own (the skin's six series colours).</summary>
    public IReadOnlyList<Option<int?>> TextAccentOptions => [.. AccentOptions.Where(a => a.Value is not null)];

    public bool HasOwnTextColor => TextColor.Value == SectionColours.Own;

    /// <summary>The amber and red thresholds show only while near-maximum colours are on.</summary>
    public bool HasNearMaxThresholds => NearMax.Value != SectionColours.Off;

    /// <summary>A section's Color colours only its bars, so it is called "Bar colour" there.</summary>
    public string ColorCaption => HasSection ? "Bar colour" : "Color";

    /// <summary>Row renames typed so far, kept while options change (automatic name → custom name).</summary>
    private readonly Dictionary<string, string> _labelEdits = new(StringComparer.Ordinal);

    /// <summary>Rows switched off (hidden), kept while options change.</summary>
    private readonly HashSet<string> _hiddenEdits = new(StringComparer.Ordinal);

    /// <summary>Rows shown as a bar, kept while options change.</summary>
    private readonly HashSet<string> _barEdits = new(StringComparer.Ordinal);

    /// <summary>Bar rows with their number after the bar, kept while options change.</summary>
    private readonly HashSet<string> _barNumberEdits = new(StringComparer.Ordinal);

    /// <param name="pickPicture">Asks for a picture or GIF file (an open-file dialog); null offers none.</param>
    public TileEditorViewModel(SensorStore store, TileSpec? existing, Func<string?>? pickPicture = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _existing = existing;
        _pickPicture = pickPicture;
        MediaFit = MediaFits[0];
        MediaOpacity = Opacities[0];

        _rows = store.Sensors.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => new SensorPickRow(g.First()));
        Rows = [.. store.Sensors.Select(s => _rows[s.Id])];
        var view = new ListCollectionView(Rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription("Sensor.GroupName"));
        view.Filter = Matches;
        View = view;

        Widget = Widgets[0];
        Window = Windows[1];
        Decimals = DecimalOptions[0];
        Accent = AccentOptions[0];
        TextAccent = TextAccentOptions[0];
        Metric = Metrics[0];
        SectionKind = SectionKinds[0];

        if (existing is not null)
        {
            Load(existing);
            View.Refresh(); // chosen rows stay visible even if they're normally hidden
        }
    }

    public bool IsEdit => _existing is not null;

    public string WindowTitle => IsEdit ? "Tile settings" : "Add tile";

    public string SaveText => IsEdit ? "Save" : "Add tile";

    public IReadOnlyList<WidgetChoice> Widgets { get; } =
    [
        new(WidgetType.BigNumber, "Big number", "One reading, large, with a scale bar and min/max."),
        new(WidgetType.Gauge, "Gauge", "A ring gauge with the reading in the middle."),
        new(WidgetType.Bar, "Bar", "Compact: name, reading and a bar on two lines."),
        new(WidgetType.Sparkline, "Number + trend", "A reading with its recent trend line."),
        new(WidgetType.Chart, "Chart", "History of one or more sensors over time."),
        new(WidgetType.List, "Sensor list", "Several sensors as rows with values and thin bars."),
        new(WidgetType.Rails, "Voltage rails", "Rails with their ATX ±5 % tolerance band."),
        new(WidgetType.Fans, "Fans & pump", "RPM with the duty FanControl is applying."),
        new(WidgetType.Label, "Label", "A section header or note."),
        new(WidgetType.FanProfiles, "Fan profiles", "Buttons that switch FanControl configs."),
        new(WidgetType.CoreMap, "Core map", "Every CPU core/thread as a colored cell: load, temperature or clock."),
        new(WidgetType.Text, "Text line", "Several values in one line, e.g. \"CPU 54 °C · GPU 61 °C\"."),
        new(WidgetType.Throughput, "Network & disk", "Transfer rates of network adapters and drives."),
        new(WidgetType.Clock, "Clock", "Time and date."),
        new(WidgetType.Uptime, "Uptime", "How long Windows has been running."),
        new(WidgetType.Section, "Hardware section", "CPU, GPU, RAM, drives… as aligned rows of readings, sidebar style (per-core clocks and temperatures)."),
        new(WidgetType.Image, "Picture or GIF", "A picture or an animated GIF, filling the tile or fitted inside it. Animates on a cooler screen too."),
    ];

    public bool IsImage => Widget.Type == WidgetType.Image;

    public string MediaText => MediaPath is null ? "No picture chosen" : Path.GetFileName(MediaPath);

    public IReadOnlyList<Option<ImageFit>> MediaFits { get; } =
        [new("Fill the tile (crop the edges)", ImageFit.Fill), new("Fit inside the tile", ImageFit.Fit)];

    public IReadOnlyList<Option<double>> Opacities { get; } =
        [new("100 %", 1.0), new("80 %", 0.8), new("60 %", 0.6), new("40 %", 0.4), new("20 %", 0.2)];

    /// <summary>"Choose…" for a picture tile. The copy is made off the UI thread (the button is off meanwhile).</summary>
    [RelayCommand]
    private async Task ChooseMediaAsync()
    {
        if (_pickPicture?.Invoke() is not { } path)
        {
            return;
        }

        if (!MediaFiles.IsImage(path))
        {
            Error = "Choose a picture (PNG, JPEG, BMP, TIFF) or a GIF.";
            return;
        }

        _importing = true;
        SaveCommand.NotifyCanExecuteChanged();
        try
        {
            MediaPath = await Task.Run(() => MediaLibrary.Import(path));
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Error = $"Couldn't use that picture: {ex.Message}";
        }
        finally
        {
            _importing = false;
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>The saved section's device while it isn't there (its own entry in <see cref="SectionHardwareOptions"/>).</summary>
    private Option<string?>? _missingDevice;

    public bool HasSection => Widget.Type == WidgetType.Section;

    public IReadOnlyList<Option<string>> SectionKinds { get; } = [.. Sections.Kinds.Select(k => new Option<string>(k.Title, k.Key))];

    partial void OnSectionKindChanged(Option<string> value)
    {
        var kind = Sections.Find(value?.Value) ?? Sections.Cpu;
        SectionOptions = SectionOptionChoice.For(kind, null);
        var options = Sections.Devices(kind.Key, _store.Sensors);
        _missingDevice = null;
        SectionHardwareOptions = options;
        SectionHardware = options[0];
    }

    partial void OnSectionHardwareChanged(Option<string?>? value) => RefreshRowNames();

    partial void OnSectionOptionsChanged(ObservableCollection<SectionOptionChoice> value)
    {
        foreach (var option in value)
        {
            option.PropertyChanged += (_, _) => RefreshRowNames();
        }

        RefreshRowNames();
    }

    /// <summary>Lists the rows the section would show now, so each can be hidden, renamed or made a bar.</summary>
    private void RefreshRowNames()
    {
        RememberRowEdits();

        if (!HasSection)
        {
            RowNames = [];
            return;
        }

        var preview = new TileSpec
        {
            Type = WidgetType.Section,
            Section = SectionKind?.Value,
            // A missing device has no rows to list: the main one's stand in, so they can still be hidden, named or made bars.
            Hardware = SectionHardware == _missingDevice ? null : SectionHardware?.Value,
            Rows = SectionOptions.Where(o => o.IsChecked).Select(o => o.Key).ToList(),
        };
        // Rows that share an automatic name (each drive's "Temperature") share their choices.
        RowNames = [.. Sections.Plan(preview, _store.Sensors, includeHidden: true).Rows
            .GroupBy(r => r.Key, StringComparer.Ordinal)
            .Select(rows => new RowNameChoice(rows.Key, _labelEdits.GetValueOrDefault(rows.Key, ""), !_hiddenEdits.Contains(rows.Key),
                BarHint(rows), _barEdits.Contains(rows.Key), _barNumberEdits.Contains(rows.Key)))];
    }

    /// <summary>Why rows can't be a bar (only a row with one value can); null when they can.</summary>
    private static string? BarHint(IEnumerable<SectionRowPlan> rows) =>
        rows.Any(r => r.IsHeading) ? "Headings have no value to show as a bar"
        : rows.All(r => r.Values.Count(v => v is not null) == 1) ? null
        : "Rows with more than one value show numbers";

    private void RememberRowEdits()
    {
        foreach (var row in RowNames)
        {
            _labelEdits[row.Automatic] = row.Custom;
            Remember(_hiddenEdits, row.Automatic, !row.IsShown);

            // A row that can't be a bar right now (another column switched on) keeps its earlier choice.
            if (row.CanBeBar)
            {
                Remember(_barEdits, row.Automatic, row.IsBar);
                Remember(_barNumberEdits, row.Automatic, row.IsBar && row.ShowNumber);
            }
        }
    }

    private static void Remember(HashSet<string> set, string key, bool on)
    {
        if (on)
        {
            set.Add(key);
        }
        else
        {
            set.Remove(key);
        }
    }

    private List<string>? CollectHidden()
    {
        RememberRowEdits();
        return _hiddenEdits.Count > 0 ? _hiddenEdits.Order(StringComparer.Ordinal).ToList() : null;
    }

    /// <summary>Every row shown as a bar (an empty list rather than null, so the rows decide and not the old kind settings).</summary>
    private List<string> CollectBarRows()
    {
        RememberRowEdits();
        return [.. _barEdits.Order(StringComparer.Ordinal)];
    }

    private List<string>? CollectBarNumberRows()
    {
        RememberRowEdits();
        var rows = _barNumberEdits.Where(_barEdits.Contains).Order(StringComparer.Ordinal).ToList();
        return rows.Count > 0 ? rows : null;
    }

    /// <summary>
    /// The saved section's bar rows: its own list, or for a section saved before rows chose for themselves, the rows
    /// its kind settings showed as bars (so it looks the same in the editor as on screen).
    /// </summary>
    private void LoadBarRows(TileSpec spec)
    {
        if (spec.BarRows is { } barRows)
        {
            _barEdits.UnionWith(barRows);
            _barNumberEdits.UnionWith(spec.BarNumberRows ?? []);
            return;
        }

        var shown = spec;
        if (Sections.IsGone(spec, _store.Sensors, _store.Customizations.FirstHardware, out _))
        {
            shown = spec.Clone(); // its device is gone: go by the main one's rows, or saving would lose the bars
            shown.Hardware = null;
        }

        foreach (var row in Sections.Plan(shown, _store.Sensors, includeHidden: true).Rows)
        {
            if (!row.IsHeading && row.Values.OfType<SensorItem>().ToList() is [var value]
                && SectionBars.RowBar(spec, row.Key, value.Kind, row.Total is not null) is { } bar)
            {
                _barEdits.Add(row.Key);
                if (bar.ShowNumber)
                {
                    _barNumberEdits.Add(row.Key);
                }
            }
        }
    }

    private Dictionary<string, string>? CollectLabels()
    {
        RememberRowEdits();

        var labels = _labelEdits
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && kv.Value.Trim() != kv.Key)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Trim(), StringComparer.Ordinal);
        return labels.Count > 0 ? labels : null;
    }

    public IReadOnlyList<string> Categories { get; } = ["All", "Temperatures", "Voltages", "Fans", "Power", "Clocks", "Load", "Data"];

    public IReadOnlyList<Option<int>> Windows { get; } =
        [new("1 min", 60), new("5 min", 300), new("15 min", 900), new("1 hour", 3600)];

    public IReadOnlyList<Option<int?>> DecimalOptions { get; } =
        [new("Automatic", null), new("0", 0), new("1", 1), new("2", 2), new("3", 3)];

    public IReadOnlyList<Option<int?>> AccentOptions { get; } =
        [new("Ink (default)", null), new("Color 1", 0), new("Color 2", 1), new("Color 3", 2), new("Color 4", 3), new("Color 5", 4), new("Color 6", 5)];

    public ObservableCollection<SensorPickRow> Rows { get; }

    public ICollectionView View { get; }

    /// <summary>Chosen sensors, in the order they were picked.</summary>
    public ObservableCollection<SensorItem> Chosen { get; } = [];

    public bool IsMultiSensor => TileSpec.IsMultiSensor(Widget.Type);

    public bool NeedsSensors => !TileSpec.NeedsNoSensor(Widget.Type);

    public bool IsLabel => Widget.Type == WidgetType.Label;

    public bool HasTemplate => Widget.Type == WidgetType.Text;

    public bool HasMetric => Widget.Type == WidgetType.CoreMap;

    public IReadOnlyList<Option<string>> Metrics { get; } = [.. CoreMap.Metrics.Select(m => new Option<string>(m.Label, m.Key))];

    public bool HasTimeWindow => Widget.Type is WidgetType.Chart or WidgetType.Sparkline;

    public bool HasScale => Widget.Type is WidgetType.BigNumber or WidgetType.Gauge or WidgetType.Bar or WidgetType.Sparkline or WidgetType.List;

    public bool HasNumberSettings => Widget.Type is WidgetType.BigNumber or WidgetType.Gauge or WidgetType.Bar or WidgetType.Sparkline or WidgetType.List;

    public string SensorHint => IsMultiSensor ? "Click sensors to add or remove them." : "Click a sensor to choose it.";

    /// <summary>Thresholds and scale limits are typed in the unit shown (°F when the app shows °F).</summary>
    public string ThresholdUnit => Chosen.FirstOrDefault() is { } s ? UnitOf(s) : "";

    private bool ConvertsToFahrenheit =>
        Chosen.FirstOrDefault()?.Kind == SensorKind.Temperature && _store.Display.TemperatureUnit == TemperatureUnit.Fahrenheit;

    /// <summary>Set by the dialog when Save succeeds.</summary>
    public TileSpec? Result { get; private set; }

    public event Action? RequestClose;

    partial void OnSearchTextChanged(string value) => View.Refresh();

    partial void OnCategoryChanged(string value) => View.Refresh();

    partial void OnWidgetChanged(WidgetChoice value)
    {
        RefreshRowNames();

        // Single-sensor widgets keep only the first choice.
        while (!IsMultiSensor && Chosen.Count > 1)
        {
            Unchoose(Chosen[^1]);
        }
    }

    [RelayCommand]
    private void Pick(SensorPickRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (row.IsChosen)
        {
            Unchoose(row.Sensor);
            return;
        }

        if (!IsMultiSensor)
        {
            foreach (var other in Chosen.ToList())
            {
                Unchoose(other);
            }
        }

        row.IsChosen = true;
        Chosen.Add(row.Sensor);
        AfterChosenChanged();
    }

    [RelayCommand]
    private void Remove(SensorItem? sensor)
    {
        if (sensor is not null)
        {
            Unchoose(sensor);
        }
    }

    // Sensors that exist in the saved tile but aren't present right now still count (they're kept on save).
    private bool CanSave() => !_importing && (!NeedsSensors || Chosen.Count > 0 || (_existing?.Sensors.Any(IsAway) ?? false));

    /// <summary>A saved sensor that isn't there now, or whose id belongs to another device.</summary>
    private bool IsAway(string id) => !_rows.ContainsKey(id) || _taken.Contains(id);

    /// <summary>Saved sensors whose processor or graphics card is gone although another one has their ids.</summary>
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    /// <summary>The saved sensors by the ids they have now (a card found at another index has new ones).</summary>
    private List<string> _saved = [];

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (!TryNumber(ScaleMinText, "Scale minimum", out var scaleMin)
            || !TryNumber(ScaleMaxText, "Scale maximum", out var scaleMax)
            || !TryNumber(WarningText, "Warning", out var warning)
            || !TryNumber(CriticalText, "Critical", out var critical))
        {
            return;
        }

        int? nearMaxWarn = null;
        int? nearMaxCritical = null;
        if (HasSection && HasNearMaxThresholds && !TryNearMaxThresholds(out nearMaxWarn, out nearMaxCritical))
        {
            return;
        }

        if (scaleMin is { } lo && scaleMax is { } hi && hi <= lo)
        {
            Error = "Scale maximum must be above the minimum.";
            return;
        }

        // Both are "at or above" limits; a critical below the warning would skip the warning color entirely.
        if (warning is { } warn && critical is { } crit && crit < warn)
        {
            Error = "Critical must be at or above the warning value.";
            return;
        }

        var spec = new TileSpec
        {
            Type = Widget.Type,
            Title = !ShowTitle ? "" : string.IsNullOrWhiteSpace(TitleText) ? null : TitleText.Trim(),
            Text = (IsLabel || HasTemplate) && !string.IsNullOrWhiteSpace(LabelText) ? LabelText.Trim() : null,
            Metric = HasMetric ? Metric.Value : null,
            Section = HasSection ? SectionKind.Value : null,
            Hardware = HasSection ? SectionHardware?.Value : null,
            HardwareName = !HasSection ? null : SectionHardware is { } device && device == _missingDevice ? _existing?.HardwareName : Sections.DeviceName(SectionHardware?.Value, _store.Sensors),
            Rows = HasSection ? SectionOptions.Where(o => o.IsChecked).Select(o => o.Key).ToList() : null,
            Labels = HasSection ? CollectLabels() : null,
            HiddenRows = HasSection ? CollectHidden() : null,
            WindowSeconds = Window.Value,
            ScaleMin = ToCelsius(scaleMin),
            ScaleMax = ToCelsius(scaleMax),
            Decimals = Decimals.Value,
            Warning = ToCelsius(warning),
            Critical = ToCelsius(critical),
            Accent = Accent.Value,
            ShowMinMax = ShowMinMax,
            Media = IsImage ? MediaPath : null,
            Fit = IsImage ? MediaFit.Value : null,
            Opacity = IsImage && MediaOpacity.Value < 1 ? MediaOpacity.Value : null,
        };

        if (NeedsSensors)
        {
            // Sensors that aren't present right now (editing while a device is unplugged) keep their place: a text tile
            // numbers them, {1}, {2}… A single-sensor tile shows the chosen one, else the one it had.
            var saved = _saved;
            spec.Sensors = IsMultiSensor
                ? KeptOrder.MergeKept(saved, [.. Chosen.Select(s => s.Id)], id => !IsAway(id))
                : [.. Chosen.Select(s => s.Id).Concat(saved.Where(IsAway)).Take(1)];
        }

        if (NeedsSensors)
        {
            spec.SensorDevices = IsMultiSensor ? _existing?.SensorDevices : null; // of those that are still missing
            TileDevices.Remember(spec, Chosen);
            if (TileDevices.IsSingleSensor(spec.Type) && Chosen.Count == 0)
            {
                spec.HardwareName = _existing?.HardwareName;
            }
        }

        if (HasSection)
        {
            // Rows choose their own bars: the kind settings of older sections are cleared, the style and fan numbers kept.
            (SectionBars.Default with { Style = BarStyle.Value, FanNumbers = FanNumbers.Value }).ApplyTo(spec);
            // Hidden (near maximum off), the thresholds stay as they were saved.
            var (nearWarn, nearCritical) = HasNearMaxThresholds
                ? SectionColours.NormalizeThresholds(nearMaxWarn, nearMaxCritical)
                : SectionColours.NormalizeThresholds(_existing?.NearMaxWarn, _existing?.NearMaxCritical);
            new SectionColours(NearMax.Value, TextColor.Value, TextAccent.Value ?? 0, nearWarn, nearCritical).ApplyTo(spec);
            spec.BarRows = CollectBarRows();
            spec.BarNumberRows = CollectBarNumberRows();
        }

        if (spec.Type == WidgetType.Label && spec.Title is null && spec.Text is null)
        {
            spec.Title = "Section";
        }

        Result = spec;
        RequestClose?.Invoke();
    }

    private void Load(TileSpec spec)
    {
        Widget = Widgets.FirstOrDefault(w => w.Type == spec.Type) ?? Widgets[0];
        foreach (var saved in TileSpec.NeedsNoSensor(spec.Type) ? [] : TileDevices.IsSingleSensor(spec.Type) ? spec.Sensors.Take(1) : spec.Sensors)
        {
            var shown = TileDevices.SensorFor(spec, saved, _store);
            _saved.Add(shown?.Id ?? saved);
            if (shown is null)
            {
                _taken.Add(saved);
            }
            else if (_rows.TryGetValue(shown.Id, out var row) && !row.IsChosen)
            {
                row.IsChosen = true;
                Chosen.Add(row.Sensor);
            }
        }

        ShowTitle = spec.Title != "";
        TitleText = spec.Title ?? "";
        LabelText = spec.Text ?? "";
        Window = Windows.FirstOrDefault(w => w.Value == spec.WindowSeconds) ?? Windows[1];
        ScaleMinText = Format(FromCelsius(spec.ScaleMin));
        ScaleMaxText = Format(FromCelsius(spec.ScaleMax));
        Decimals = DecimalOptions.FirstOrDefault(d => d.Value == spec.Decimals) ?? DecimalOptions[0];
        WarningText = Format(FromCelsius(spec.Warning));
        CriticalText = Format(FromCelsius(spec.Critical));
        Accent = AccentOptions.FirstOrDefault(a => a.Value == spec.Accent) ?? AccentOptions[0];
        ShowMinMax = spec.ShowMinMax;
        Metric = Metrics.FirstOrDefault(m => m.Value == spec.Metric) ?? Metrics[0];
        MediaPath = spec.Media;
        MediaFit = MediaFits.FirstOrDefault(f => f.Value == (spec.Fit ?? ImageFit.Fill)) ?? MediaFits[0];
        MediaOpacity = Opacities.MinBy(o => Math.Abs(o.Value - (spec.Opacity ?? 1))) ?? Opacities[0];
        if (spec.Type == WidgetType.Section)
        {
            // Setting Widget above listed the default section's rows; drop them so remembering their edits can't
            // overwrite the saved ones below.
            RowNames = [];
            foreach (var key in spec.HiddenRows ?? Enumerable.Empty<string>())
            {
                _hiddenEdits.Add(key);
            }

            if (spec.Labels is { } savedLabels)
            {
                foreach (var (automatic, custom) in savedLabels)
                {
                    _labelEdits[automatic] = custom;
                }
            }

            LoadBarRows(spec);
            SectionKind = SectionKinds.FirstOrDefault(k => k.Value == spec.Section) ?? SectionKinds[0];
            var bars = SectionBars.Of(spec);
            BarStyle = SectionBarChoices.Style(bars.Style);
            FanNumbers = SectionBarChoices.FanNumber(bars.FanNumbers);
            var colours = SectionColours.Of(spec);
            NearMax = SectionBarChoices.NearMax(colours.NearMax);
            TextColor = SectionBarChoices.TextColor(colours.TextColor);
            TextAccent = TextAccentOptions.FirstOrDefault(a => a.Value == colours.TextAccent) ?? TextAccentOptions[0];
            NearMaxWarnText = colours.NearMaxWarn.ToString(CultureInfo.CurrentCulture);
            NearMaxCriticalText = colours.NearMaxCritical.ToString(CultureInfo.CurrentCulture);
            SectionOptions = SectionOptionChoice.For(Sections.Find(spec.Section) ?? Sections.Cpu, spec.Rows);
            if (Sections.IsGone(spec, _store.Sensors, _store.Customizations.FirstHardware, out var missingName))
            {
                // Not there right now: keep it rather than silently switching to the main one.
                _missingDevice = new Option<string?>($"{(missingName is null ? "Saved hardware" : DisplayNames.Short(missingName))} ({TileDevices.NotFoundNote})", spec.Hardware);
                SectionHardwareOptions = [.. SectionHardwareOptions, _missingDevice];
                SectionHardware = _missingDevice;
            }
            else
            {
                var device = Sections.DeviceId(spec, _store.Sensors, _store.Customizations.FirstHardware);
                SectionHardware = SectionHardwareOptions.FirstOrDefault(h => h.Value == device) ?? SectionHardwareOptions[0];
            }
        }

        OnPropertyChanged(nameof(ThresholdUnit));
    }

    private void Unchoose(SensorItem sensor)
    {
        if (_rows.TryGetValue(sensor.Id, out var row))
        {
            row.IsChosen = false;
        }

        Chosen.Remove(sensor);
        AfterChosenChanged();
    }

    private void AfterChosenChanged()
    {
        Error = null;
        OnPropertyChanged(nameof(ThresholdUnit));
        SaveCommand.NotifyCanExecuteChanged();
    }

    private bool Matches(object obj)
    {
        if (obj is not SensorPickRow row)
        {
            return false;
        }

        var item = row.Sensor;
        if (row.IsChosen)
        {
            return true; // chosen sensors stay visible so they can be removed
        }

        if (item.IsHidden)
        {
            return false;
        }

        if (!SensorsViewModel.InCategory(item.Kind, Category))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
        {
            return !item.IsAdvanced;
        }

        return SensorsViewModel.MatchesSearch(item, SearchText);
    }

    private bool TryNumber(string text, string what, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed) && double.IsFinite(parsed))
        {
            value = parsed;
            return true;
        }

        Error = $"{what} isn't a number.";
        return false;
    }

    /// <summary>
    /// Reads the near-maximum thresholds: whole percents within 1–100, blank for the default (80 / 90), red above amber.
    /// </summary>
    private bool TryNearMaxThresholds(out int? warn, out int? critical)
    {
        critical = null;
        if (!TryPercent(NearMaxWarnText, "Amber from", out warn) || !TryPercent(NearMaxCriticalText, "Red from", out critical))
        {
            return false;
        }

        if ((critical ?? SectionColours.DefaultCriticalPercent) <= (warn ?? SectionColours.DefaultWarnPercent))
        {
            Error = "Red must start above amber.";
            return false;
        }

        return true;
    }

    private bool TryPercent(string text, string what, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (int.TryParse(text.Trim().TrimEnd('%').TrimEnd(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var parsed) && parsed is >= 1 and <= 100)
        {
            value = parsed;
            return true;
        }

        Error = $"{what} must be a whole number from 1 to 100.";
        return false;
    }

    private double? ToCelsius(double? shown) => shown is { } v && ConvertsToFahrenheit ? (v - 32) * 5 / 9 : shown;

    private double? FromCelsius(double? celsius) => celsius is { } v && ConvertsToFahrenheit ? (v * 9 / 5) + 32 : celsius;

    private static string Format(double? value) => value?.ToString("0.###", CultureInfo.CurrentCulture) ?? "";

    private string UnitOf(SensorItem sensor)
    {
        var text = UnitFormatter.Format(sensor.Kind, 0f, _store.Display.TemperatureUnit);
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? "" : text[(space + 1)..];
    }
}
