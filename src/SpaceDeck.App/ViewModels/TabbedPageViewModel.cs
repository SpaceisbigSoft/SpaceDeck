using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceDeck.App.ViewModels;

/// <summary>One tab of a <see cref="TabbedPageViewModel"/>.</summary>
/// <param name="Key">Stable name for links and for remembering the tab, e.g. "fans".</param>
/// <param name="Page">The page's view model; its view comes from the DataTemplates.</param>
public sealed record PageTab(string Key, string Title, object Page);

/// <summary>A page of the new look that holds several of the earlier pages as tabs (Sensors, History, Fan profiles, Screens).</summary>
public sealed partial class TabbedPageViewModel : ObservableObject
{
    [ObservableProperty]
    private PageTab _selectedTab;

    public TabbedPageViewModel(params PageTab[] tabs)
    {
        ArgumentOutOfRangeException.ThrowIfZero(tabs.Length);
        Tabs = tabs;
        _selectedTab = tabs[0];
    }

    public IReadOnlyList<PageTab> Tabs { get; }

    /// <summary>Opens the tab with this key; false (and no change) if there is none.</summary>
    public bool Show(string key)
    {
        if (Tabs.FirstOrDefault(t => t.Key == key) is not { } tab)
        {
            return false;
        }

        SelectedTab = tab;
        return true;
    }
}
