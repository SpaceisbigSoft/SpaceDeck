using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>A fan's speed sensor paired with the duty (%) FanControl is driving it at, when available.</summary>
public sealed class FanRow
{
    public FanRow(SensorItem fan, SensorItem? duty)
    {
        Fan = fan;
        Duty = duty;
    }

    public SensorItem Fan { get; }

    public SensorItem? Duty { get; }

    public string Name => BoardChips.Named(Fan.ListName, Chip);

    /// <summary>The motherboard's chip it is on, where the tile has another of its name; not on the Fans page, which is grouped by chip.</summary>
    public string? Chip { get; init; }

    public string GroupName => Fan.GroupName;

    public bool HasDuty => Duty is not null;

    /// <summary>
    /// Pairs each fan speed sensor with its duty sensor. LHM names a header's duty sensor (Control) the same as its
    /// speed sensor (Fan) on the same chip. For a few boards it doesn't ("Pump Fan #1" and "Pump Fan" on MSI's X870 and B850): there
    /// the one with the same number on the chip belongs to it, unless its name is another fan's.
    /// </summary>
    public static IEnumerable<FanRow> Build(IEnumerable<SensorItem> sensors)
    {
        var all = sensors.ToList();
        var controls = all
            .Where(s => s.Kind == SensorKind.Control)
            .GroupBy(s => (s.HardwareId, s.OriginalName))
            .ToDictionary(g => g.Key, g => g.First());

        var fans = all.Where(s => s.Kind == SensorKind.Fan).ToList();
        foreach (var fan in fans)
        {
            if (!controls.TryGetValue((fan.HardwareId, fan.OriginalName), out var duty) && fan.HardwareKind == HardwareKind.SuperIo)
            {
                var id = Core.Dashboards.FullSpeedLearner.ControlIdFor(fan.Id);
                duty = controls.Values.FirstOrDefault(c => c.Id == id
                    && (IsNamedFor(c, fan) || !fans.Exists(f => f.HardwareId == c.HardwareId && IsNamedFor(c, f))));
            }

            yield return new FanRow(fan, duty);
        }

        // "CPU Fan PWM Control" for "CPU Fan"; "System Fan #10 Control" not for "System Fan #1".
        static bool IsNamedFor(SensorItem control, SensorItem fan) =>
            $"{control.OriginalName} ".StartsWith($"{fan.OriginalName} ", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Every fan and pump header with RPM and duty. Read-only: FanControl does the controlling.</summary>
public sealed partial class FansViewModel : ObservableObject
{
    public const string AllFans = "All";
    public const string Spinning = "Spinning";
    public const string Stopped = "Stopped";

    private readonly SensorStore _store;
    private int _shownFans;

    [ObservableProperty]
    private string _searchText = "";

    /// <summary><see cref="AllFans"/>, <see cref="Spinning"/> or <see cref="Stopped"/>.</summary>
    [ObservableProperty]
    private string _filter = AllFans;

    /// <summary>What the table says when nothing is left to show; null while there are rows.</summary>
    [ObservableProperty]
    private EmptyList? _empty;

    public FansViewModel(SensorStore store, SensorsViewModel sensors)
    {
        Sensors = sensors;
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        var view = new ListCollectionView(Rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FanRow.GroupName)));
        View = view;
        var table = new ListCollectionView(store.Sensors);
        table.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorItem.GroupName)));
        table.Filter = o => o is SensorItem fan && IsShown(fan);
        Table = table;
        store.ValuesApplied += _ => FollowFilter();
        store.CatalogApplied += Rebuild;
        store.CustomizationApplied += _ => Rebuild(); // renamed / hidden fans
        RefreshTable(); // says "No fan yet." until the first sensors come
    }

    public ObservableCollection<FanRow> Rows { get; } = [];

    public ICollectionView View { get; }

    /// <summary>The same fans for the new look's table, searched and filtered.</summary>
    public ICollectionView Table { get; }

    /// <summary>What the buttons in a row do.</summary>
    public SensorsViewModel Sensors { get; }

    partial void OnSearchTextChanged(string value) => RefreshTable();

    partial void OnFilterChanged(string value) => RefreshTable();

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = "";
        Filter = AllFans;
    }

    private bool IsShown(SensorItem fan) =>
        fan is { Kind: SensorKind.Fan, IsHidden: false }
        && (Filter == AllFans || (Filter == Spinning ? fan.Value is >= 1 : fan.Value is < 1))
        && SensorsViewModel.MatchesSearch(fan, SearchText);

    /// <summary>A fan that starts or stops joins or leaves a filtered list; the list stays untouched while none does.</summary>
    private void FollowFilter()
    {
        if (Filter != AllFans && ShownFans() != _shownFans)
        {
            RefreshTable();
        }
    }

    private int ShownFans()
    {
        var hash = default(HashCode);
        foreach (var sensor in _store.Sensors)
        {
            if (sensor.Kind == SensorKind.Fan && IsShown(sensor))
            {
                hash.Add(sensor.Id, StringComparer.Ordinal);
            }
        }

        return hash.ToHashCode();
    }

    private void RefreshTable()
    {
        Table.Refresh();
        _shownFans = ShownFans();
        Empty = !Table.IsEmpty ? null
            : SensorWords.Empty(Filter == AllFans ? "fan" : Filter == Spinning ? "spinning fan" : "stopped fan", SearchText, Filter != AllFans);
    }

    private void Rebuild()
    {
        Rows.Clear();
        foreach (var row in FanRow.Build(_store.Sensors).Where(r => !r.Fan.IsHidden))
        {
            Rows.Add(row);
        }

        RefreshTable();
    }
}
