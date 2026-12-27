using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>One reading on a card.</summary>
public sealed record DeviceCardReading(SensorItem Sensor, string Label);

/// <summary>The readings of a card under one small heading, or under none.</summary>
/// <param name="Heading">Empty = none.</param>
/// <param name="IsCores">The small grid of a processor's cores.</param>
public sealed record DeviceCardGroup(string Heading, bool IsCores, IReadOnlyList<DeviceCardReading> Readings)
{
    /// <summary>The same sensors under the same names: then nothing is drawn anew.</summary>
    internal bool Shows(DeviceCardGroup other) => Heading == other.Heading && IsCores == other.IsCores && Readings.SequenceEqual(other.Readings);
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

    [ObservableProperty]
    private IReadOnlyList<DeviceCardGroup> _groups = [];

    /// <summary>What the rules made of the device.</summary>
    public DeviceCard Card { get; private set; } = card;

    public string Key => Card.Key;

    /// <summary>For a screen reader, as the button only shows three dots.</summary>
    public string MenuName => $"Menu for {Title}";

    public string ChooseName => $"Choose rows for {Title}";

    public string FullName => KindText.Length == 0 ? Title : $"{Title}, {KindText}";

    internal void Update(DeviceCard card, IReadOnlyList<DeviceCardGroup> groups)
    {
        Card = card;
        Title = card.Title;
        KindText = card.KindText;
        HiddenText = card.HiddenCount == 0 ? "All readings shown" : string.Create(CultureInfo.CurrentCulture, $"{card.HiddenCount} hidden");
        if (groups.Count != Groups.Count || groups.Where((g, i) => !g.Shows(Groups[i])).Any())
        {
            Groups = groups;
        }
    }
}

/// <summary>The colour of each kind of reading as chosen on a tile, made to stand out from the skin's background.</summary>
public sealed class ReadingInks(TileSpec spec)
{
    private readonly TileSpec _spec = spec.Clone(); // the tile's own changes only show with new inks
    private readonly Dictionary<SensorKind, Brush> _brushes = [];

    /// <summary>All kinds in one colour: then there is nothing to explain.</summary>
    public bool IsOneColour => _spec.OneColour is not null;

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

    /// <summary>What the cards depend on besides the sensor list: which sensors have delivered, and which fans have turned.</summary>
    private int _facts;

    /// <summary>In place of the cards while there are none: what it waits for.</summary>
    [ObservableProperty]
    private string _emptyText = "";

    /// <summary>"Hidden: Samsung SSD 980." below the cards.</summary>
    [ObservableProperty]
    private string _hiddenText = "";

    /// <summary>"Switched off: drives, network adapters." below the cards.</summary>
    [ObservableProperty]
    private string _switchedOffText = "";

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

    /// <summary>Every reading on the cards.</summary>
    internal IEnumerable<SensorItem> Shown => _cards.SelectMany(c => c.Groups).SelectMany(g => g.Readings).Select(r => r.Sensor);

    public void Dispose()
    {
        _store.ValuesApplied -= OnValues;
        _store.CatalogApplied -= Refresh;
        _store.CustomizationApplied -= OnCustomized;
        _store.PropertyChanged -= OnStoreChanged;
    }

    /// <summary>The cards for the tile's settings and the devices as they are now. A card that shows the same stays as it is.</summary>
    internal void Refresh()
    {
        _facts = FactsNow();
        var all = Build(_store, WithoutHiddenDevices(_spec));
        var cards = Build(_store, _spec).Where(c => !IsHidden(c.Key)).ToList();
        HiddenCards = [.. all.Where(c => IsHidden(c.Key))];
        KeyedRows.Sync(_cards, cards, row => row.Key, card => card.Key, card => new DeviceCardItem(card), (row, card) => row.Update(card, GroupsOf(card)));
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
        var legend = Inks.IsOneColour ? [] : Shown.Select(s => s.Kind).DistinctBy(ReadingColours.Of).OrderBy(ReadingColours.Of)
            .Select(k => new LegendEntry(ReadingColours.NameOf(ReadingColours.Of(k)), Inks.Of(k))).ToList();
        if (!legend.SequenceEqual(Legend))
        {
            Legend = legend;
        }
    }

    /// <summary>The cards of a tile in their order, for this PC.</summary>
    internal static IReadOnlyList<DeviceCard> Build(SensorStore store, TileSpec spec) => DeviceCards.Build(DeviceReadings.Of(store), spec);

    /// <summary>The same settings with every device shown.</summary>
    internal TileSpec WithoutHiddenDevices(TileSpec spec)
    {
        var shown = spec.Clone();
        shown.HiddenRows = spec.HiddenRows?.Where(id => _store.SensorsById.ContainsKey(id)).ToList();
        return shown;
    }

    private bool IsHidden(string key) => _spec.HiddenRows?.Contains(key) == true;

    private List<DeviceCardGroup> GroupsOf(DeviceCard card) =>
        [.. card.Groups.Select(g => new DeviceCardGroup(g.Heading ?? "", g.Style == CardGroupStyle.Cores, DeviceCardNames.Label(
            [.. g.SensorIds.Select(id => _store.SensorsById.GetValueOrDefault(id)).OfType<SensorItem>()]))).Where(g => g.Readings.Count > 0)];

    private void OnValues(long timestampUnixMs)
    {
        if (FactsNow() != _facts)
        {
            Refresh(); // a first reading came in, or a fan turned for the first time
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

    private void OnCustomized(string? sensorId) => Refresh();

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SensorStore.SwitchedOff) or nameof(SensorStore.IsSettling))
        {
            Refresh();
        }
    }
}
