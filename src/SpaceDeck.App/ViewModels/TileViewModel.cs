using System.ComponentModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>One of a tile's sensors that isn't there: its own row in place of a reading.</summary>
/// <param name="Name">The sensor's name when it was there; "Sensor" when it was never seen.</param>
/// <param name="State">"Not found" or "Switched off" with the device, or "Waiting for the graphics card".</param>
public sealed record MissingRow(string Name, ReadingState State);

/// <summary>
/// One tile on a dashboard: its <see cref="TileSpec"/> (what gets saved) plus the live sensors it resolved to.
/// Rebuilt whenever the collector sends a new catalog or the tile's settings change.
/// </summary>
public sealed partial class TileViewModel : ObservableObject, IDisposable
{
    [ObservableProperty]
    private int _col;

    [ObservableProperty]
    private int _row;

    [ObservableProperty]
    private int _colSpan;

    [ObservableProperty]
    private int _rowSpan;

    private readonly bool _fillNumbers;
    private readonly SensorStore _store;
    private readonly string? _missingName;
    private readonly string? _missingDevice;
    private readonly SensorKind? _missingKind;
    private readonly bool _hasDevice;

    /// <summary>This PC has another processor or graphics card with a sensor for this tile. (A change of the sensor list makes the tiles again.)</summary>
    private readonly bool _hasOtherDevice;

    /// <summary>The tile's sensors in the order they were chosen; null for one that isn't there.</summary>
    private readonly IReadOnlyList<SensorItem?> _chosen = [];

    /// <summary>One that isn't there.</summary>
    /// <param name="Device">Its device's short name.</param>
    /// <param name="StatusName">What the status line calls it.</param>
    /// <param name="Hardware">What kind of device it is.</param>
    /// <param name="Card">Its graphics card, when that is gone as a whole; null while only the sensor is.</param>
    private sealed record MissingSensor(string Id, string Name, string? Device, string StatusName, HardwareKind Hardware, TileDevice? Card);

    private readonly List<MissingSensor> _missing = [];

    /// <summary><see cref="MissingDevice"/> is a graphics card that is gone: in the new look the status line has its button.</summary>
    private readonly bool _isDeviceAGoneCard;

    /// <summary>A sensor's id is there, but another processor or graphics card has it now.</summary>
    private readonly bool _isTaken;

    /// <summary>The big number is drawn for a cooler screen layout: large title and unit (<see cref="ScreenText"/>).</summary>
    public bool IsForScreen => _fillNumbers && Type == WidgetType.BigNumber;

    /// <summary>Text sizes on a cooler screen layout.</summary>
    public ScreenTileText ScreenText => ScreenTileText.For(ColSpan, RowSpan, HasTitle, ShowMinMax);

    /// <summary>Takes the empty space above and below the digits off the number's line on a cooler screen layout.</summary>
    public System.Windows.Thickness ScreenNumberMargin =>
        new(0, -ScreenText.Number * ScreenTileText.TrimTop, 0, -ScreenText.Number * ScreenTileText.TrimBottom);

    private ScreenLook? _screen;

    /// <summary>The number as the new look draws it on a cooler screen; made when its view asks for it.</summary>
    public ScreenLook Screen => _screen ??= new ScreenLook(this, _store);

    /// <param name="fillNumbers">On a cooler screen layout: the main number is as large as the tile allows.</param>
    public TileViewModel(TileSpec spec, SensorStore store, FanProfileService fanProfiles, bool fillNumbers = false)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        Spec = spec;
        _fillNumbers = fillNumbers;
        Col = spec.Col;
        Row = spec.Row;
        ColSpan = spec.ColSpan;
        RowSpan = spec.RowSpan;

        if (spec.Type != WidgetType.Throughput)
        {
            _chosen = [.. (TileDevices.IsSingleSensor(spec.Type) ? spec.Sensors.Take(1) : spec.Sensors).Select(id => TileDevices.SensorFor(spec, id, store))];
        }

        List<SensorItem> sensors = spec.Type == WidgetType.Throughput
            ? [.. store.Sensors.Where(s => s.Kind == Core.Model.SensorKind.Throughput && !s.IsHidden
                                            && s.HardwareKind is Core.Model.HardwareKind.Network or Core.Model.HardwareKind.Storage)]
            : [.. _chosen.OfType<SensorItem>()];
        Readings = [.. sensors.Select(s => new TileReading(s, spec, store.Display) { Chip = spec.Type is WidgetType.Fans or WidgetType.Rails ? BoardChips.Of(s, sensors) : null })];
        MissingCount = _chosen.Count(s => s is null);
        _store = store;
        for (var i = 0; i < _chosen.Count && store.Sensors.Count > 0; i++)
        {
            if (_chosen[i] is null)
            {
                var missing = Describe(spec, spec.Sensors[i], store);
                _missing.Add(missing);
                if (TileDevices.Of(spec, spec.Sensors[i], store) is { } of
                    && (MissingDevice is null || (SkinManager.NewLook && _isDeviceAGoneCard && missing.Card is null))) // the tile's button is for this one
                {
                    MissingDevice = of;
                    _isDeviceAGoneCard = missing.Card is not null;
                }

                _isTaken |= store.SensorsById.ContainsKey(spec.Sensors[i]);
            }
        }

        var known = spec.Sensors.Count > 0 && sensors.Count == 0 ? store.Customizations.Known(spec.Sensors[0]) : null;
        _missingName = known?.FirstName ?? known?.Name;
        _missingKind = known?.Kind;
        var device = sensors.Count == 0 ? TileDevices.Of(spec, store) : null;
        _hasDevice = device is not null;
        _hasOtherDevice = (device ?? MissingDevice) is { } from && store.Sensors.Where(s => s.HardwareKind == from.Kind).Select(s => s.HardwareId).Distinct()
            .Any(id => TileDevices.Replacements(spec, from, id, store).Count > 0);
        _missingDevice = (device?.Name ?? known?.Hardware) is { } name ? Core.Formatting.DisplayNames.Short(name) : null;
        store.PropertyChanged += OnStoreChanged;
        if (Reading is { } first)
        {
            first.PropertyChanged += OnFirstReadingChanged;
        }

        switch (spec.Type)
        {
            case WidgetType.Chart:
                Series = [.. Readings.Select((r, i) => new ChartSeries(r.Name, r.History, SkinManager.Brush($"Skin.Series.{((spec.Accent ?? 0) + i) % 6}"), r.Sensor.Kind, store.Display))];
                break;
            case WidgetType.Fans:
                var all = FanRow.Build(store.Sensors).ToList();
                FanRows = [.. sensors.Select(s => new FanRow(s, all.FirstOrDefault(r => r.Fan == s)?.Duty) { Chip = BoardChips.Of(s, sensors) })];
                break;
        }

        switch (spec.Type)
        {
            case WidgetType.FanProfiles:
                Profiles = new FanProfilesTile(fanProfiles);
                break;
            case WidgetType.Clock or WidgetType.Uptime:
                Clock = new ClockTile();
                break;
            case WidgetType.ClosestToLimit:
                Closest = new ClosestToLimitTile(store);
                break;
            case WidgetType.ActiveWarnings:
                Warnings = new ActiveWarningsTile(store);
                break;
            case WidgetType.Devices:
                Devices = new DevicesTile(spec, store);
                Devices.PropertyChanged += OnDevicesChanged; // it goes with the tile
                break;
            case WidgetType.CoreMap:
                CoreGroups = CoreMap.Build(store.Sensors, spec.Metric, store.Display);
                break;
            case WidgetType.Section:
                Section = new SectionTile(spec, store);
                Section.PropertyChanged += OnSectionChanged;
                break;
            case WidgetType.Text:
                foreach (var reading in Readings)
                {
                    reading.PropertyChanged += OnReadingChanged;
                }

                break;
        }
    }

    public ClockTile? Clock { get; }

    /// <summary>The "Closest to limit" tile's content; null on every other kind.</summary>
    public ClosestToLimitTile? Closest { get; }

    /// <summary>The "Warnings" tile's content; null on every other kind.</summary>
    public ActiveWarningsTile? Warnings { get; }

    private void OnDevicesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DevicesTile.Title))
        {
            OnPropertyChanged(nameof(Title));
        }
    }

    /// <summary>A device's card; null on every other kind.</summary>
    public DevicesTile? Devices { get; }

    /// <summary>Section tile content (heading, hardware name, rows).</summary>
    public SectionTile? Section { get; }

    /// <summary>
    /// In a stacked layout (the sidebar) this tile is exactly as tall as its content. Until the sensors are known there are no
    /// rows: it then keeps its saved height, so the sidebar has its shape from the start (new look).
    /// </summary>
    public bool FitsContent => Spec.Type is WidgetType.Section or WidgetType.Devices && !(SkinManager.NewLook && _store.Sensors.Count == 0);

    public bool HasReadings => Readings.Count > 0;

    public IReadOnlyList<CoreGroup> CoreGroups { get; } = [];

    /// <summary>Core map: nothing matched (sensors not loaded, or a CPU LibreHardwareMonitor names differently).</summary>
    public bool HasNoCores => CoreGroups.All(g => g.Cells.Count == 0);

    /// <summary>Why the core map is empty. AMD processors have one temperature for all cores: waiting brings none.</summary>
    public string NoCoresText => Spec.Metric == "temperature"
        && !_store.Sensors.Any(s => Core.Readings.ReadingRules.IsCpuCore(s.Kind, s.HardwareKind, s.OriginalName)) // hidden ones are there all the same
        && CoreMap.Describe(_store.Sensors, "clock").Groups.Any(g => g.Cells.Count > 0)
        ? "This processor has no temperature per core. Choose load or clock."
        : "No per-core sensors found yet.";

    /// <summary>Text tile: the template with {1}, {2}… replaced by readings ({1:name} = the sensor's name).</summary>
    public string TextValue
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Spec.Text))
            {
                return string.Join("   ·   ", SkinManager.NewLook
                    ? ListRows.Select(r => r is MissingRow gone ? $"{gone.Name} {gone.State.ShortText}" : $"{((TileReading)r).Name} {TextOf((TileReading)r)}")
                    : Readings.Select(r => $"{r.Name} {TextOf(r)}"));
            }

            return Placeholder().Replace(Spec.Text, m =>
            {
                var index = int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture) - 1;
                if (index < 0)
                {
                    return "?";
                }

                // {n} is the n-th chosen sensor, even when an earlier one is missing right now.
                if (index >= _chosen.Count || Readings.FirstOrDefault(r => r.Sensor == _chosen[index]) is not { } reading)
                {
                    return SkinManager.NewLook && Slots().ElementAtOrDefault(index).Missing is { State: { Kind: not ReadingStateKind.Waiting } state } ? state.ShortText : "–";
                }

                return m.Groups["name"].Success ? reading.Name : TextOf(reading);
            });
        }
    }

    private static string TextOf(TileReading reading) => !SkinManager.NewLook ? reading.DisplayValue
        : reading.Bar.IsLive ? reading.Bar.Text : reading.Bar.RowText;

    // ASCII digits, at most 4: the template can come from an imported dashboard, and int.Parse must not throw on
    // "{99999999999}" (overflow) or non-ASCII digits (\d also matches those).
    [GeneratedRegex(@"\{(?<n>[0-9]{1,4})(?<name>:name)?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    private void OnReadingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TileReading.DisplayValue))
        {
            OnPropertyChanged(nameof(TextValue));
        }
    }

    public TileSpec Spec { get; }

    public string Id => Spec.Id;

    public WidgetType Type => Spec.Type;

    /// <summary>The tile's heading: the override if set (empty hides it), else the first sensor's name.</summary>
    public string Title => Devices is { } device ? device.Title : OwnTitle ?? Spec.Type switch
    {
        WidgetType.Rails => SkinManager.NewLook ? "Voltages" : "Voltage rails",
        WidgetType.Fans => SkinManager.NewLook ? "Fans and pump" : "Fans & pump",
        WidgetType.Chart => Readings.Count == 1 ? AutomaticName(Readings[0].Sensor) : "History",
        WidgetType.List => "Sensors",
        WidgetType.FanProfiles => "Fan profile",
        WidgetType.Label => "",
        WidgetType.CoreMap => CoreMap.MetricLabel(Spec.Metric),
        WidgetType.Clock => "",
        WidgetType.Uptime => "Windows uptime",
        WidgetType.Throughput => SkinManager.NewLook ? "Network and drives" : "Network & disk",
        WidgetType.Text => "",
        WidgetType.Image => "",
        WidgetType.ClosestToLimit => "Closest to limit",
        WidgetType.ActiveWarnings => "Warnings",
        WidgetType.Section => Section?.HardwareName ?? Sections.Find(Spec.Section)?.Title ?? "Section", // "Intel Core i9-14900K" beats "CPU"
        _ => (Reading is { } reading ? AutomaticName(reading.Sensor) : KeepsClassicWords ? null : AutomaticMissingName) ?? "Sensor",
    };

    /// <summary>
    /// The saved title. The main dashboard SpaceDeck 0.3.0 made has "Motherboard pump" saved in it: in the new look that
    /// reading has one name everywhere, so it is not taken for a name the user gave.
    /// </summary>
    private string? OwnTitle =>
        SkinManager.NewLook && Spec.Title == Core.Status.StatusNames.FormerBoardPump && Reading?.Sensor is { } sensor
            && sensor.Kind == SensorKind.Fan && PumpNames.SaysPump(sensor.OriginalName)
            ? Core.Status.StatusNames.Pump(sensor.HardwareKind) : Spec.Title;

    /// <summary>
    /// A sensor's name as a tile's title. The hardware calls the load and the temperature of a graphics card "GPU Core" both,
    /// so the new look says which; a name the user gave stays as it is.
    /// </summary>
    private static string AutomaticName(SensorItem sensor) =>
        !SkinManager.NewLook || sensor.IsRenamed || sensor.HardwareId == "calc" ? sensor.Name
            : Core.Status.StatusNames.For(sensor.AutomaticName, sensor.Kind, sensor.HardwareKind, Core.Formatting.DisplayNames.Short(sensor.GroupName));

    /// <summary>The same for a sensor that isn't there, so that its title doesn't change with it.</summary>
    private string? AutomaticMissingName =>
        SkinManager.NewLook && _missingName is { } name && _missingKind is { } kind && _missingDevice is { } device
            ? Core.Status.StatusNames.For(name, kind, ReadingState.KindOfId(Spec.Sensors[0]), device)
            : _missingName;

    /// <summary>The processor or graphics card the first of the tile's missing sensors was chosen from; null without one.</summary>
    internal TileDevice? MissingDevice { get; }

    public bool HasTitle => Title.Length > 0;

    /// <summary>The (first) sensor, for single-sensor widgets.</summary>
    public TileReading? Reading => Readings.Count > 0 ? Readings[0] : null;

    public IReadOnlyList<TileReading> Readings { get; }

    /// <summary>Raw sensors (rail rows use the sensor's own nominal/tolerance logic).</summary>
    public IReadOnlyList<SensorItem> Sensors => [.. Readings.Select(r => r.Sensor)];

    public IReadOnlyList<ChartSeries> Series { get; } = [];

    public IReadOnlyList<FanRow> FanRows { get; } = [];

    public FanProfilesTile? Profiles { get; }

    public int MissingCount { get; }

    /// <summary>True when the tile needs sensors and none of them exist (e.g. hardware removed).</summary>
    public bool IsMissing => !TileSpec.NeedsNoSensor(Spec.Type) && Readings.Count == 0;

    /// <summary>No sensor list yet, or the first half minute after a start or wake: sensors aren't "missing", just not there yet.</summary>
    public bool IsWaiting => _store.Sensors.Count == 0 || (_store.IsSettling && !KeepsClassicWords);

    /// <summary>
    /// The classic look says and offers what it did before 0.3 for a sensor that is gone. Not where another card has taken its
    /// id: before 0.3 the tile then showed that card's readings, so there are no classic words.
    /// </summary>
    private bool KeepsClassicWords => !SkinManager.NewLook && !_isTaken;

    /// <summary>The tile's sensors that aren't there, in order, each a row of its own beside <see cref="Readings"/>.</summary>
    public IReadOnlyList<MissingRow> MissingRows =>
        [.. _missing.Select(m => new MissingRow(m.Name, _store.StateOfMissing(m.Hardware, m.Device)))];

    /// <summary>The missing ones that aren't just switched off: only those can be replaced.</summary>
    public int GoneCount => _missing.Count(m => !_store.IsSwitchedOff(m.Hardware));

    /// <summary>The classic tile's advice to pick another sensor or remove the tile: not while its sensors are only switched off.</summary>
    public bool AsksForSensor => !IsWaiting && (MissingCount == 0 || GoneCount > 0);

    /// <summary>Per chosen sensor, in the tile's own order: the sensor, or the row that stands in for it.</summary>
    internal IEnumerable<(SensorItem? Sensor, MissingRow? Missing)> Slots()
    {
        var missing = new Queue<MissingRow>(MissingRows);
        return _chosen.Select(s => (s, s is null && missing.TryDequeue(out var row) ? row : null));
    }

    /// <summary>What isn't there, as the status line names it: the card, or the sensor.</summary>
    public IEnumerable<string> MissingNames =>
        Section is not null ? Section.MissingName is { } device ? [device] : [] : _missing.Select(m => m.StatusName);

    private static MissingSensor Describe(TileSpec spec, string id, SensorStore store)
    {
        var known = store.Customizations.Known(id);
        var device = TileDevices.Of(spec, id, store);
        var kind = device?.Kind ?? ReadingState.KindOfId(id);
        var hardware = (device?.Name ?? known?.Hardware) is { Length: > 0 } full ? Core.Formatting.DisplayNames.Short(full) : null;
        var name = known?.FirstName ?? known?.Name;
        var status = device is not null && hardware is not null ? hardware
            : name is null ? "a sensor"
            : Core.Status.StatusNames.For(name, known!.Kind, kind, hardware ?? "");
        var card = device is { Kind: HardwareKind.Gpu } && hardware is not null && TileDevices.IdNow(device, store) is null
            ? device with { Name = device.Name ?? known?.Hardware } : null;
        return new(id, name ?? "Sensor", hardware, status.Trim(), kind, card);
    }

    /// <summary>
    /// What the tile says in place of its number: its section's state, its (first) sensor's, or why it has none. Several
    /// sensors in one tile each have their own (<see cref="TileReading.State"/>).
    /// </summary>
    public ReadingState State =>
        Section is not null ? Section.State
        : Reading is not null ? TileSpec.IsMultiSensor(Spec.Type) ? ReadingState.Live : Reading.State
        : !IsMissing ? ReadingState.Live
        : _store.Sensors.Count == 0 ? ReadingState.WaitingForSensors
        : Spec.Sensors.Count == 0 ? ReadingState.NotChosen
        : _store.StateOfMissing(_missing.Count > 0 ? _missing[0].Hardware : ReadingState.KindOfId(Spec.Sensors[0]), _missingDevice); // none: made before the sensor list came

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.IsSettling) or nameof(SensorStore.SwitchedOff))
        {
            OnPropertyChanged(nameof(GoneCount));
            OnPropertyChanged(nameof(AsksForSensor));
            OnPropertyChanged(nameof(IsWaiting));
            OnPropertyChanged(nameof(CanReplace));
            OnPropertyChanged(nameof(CanChooseDevice));
            OnPropertyChanged(nameof(MissingText));
            OnPropertyChanged(nameof(MissingRows));
            OnPropertyChanged(nameof(State));
            if (Type == WidgetType.Text)
            {
                OnPropertyChanged(nameof(TextValue));
            }
        }
        else if (e.PropertyName == nameof(SensorStore.IsStale))
        {
            OnPropertyChanged(nameof(HasStopped));
        }
    }

    private void OnFirstReadingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TileReading.State))
        {
            OnPropertyChanged(nameof(State));
        }
    }

    private void OnSectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SectionTile.State))
        {
            OnPropertyChanged(nameof(State));
        }
    }

    /// <summary>The tile's sensors are gone (not just never chosen, switched off, or without a reading), so "Replace sensor…" makes sense.</summary>
    public bool CanReplace => MissesOthers && !IsWaiting && Spec.Sensors.Count > 0 && !CanChooseDevice;

    /// <summary>
    /// The tile's processor or graphics card is gone: "Choose another…" offers the ones there are (and any other sensor). In the
    /// new look not without another one: "Replace sensor…" then says what there is to do.
    /// </summary>
    public bool CanChooseDevice => (SkinManager.NewLook ? _hasOtherDevice && !_isDeviceAGoneCard : _hasDevice) && State.CanChooseAnother && !KeepsClassicWords;

    public string MissingText => !KeepsClassicWords || State.Kind == ReadingStateKind.SwitchedOff ? State.TextWithDevice
        : _store.Sensors.Count == 0 ? "Waiting for sensors…"
        : Spec.Sensors.Count == 0 ? "No sensor chosen"
        : "Sensor not found";

    public string? Text => Spec.Text;

    public int WindowSeconds => Spec.WindowSeconds;

    public bool ShowMinMax => Spec.ShowMinMax;

    /// <summary>A picture tile's file (SpaceDeck's own copy).</summary>
    public string? MediaPath => Spec.Media;

    public bool HasMedia => !string.IsNullOrEmpty(Spec.Media);

    public Core.Screens.ImageFit MediaFit => Spec.Fit ?? Core.Screens.ImageFit.Fill;

    public double MediaOpacity => Spec.Opacity ?? 1;

    /// <summary>Size of the main number, scaled to the tile's height (on a cooler screen layout: filling the tile).</summary>
    public double HeroSize => _fillNumbers ? ScreenText.Number : RowSpan switch
    {
        >= 5 => SkinManager.Double("Skin.Size.Hero", 52) * 1.25,
        4 => SkinManager.Double("Skin.Size.Hero", 52),
        3 when IsNewNumber => ThreeRowNumber.Size,
        3 => SkinManager.Double("Skin.Size.Large", 28) * 1.25,
        _ => SkinManager.Double("Skin.Size.Large", 28),
    };

    /// <summary>Number size for trend, bar and compact tiles.</summary>
    public double CompactNumberSize => RowSpan >= 6 && ColSpan >= 3
        ? SkinManager.Double("Skin.Size.Hero", 52)
        : SkinManager.Double("Skin.Size.Large", 28);

    /// <summary>Gauge number size, scaled to the smaller tile side.</summary>
    public double GaugeNumberSize => Math.Clamp(Math.Min(ColSpan * 18, RowSpan * 9), 18, 52);

    public CellRect Cells => new(Col, Row, ColSpan, RowSpan);

    /// <summary>Copies the on-screen position back into the spec (before saving).</summary>
    public void SyncSpec()
    {
        Spec.Col = Col;
        Spec.Row = Row;
        Spec.ColSpan = ColSpan;
        Spec.RowSpan = RowSpan;
    }

    /// <summary>Takes the spec's position (after collision resolution moved it).</summary>
    public void LoadPosition()
    {
        Col = Spec.Col;
        Row = Spec.Row;
        ColSpan = Spec.ColSpan;
        RowSpan = Spec.RowSpan;
    }

    partial void OnRowSpanChanged(int value)
    {
        OnPropertyChanged(nameof(HeroSize));
        OnPropertyChanged(nameof(ScreenText));
        OnPropertyChanged(nameof(ScreenNumberMargin));
        OnPropertyChanged(nameof(GaugeNumberSize));
        OnPropertyChanged(nameof(CompactNumberSize));
        _screen?.Resize();
    }

    partial void OnColSpanChanged(int value)
    {
        OnPropertyChanged(nameof(HeroSize));
        OnPropertyChanged(nameof(ScreenText));
        OnPropertyChanged(nameof(ScreenNumberMargin));
        OnPropertyChanged(nameof(GaugeNumberSize));
        OnPropertyChanged(nameof(CompactNumberSize));
        _screen?.Resize();
    }

    public void Dispose()
    {
        _store.PropertyChanged -= OnStoreChanged;
        if (Reading is { } first)
        {
            first.PropertyChanged -= OnFirstReadingChanged;
        }

        if (Section is not null)
        {
            Section.PropertyChanged -= OnSectionChanged;
        }

        foreach (var reading in Readings)
        {
            reading.PropertyChanged -= OnReadingChanged;
            reading.Dispose();
        }

        _screen?.Dispose();
        Profiles?.Dispose();
        Clock?.Dispose();
        Closest?.Dispose();
        Warnings?.Dispose();
        Devices?.Dispose();
        Section?.Dispose();
        foreach (var cell in CoreGroups.SelectMany(g => g.Cells))
        {
            cell.Dispose();
        }
    }
}
