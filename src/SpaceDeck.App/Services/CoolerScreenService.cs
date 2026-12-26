using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.App.Services;

/// <summary>
/// Cooler screens (<c>docs/SCREEN-PIPE.md</c>): one <see cref="CoolerScreenViewModel"/> per screen the collector reports,
/// each drawing its dashboard or ready-made display and sending it while it is on and the collector is connected. Settings → Cooler screen
/// shows them. UI thread.
/// </summary>
/// <remarks>
/// Nothing is sent unless the user turned a screen on. Frames stop when a screen is turned off, its dashboard is
/// deleted, the collector disconnects (or is too old) and when the app exits; nothing is ever re-sent on its own, so the
/// collector turns the cooler's screen black about 20 s later. When the readings stop while a dashboard is on, one last frame says
/// so (<see cref="StoppedScreen"/>) and nothing follows until they are back. A replay window never draws on a cooler.
/// </remarks>
public sealed class CoolerScreenService : ObservableObject, IDisposable
{
    private readonly SensorStore _store;
    private readonly DashboardViewModel _dashboards;
    private readonly AppSettings _settings;
    private readonly DialogService _dialogs;
    private bool _disposed;
    private bool _wasCoolerSilent;

    /// <summary>What the last few screens that went away were sent last, for when they are back; the newest at the end.</summary>
    private readonly List<(string HardwareId, SentFrame Sent)> _sentBefore = [];

    private const int MostSentBefore = 4;

    public CoolerScreenService(SensorStore store, DashboardViewModel dashboards, AppSettings settings, DialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(dashboards);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dialogs);
        _store = store;
        _dashboards = dashboards;
        _settings = settings;
        _dialogs = dialogs;
        if (AppMode.IsReplay)
        {
            return;
        }

        store.PropertyChanged += OnStoreChanged;
        store.CatalogApplied += Refresh;
        dashboards.Dashboards.CollectionChanged += OnDashboardsChanged;
        Themes.SkinManager.SkinChanged += OnSkinChanged;
        Refresh();
    }

    /// <summary>"Edit layout" in a cooler screen's row: the main window shows that dashboard in edit mode.</summary>
    public event Action<DashboardDocumentViewModel>? EditLayoutRequested;

    public ObservableCollection<CoolerScreenViewModel> Screens { get; } = [];

    public bool IsEmpty => Screens.Count == 0;

    /// <summary>For the page while <see cref="IsEmpty"/>: just after a start it isn't known yet whether there is a screen.</summary>
    public string EmptyText => (_store.IsSettling && !AppMode.IsReplay ? "Waiting for the cooler’s screen." : "No cooler with a screen is connected.")
        + " It appears here once FanControl runs with SpaceDeck’s Lian Li plugin and the plugin reports the screen.";

    public ObservableCollection<DashboardDocumentViewModel> Dashboards => _dashboards.Dashboards;

    /// <summary>The collector is connected and takes frames from this app.</summary>
    internal bool CanSend => !_disposed && _store.SupportsScreens && _store.CollectorChangesRefused is null;

    /// <summary>Why nothing can be sent right now (for a screen that is on), or null.</summary>
    internal string? Blocked => _disposed ? "Off"
        : _store.ConnectionState != ConnectionState.Connected ? "Waiting for the collector…"
        : _store.CollectorProtocolVersion < ProtocolInfo.ScreenVersion ? "The collector is older than this app: update it to use cooler screens."
        : _store.CollectorChangesRefused is { } refused ? refused
        : IsCoolerSilent ? CoolerSilence.Text
        : null;

    private bool IsCoolerSilent => CoolerSilence.IsSilent(_store.CoolerRestart, _store.SourceStatuses);

    /// <summary>
    /// "No readings since 9:14 PM" while the readings are stopped, else null. Always null in the classic look: there the
    /// dashboard goes on with dashes, as before 0.3.
    /// </summary>
    internal string? NoReadings => _store.IsStale && Themes.SkinManager.NewLook ? _store.StaleText : null;

    /// <summary>What a ready-made display on this screen says now; null while no sensors are known yet.</summary>
    internal ArtModel? DisplayModel(ScreenTarget target) => PumpDisplaySource.Of(_store, target.HardwareId);

    /// <summary>The readings are stopped, for a ready-made display: it has one rule for both looks, unlike <see cref="NoReadings"/>.</summary>
    internal string? NoReadingsForDisplay => PumpDisplaySource.Stopped(_store);

    internal void Save() => _settings.Save();

    internal DashboardDocumentViewModel? FindDashboard(string? id) =>
        id is null ? null : _dashboards.Dashboards.FirstOrDefault(d => d.Id == id);

    /// <summary>Makes the built-in "Cooler screen" dashboard for this screen; null while no sensors are known yet.</summary>
    internal DashboardDocumentViewModel? CreateDefaultDashboard(ScreenTarget target)
    {
        if (_store.Sensors.Count == 0)
        {
            return null;
        }

        return _dashboards.AddDashboard(DefaultDashboard.CreateCoolerScreen(_store.Sensors, target.HardwareId, target.Width, target.Height));
    }

    /// <summary>
    /// After asking: replaces <paramref name="dashboard"/>'s tiles with the built-in layout for this screen (and makes it
    /// a screen layout). Its name, background and everything else stay. False when cancelled or there are no sensors yet.
    /// </summary>
    internal bool ResetLayout(DashboardDocumentViewModel dashboard, ScreenTarget target)
    {
        ArgumentNullException.ThrowIfNull(dashboard);
        if (_store.Sensors.Count == 0)
        {
            _dialogs.ShowError("The default layout is built from the detected sensors. Wait until the collector is connected, then try again.");
            return false;
        }

        if (!_dialogs.Confirm($"Replace every tile on \"{dashboard.Name}\" with the default cooler screen layout (large numbers filling the screen)?"))
        {
            return false;
        }

        dashboard.ApplyScreenLayout(DefaultDashboard.CreateCoolerScreen(_store.Sensors, target.HardwareId, target.Width, target.Height));
        return true;
    }

    internal void RequestEditLayout(DashboardDocumentViewModel dashboard) => EditLayoutRequested?.Invoke(dashboard);

    internal void ShowError(string message) => _dialogs.ShowError(message);

    internal string? PickFile(string title, string filter) => _dialogs.PickOpenFile(title, filter);

    internal string? PickFolder(string title) => _dialogs.PickFolder(title);

    /// <summary>
    /// Tells each dashboard whether a cooler screen shows it (<see cref="DashboardDocumentViewModel.ScreenUse"/>): one
    /// that fits the screen's area is then edited in the square frame and drawn as that area. Once set it stays while the
    /// screen shows the dashboard, so dragging a tile out of the frame doesn't take the frame away.
    /// </summary>
    internal void UpdateScreenUse()
    {
        foreach (var dashboard in _dashboards.Dashboards)
        {
            var screen = Screens.FirstOrDefault(s => s.ShowsDashboard(dashboard));
            if (screen is null)
            {
                dashboard.ScreenUse = null;
                continue;
            }

            if (dashboard.ScreenUse is null)
            {
                var size = new DashboardScreen { Width = screen.Target.Width, Height = screen.Target.Height };
                if (dashboard.Document.Screen is not null || ScreenLayoutGrid.For(size).Contains(dashboard.Document.Tiles))
                {
                    dashboard.ScreenUse = size;
                }
            }
        }
    }

    internal Task SendAsync(string hardwareId, byte[] jpeg, CancellationToken cancellationToken) => _store.Client.SendScreenFrameAsync(hardwareId, jpeg, cancellationToken);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _store.PropertyChanged -= OnStoreChanged;
        _store.CatalogApplied -= Refresh;
        _dashboards.Dashboards.CollectionChanged -= OnDashboardsChanged;
        Themes.SkinManager.SkinChanged -= OnSkinChanged;
        foreach (var screen in Screens)
        {
            screen.Dispose();
        }

    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SensorStore.IsStale))
        {
            foreach (var screen in Screens.Where(s => s.IsDisplayMode || Themes.SkinManager.NewLook))
            {
                screen.OnReadingsStoppedOrBack();
            }
        }

        if (e.PropertyName == nameof(SensorStore.IsSettling))
        {
            OnPropertyChanged(nameof(EmptyText));
        }

        if (e.PropertyName is nameof(SensorStore.Screens) or nameof(SensorStore.ConnectionState)
            or nameof(SensorStore.CollectorProtocolVersion) or nameof(SensorStore.SupportsScreens)
            or nameof(SensorStore.CollectorChangesRefused))
        {
            Refresh();
        }
        else if (e.PropertyName is nameof(SensorStore.CoolerRestart) or nameof(SensorStore.SourceStatuses) && IsCoolerSilent != _wasCoolerSilent)
        {
            Refresh(); // drawing for a cooler that takes nothing only costs time
        }
    }

    private void OnDashboardsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var screen in Screens)
        {
            screen.OnDashboardsChanged();
        }

        UpdateScreenUse();
    }

    /// <summary>Raised for a new look and a new accent too.</summary>
    private void OnSkinChanged()
    {
        foreach (var screen in Screens)
        {
            screen.OnSkinChanged();
        }
    }

    /// <summary>One row per reported screen (settings are kept for screens that are away), then each starts or stops.</summary>
    private void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        _wasCoolerSilent = IsCoolerSilent;
        var reported = _store.Screens;
        foreach (var gone in Screens.Where(s => reported.All(r => r.HardwareId != s.HardwareId)).ToList())
        {
            if (gone.LastSent is { } last)
            {
                _sentBefore.Add((gone.HardwareId, last));
                if (_sentBefore.Count > MostSentBefore)
                {
                    _sentBefore.RemoveAt(0);
                }
            }

            gone.Dispose();
            Screens.Remove(gone);
        }

        foreach (var target in reported)
        {
            if (Screens.FirstOrDefault(s => s.HardwareId == target.HardwareId) is { } existing)
            {
                existing.Target = target;
                continue;
            }

            var settings = _settings.CoolerScreens.FirstOrDefault(s => s.HardwareId == target.HardwareId);
            if (settings is null)
            {
                settings = new CoolerScreenSettings { HardwareId = target.HardwareId };
                _settings.CoolerScreens.Add(settings); // saved with the first change
            }

            var screen = new CoolerScreenViewModel(this, settings, target);
            if (_sentBefore.FindIndex(s => s.HardwareId == target.HardwareId) is var at and >= 0)
            {
                screen.TakeOver(_sentBefore[at].Sent);
                _sentBefore.RemoveAt(at);
            }

            Screens.Add(screen);
        }

        OnPropertyChanged(nameof(IsEmpty));
        foreach (var screen in Screens)
        {
            screen.UpdateRunning();
        }

        UpdateScreenUse();
    }
}
