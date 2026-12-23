using SpaceDeck.App.Services;

namespace SpaceDeck.App.ViewModels;

/// <summary>The "Profiles" tab of Fan profiles: FanControl's saved configurations, as on the dashboard tile.</summary>
public sealed class FanProfilesViewModel(FanProfileService service)
{
    /// <summary>The list and the switching. Lives as long as the app, so it always follows a switch made elsewhere.</summary>
    public FanProfilesTile Profiles { get; } = new(service);

    /// <summary>Reads FanControl's list again: configurations can come and go while SpaceDeck runs.</summary>
    public void Refresh()
    {
        service.Refresh();
        Profiles.Reload();
    }
}
