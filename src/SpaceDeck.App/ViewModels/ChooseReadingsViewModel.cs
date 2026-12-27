using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceDeck.App.ViewModels;

public sealed partial class ChooseReadingsViewModel : ObservableObject, IDisposable
{
    public ChooseReadingsViewModel(SensorStore store, DeviceCard card, IReadOnlyList<SensorItem> all, TileSpec spec)
    {
    }

    public void Dispose()
    {
    }
}
