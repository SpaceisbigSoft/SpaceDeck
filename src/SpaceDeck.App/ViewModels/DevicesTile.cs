using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>One thing on a device's card: a reading or a heading.</summary>
/// <param name="Item">Its place in the order, and its size.</param>
/// <param name="Sensor">What is shown: of an AMD core's load its busiest thread's, as in the core map; of a graphics card's memory its share. Null for a heading.</param>
/// <param name="Label">The reading's name on the card, or the heading.</param>
public sealed record DeviceCardEntry(CardItem Item, SensorItem? Sensor, string Label)
{
    /// <summary>The sensor the choice is saved by, or the heading's key ("#fans").</summary>
    public string Id => Item.Id;
}

/// <summary>The colour of each kind of reading as chosen on a tile, made to stand out from the skin's background.</summary>
public sealed class ReadingInks(TileSpec spec)
{
    private readonly TileSpec _spec = spec.Clone(); // the tile's own changes only show with new inks
    private readonly Dictionary<SensorKind, Brush> _brushes = [];

    /// <summary>All kinds in one colour: then there is nothing to explain.</summary>
    public bool IsOneColour => ReadingColours.Normalize(_spec.OneColour) is not null;

    public Brush Of(SensorKind kind)
    {
        if (!_brushes.TryGetValue(kind, out var brush))
        {
            _brushes[kind] = brush = DeviceReadings.InkOf(_spec, kind);
        }

        return brush;
    }
}

/// <summary>One colour of the legend above the tiles.</summary>
public sealed record LegendEntry(string Name, Brush Ink);

/// <summary>
/// The content of a "Devices" tile: the card of one device (<see cref="DeviceCards.CardFor"/>), or of single readings of it. Only
/// what the user chose is saved. A tile without a device is the first version's, with all of them: it only waits to be
/// replaced by a tile for each (<see cref="DeviceTiles.Replace"/>).
/// </summary>
public sealed partial class DevicesTile : ObservableObject, IDisposable
{
    private readonly SensorStore _store;
    private readonly TileSpec _spec;

    /// <summary>What the user is trying out while he drags; null = the tile as it is saved.</summary>
    private TileSpec? _preview;

    /// <summary>A card doesn't change every second: what shows up after the start comes at most this often.</summary>
    private const long RebuildEveryMs = 60_000;

    /// <summary>What the card depends on besides the sensor list: which sensors have delivered, and which fans have turned.</summary>
    private int _facts;
    private long? _lookedMs;

    /// <summary>The graphics cards' memory in percent, where they only tell MB.</summary>
    private readonly List<MemoryShare> _shares = [];

    /// <summary>The headings of very many cores that the user opened.</summary>
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MenuName))]
    [NotifyPropertyChangedFor(nameof(ChooseName))]
    [NotifyPropertyChangedFor(nameof(FullName))]
    private string _title = "";

    /// <summary>"Processor"; of a tile with one reading the device.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    private string _kindText = "";

    /// <summary>"12 hidden" or "All readings shown".</summary>
    [ObservableProperty]
    private string _hiddenText = "";

    /// <summary>In place of the readings: "Not found", or what it waits for; empty while there are any.</summary>
    [ObservableProperty]
    private string _stateText = "";

    /// <summary>The device is there, so its rows can be chosen.</summary>
    [ObservableProperty]
    private bool _hasDevice;

    [ObservableProperty]
    private IReadOnlyList<DeviceCardEntry> _entries = [];

    /// <summary>On an empty card: the device's sensors that haven't delivered yet. The first of them that does makes the card at once.</summary>
    private List<SensorItem> _awaited = [];

    [ObservableProperty]
    private ReadingInks _inks;

    public DevicesTile(TileSpec spec, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        _spec = spec;
        _store = store;
        _inks = new ReadingInks(spec);
        store.ValuesApplied += OnValues;
        store.CatalogApplied += Refresh;
        store.CustomizationApplied += OnCustomized;
        store.PropertyChanged += OnStoreChanged;
        Refresh();
    }

    /// <summary>What the rules make of the device; null while it isn't there.</summary>
    internal DeviceCard? Card { get; private set; }

    /// <summary>For a screen reader, as the button only shows three dots.</summary>
    public string MenuName => $"Menu for {Title}";

    public string ChooseName => $"Choose rows for {Title}";

    public string FullName => KindText.Length == 0 ? Title : $"{Title}, {KindText}";

    /// <summary>Something else is on the card now.</summary>
    internal event Action? Changed;

    /// <summary>For tests.</summary>
    internal int ShareCount => _shares.Count;

    /// <summary>For tests: how often it went through all sensors.</summary>
    internal int LookCount { get; private set; }

    /// <summary>For tests.</summary>
    internal Func<long> ClockMs { get; set; } = () => Environment.TickCount64;

    /// <summary>Every reading on the card, as the rest of the app knows it.</summary>
    internal IEnumerable<SensorItem> Shown => Entries.Where(e => e.Sensor is not null).Select(SourceOf);

    /// <summary>The kinds of reading in their colours' order.</summary>
    internal IEnumerable<SensorKind> Kinds => Entries.Select(e => e.Sensor?.Kind).OfType<SensorKind>();

    /// <summary>The sensor behind a reading: of a share of the memory the one in MB, with its limits and its history.</summary>
    internal SensorItem SourceOf(DeviceCardEntry reading) =>
        _shares.Exists(s => ReferenceEquals(s.Item, reading.Sensor)) ? _store.SensorsById.GetValueOrDefault(reading.Id) ?? reading.Sensor! : reading.Sensor!;

    public void Dispose()
    {
        _store.ValuesApplied -= OnValues;
        _store.CatalogApplied -= Refresh;
        _store.CustomizationApplied -= OnCustomized;
        _store.PropertyChanged -= OnStoreChanged;
        _shares.ForEach(s => s.Dispose());
    }

    /// <summary>Shows the card with other choices without saving them, while something is dragged; null = as it is saved again.</summary>
    internal void Preview(TileSpec? spec)
    {
        if (spec is not null || _preview is not null)
        {
            _preview = spec;
            Refresh();
        }
    }

    /// <summary>The card for the tile's settings and the device as it is now. Nothing is drawn anew while it shows the same.</summary>
    internal void Refresh()
    {
        _facts = FactsNow();
        _lookedMs = ClockMs();
        var spec = _preview ?? _spec;
        Card = spec.Hardware is null ? null : DeviceCards.CardFor(DeviceReadings.Of(_store), spec);
        IReadOnlyList<DeviceCardEntry> entries = Card is not { } card ? []
            : [.. CardFlow.Items(card, spec, _open.Contains).Select(i => EntryOf(i, card)).OfType<DeviceCardEntry>()];
        if (!entries.SequenceEqual(Entries))
        {
            Entries = entries;
        }

        _awaited = Entries.Count > 0 || spec.Hardware is null ? [] : AwaitedFor(spec);
        foreach (var old in _shares.Where(s => !Entries.Any(e => ReferenceEquals(e.Sensor, s.Item))).ToList())
        {
            old.Dispose(); // the sensor has a new object, or isn't shown any more
            _shares.Remove(old);
        }

        HasDevice = Card is not null;
        Title = Card?.Title ?? spec.Labels?.GetValueOrDefault(spec.Hardware ?? "") ?? spec.HardwareName ?? "All devices";
        KindText = Card?.KindText ?? "";
        HiddenText = Card is null || spec.Only is not null ? "" : Card.HiddenCount == 0 ? "All readings shown" : string.Create(CultureInfo.CurrentCulture, $"{Card.HiddenCount} hidden");
        StateText = Card is null ? StateOf(spec)
            : Entries.Count == 0 && spec.Only?.Find(id => !_store.SensorsById.ContainsKey(id)) is { } gone ? _store.StateOfMissing(ReadingState.KindOfId(gone), null).Text : "";
        Changed?.Invoke();
    }

    private string StateOf(TileSpec spec) =>
        _store.Sensors.Count == 0 ? ReadingState.WaitingForSensors.Text
        : spec.Hardware is not { } id ? _store.IsSettling ? ReadingState.WaitingForSensors.Text : "Each device gets a tile of its own as soon as the layout isn’t being edited."
        : _store.StateOfMissing(ReadingState.KindOfId(id + "/"), null).Text;

    /// <param name="preview">The colours while they are being chosen; null = the tile's own.</param>
    internal void RefreshInks(TileSpec? preview = null) => Inks = new ReadingInks(preview ?? _spec);

    /// <summary>"Show 96 cores" and "Hide cores".</summary>
    [RelayCommand]
    internal void Fold(string? heading)
    {
        if (heading is not null)
        {
            if (!_open.Remove(heading))
            {
                _open.Add(heading);
            }

            Refresh();
        }
    }

    /// <summary>The first of the cores behind a closed heading: what is put right below the heading goes in front of it. Null = nothing is closed there.</summary>
    internal string? HiddenBelow(CardItem heading) =>
        heading.FoldedCount > 0 && !_open.Contains(heading.Id) && Card is { } card ? CardFlow.Section(CardFlow.Order(card, _preview ?? _spec), heading.Id).Skip(1).FirstOrDefault() : null;

    internal string FoldTextOf(CardItem heading) =>
        _open.Contains(heading.Id) ? "Hide cores" : string.Create(CultureInfo.CurrentCulture, $"Show {heading.FoldedCount} cores");

    private DeviceCardEntry? EntryOf(CardItem item, DeviceCard card) =>
        item.Heading is { } heading ? new(item, null, heading)
        : _store.SensorsById.GetValueOrDefault(item.Id) is { } sensor ? new(item, ShownFor(sensor, card), card.Labels.GetValueOrDefault(item.Id) ?? sensor.ListName) : null;

    private SensorItem ShownFor(SensorItem sensor, DeviceCard card)
    {
        if (sensor.CoreLoad is { } core)
        {
            return core;
        }

        // Only the one the card starts with; MB that somebody chose stay MB.
        if (sensor.Kind != SensorKind.SmallData || !card.StandardSensorIds.Contains(sensor.Id))
        {
            return sensor;
        }

        if (_shares.Find(s => s.IsOf(sensor)) is { } known)
        {
            return known.Item;
        }

        if (MemoryShare.Of(sensor) is not { } share)
        {
            return sensor;
        }

        _shares.Add(share);
        return share.Item;
    }

    /// <summary>
    /// The first readings make the card; what else shows up in the first half minute comes together when that is over
    /// (<see cref="SensorStore.IsSettling"/>), and later things, such as a fan that turns for the first time, within a minute.
    /// </summary>
    private void OnValues(long timestampUnixMs)
    {
        foreach (var share in _shares)
        {
            share.Update();
        }

        var now = ClockMs();
        if (_awaited.Exists(s => s.HasDelivered))
        {
            Refresh();
            return;
        }

        if (_store.IsSettling || now - _lookedMs < RebuildEveryMs)
        {
            return;
        }

        _lookedMs = now;
        if (FactsNow() != _facts)
        {
            Refresh();
        }
    }

    private List<SensorItem> AwaitedFor(TileSpec spec)
    {
        var card = DeviceCards.CardFor([.. DeviceReadings.Of(_store).Select(s => s with { HasDelivered = true })], spec);
        return [.. (card?.AllSensorIds ?? []).Select(id => _store.SensorsById.GetValueOrDefault(id)).OfType<SensorItem>().Where(s => !s.HasDelivered)];
    }

    private int FactsNow()
    {
        LookCount++;
        var facts = new HashCode();
        foreach (var sensor in _store.Sensors)
        {
            facts.Add(sensor.HasDelivered);
            if (sensor.Kind == SensorKind.Fan)
            {
                facts.Add(Sections.HasTurned(sensor));
            }
        }

        return facts.ToHashCode();
    }

    private void OnCustomized(string? sensorId)
    {
        Refresh();
        _shares.ForEach(s => s.Update(isReading: false));
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.SwitchedOff) or nameof(SensorStore.IsSettling))
        {
            Refresh();
        }
        else if (e.PropertyName == nameof(SensorStore.IsStale) && _store.IsStale)
        {
            _shares.ForEach(s => s.Stop());
        }
    }
}
