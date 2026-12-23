using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceDeck.App.ViewModels;

/// <summary>One tab of a <see cref="TabbedPageViewModel"/>.</summary>
/// <param name="Key">Stable name for links and for remembering the tab, e.g. "fans".</param>
/// <param name="Page">The page's view model; its view comes from the DataTemplates.</param>
public sealed record PageTab(string Key, string Title, object Page);

/// <summary>
/// A page that links open at one of its parts ("diagnostics" in Settings). <see cref="TabbedPageViewModel"/> is one; a page
/// that is one long list can be one too.
/// </summary>
public interface IPageWithParts
{
    /// <summary>The key of the part that is open; null = nothing in particular.</summary>
    string? OpenPart { get; }

    /// <summary>Opens the part with this key; false (and no change) if there is none.</summary>
    bool Show(string key);
}

/// <summary>A page of the new look that holds several of the earlier pages as tabs (Sensors, History, Fan profiles, Screens).</summary>
public class TabbedPageViewModel : ObservableObject, IPageWithParts
{
    private PageTab _selectedTab;

    public TabbedPageViewModel(params PageTab[] tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentOutOfRangeException.ThrowIfZero(tabs.Length);
        Tabs = tabs;
        _selectedTab = tabs[0];
    }

    public IReadOnlyList<PageTab> Tabs { get; }

    public PageTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            // A tab strip that is taken down (the look was changed) lets go of its choice: the page keeps it.
            if (value is not null)
            {
                SetProperty(ref _selectedTab, value);
            }
        }
    }

    public string? OpenPart => SelectedTab.Key;

    /// <inheritdoc />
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
