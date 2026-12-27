using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>One reading in the list of a device.</summary>
public sealed partial class ReadingChoice : ObservableObject
{
    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    private string _name = "";

    /// <summary>The name of its group.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    private string _group = "";

    /// <summary>The live reading; null while the sensor is gone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGone))]
    private SensorItem? _sensor;

    internal ReadingChoice(SensorItem sensor)
    {
        Id = sensor.Id;
        IsAdvanced = sensor.IsAdvanced;
        _sensor = sensor;
    }

    public string Id { get; }

    internal bool IsAdvanced { get; }

    public bool IsGone => Sensor is null;

    /// <summary>For a screen reader: "Core 1, Clocks".</summary>
    public string Spoken => $"{Name}, {Group}";
}

/// <summary>The readings of one kind, under a box that switches all of them.</summary>
public sealed partial class ReadingChoiceGroup : ObservableObject
{
    private bool _isBusy;

    internal ReadingChoiceGroup(string name) => Name = name;

    public string Name { get; }

    public ObservableCollection<ReadingChoice> Rows { get; } = [];

    /// <summary>Its rows are others, or one was switched.</summary>
    internal void Changed()
    {
        if (!_isBusy)
        {
            OnPropertyChanged(nameof(All));
        }
    }

    public string Spoken => $"All of {Name}";

    /// <summary>Null = some of them.</summary>
    public bool? All
    {
        get => Rows.All(r => r.IsShown) ? true : Rows.Any(r => r.IsShown) ? null : false;
        set
        {
            _isBusy = true;
            foreach (var row in Rows)
            {
                row.IsShown = value == true;
            }

            _isBusy = false;
            OnPropertyChanged();
        }
    }
}

/// <summary>
/// "Choose rows…" of one device on a Devices tile: which of its readings the card shows. Works on a copy; <see cref="ApplyTo"/>
/// saves only what differs from the standard selection (<see cref="DeviceCards.Choose"/>).
/// </summary>
public sealed partial class ChooseReadingsViewModel : ObservableObject, IDisposable
{
    private const string Cores = "Cores";

    /// <summary>The names of the groups, in their order.</summary>
    private static readonly (ReadingColour Kind, string Name)[] Kinds =
    [
        (ReadingColour.Temperature, "Temperatures"), (ReadingColour.Load, "Load and use"), (ReadingColour.Power, "Power"), (ReadingColour.Voltage, "Voltages"),
        (ReadingColour.Fan, "Fans and pump"), (ReadingColour.Clock, "Clocks"), (ReadingColour.Data, "Data"), (ReadingColour.Other, "Other"),
    ];

    private readonly SensorStore _store;
    private readonly TileSpec _spec;
    private readonly Dictionary<string, ReadingChoice> _rows = new(StringComparer.Ordinal);

    /// <summary>The readings the user switched, and whether each was in the standard selection then. The others follow the card.</summary>
    private readonly Dictionary<string, bool> _switched = new(StringComparer.Ordinal);
    private DeviceCard _card;
    private HashSet<string> _standard = [];
    private int _facts;
    private bool _isFollowing;

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    private bool _canApply;

    public ChooseReadingsViewModel(SensorStore store, DeviceCard card, IReadOnlyList<SensorItem> all, TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(spec);
        _store = store;
        _card = card;
        _spec = spec;
        Heading = $"Rows of “{card.Title}”";
        Follow(card, all);
        _facts = FactsNow();
        store.CatalogApplied += FindSensors;
        store.ValuesApplied += OnValues;
    }

    /// <summary>Makes the rows those of the card. A reading that is gone keeps its row, where it is.</summary>
    private void Follow(DeviceCard card, IReadOnlyList<SensorItem> all)
    {
        _isFollowing = true;
        var known = all.DistinctBy(s => s.Id).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var shown = card.Groups.SelectMany(g => g.SensorIds).ToHashSet(StringComparer.Ordinal);
        List<string> order = [.. card.AllSensorIds.Union(shown).Where(known.ContainsKey)];
        var there = order.ToHashSet(StringComparer.Ordinal);
        _standard = [.. card.StandardSensorIds, .. _standard.Where(id => !there.Contains(id))];

        // The entry of each core, also of those switched off now: the card as it is when nobody chose.
        var plain = DeviceCards.Build(DeviceReadings.Of(_store), new TileSpec { Type = WidgetType.Devices }).FirstOrDefault(c => c.Key == card.Key) ?? card;
        var cores = plain.Groups.Where(g => g.Style == CardGroupStyle.Cores).SelectMany(g => g.SensorIds).Where(_standard.Contains).ToHashSet(StringComparer.Ordinal);
        foreach (var id in order)
        {
            var sensor = known[id];
            if (!_rows.TryGetValue(id, out var row))
            {
                _rows[id] = row = new ReadingChoice(sensor);
                row.PropertyChanged += OnRowChanged;
            }

            row.Name = card.Labels.GetValueOrDefault(id) ?? sensor.ListName;
            row.Group = cores.Contains(id) ? Cores : Kinds.First(k => k.Kind == ReadingColours.Of(sensor.Kind)).Name;
            row.IsShown = _switched.ContainsKey(id) ? row.IsShown : shown.Contains(id);
        }

        var before = "";
        foreach (var id in Groups.SelectMany(g => g.Rows).Select(r => r.Id).ToList())
        {
            if (!there.Contains(id))
            {
                order.Insert(order.IndexOf(before) + 1, id);
            }

            before = id;
        }

        var rows = order.Select(id => _rows[id]).OrderBy(r => r.IsAdvanced).ToLookup(r => r.Group);
        var names = Kinds.Select(k => k.Name).Where(rows.Contains).ToList();
        if (rows.Contains(Cores))
        {
            names.Insert(Math.Min(1, names.Count), Cores);
        }

        Arrange(Groups, [.. names.Select(n => Groups.FirstOrDefault(g => g.Name == n) ?? new ReadingChoiceGroup(n))]);
        foreach (var group in Groups)
        {
            Arrange(group.Rows, [.. rows[group.Name]]);
            group.Changed();
        }

        _isFollowing = false;
        Refresh();
    }

    /// <summary>Makes a list like the wanted one. What is in both isn't touched: the box with the focus keeps it.</summary>
    private static void Arrange<T>(ObservableCollection<T> list, IReadOnlyList<T> wanted)
    {
        foreach (var item in list.Except(wanted).ToList())
        {
            list.Remove(item);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (list.IndexOf(wanted[i]) is var at && at < 0)
            {
                list.Insert(i, wanted[i]);
            }
            else if (at != i)
            {
                list.Move(at, i);
            }
        }
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReadingChoice.IsShown) && !_isFollowing && sender is ReadingChoice row)
        {
            _switched[row.Id] = _standard.Contains(row.Id);
            Groups.First(g => g.Rows.Contains(row)).Changed();
            Refresh();
        }
    }

    public string Heading { get; }

    public ObservableCollection<ReadingChoiceGroup> Groups { get; } = [];

    public void Dispose()
    {
        _store.CatalogApplied -= FindSensors;
        _store.ValuesApplied -= OnValues;
    }

    /// <summary>Writes what the user switched into the tile, and nothing else.</summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (_switched.Count > 0)
        {
            // By the standard selection of the moment it was switched: that can be another one now, and again when a sensor is back.
            var card = _card with { AllSensorIds = [.. _rows.Keys], StandardSensorIds = [.. _rows.Keys.Where(id => _switched.TryGetValue(id, out var was) ? was : _standard.Contains(id))] };
            DeviceCards.Choose(spec, card, _rows.Values.Where(r => r.IsShown).Select(r => r.Id), _rows.Values.Where(r => r.IsShown != _switched.ContainsKey(r.Id)).Select(r => r.Id));
        }
    }

    [RelayCommand]
    private void SelectAll() => Show(_ => true);

    [RelayCommand]
    private void SelectStandard() => Show(_standard.Contains);

    private void Show(Func<string, bool> isShown)
    {
        foreach (var row in _rows.Values)
        {
            row.IsShown = isShown(row.Id);
        }
    }

    private void Refresh()
    {
        // One that isn't there now keeps its tick, but doesn't fill the card. With the whole device gone, the ticks are all there is.
        var shown = _rows.Values.Count(r => r.IsShown);
        CanApply = shown > 0 && (_rows.Values.Any(r => r.IsShown && !r.IsGone) || _rows.Values.All(r => r.IsGone));
        Summary = _rows.Count == 0 ? "This device has no readings at the moment."
            : shown == 0 ? "Select at least one. To hide the whole device, use its menu on the dashboard."
            : !CanApply ? "What is selected isn’t found at the moment. Select at least one other."
            : $"{shown} of {_rows.Count} selected";
    }

    /// <summary>A new sensor list: the same readings have new objects, some may be gone, others new, and the standard selection another.</summary>
    private void FindSensors()
    {
        _facts = FactsNow();
        foreach (var row in _rows.Values)
        {
            row.Sensor = _store.SensorsById.GetValueOrDefault(row.Id);
        }

        if (DeviceCards.Build(DeviceReadings.Of(_store), _spec).FirstOrDefault(c => c.Key == _card.Key) is { } card)
        {
            Follow(_card = card, _store.Sensors);
        }
        else
        {
            Refresh();
        }
    }

    private void OnValues(long timestampUnixMs)
    {
        if (FactsNow() != _facts)
        {
            FindSensors();
        }
    }

    /// <summary>What of the readings changes a card: the first one of a sensor, and a fan that turns for the first time.</summary>
    private int FactsNow()
    {
        var facts = new HashCode();
        foreach (var sensor in _store.Sensors)
        {
            facts.Add((sensor.HasDelivered, sensor.Kind == SensorKind.Fan ? Sections.HasTurned(sensor) : null));
        }

        return facts.ToHashCode();
    }
}
