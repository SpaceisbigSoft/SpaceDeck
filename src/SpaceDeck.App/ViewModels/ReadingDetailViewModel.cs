using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceDeck.App.ViewModels;

public sealed partial class ReadingDetailViewModel : ObservableObject, IDisposable
{
    public ReadingDetailViewModel(SensorStore store, SensorItem sensor, System.Windows.Media.Brush ink)
    {
    }

    public Action<SensorItem>? EditLimits { get; init; }

    public Action<SensorItem>? OpenHistory { get; init; }

    public void Dispose()
    {
    }
}
