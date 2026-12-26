using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Search;

namespace SpaceDeck.App.ViewModels;

/// <summary>Screens (new look): every place besides the main window where SpaceDeck shows readings, one tab each.</summary>
public sealed class ScreensPageViewModel : TabbedPageViewModel
{
    public ScreensPageViewModel(SidebarSettingsViewModel sidebar, CoolerScreenService coolerScreens, CoolerRestartViewModel coolerRestart,
        RemoteSettingsViewModel remote, DialogService dialogs, DashboardViewModel dashboards)
        : base([.. SettingsIndex.ScreensTabs.Select(t => new PageTab(t.Key, t.Title, t.Key switch
        {
            SettingsIndex.SidebarTab => sidebar,
            SettingsIndex.CoolerTab => new CoolerScreenPageViewModel(coolerScreens, coolerRestart),
            SettingsIndex.PhoneTab => new PhonePageViewModel(remote),
            SettingsIndex.MonitorsTab => new OtherMonitorsViewModel(dialogs, dashboards),
            _ => new OtherProgramsViewModel(remote),
        }))])
    {
    }

    /// <summary>
    /// The status line's "Fix…": the cooler tab, at the panel that restarts the cooler's USB connection. Open the page first.
    /// </summary>
    public void ShowCoolerRestart()
    {
        Show(SettingsIndex.CoolerTab);
        ((CoolerScreenPageViewModel)SelectedTab.Page).RequestRestartPanel();
    }
}

/// <summary>Screens → Cooler screen: the cooler's USB connection when it has stopped answering, and what its screen shows.</summary>
public sealed class CoolerScreenPageViewModel(CoolerScreenService screens, CoolerRestartViewModel restart)
{
    private bool _restartPanelWanted;

    public CoolerScreenService Screens { get; } = screens;

    public CoolerRestartViewModel Restart { get; } = restart;

    /// <summary>The view should bring the restart panel into sight (<see cref="TakeRestartPanelRequest"/>).</summary>
    public event Action? RestartPanelRequested;

    internal void RequestRestartPanel()
    {
        _restartPanelWanted = true;
        RestartPanelRequested?.Invoke();
    }

    /// <summary>True once per request: also for a view that is only made after it.</summary>
    internal bool TakeRestartPanelRequest()
    {
        var wanted = _restartPanelWanted;
        _restartPanelWanted = false;
        return wanted;
    }
}

/// <summary>Screens → Phone: the dashboards in a browser on the home network, and alerts through ntfy.</summary>
public sealed record PhonePageViewModel(RemoteSettingsViewModel Remote);

/// <summary>Screens → Other programs: /data.json and /metrics.</summary>
public sealed record OtherProgramsViewModel(RemoteSettingsViewModel Remote);

/// <summary>A dashboard that has, or had, its own window.</summary>
public sealed record DashboardWindowRow(string DashboardId, string Name, string State, string ButtonText)
{
    /// <summary>For a screen reader: which window the button is about.</summary>
    public string ButtonName => $"{ButtonText} {Name}";
}

/// <summary>Screens → Other monitors: the dashboards in their own windows, and opening another one.</summary>
public sealed partial class OtherMonitorsViewModel : ObservableObject
{
    private readonly DialogService _dialogs;
    private readonly DashboardViewModel _dashboards;

    /// <summary>What came of "New dashboard…"; null before it.</summary>
    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoWindows))]
    private IReadOnlyList<DashboardWindowRow> _windows = [];

    public OtherMonitorsViewModel(DialogService dialogs, DashboardViewModel dashboards)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(dashboards);
        _dialogs = dialogs;
        _dashboards = dashboards;
        Dashboards = dashboards.Dashboards;
        dialogs.DashboardWindowsChanged += Refresh;
        Dashboards.CollectionChanged += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<DashboardDocumentViewModel> Dashboards { get; }

    public bool HasNoWindows => Windows.Count == 0;

    /// <summary>Reads the list again (also when the page is shown: a dashboard may have a new name).</summary>
    public void Refresh()
    {
        List<DashboardWindowRow> rows =
        [
            .. _dialogs.DashboardWindowList().Select(w =>
                new DashboardWindowRow(w.DashboardId, w.Name, PlacedWindows.StateText(w), w.IsOpen ? "Bring to front" : "Open")),
        ];
        if (!rows.SequenceEqual(Windows))
        {
            Windows = rows; // only when something changed, so that a button isn't replaced under the mouse
        }
    }

    [RelayCommand]
    private void NewForSmallScreen()
    {
        if (_dashboards.NewSmallScreenDashboard() is { } made)
        {
            Status = _dialogs.DashboardWindowList().Any(w => w.DashboardId == made.Id && w.IsOpen)
                ? $"Made “{made.Name}” and opened it."
                : $"Made “{made.Name}”. Choose “Open a dashboard…” above to show it.";
        }
    }

    [RelayCommand]
    private void Open(string? dashboardId)
    {
        if (Dashboards.FirstOrDefault(d => d.Id == dashboardId) is { } dashboard)
        {
            _dialogs.OpenDashboardWindow(dashboard);
        }
    }
}
