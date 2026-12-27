using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Services.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Alerts;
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
    [NotifyPropertyChangedFor(nameof(IsMultiSensor), nameof(HasDevice), nameof(HasTitle), nameof(HasColour), nameof(NeedsSensors), nameof(IsLabel), nameof(HasTimeWindow), nameof(HasScale), nameof(HasNumberSettings), nameof(SensorHint), nameof(HasTemplate), nameof(HasMetric), nameof(HasSection), nameof(IsImage), nameof(ColorCaption))]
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
    private bool _showMinMax = true;

    [ObservableProperty]
    private Option<string> _metric = null!;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private Option<string> _sectionKind = null!;

    /// <summary>Rows, or a group with big numbers (<see cref="SectionLayouts"/>). Only the new look offers it; the classic one keeps it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPart), nameof(HasBarStyles))]
    private Option<string?> _sectionLayout = null!;

    [ObservableProperty]
    private IReadOnlyList<Option<string?>> _sectionHardwareOptions = [];

    [ObservableProperty]
    private Option<string?>? _sectionHardware;

    [ObservableProperty]
    private ObservableCollection<SectionOptionChoice> _sectionOptions = [];

    /// <summary>A device tile's device; null while the PC's devices aren't known.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private Option<string?>? _device;

    /// <summary>A section's bars and number colours, and any tile's colour.</summary>
    public BarChoicesViewModel Bars { get; } = new();

    /// <summary>A section's rows: hidden, renamed, shown as a bar.</summary>
    public SectionRowChoices RowChoices { get; }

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

    /// <summary>A section's Color colours only its bars, so it is called "Bar color" there.</summary>
    public string ColorCaption => HasSection ? "Bar color" : "Color";

    /// <param name="pickPicture">Asks for a picture or GIF file (an open-file dialog); null offers none.</param>
    /// <param name="shownDevices">The devices that have a tile on the dashboard: a new tile starts with one that hasn't.</param>
    public TileEditorViewModel(SensorStore store, TileSpec? existing, Func<string?>? pickPicture = null, IReadOnlyCollection<string>? shownDevices = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _existing = existing;
        _pickPicture = pickPicture;
        RowChoices = new SectionRowChoices(store);
        MediaFit = MediaFits[0];
        MediaOpacity = Opacities[0];

        _rows = store.Sensors.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => new SensorPickRow(g.First()));
        Rows = [.. store.Sensors.Select(s => _rows[s.Id])];
        var view = new ListCollectionView(Rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription("Sensor.GroupHeading"));
        view.Filter = Matches;
        View = view;

        Widget = Widgets[0];
        Window = Windows[1];
        Decimals = DecimalOptions[0];
        Metric = Metrics[0];
        SectionLayout = Layouts[0];
        SectionKind = SectionKinds[0];
        Devices = DevicesFor(existing);
        Device = existing?.Type == WidgetType.Devices ? Devices.FirstOrDefault(d => d.Value == existing.Hardware)
            : Devices.FirstOrDefault(d => shownDevices?.Contains(d.Value!) != true) ?? Devices.FirstOrDefault();

        if (existing is not null)
        {
            Load(existing);
            View.Refresh(); // chosen rows stay visible even if they're normally hidden
        }
    }

    public bool IsEdit => _existing is not null;

    public string WindowTitle => IsEdit ? LookWords.Pick("Tile settings", "Change tile") : "Add tile";

    public string SaveText => IsEdit ? "Save" : "Add tile";

    public IReadOnlyList<WidgetChoice> Widgets { get; } = SkinManager.NewLook ? NewWidgets : ClassicWidgets;

    private static readonly IReadOnlyList<WidgetChoice> ClassicWidgets =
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
        new(WidgetType.ClosestToLimit, "Closest to limit", "The readings closest to their limits, the closest first."),
        new(WidgetType.ActiveWarnings, "Warnings", "What is past its limit now."),
    ];

    /// <summary>The same kinds in the words the rest of the new look uses.</summary>
    private static readonly IReadOnlyList<WidgetChoice> NewWidgets =
    [
        new(WidgetType.Devices, "Device", "One part of the PC with all its readings, each with a small graph."),
        new(WidgetType.BigNumber, "Big number", "One reading, large, with its scale, peak and low."),
        new(WidgetType.Gauge, "Gauge", "A ring with the reading in the middle."),
        new(WidgetType.Bar, "Bar", "One reading with a bar, in a small tile."),
        new(WidgetType.Sparkline, "Small graph", "One reading and how it went in the last minutes."),
        new(WidgetType.Chart, "Chart", "One or more sensors over time."),
        new(WidgetType.List, "Sensor list", "Several sensors as rows, each with a bar."),
        new(WidgetType.Rails, "Voltages", "How far each voltage is from what it should be."),
        new(WidgetType.Fans, "Fans and pump", "Speeds. A bar ends at the fan’s full speed; point at a row for its duty."),
        new(WidgetType.Label, "Heading or note", "Text to name a group of tiles."),
        new(WidgetType.FanProfiles, "Fan profiles", "Buttons that switch the fan profile."),
        new(WidgetType.CoreMap, "Core map", "Every core as a colored cell: load, temperature or clock."),
        new(WidgetType.Text, "Text line", "Several readings in one line, like “CPU 54 °C · GPU 61 °C”."),
        new(WidgetType.Throughput, "Network and drives", "How fast network adapters and drives transfer."),
        new(WidgetType.Clock, "Clock", "Time and date."),
        new(WidgetType.Uptime, "Uptime", "How long Windows has been running."),
        new(WidgetType.Section, "Hardware section", "One part of the PC: rows as in the sidebar, or a group with big numbers."),
        new(WidgetType.Image, "Picture or GIF", "Fills the tile or fits inside it. A GIF also moves on a cooler screen."),
        new(WidgetType.ClosestToLimit, "Closest to limit", "The readings closest to their limits, the closest first."),
        new(WidgetType.ActiveWarnings, "Warnings", "What is past its limit now."),
    ];

    public bool HasDevice => Widget.Type == WidgetType.Devices;

    /// <summary>A device tile has its device's name, or the heading given to it there.</summary>
    public bool HasTitle => !HasDevice;

    /// <summary>A section's color stands with its other bar choices, a device tile's are chosen for the whole dashboard ("Colors…").</summary>
    public bool HasColour => !HasSection && !HasDevice;

    /// <summary>The parts of this PC as the device tiles name them; one that is gone stays the saved tile's own.</summary>
    public IReadOnlyList<Option<string?>> Devices { get; }

    private readonly Dictionary<string, string> _deviceNames = new(StringComparer.Ordinal);

    private List<Option<string?>> DevicesFor(TileSpec? existing)
    {
        var cards = DeviceCards.Build(DeviceReadings.Of(_store), new TileSpec { Type = WidgetType.Devices });
        List<Option<string?>> devices = [];
        foreach (var card in cards)
        {
            _deviceNames[card.Key] = card.Title;
            var name = card.KindText.Length == 0 ? card.Title : $"{card.Title} ({char.ToLowerInvariant(card.KindText[0])}{card.KindText[1..]})";
            devices.Add(new(name, card.Key));
        }

        if (existing?.Type == WidgetType.Devices && !devices.Any(d => d.Value == existing.Hardware))
        {
            // Null: a tile with all of them, as the first test version made it. It is about to be taken apart.
            var name = existing.Hardware is null ? "All devices" : $"{DisplayNames.Short(existing.HardwareName ?? "Saved device")} (not found)";
            devices.Insert(0, new(name, existing.Hardware));
        }

        return devices;
    }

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

    /// <summary>The classic editor offers the parts it always had; a section of a newer kind keeps its own.</summary>
    public IReadOnlyList<Option<string>> SectionKinds => _sectionKinds ??= [.. Sections.Kinds
        .Where(k => SkinManager.NewLook || k.Key is not ("cooling" or "voltages") || k.Key == _existing?.Section)
        .Select(k => new Option<string>(k.Title, k.Key))];

    private IReadOnlyList<Option<string>>? _sectionKinds;

    public IReadOnlyList<Option<string?>> Layouts { get; } =
        [new("Rows, as in the sidebar", null), new("Group with big numbers", SectionLayouts.Part)];

    /// <summary>A group with big numbers: its rows are chosen on the tile ("Choose rows…").</summary>
    public bool IsPart => SectionLayouts.IsPart(SectionLayout?.Value);

    /// <summary>A group draws every bar solid, so its style would be a choice without effect; what was saved stays.</summary>
    public bool HasBarStyles => !IsPart;

    /// <summary>What a section starts with. A group shows more than the sidebar (hot spot, Vcore), and its cores in a grid.</summary>
    private IReadOnlyList<string> DefaultOptions(SectionKind kind) => kind.DefaultsFor(SectionLayout?.Value);

    partial void OnSectionLayoutChanged(Option<string?> value)
    {
        if (SectionKind is not null)
        {
            var kind = Sections.Find(SectionKind.Value) ?? Sections.Cpu;
            SectionOptions = SectionOptionChoice.For(kind, DefaultOptions(kind));
        }
    }

    partial void OnSectionKindChanged(Option<string> value)
    {
        var kind = Sections.Find(value?.Value) ?? Sections.Cpu;
        SectionOptions = SectionOptionChoice.For(kind, DefaultOptions(kind));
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
    private void RefreshRowNames() => RowChoices.Show(!HasSection || IsPart ? null : new TileSpec
    {
        Type = WidgetType.Section,
        Section = SectionKind?.Value,
        // A missing device has no rows to list: the main one's stand in, so they can still be hidden, named or made bars.
        Hardware = SectionHardware == _missingDevice ? null : SectionHardware?.Value,
        Rows = SectionOptions.Where(o => o.IsChecked).Select(o => o.Key).ToList(),
    });

    public IReadOnlyList<string> Categories { get; } = ["All", "Temperatures", "Voltages", "Fans", "Power", "Clocks", "Load", "Data"];

    public IReadOnlyList<Option<int>> Windows { get; } =
        [new("1 min", 60), new("5 min", 300), new("15 min", 900), new("1 hour", 3600)];

    public IReadOnlyList<Option<int?>> DecimalOptions { get; } =
        [new("Automatic", null), new("0", 0), new("1", 1), new("2", 2), new("3", 3)];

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

    public string SensorHint => IsMultiSensor
        ? LookWords.Pick("Click sensors to add or remove them.", "Check the ones to show. They appear in the order you check them.")
        : LookWords.Pick("Click a sensor to choose it.", "Select the one to show.");

    /// <summary>Thresholds and scale limits are typed in the unit shown (°F when the app shows °F).</summary>
    public string ThresholdUnit => Chosen.FirstOrDefault() is { } s ? UnitOf(s) : "";

    /// <summary>"Warns at (°C)", as the new look names a limit; without a unit while no sensor is chosen.</summary>
    public string WarnsAtLabel => WithUnit("Warns at");

    public string CriticalFromLabel => WithUnit("Critical from");

    /// <summary>The classic look's one label for both.</summary>
    public string AtOrAboveLabel => WithUnit("Warning / critical at or above");

    private string WithUnit(string name) => ThresholdUnit is { Length: > 0 } unit ? $"{name} ({unit})" : name;

    private void ThresholdUnitChanged()
    {
        OnPropertyChanged(nameof(ThresholdUnit));
        OnPropertyChanged(nameof(WarnsAtLabel));
        OnPropertyChanged(nameof(CriticalFromLabel));
        OnPropertyChanged(nameof(AtOrAboveLabel));
    }

    private bool ConvertsToFahrenheit =>
        Chosen.FirstOrDefault()?.Kind == SensorKind.Temperature && _store.Display.TemperatureUnit == TemperatureUnit.Fahrenheit;

    /// <summary>The numbers typed for the scale and the limits are in °F; null while no sensor has decided it yet.</summary>
    private bool? _isInFahrenheit;

    /// <summary>
    /// Another sensor comes first now. The numbers stand for the same limits, so they change with the unit beside them; else
    /// a limit of 85 °C would be saved as 85 °F.
    /// </summary>
    private void FollowUnit()
    {
        if (Chosen.Count == 0)
        {
            return; // another one may follow at once
        }

        var now = ConvertsToFahrenheit;
        if (_isInFahrenheit is { } before && before != now)
        {
            (ScaleMinText, ScaleMaxText) = (Changed(ScaleMinText, _existing?.ScaleMin), Changed(ScaleMaxText, _existing?.ScaleMax));
            (WarningText, CriticalText) = (Changed(WarningText, _existing?.Warning), Changed(CriticalText, _existing?.Critical));
        }

        _isInFahrenheit = now;

        string Changed(string text, double? saved) =>
            LimitText.TryRead(text, saved, !now, CultureInfo.CurrentCulture, out var value) && value is not null ? Show(value, now) : text;
    }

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
            if (SkinManager.NewLook && !IsMultiSensor)
            {
                return; // one of several: choosing it again changes nothing
            }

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
    private bool CanSave() => !_importing && (!HasDevice || Device is not null) && (!NeedsSensors || Chosen.Count > 0 || (_existing?.Sensors.Any(IsAway) ?? false));

    /// <summary>A saved sensor that isn't there now, or whose id belongs to another device.</summary>
    private bool IsAway(string id) => !_rows.ContainsKey(id) || _taken.Contains(id);

    /// <summary>Saved sensors whose processor or graphics card is gone although another one has their ids.</summary>
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    /// <summary>The saved sensors by the ids they have now (a card found at another index has new ones).</summary>
    private List<string> _saved = [];

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (HasDevice)
        {
            Result = DeviceTile();
            RequestClose?.Invoke();
            return;
        }

        if (!TryNumber(ScaleMinText, LookWords.Pick("Scale minimum", "“Scale from”"), _existing?.ScaleMin, out var scaleMin, HasScale)
            || !TryNumber(ScaleMaxText, LookWords.Pick("Scale maximum", "“Scale to”"), _existing?.ScaleMax, out var scaleMax, HasScale)
            || !TryNumber(WarningText, LookWords.Pick("Warning", "“Warns at”"), _existing?.Warning, out var warning, HasNumberSettings)
            || !TryNumber(CriticalText, LookWords.Pick("Critical", "“Critical from”"), _existing?.Critical, out var critical, HasNumberSettings))
        {
            return;
        }

        if (!HasScale)
        {
            (scaleMin, scaleMax) = InOrder(scaleMin, scaleMax, mayBeEqual: false);
        }

        if (!NeedsSensors)
        {
            (warning, critical) = InOrder(warning, critical, mayBeEqual: true);
        }

        if (HasSection && !Bars.Check(out var problem))
        {
            Error = problem;
            return;
        }

        if (HasScale && scaleMin is { } lo && scaleMax is { } hi && hi <= lo)
        {
            Error = LookWords.Pick("Scale maximum must be above the minimum.", "“Scale to” must be above “Scale from”.");
            return;
        }

        // Both are "at or above" limits; a critical below the warning would skip the warning color entirely.
        if (HasNumberSettings && warning is { } warn && critical is { } crit && crit < warn)
        {
            Error = LookWords.Pick("Critical must be at or above the warning value.", "“Critical from” can’t be lower than “Warns at”.");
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
            WindowSeconds = Window.Value,
            ScaleMin = scaleMin,
            ScaleMax = scaleMax,
            Decimals = Decimals.Value,
            Warning = warning,
            Critical = critical,
            Accent = Bars.Accent.Value,
            ShowMinMax = ShowMinMax,
            Media = IsImage ? MediaPath : null,
            Fit = IsImage ? MediaFit.Value : null,
            Opacity = IsImage && MediaOpacity.Value < 1 ? MediaOpacity.Value : null,
            OtherKeys = _existing?.Type == Widget.Type ? _existing.OtherKeys : null, // a newer version's settings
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
            // Hidden (near maximum off), the thresholds stay as they were saved.
            (spec.NearMaxWarn, spec.NearMaxCritical) = (_existing?.NearMaxWarn, _existing?.NearMaxCritical);
            Bars.ApplyTo(spec);
            SaveRows(spec);
        }

        if (spec.Type == WidgetType.Label && spec.Title is null && spec.Text is null)
        {
            spec.Title = "Section";
        }

        Result = spec;
        RequestClose?.Invoke();
    }

    /// <summary>Everything but the device is chosen on the tile itself. Another device starts with its standard readings; the colors stay.</summary>
    private TileSpec DeviceTile()
    {
        var saved = _existing?.Type == WidgetType.Devices ? _existing.Clone() : null;
        if (saved is not null && saved.Hardware == Device?.Value)
        {
            return saved;
        }

        return new TileSpec
        {
            Type = WidgetType.Devices,
            Hardware = Device?.Value,
            HardwareName = _deviceNames.GetValueOrDefault(Device?.Value ?? ""),
            KindColours = saved?.KindColours,
            OneColour = saved?.OneColour,
        };
    }

    /// <summary>A list's rows are chosen here; a group's ("Choose rows…" on the tile) stay as they were saved.</summary>
    private void SaveRows(TileSpec spec)
    {
        spec.Layout = SectionLayout?.Value;
        var saved = _existing?.Type == WidgetType.Section && _existing.Section == spec.Section ? _existing : null;
        if (saved is not null && saved.Layout == spec.Layout)
        {
            (spec.BigRows, spec.PeakRows, spec.RowOrder) = (saved.BigRows?.ToList(), saved.PeakRows?.ToList(), saved.RowOrder?.ToList());
        }

        if (!IsPart)
        {
            RowChoices.ApplyTo(spec);
            return;
        }

        spec.HiddenRows = saved?.HiddenRows?.ToList();
        spec.Labels = saved?.Labels is { } labels ? new Dictionary<string, string>(labels, StringComparer.Ordinal) : null;
        if (saved is not null && saved.Layout == spec.Layout)
        {
            (spec.BarRows, spec.BarNumberRows) = (saved.BarRows?.ToList(), saved.BarNumberRows?.ToList());
        }

        // Null = a group's own choice, which can grow with a later version.
        var kind = Sections.Find(spec.Section) ?? Sections.Cpu;
        if (saved?.Rows is null && DefaultOptions(kind).ToHashSet(StringComparer.Ordinal).SetEquals(spec.Rows ?? []))
        {
            spec.Rows = null;
        }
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
        _isInFahrenheit = ConvertsToFahrenheit;
        ScaleMinText = Show(spec.ScaleMin, ConvertsToFahrenheit);
        ScaleMaxText = Show(spec.ScaleMax, ConvertsToFahrenheit);
        Decimals = DecimalOptions.FirstOrDefault(d => d.Value == spec.Decimals) ?? DecimalOptions[0];
        WarningText = Show(spec.Warning, ConvertsToFahrenheit);
        CriticalText = Show(spec.Critical, ConvertsToFahrenheit);
        Bars.Load(spec);
        ShowMinMax = spec.ShowMinMax;
        Metric = Metrics.FirstOrDefault(m => m.Value == spec.Metric) ?? Metrics[0];
        MediaPath = spec.Media;
        MediaFit = MediaFits.FirstOrDefault(f => f.Value == (spec.Fit ?? ImageFit.Fill)) ?? MediaFits[0];
        MediaOpacity = Opacities.MinBy(o => Math.Abs(o.Value - (spec.Opacity ?? 1))) ?? Opacities[0];
        if (spec.Type == WidgetType.Section)
        {
            RowChoices.StartsWithBars = SectionLayouts.IsPart(spec.Layout) && spec.BarRows is null; // made a list, a group keeps its bars
            RowChoices.Load(spec);
            SectionLayout = Layouts.FirstOrDefault(l => l.Value == spec.Layout) ?? Layouts[0];
            SectionKind = SectionKinds.FirstOrDefault(k => k.Value == spec.Section) ?? SectionKinds[0];
            var kind = Sections.Find(spec.Section) ?? Sections.Cpu;
            SectionOptions = SectionOptionChoice.For(kind, spec.Rows ?? DefaultOptions(kind));
            if (Sections.IsGone(spec, _store.Sensors, _store.Customizations.FirstHardware, out var missingName))
            {
                // Not there right now: keep it rather than silently switching to the main one.
                _missingDevice = new Option<string?>($"{(missingName is null ? "Saved hardware" : DisplayNames.Short(missingName))} ({TileDevices.MissingNote(_store, Sections.DeviceKind(spec.Section))})", spec.Hardware);
                SectionHardwareOptions = [.. SectionHardwareOptions, _missingDevice];
                SectionHardware = _missingDevice;
            }
            else
            {
                var device = Sections.DeviceId(spec, _store.Sensors, _store.Customizations.FirstHardware);
                SectionHardware = SectionHardwareOptions.FirstOrDefault(h => h.Value == device) ?? SectionHardwareOptions[0];
            }
        }

        ThresholdUnitChanged();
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
        FollowUnit();
        ThresholdUnitChanged();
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

    /// <summary>Reads a box, as it is saved: temperatures in °C, also after the sensor was taken off the tile.</summary>
    /// <param name="saved">What the box was filled from (<see cref="LimitText.TryRead"/>).</param>
    /// <param name="isShown">False: this kind of tile doesn't have the box, so what is wrong in it is left out and stops nothing.</param>
    private bool TryNumber(string text, string what, double? saved, out double? value, bool isShown)
    {
        if (LimitText.TryRead(text, saved, _isInFahrenheit == true, CultureInfo.CurrentCulture, out value) || !isShown)
        {
            return true;
        }

        Error = $"{what} isn't a number.";
        return false;
    }

    /// <summary>Two numbers nobody sees: both are dropped when they contradict each other.</summary>
    private static (double? Low, double? High) InOrder(double? low, double? high, bool mayBeEqual) =>
        low is { } l && high is { } h && (h < l || (h == l && !mayBeEqual)) ? (null, null) : (low, high);

    private static string Show(double? value, bool isFahrenheit) => LimitText.Show(value, isFahrenheit, CultureInfo.CurrentCulture);

    private string UnitOf(SensorItem sensor)
    {
        var text = UnitFormatter.Format(sensor.Kind, 0f, _store.Display.TemperatureUnit);
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? "" : text[(space + 1)..];
    }
}
