using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.ViewModels;

/// <summary>All voltages, with standard rails checked against ATX tolerance.</summary>
public sealed partial class VoltagesViewModel : ObservableObject
{
    private readonly SensorStore _store;

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    private RailStatus _overallStatus = RailStatus.Unknown;

    /// <summary>What the new look's table says while it has no row.</summary>
    [ObservableProperty]
    private EmptyList? _empty;

    public VoltagesViewModel(SensorStore store, SensorsViewModel sensors)
    {
        Sensors = sensors;
        Themes.SkinManager.SkinChanged += () => OnPropertyChanged(nameof(OverallStatus)); // re-color the summary

        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        var view = new ListCollectionView(store.Sensors);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorItem.GroupName)));
        view.Filter = o => o is SensorItem { Kind: SensorKind.Voltage, IsHidden: false };
        View = view;
        Themes.SkinManager.NewLookChanged += (_, _) =>
        {
            if (!Themes.SkinManager.NewLook)
            {
                view.SortDescriptions.Clear(); // sorted by the new table's headings; the classic page may have none to undo it
            }

            UpdateSummary(); // each look counts and words it its own way
        };

        store.CatalogApplied += () =>
        {
            view.Refresh();
            UpdateEmpty();
        };
        store.CustomizationApplied += _ =>
        {
            view.Refresh();
            UpdateEmpty();
            UpdateSummary();
        };
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStore.LastUpdate) or nameof(SensorStore.IsStale))
            {
                UpdateSummary();
            }
        };
        UpdateEmpty();
        UpdateSummary();
    }

    public ICollectionView View { get; }

    /// <summary>What the buttons in a row of the new look's table do.</summary>
    public SensorsViewModel Sensors { get; }

    private void UpdateEmpty() =>
        Empty = !View.IsEmpty ? null : _store.Sensors.Count == 0 ? SensorWords.Empty("voltage", null, isFiltered: false) : new EmptyList("No voltage to show.");

    private void UpdateSummary()
    {
        if (_store.LastUpdate is null)
        {
            (OverallStatus, Summary) = (RailStatus.Unknown, Themes.LookWords.Pick("Waiting for data…", "Waiting for the first readings."));
            return;
        }

        var rails = _store.Sensors.Where(s => s is { Kind: SensorKind.Voltage, HasNominal: true, IsHidden: false }).ToList();
        (OverallStatus, Summary) = Themes.SkinManager.NewLook
            ? VoltageRails.Summarize([.. rails.Where(r => r.HasTolerance).Select(Words)], [.. rails.Where(r => !r.HasTolerance).Select(r => (r.RailStatus, r.DisplayValue))])
            : VoltageRails.Summarize([.. rails.Select(Words)]);

        static (RailStatus, string) Words(SensorItem r) => (r.RailStatus, $"{r.Name} {r.DisplayValue} ({r.DeviationText})");
    }
}
