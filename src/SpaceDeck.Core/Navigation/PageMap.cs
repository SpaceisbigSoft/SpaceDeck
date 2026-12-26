namespace SpaceDeck.Core.Navigation;

/// <summary>A place in the new menu.</summary>
/// <param name="Page">The page's key.</param>
/// <param name="Tab">The tab's key; null = whichever is open there.</param>
public readonly record struct PagePlace(string Page, string? Tab = null);

/// <summary>
/// The menu's pages by key. The classic menu's twelve keys are used all over (saved settings, notifications, setup); in the
/// new menu several of them became tabs, which keep the same key. So every key opens the right page in both looks.
/// </summary>
public static class PageMap
{
    public const string Dashboard = "overview";
    public const string Sensors = "sensors";
    public const string History = "history";
    public const string Alerts = "alerts";
    public const string FanProfiles = "profiles";
    public const string Stability = "stability";
    public const string Screens = "screens";
    public const string Settings = "settings";

    /// <summary>The new menu, in its order.</summary>
    public static IReadOnlyList<string> Pages { get; } = [Dashboard, Sensors, History, Alerts, FanProfiles, Stability, Screens, Settings];

    /// <summary>Where each page of the classic menu is in the new one.</summary>
    private static readonly Dictionary<string, PagePlace> Classic = new(StringComparer.Ordinal)
    {
        ["overview"] = new(Dashboard),
        ["sensors"] = new(Sensors, "sensors"),
        ["voltages"] = new(Sensors, "voltages"),
        ["fans"] = new(Sensors, "fans"),
        ["history"] = new(History, "history"),
        ["recordings"] = new(History, "recordings"),
        ["stability"] = new(Stability),
        ["alerts"] = new(Alerts),
        ["automation"] = new(FanProfiles, "automation"),
        ["settings"] = new(Settings, "settings"),
        ["diagnostics"] = new(Settings, "diagnostics"),
        ["about"] = new(Settings, "about"),
    };

    /// <summary>
    /// The place a key means: one of the classic menu, a page of the new one, or "page/tab" (<see cref="KeyOf"/>). Null for
    /// an unknown one, e.g. saved by a newer version.
    /// </summary>
    public static PagePlace? Find(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        if (Classic.TryGetValue(key, out var place))
        {
            return place;
        }

        var parts = key.Split('/', 2);
        return Pages.Contains(parts[0]) ? new PagePlace(parts[0], parts.Length == 2 && parts[1].Length > 0 ? parts[1] : null) : null;
    }

    /// <summary>The page of the classic menu that shows this place, or the closest one: the screens are set up in its Settings.</summary>
    public static string ToClassic(PagePlace place) =>
        place.Tab is { } tab && Classic.TryGetValue(tab, out var same) && same.Page == place.Page ? tab : place.Page switch
        {
            FanProfiles => "automation",
            Screens => "settings",
            _ => place.Page,
        };

    /// <summary>The key to save: the classic menu's where it has one, so an older version finds the page too.</summary>
    public static string KeyOf(PagePlace place)
    {
        var classic = ToClassic(place);
        return Find(classic) == place || place.Tab is null && classic == place.Page ? classic
            : place.Tab is { } tab ? $"{place.Page}/{tab}"
            : place.Page;
    }
}
