using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Navigation;
using SpaceDeck.Core.Search;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// Which page is open. The classic list (<see cref="NavItems"/>) and the new look's menu (<see cref="Pages"/>) always point
/// at the same place (<see cref="PageMap"/>), so the look can be switched at any moment without losing it.
/// </summary>
public sealed partial class MainViewModel
{
    private MenuPage _selectedPage = null!; // set by CreatePages

    /// <summary>Both lists are being moved: their own change events have nothing to do.</summary>
    private bool _moving;

    [ObservableProperty]
    private bool _isLive;

    /// <summary>"Live", "Waiting" or "No readings", under the new look's menu.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveTip))]
    private string _liveText = "Waiting";

    /// <summary>Why the fan profile couldn't be switched, or can't be at all; null = nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FanProfileLabel))]
    private string? _fanProfileProblem;

    public string LiveTip => $"{LiveText}. Opens Troubleshooting";

    public string FanProfileLabel => FanProfileProblem ?? "Fan profile";

    /// <summary>The new look's menu.</summary>
    public IReadOnlyList<MenuPage> Pages { get; private set; } = [];

    /// <summary>The new look's open page; each keeps its last tab.</summary>
    public MenuPage SelectedPage
    {
        get => _selectedPage;
        set
        {
            // Null: a menu that is taken down (the look was changed) lets go of its choice.
            if (value is not null && value != _selectedPage)
            {
                Go(new PagePlace(value.Key));
            }
        }
    }

    /// <summary>What the new look shows: the open page, or its open tab.</summary>
    public object ShownPage => SelectedPage.Tabs?.SelectedTab.Page ?? SelectedPage.Page;

    /// <summary>The dashboards, for the new look's header.</summary>
    public DashboardViewModel Dashboards { get; private set; } = null!; // set by CreatePages

    /// <summary>The status line's button; none where "Show dashboard", "Show all" or "Show checks" would lead to what is already on screen.</summary>
    public StatusAction? StatusLineAction =>
        Status.Line.Action is { } action && !LeadsHere(action, Here, Dashboards.IsShowing) ? action : null;

    /// <summary>The quieter button beside it: "Remove its tiles…".</summary>
    public StatusAction? StatusLineSecondAction => Status.Line.Second;

    /// <summary>Not null, so that it has no size where there is none.</summary>
    public string StatusLineShortText => Status.Line.ShortText ?? "";

    internal static bool LeadsHere(StatusAction action, PagePlace here, Func<StatusAction, bool> isShowing) =>
        (here.Page == PageMap.Dashboard && isShowing(action))
        || (here.Page == PageMap.Alerts && action.Kind == StatusActionKind.ShowAll)
        || (here == new PagePlace(PageMap.Settings, SettingsIndex.Troubleshooting) && action.Kind == StatusActionKind.ShowChecks);

    /// <summary>What the window shows, in either look.</summary>
    private object? CurrentPage => SkinManager.NewLook ? ShownPage : SelectedNav?.Page;

    /// <summary>Where the new look is.</summary>
    private PagePlace Here => new(SelectedPage.Key, (SelectedPage.Page as IPageWithParts)?.OpenPart);

    /// <summary>
    /// Opens a page by its key, in either look: one of the classic menu ("fans", "diagnostics"), of the new one ("screens")
    /// or with its tab ("screens/cooler"). An unknown key changes nothing.
    /// </summary>
    public void Open(string? key)
    {
        if (PageMap.Find(key) is { } place)
        {
            Go(place);
        }
    }

    private void CreatePages(DashboardViewModel dashboard, FanProfilesViewModel profiles, ScreensPageViewModel screens, SettingsPageViewModel settingsPage)
    {
        Dashboards = dashboard;
        Pages =
        [
            new(PageMap.Dashboard, "Dashboard", MenuIcons.Dashboard, dashboard),
            new(PageMap.Sensors, "Sensors", MenuIcons.Thermometer, new TabbedPageViewModel(
                Tab("sensors", "All sensors"), Tab("fans", "Fans and pump"), Tab("voltages", "Voltages"))),
            new(PageMap.History, "History", MenuIcons.Chart, new TabbedPageViewModel(
                Tab("history", "Charts"), Tab("recordings", "Recordings"))),
            new(PageMap.Alerts, "Alerts", MenuIcons.Bell, Classic("alerts").Page),
            new(PageMap.FanProfiles, "Fan profiles", MenuIcons.Fan, new TabbedPageViewModel(
                new PageTab("profiles", "Profiles", profiles), Tab("automation", "Automatic switching"))) { StartsGroup = true },
            new(PageMap.Stability, "Stability", MenuIcons.Shield, Classic("stability").Page),
            new(PageMap.Screens, "Screens", MenuIcons.Screen, screens),
            new(PageMap.Settings, "Settings", MenuIcons.Gear, settingsPage) { IsAtBottom = true },
        ];
        _selectedPage = Pages[0];
        _selectedPage.IsOpen = true;

        foreach (var page in Pages)
        {
            if (page.Page is INotifyPropertyChanged parts and IPageWithParts)
            {
                parts.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(TabbedPageViewModel.SelectedTab) or nameof(IPageWithParts.OpenPart) && page == SelectedPage && !_moving)
                    {
                        Go(Here, isThere: true);
                    }
                };
            }
        }

        var alerts = Pages.First(p => p.Key == PageMap.Alerts);
        alerts.Badge = Status.Badge;
        Status.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Services.StatusLineService.Badge))
            {
                alerts.Badge = Status.Badge;
            }
            else if (e.PropertyName == nameof(Services.StatusLineService.Line))
            {
                NoteNewLimitsSeen();
                OnPropertyChanged(nameof(StatusLineAction));
                OnPropertyChanged(nameof(StatusLineSecondAction));
                OnPropertyChanged(nameof(StatusLineShortText));
                UpdateLive(); // "Waiting" ends with the line's
            }
        };
        UpdateLive();
        dashboard.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.Selected))
            {
                OnPropertyChanged(nameof(StatusLineAction));
            }
        };

        dashboard.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.Selected))
            {
                TellOpenDashboard();
            }
        };

        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        SkinManager.NewLookChanged += (_, _) =>
        {
            Arrived();
            // The old look's picker has let go of its choice by then.
            dispatcher.BeginInvoke(ShowCurrentProfile, System.Windows.Threading.DispatcherPriority.Background);
        };

        NavItem Classic(string key) => NavItems.First(n => n.Key == key);

        PageTab Tab(string key, string title) => new(key, title, Classic(key).Page);
    }

    /// <summary>Opens a place in both looks' lists. <paramref name="isThere"/>: its page has already opened that part itself.</summary>
    private void Go(PagePlace place, bool isThere = false)
    {
        _moving = true;
        try
        {
            var page = Pages.First(p => p.Key == place.Page);
            if (!isThere && place.Tab is { } tab && page.Page is IPageWithParts parts)
            {
                parts.Show(tab);
            }

            foreach (var other in Pages)
            {
                other.IsOpen = other == page;
            }

            SetProperty(ref _selectedPage, page, nameof(SelectedPage));

            // From the asked place where it names one: the classic look mustn't depend on which parts the new page has.
            var classic = PageMap.ToClassic(place.Tab is null ? Here : place);
            SelectedNav = NavItems.First(n => n.Key == classic);
        }
        finally
        {
            _moving = false;
        }

        Arrived();
    }

    partial void OnSelectedNavChanged(NavItem? oldValue, NavItem? newValue)
    {
        if (_moving)
        {
            return;
        }

        if (newValue is not null)
        {
            Open(newValue.Key);
        }
        else if (oldValue is not null)
        {
            // The classic list was taken down with its look.
            _moving = true;
            SelectedNav = oldValue;
            _moving = false;
        }
    }

    /// <summary>A page came on screen: brings it up to date and remembers it for the next start.</summary>
    private void Arrived()
    {
        OnPropertyChanged(nameof(ShownPage));
        TellOpenDashboard();
        OnPropertyChanged(nameof(StatusLineAction));
        switch (CurrentPage)
        {
            case RecordingsViewModel recordings:
                recordings.Refresh();
                break;
            case AutomationViewModel automation:
                automation.LoadProfiles(); // FanControl configs may have changed
                break;
            case FanProfilesViewModel profiles:
                profiles.Refresh();
                break;
        }

        UpdatePageVisibility();
        _settings.LastPage = SkinManager.NewLook ? PageMap.KeyOf(Here) : SelectedNav?.Key;
        _settings.Save();
    }

    /// <summary>The status line offers no way to the dashboard that is open already.</summary>
    private void TellOpenDashboard() => Status.OpenDashboardId = SelectedPage.Key == PageMap.Dashboard ? Dashboards.Selected?.Id : null;

    private void UpdateLive()
    {
        IsLive = _store.ConnectionState == ConnectionState.Connected && !_store.IsStale && _store.LastUpdate is not null;
        LiveText = IsLive ? AppMode.IsReplay ? "Replay" : "Live" : NotLiveText(_store.LastUpdate is not null, Status.Line.Severity);
    }

    /// <summary>A start isn't called "No readings" while the status line still waits for the first ones.</summary>
    internal static string NotLiveText(bool hadReadings, StatusSeverity line) => !hadReadings && line == StatusSeverity.Waiting ? "Waiting" : "No readings";
}
