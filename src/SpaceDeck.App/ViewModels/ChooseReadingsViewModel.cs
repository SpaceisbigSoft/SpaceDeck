using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.ViewModels;

/// <summary>One reading in the list of a device.</summary>
public sealed partial class ReadingChoice : ObservableObject
{
    private readonly string _group;

    [ObservableProperty]
    private bool _isShown;

    /// <summary>The live reading; null while the sensor is gone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGone))]
    private SensorItem? _sensor;

    internal ReadingChoice(SensorItem sensor, string name, string group, bool isShown)
    {
        Id = sensor.Id;
        Name = name;
        _group = group;
        _sensor = sensor;
        _isShown = isShown;
    }

    public string Id { get; }

    public string Name { get; }

    public bool IsGone => Sensor is null;

    /// <summary>For a screen reader: "Core 1, Clocks".</summary>
    public string Spoken => $"{Name}, {_group}";
}

/// <summary>The readings of one kind, under a box that switches all of them.</summary>
public sealed partial class ReadingChoiceGroup : ObservableObject
{
    private bool _isBusy;

    internal ReadingChoiceGroup(string name) => Name = name;

    public string Name { get; }

    public ObservableCollection<ReadingChoice> Rows { get; } = [];

    internal void Insert(int index, ReadingChoice row)
    {
        Rows.Insert(Math.Min(index, Rows.Count), row);
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReadingChoice.IsShown) && !_isBusy)
            {
                OnPropertyChanged(nameof(All));
            }
        };
        OnPropertyChanged(nameof(All));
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
    /// <summary>The names of the groups, in their order.</summary>
    private static readonly (ReadingColour Kind, string Name)[] Kinds =
    [
        (ReadingColour.Temperature, "Temperatures"), (ReadingColour.Load, "Load and use"), (ReadingColour.Power, "Power"), (ReadingColour.Voltage, "Voltages"),
        (ReadingColour.Fan, "Fans and pump"), (ReadingColour.Clock, "Clocks"), (ReadingColour.Data, "Data"), (ReadingColour.Other, "Other"),
    ];

    private readonly SensorStore _store;
    private readonly TileSpec _spec;
    private readonly Dictionary<string, ReadingChoice> _rows = new(StringComparer.Ordinal);
    private DeviceCard _card;
    private HashSet<string> _before; // what the card shows as it is saved
    private HashSet<string> _standard;
    private int _delivered;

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
        _before = ShownOf(card);
        _standard = [.. card.StandardSensorIds];
        AddRows(card, all);
        _delivered = Delivered();
        store.CatalogApplied += FindSensors;
        store.ValuesApplied += OnValues;
        Refresh();
    }

    private static HashSet<string> ShownOf(DeviceCard card) => [.. card.Groups.SelectMany(g => g.SensorIds)];

    /// <summary>Adds the readings of the card that have no row yet, each in its place.</summary>
    private void AddRows(DeviceCard card, IReadOnlyList<SensorItem> all)
    {
        // The entry of each core, also of those switched off now: the card as it is when nobody chose.
        var plain = DeviceCards.Build(DeviceReadings.Of(_store), new TileSpec { Type = WidgetType.Devices }).FirstOrDefault(c => c.Key == card.Key) ?? card;
        var cores = plain.Groups.Where(g => g.Style == CardGroupStyle.Cores).SelectMany(g => g.SensorIds).Where(_standard.Contains).ToHashSet(StringComparer.Ordinal);
        var known = all.DistinctBy(s => s.Id).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var sensors = card.AllSensorIds.Concat(_before).Distinct(StringComparer.Ordinal).Select(known.GetValueOrDefault).OfType<SensorItem>().ToList();
        List<(string Name, List<SensorItem> Sensors)> groups =
        [
            .. Kinds.Select(k => (k.Name, sensors.Where(s => !cores.Contains(s.Id) && ReadingColours.Of(s.Kind) == k.Kind).OrderBy(s => s.IsAdvanced).ToList())).Where(g => g.Item2.Count > 0),
        ];
        if (cores.Count > 0)
        {
            groups.Insert(Math.Min(1, groups.Count), ("Cores", [.. sensors.Where(s => cores.Contains(s.Id))]));
        }

        for (var g = 0; g < groups.Count; g++)
        {
            for (var r = 0; r < groups[g].Sensors.Count; r++)
            {
                if (!_rows.ContainsKey(groups[g].Sensors[r].Id))
                {
                    AddRow(groups[g].Sensors[r], card, groups[g].Name, g, r);
                }
            }
        }
    }

    private void AddRow(SensorItem sensor, DeviceCard card, string groupName, int groupIndex, int index)
    {
        var group = Groups.FirstOrDefault(g => g.Name == groupName);
        if (group is null)
        {
            Groups.Insert(Math.Min(groupIndex, Groups.Count), group = new ReadingChoiceGroup(groupName));
        }

        var row = _rows[sensor.Id] = new ReadingChoice(sensor, card.Labels.GetValueOrDefault(sensor.Id) ?? sensor.ListName, groupName, _before.Contains(sensor.Id));
        group.Insert(index, row);
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReadingChoice.IsShown))
            {
                Refresh();
            }
        };
    }

    public string Heading { get; }

    public ObservableCollection<ReadingChoiceGroup> Groups { get; } = [];

    public void Dispose()
    {
        _store.CatalogApplied -= FindSensors;
        _store.ValuesApplied -= OnValues;
    }

    /// <summary>Writes the choice into the tile. What it says about other devices, and about readings that aren't here now, stays.</summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (_rows.Values.Any(r => r.IsShown != _before.Contains(r.Id)))
        {
            DeviceCards.Choose(spec, _card, _rows.Values.Where(r => r.IsShown).Select(r => r.Id));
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

    /// <summary>A new sensor list: the same readings have new objects, some may be gone, others new.</summary>
    private void FindSensors()
    {
        _delivered = Delivered();
        foreach (var row in _rows.Values)
        {
            row.Sensor = _store.SensorsById.GetValueOrDefault(row.Id);
        }

        if (DeviceCards.Build(DeviceReadings.Of(_store), _spec).FirstOrDefault(c => c.Key == _card.Key) is { } card)
        {
            // What the card shows by itself can change with it. A tick that wasn't touched follows; one that was stays.
            var untouched = _rows.Values.Where(r => r.IsShown == _before.Contains(r.Id)).ToList();
            var gone = _card.AllSensorIds.Except(card.AllSensorIds).ToHashSet(StringComparer.Ordinal);
            _before = [.. ShownOf(card), .. _before.Where(gone.Contains)];
            _standard = [.. card.StandardSensorIds, .. _standard.Where(gone.Contains)];
            untouched.ForEach(r => r.IsShown = _before.Contains(r.Id));
            AddRows(card, _store.Sensors);

            // Those that are gone stay its readings, so that what was chosen for them is saved too.
            _card = card with { AllSensorIds = [.. card.AllSensorIds, .. gone], StandardSensorIds = [.. _standard] };
        }

        Refresh();
    }

    /// <summary>A sensor in the list counts once it has given a reading.</summary>
    private void OnValues(long timestampUnixMs)
    {
        if (Delivered() != _delivered)
        {
            FindSensors();
        }
    }

    private int Delivered() => _store.Sensors.Count(s => s.HasDelivered);
}
