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
    private string _summary = "Waiting for data…";

    [ObservableProperty]
    private RailStatus _overallStatus = RailStatus.Unknown;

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
        };

        store.CatalogApplied += view.Refresh;
        store.CustomizationApplied += _ =>
        {
            view.Refresh();
            UpdateSummary();
        };
        store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SensorStore.LastUpdate) or nameof(SensorStore.IsStale))
            {
                UpdateSummary();
            }
        };
    }

    public ICollectionView View { get; }

    /// <summary>What the buttons in a row of the new look's table do.</summary>
    public SensorsViewModel Sensors { get; }

    private void UpdateSummary()
    {
        var rails = _store.Sensors.Where(s => s is { Kind: SensorKind.Voltage, HasNominal: true, IsHidden: false });
        (OverallStatus, Summary) = VoltageRails.Summarize([.. rails.Select(r => (r.RailStatus, $"{r.Name} {r.DisplayValue} ({r.DeviationText})"))]);
    }
}
