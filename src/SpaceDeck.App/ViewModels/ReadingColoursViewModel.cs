using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceDeck.App.ViewModels;

public sealed partial class ReadingColoursViewModel : ObservableObject
{
    public ReadingColoursViewModel(TileSpec spec, Action preview)
    {
    }

    public void Cancel()
    {
    }
}
