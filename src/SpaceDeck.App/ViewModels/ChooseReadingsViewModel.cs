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

    internal ReadingChoiceGroup(string name, IReadOnlyList<ReadingChoice> rows)
    {
        Name = name;
        Rows = rows;
        foreach (var row in rows)
        {
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ReadingChoice.IsShown) && !_isBusy)
                {
                    OnPropertyChanged(nameof(All));
                }
            };
        }
    }

    public string Name { get; }

    public IReadOnlyList<ReadingChoice> Rows { get; }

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
/// writes only what differs from the standard selection, so readings that a later version adds still come by themselves.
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
    private readonly IReadOnlyList<ReadingChoice> _rows;
    private readonly HashSet<string> _before;
    private readonly HashSet<string> _standard;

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
        Heading = $"Rows of “{card.Title}”";
        _before = [.. card.Groups.SelectMany(g => g.SensorIds)];

        // What the card has without any choice for its readings. The device may be switched off as a whole: that doesn't count here.
        var ids = card.AllSensorIds.ToHashSet(StringComparer.Ordinal);
        ids.UnionWith(_before);
        var plain = spec.Clone();
        plain.Rows = Without(plain.Rows, ids);
        plain.HiddenRows = Without(plain.HiddenRows, [.. ids, card.Key]);
        var standard = DeviceCards.Build(DeviceReadings.Of(store), plain).FirstOrDefault(c => c.Key == card.Key) ?? card;
        _standard = [.. standard.Groups.SelectMany(g => g.SensorIds)];

        var cores = standard.Groups.Concat(card.Groups).Where(g => g.Style == CardGroupStyle.Cores).SelectMany(g => g.SensorIds).ToHashSet(StringComparer.Ordinal);
        var known = all.DistinctBy(s => s.Id).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var sensors = card.AllSensorIds.Concat(_before).Distinct(StringComparer.Ordinal).Select(known.GetValueOrDefault).OfType<SensorItem>().ToList();
        ReadingChoice Row(SensorItem s, string name, string group) => new(s, name, group, _before.Contains(s.Id));
        List<ReadingChoiceGroup> groups = [];
        foreach (var (kind, name) in Kinds)
        {
            var rows = sensors.Where(s => !cores.Contains(s.Id) && ReadingColours.Of(s.Kind) == kind).OrderBy(s => s.IsAdvanced).Select(s => Row(s, s.ListName, name)).ToList();
            if (rows.Count > 0)
            {
                groups.Add(new ReadingChoiceGroup(name, rows));
            }
        }

        if (cores.Count > 0)
        {
            groups.Add(new ReadingChoiceGroup("Cores", [.. sensors.Where(s => cores.Contains(s.Id))
                .Select(s => Row(s, s.IsRenamed ? s.Name : DeviceCards.ShortCoreName(s.OriginalName) ?? s.ListName, "Cores"))]));
        }

        Groups = groups;
        _rows = [.. groups.SelectMany(g => g.Rows)];
        foreach (var row in _rows)
        {
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ReadingChoice.IsShown))
                {
                    Refresh();
                }
            };
        }

        store.CatalogApplied += FindSensors;
        Refresh();
    }

    public string Heading { get; }

    public IReadOnlyList<ReadingChoiceGroup> Groups { get; }

    public void Dispose() => _store.CatalogApplied -= FindSensors;

    /// <summary>Writes the choice into the tile. What it says about other devices, and about readings that aren't here now, stays.</summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        foreach (var row in _rows.Where(r => r.IsShown != _before.Contains(r.Id)))
        {
            var isStandard = _standard.Contains(row.Id);
            spec.HiddenRows = With(spec.HiddenRows, row.Id, isIn: !row.IsShown && isStandard);
            spec.Rows = With(spec.Rows, row.Id, isIn: row.IsShown && !isStandard);
        }
    }

    [RelayCommand]
    private void SelectAll() => Show(_ => true);

    [RelayCommand]
    private void SelectStandard() => Show(_standard.Contains);

    private void Show(Func<string, bool> isShown)
    {
        foreach (var row in _rows)
        {
            row.IsShown = isShown(row.Id);
        }
    }

    private void Refresh()
    {
        var shown = _rows.Count(r => r.IsShown);
        CanApply = shown > 0;
        Summary = _rows.Count == 0 ? "This device has no readings at the moment."
            : shown == 0 ? "Select at least one. To hide the whole device, use its menu on the dashboard."
            : $"{shown} of {_rows.Count} selected";
    }

    /// <summary>A new sensor list: the same readings have new objects, and some may be gone.</summary>
    private void FindSensors()
    {
        foreach (var row in _rows)
        {
            row.Sensor = _store.SensorsById.GetValueOrDefault(row.Id);
        }
    }

    private static List<string>? Without(List<string>? list, HashSet<string> ids) => list?.Where(id => !ids.Contains(id)).ToList() is { Count: > 0 } left ? left : null;

    private static List<string>? With(List<string>? list, string id, bool isIn)
    {
        List<string> result = [.. (list ?? []).Where(i => i != id)];
        if (isIn)
        {
            result.Add(id);
        }

        return result.Count > 0 ? result : null;
    }
}
