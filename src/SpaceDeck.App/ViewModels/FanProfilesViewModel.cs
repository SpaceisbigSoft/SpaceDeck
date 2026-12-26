using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Automation;

namespace SpaceDeck.App.ViewModels;

/// <summary>The "Profiles" tab of Fan profiles: FanControl's saved configurations, as on the dashboard tile.</summary>
public sealed class FanProfilesViewModel(FanProfileService service, AppSettings settings) : ObservableObject
{
    /// <summary>The list and the switching. Lives as long as the app, so it always follows a switch made elsewhere.</summary>
    public FanProfilesTile Profiles { get; } = new(service);

    /// <summary>What "Switch" does to the rules of the other tab; null while they are off. Told again each time the tab opens.</summary>
    public string? PauseNote => PauseWords.BeforeSwitching(settings.Automation);

    /// <summary>Reads FanControl's list again: configurations can come and go while SpaceDeck runs.</summary>
    public void Refresh()
    {
        service.Refresh();
        Profiles.Reload();
        OnPropertyChanged(nameof(PauseNote));
    }
}
