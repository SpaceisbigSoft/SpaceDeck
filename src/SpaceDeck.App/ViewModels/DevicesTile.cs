using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>One reading on a card.</summary>
/// <param name="Sensor">What is shown: of an AMD core's load its busiest thread's, as in the core map; of a graphics card's memory its share.</param>
/// <param name="Id">The sensor the choice is saved by.</param>
public sealed record DeviceCardReading(SensorItem Sensor, string Id, string Label);

/// <summary>The readings of a card under one small heading, or under none.</summary>
/// <param name="heading">Empty = none.</param>
/// <param name="isCores">The small grid of a processor's cores.</param>
/// <param name="canFold">Very many cores: closed until the user opens them.</param>
public sealed partial class DeviceCardGroup(string heading, bool isCores, IReadOnlyList<DeviceCardReading> readings, bool canFold) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FoldText))]
    private bool _isFolded = canFold;

    public string Heading { get; } = heading;

    public bool IsCores { get; } = isCores;

    public IReadOnlyList<DeviceCardReading> Readings { get; } = readings;

    public bool CanFold { get; } = canFold;

    public string FoldText => IsFolded ? string.Create(CultureInfo.CurrentCulture, $"Show {Readings.Count} cores") : "Hide cores";

    [RelayCommand]
    private void Fold() => IsFolded = !IsFolded;

    /// <summary>The same sensors under the same names: then nothing is drawn anew, and what was opened stays open.</summary>
    internal bool Shows(DeviceCardGroup other) =>
        Heading == other.Heading && IsCores == other.IsCores && CanFold == other.CanFold && Readings.SequenceEqual(other.Readings);
}

/// <summary>One device on the Devices dashboard.</summary>
public sealed partial class DeviceCardItem(DeviceCard card) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MenuName))]
    [NotifyPropertyChangedFor(nameof(ChooseName))]
    [NotifyPropertyChangedFor(nameof(FullName))]
    private string _title = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    private string _kindText = "";

    /// <summary>"12 hidden" or "All readings shown".</summary>
    [ObservableProperty]
    private string _hiddenText = "";

    /// <summary>It has a button for very many cores, which needs a Tab stop of its own.</summary>
    [ObservableProperty]
    private bool _canFold;

    public ObservableCollection<DeviceCardGroup> Groups { get; } = [];

    /// <summary>What the rules made of the device.</summary>
    public DeviceCard Card { get; private set; } = card;

    public string Key => Card.Key;

    /// <summary>For a screen reader, as the button only shows three dots.</summary>
    public string MenuName => $"Menu for {Title}";

    public string ChooseName => $"Choose rows for {Title}";

    public string FullName => KindText.Length == 0 ? Title : $"{Title}, {KindText}";

    internal void Update(DeviceCard card, List<DeviceCardGroup> groups)
    {
        Card = card;
        Title = card.Title;
        KindText = card.KindText;
        HiddenText = card.HiddenCount == 0 ? "All readings shown" : string.Create(CultureInfo.CurrentCulture, $"{card.HiddenCount} hidden");
        CanFold = groups.Any(g => g.CanFold);

        // One group at a time: the others stay as they are, and the cores stay open.
        List<DeviceCardGroup> wanted = [.. groups.Select(g => Groups.FirstOrDefault(g.Shows) ?? g)];
        foreach (var cores in wanted.Except(Groups).Where(g => g.CanFold))
        {
            cores.IsFolded = Groups.FirstOrDefault(g => g.CanFold && g.Heading == cores.Heading)?.IsFolded ?? true;
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (Groups.IndexOf(wanted[i]) is >= 0 and var at)
            {
                if (at != i)
                {
                    Groups.Move(at, i);
                }
            }
            else if (i < Groups.Count && !wanted.Contains(Groups[i]))
            {
                Groups[i] = wanted[i];
            }
            else
            {
                Groups.Insert(i, wanted[i]);
            }
        }

        while (Groups.Count > groups.Count)
        {
            Groups.RemoveAt(Groups.Count - 1);
        }
    }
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

/// <summary>One colour of the legend above the cards.</summary>
public sealed record LegendEntry(string Name, Brush Ink);

/// <summary>
/// The content of a "Devices" tile: a card for every device there is now (<see cref="DeviceCards"/>). What is found is never
/// saved, only what the user chose; so a new part shows up by itself, and one that is gone leaves nothing behind.
/// </summary>
public sealed partial class DevicesTile : ObservableObject, IDisposable
{
    private readonly SensorStore _store;
    private readonly TileSpec _spec;
    private readonly ObservableCollection<DeviceCardItem> _cards = [];

    /// <summary>Cards don't move about every second: what shows up after the start comes at most this often.</summary>
    private const long RebuildEveryMs = 60_000;

    /// <summary>What the cards depend on besides the sensor list: which sensors have delivered, and which fans have turned.</summary>
    private int _facts;
    private long? _lookedMs;

    /// <summary>The graphics cards' memory in percent, where they only tell MB.</summary>
    private readonly List<MemoryShare> _shares = [];

    /// <summary>In place of the cards while there are none: what it waits for.</summary>
    [ObservableProperty]
    private string _emptyText = "";

    /// <summary>"Hidden: Samsung SSD 980." below the cards.</summary>
    [ObservableProperty]
    private string _hiddenText = "";

    /// <summary>"Switched off: drives, network adapters." below the cards.</summary>
    [ObservableProperty]
    private string _switchedOffText = "";

    /// <summary>The user moved a card: they flow in his order, instead of where they fit best.</summary>
    [ObservableProperty]
    private bool _isOrdered;

    [ObservableProperty]
    private ReadingInks _inks;

    /// <summary>The kinds of reading on the cards with their colours; empty while all have the same.</summary>
    [ObservableProperty]
    private IReadOnlyList<LegendEntry> _legend = [];

    public DevicesTile(TileSpec spec, SensorStore store)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(store);
        _spec = spec;
        _store = store;
        _inks = new ReadingInks(spec);
        Cards = new(_cards);
        store.ValuesApplied += OnValues;
        store.CatalogApplied += Refresh;
        store.CustomizationApplied += OnCustomized;
        store.PropertyChanged += OnStoreChanged;
        Refresh();
    }

    public ReadOnlyObservableCollection<DeviceCardItem> Cards { get; }

    /// <summary>The devices the user switched off here and that are there now.</summary>
    internal IReadOnlyList<DeviceCard> HiddenCards { get; private set; } = [];

    /// <summary>For tests.</summary>
    internal int ShareCount => _shares.Count;

    /// <summary>For tests.</summary>
    internal Func<long> ClockMs { get; set; } = () => Environment.TickCount64;

    /// <summary>Every reading on the cards, as the rest of the app knows it.</summary>
    internal IEnumerable<SensorItem> Shown => _cards.SelectMany(c => c.Groups).SelectMany(g => g.Readings).Select(SourceOf);

    /// <summary>The sensor behind a reading: of a share of the memory the one in MB, with its limits and its history.</summary>
    internal SensorItem SourceOf(DeviceCardReading reading) =>
        _shares.Exists(s => ReferenceEquals(s.Item, reading.Sensor)) ? _store.SensorsById.GetValueOrDefault(reading.Id) ?? reading.Sensor : reading.Sensor;

    public void Dispose()
    {
        _store.ValuesApplied -= OnValues;
        _store.CatalogApplied -= Refresh;
        _store.CustomizationApplied -= OnCustomized;
        _shares.ForEach(s => s.Dispose());
        _store.PropertyChanged -= OnStoreChanged;
    }

    /// <summary>The cards for the tile's settings and the devices as they are now. A card that shows the same stays as it is.</summary>
    internal void Refresh()
    {
        _facts = FactsNow();
        var sensors = DeviceReadings.Of(_store);
        _lookedMs = ClockMs();
        IsOrdered = _spec.RowOrder is { Count: > 0 };
        (var shown, HiddenCards) = DeviceCards.Split(sensors, _spec);
        KeyedRows.Sync(_cards, shown, row => row.Key, card => card.Key, card => new DeviceCardItem(card), (row, card) => row.Update(card, GroupsOf(card)));
        var used = _cards.SelectMany(c => c.Groups).SelectMany(g => g.Readings).Select(r => r.Sensor).ToHashSet();
        foreach (var old in _shares.Where(s => !used.Contains(s.Item)).ToList())
        {
            old.Dispose(); // the sensor has a new object, or isn't shown any more
            _shares.Remove(old);
        }

        RefreshLegend();

        HiddenText = HiddenCards.Count == 0 ? "" : $"Hidden: {string.Join(", ", HiddenCards.Select(c => c.Title))}.";
        SwitchedOffText = _store.SwitchedOff.Count == 0 ? "" : $"Switched off: {string.Join(", ", _store.SwitchedOff.Select(g => g.Name))}.";
        EmptyText = _cards.Count > 0 ? ""
            : HiddenCards.Count > 0 ? "All devices are hidden."
            : _store.Sensors.Count == 0 || _store.IsSettling ? ReadingState.WaitingForSensors.Text
            : "No device has a reading.";
    }

    /// <param name="preview">The colours while they are being chosen; null = the tile's own.</param>
    internal void RefreshInks(TileSpec? preview = null)
    {
        Inks = new ReadingInks(preview ?? _spec);
        RefreshLegend();
    }

    private void RefreshLegend()
    {
        var legend = Inks.IsOneColour ? [] : _cards.SelectMany(c => c.Groups).SelectMany(g => g.Readings).Select(r => r.Sensor.Kind).DistinctBy(ReadingColours.Of).OrderBy(ReadingColours.Of)
            .Select(k => new LegendEntry(ReadingColours.NameOf(ReadingColours.Of(k)), Inks.Of(k))).ToList();
        if (!legend.SequenceEqual(Legend))
        {
            Legend = legend;
        }
    }

    /// <summary>All devices there are, also the hidden ones, in their order.</summary>
    internal IReadOnlyList<string> AllKeys()
    {
        var shown = _spec.Clone();
        shown.HiddenRows = null;
        return [.. DeviceCards.Build(DeviceReadings.Of(_store), shown).Select(c => c.Key)];
    }

    private List<DeviceCardGroup> GroupsOf(DeviceCard card) =>
        [.. card.Groups.Select(g => new DeviceCardGroup(g.Heading ?? "", g.Style == CardGroupStyle.Cores,
            [.. g.SensorIds.Select(id => _store.SensorsById.GetValueOrDefault(id)).OfType<SensorItem>().Select(s => new DeviceCardReading(ShownFor(s, card), s.Id, card.Labels.GetValueOrDefault(s.Id) ?? s.ListName))],
            g.StartsFolded)).Where(g => g.Readings.Count > 0)];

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
    /// The first readings make the cards; what else shows up in the first half minute comes together when that is over
    /// (<see cref="SensorStore.IsSettling"/>), and later things, such as a fan that turns for the first time, within a minute.
    /// </summary>
    private void OnValues(long timestampUnixMs)
    {
        foreach (var share in _shares)
        {
            share.Update();
        }

        var isLate = _cards.Count > 0 || HiddenCards.Count > 0;
        var now = ClockMs();
        if (isLate && (_store.IsSettling || now - _lookedMs < RebuildEveryMs))
        {
            return;
        }

        _lookedMs = now;
        if (FactsNow() != _facts)
        {
            Refresh();
        }
    }

    private int FactsNow()
    {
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
