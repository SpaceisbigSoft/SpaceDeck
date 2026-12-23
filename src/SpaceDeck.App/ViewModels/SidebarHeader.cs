using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// The sidebar's first line in the new look: "All within limits" with the clock beside it, or what is wrong
/// (<see cref="StatusLineService.Header"/>). The classic look only says when the readings stopped (<see cref="Store"/>).
/// </summary>
public sealed partial class SidebarHeader : ObservableObject, IDisposable
{
    private readonly StatusLineService _status;

    [ObservableProperty]
    private string _clock = "";

    public SidebarHeader(SensorStore store, StatusLineService status)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(status);
        Store = store;
        _status = status;
        status.PropertyChanged += OnStatusChanged;
        UiClock.Tick += Tick;
        Tick();
    }

    public SensorStore Store { get; }

    public string Text => _status.Header.Text;

    /// <summary>All is well: the only time there is room, and calm, for a clock.</summary>
    public bool IsCalm => _status.Header.Severity == StatusSeverity.Calm;

    /// <summary>For the symbol.</summary>
    public BarState Mark => MarkOf(_status.Header.Severity);

    public bool IsProblem => Mark != BarState.Normal;

    internal static BarState MarkOf(StatusSeverity severity) => severity switch
    {
        StatusSeverity.Critical => BarState.Critical,
        StatusSeverity.Warning => BarState.Warning,
        _ => BarState.Normal,
    };

    public void Dispose()
    {
        _status.PropertyChanged -= OnStatusChanged;
        UiClock.Tick -= Tick;
    }

    private void Tick() => Clock = Appearance.Time(DateTime.Now);

    private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StatusLineService.Header))
        {
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(IsCalm));
            OnPropertyChanged(nameof(Mark));
            OnPropertyChanged(nameof(IsProblem));
        }
    }
}
