using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// The Dashboard page: one or more user-built dashboards shown as tabs, each a grid of tiles. The first one is
/// generated from the detected hardware; after that everything is the user's: add, move, resize, restyle, and
/// keep several dashboards ("Main", "Gaming", "Second monitor").
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly DashboardServices _services;
    private readonly AppSettings _settings;
    private readonly LayoutHistory _history = new();

    /// <summary>One step or one restore is being carried out: the saves it makes are no steps of their own.</summary>
    private bool _busy;

    private bool _isDiscarding;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveLeftCommand), nameof(MoveRightCommand))]
    private DashboardDocumentViewModel? _selected;

    [ObservableProperty]
    private bool _isEditing;

    /// <summary>"Layout saved." with one Undo: after Done, or after a change made without editing, until the next edit.</summary>
    [ObservableProperty]
    private bool _showLayoutSaved;

    /// <summary>The words before that Undo: "Layout saved.", or "Changes discarded.".</summary>
    [ObservableProperty]
    private string _layoutSavedText = LayoutSaved;

    private const string LayoutSaved = "Layout saved.";

    public DashboardViewModel(SensorStore store, FanProfileService fanProfiles, DashboardRepository repository, DialogService dialogs, AppSettings settings, SensorLinker linker)
    {
        ArgumentNullException.ThrowIfNull(store);
        _services = new DashboardServices(store, fanProfiles, repository, dialogs, linker) { Settings = settings };
        _settings = settings;

        foreach (var doc in repository.LoadAll())
        {
            Dashboards.Add(NewViewModel(doc));
        }

        if (repository.LoadProblem is { } problem)
        {
            StorageNotices.Shared.Report("dashboards", problem);
        }

        _history.Track(Capture());
        Selected = Dashboards.FirstOrDefault(d => d.Id == settings.LastDashboard) ?? Dashboards.FirstOrDefault();
        _services.Dialogs.AllDashboards = () => Dashboards;
        Dashboards.CollectionChanged += (_, _) =>
        {
            MoveLeftCommand.NotifyCanExecuteChanged();
            MoveRightCommand.NotifyCanExecuteChanged();
            _services.Dialogs.OnDashboardsChanged();
        };
        _services.Dialogs.SelectedDashboard = () => Selected;
        store.CatalogApplied += OnCatalogApplied;
        store.ValuesApplied += _ => OnValuesApplied();

        // Renamed/corrected sensors: rebuild tiles so titles and chart labels follow.
        store.CustomizationApplied += _ =>
        {
            foreach (var dashboard in Dashboards)
            {
                dashboard.Rebuild();
            }
        };

        linker.Relinked += moves =>
        {
            if (moves.Count == 0)
            {
                return;
            }

            if (_busy)
            {
                Replace(); // part of a larger step
                return;
            }

            // One step for all dashboards. Undo brings back the tiles with the missing sensor, as they were; the alert limits,
            // the name and History stay with the new one, where nothing is lost.
            var name = store.SensorsById.TryGetValue(moves[0].NewId, out var sensor) ? sensor.Name : "another";
            AsStep(LayoutStepNames.ReplaceSensor(name), Replace);

            void Replace()
            {
                foreach (var dashboard in Dashboards)
                {
                    foreach (var (oldId, newId) in moves)
                    {
                        dashboard.ReplaceSensor(oldId, newId);
                    }
                }
            }
        };
        linker.OneReplaced += (from, sensor) => OfferRest(from, sensor.HardwareId);

        // Chart colors and number sizes are taken from the skin when tiles are built.
        Themes.SkinManager.SkinChanged += () =>
        {
            foreach (var dashboard in Dashboards)
            {
                dashboard.Rebuild();
            }
        };
    }

    public ObservableCollection<DashboardDocumentViewModel> Dashboards { get; } = [];

    public SensorStore Store => _services.Store;

    /// <summary>True until the first catalog arrives when there's no saved dashboard to show yet.</summary>
    public bool IsWaiting => Dashboards.Count == 0;

    partial void OnSelectedChanged(DashboardDocumentViewModel? oldValue, DashboardDocumentViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsEditing = false;
        }

        if (newValue is null && oldValue is not null && Dashboards.Contains(oldValue))
        {
            // Nobody chose "none": the tabs were taken down when the look was changed.
            Selected = oldValue;
            return;
        }

        if (newValue is not null)
        {
            newValue.IsEditing = IsEditing;
            _settings.LastDashboard = newValue.Id;
            _settings.Save();
        }
    }

    /// <summary>Saves what the arrow keys moved a moment ago: before anything that looks at the steps, and when the app closes.</summary>
    public void SaveNudges()
    {
        foreach (var dashboard in Dashboards)
        {
            dashboard.SaveNudges();
        }
    }

    partial void OnIsEditingChanged(bool value)
    {
        SaveNudges();
        if (Selected is not null)
        {
            Selected.IsEditing = value;
        }

        if (value)
        {
            _history.BeginEdit();
            ShowLayoutSaved = false;
        }
        else
        {
            LayoutSavedText = LayoutSaved;
            ShowLayoutSaved = _history.HasEditChanges && !Dashboards.Any(d => d.SaveFailed);
            _history.EndEdit();
            if (!_isDiscarding) // "Changes discarded." must not come with new tiles: they join with the next change of the sensors
            {
                foreach (var dashboard in Dashboards)
                {
                    Complete(dashboard); // sensors may have arrived meanwhile
                }

                _devicesLookedMs = null;
            }
        }

        OnHistoryChanged();
    }

    /// <summary>For the undo button: "Undo: remove GPU power", or "Undo" when there is nothing to undo.</summary>
    public string UndoText => _history.UndoName is { } name ? $"Undo: {name}" : "Undo";

    /// <summary>For the redo button: "Redo: remove GPU power", or "Redo".</summary>
    public string RedoText => _history.RedoName is { } name ? $"Redo: {name}" : "Redo";

    private bool CanUndo => _history.UndoName is not null || Dashboards.Any(d => d.HasUnsavedNudges);

    private bool CanRedo => _history.RedoName is not null;

    private bool CanDiscard => _history.HasEditChanges || Dashboards.Any(d => d.HasUnsavedNudges);

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        SaveNudges();
        _history.Undo(changes => ApplyChanges(changes, reopenWindows: true));
        TakeDevices(isUndo: true);
        ShowLayoutSaved = false; // offered once
        OnHistoryChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        SaveNudges();
        _history.Redo(changes => ApplyChanges(changes, reopenWindows: true));
        TakeDevices(isUndo: true);
        ShowLayoutSaved = false;
        OnHistoryChanged();
    }

    /// <summary>Back to how every dashboard was when editing began, and editing ends. Itself a step, so it can be undone.</summary>
    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void DiscardChanges()
    {
        SaveNudges();
        if (ApplyChanges(_history.ChangesToEditStart(), reopenWindows: true))
        {
            var discarded = _history.Record("discard changes", Capture());
            _isDiscarding = true;
            IsEditing = false;
            _isDiscarding = false;
            LayoutSavedText = "Changes discarded.";
            ShowLayoutSaved = discarded && !Dashboards.Any(d => d.SaveFailed); // Ctrl+Z works only while editing
        }

        OnHistoryChanged();
    }

    private void OnHistoryChanged()
    {
        OnPropertyChanged(nameof(UndoText));
        OnPropertyChanged(nameof(RedoText));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        DiscardChangesCommand.NotifyCanExecuteChanged();
    }

    private Dictionary<string, string> Capture() =>
        Dashboards.ToDictionary(d => d.Id, d => DashboardRepository.Serialize(d.Document), StringComparer.Ordinal);

    private DashboardDocumentViewModel NewViewModel(DashboardDocument doc)
    {
        var vm = new DashboardDocumentViewModel(doc, _services);
        vm.Saved += OnSaved;
        vm.Saved += (_, _) => _services.Dialogs.OnDashboardsChanged();
        vm.DeviceReplaced += OfferRest;
        vm.EditRequested += d => EditRequested?.Invoke(d);
        return vm;
    }

    /// <summary>What the user didn't want replaced: old device and new one. Asked once until SpaceDeck restarts.</summary>
    private readonly HashSet<(string Id, string? Name, string NewId)> _restDeclined = [];

    /// <summary>One sensor or tile of a device that is gone was set to another device: offers to do the same with all the others.</summary>
    private void OfferRest(TileDevice from, string hardwareId)
    {
        SaveNudges(); // the list is made from the documents
        var key = (from.Id, from.Name, hardwareId);
        if (Find() is not { } rest || (rest.Swapped is null && _restDeclined.Contains(key)))
        {
            return; // settings that go by a wrong reading are never kept quiet about
        }

        Carry(rest, Find, () => _restDeclined.Add(key));

        RestOfDevice? Find() => RestOfDevice.Find(from, hardwareId, _services.Store, _settings, Documents());
    }

    private List<DashboardDocument> Documents() => [.. Dashboards.Select(d => d.Document)];

    /// <summary>Said until the user decides: since a card was swapped, limits or rules go by another reading. Null = nothing to say.</summary>
    public string? SwapNotice => _services.Store.Customizations is { HasUndecided: true } or { Chosen.Count: > 0 } ? FindSwapped()?.Swapped?.Text : null;

    /// <summary>"Check…" beside <see cref="SwapNotice"/>: the list, with everything else that still uses the old card.</summary>
    public void CheckSwap()
    {
        SaveNudges();
        if (FindSwapped() is { } rest)
        {
            Carry(rest, FindSwapped, () => { });
        }
    }

    private RestOfDevice? FindSwapped() => RestOfDevice.FindSwapped(_services.Store, _settings, Documents());

    /// <summary>Shows the list and does what the user says.</summary>
    /// <param name="find">Makes the same list again, to see whether it still holds.</param>
    private void Carry(RestOfDevice rest, Func<RestOfDevice?> find, Action declined)
    {
        var answer = _services.Dialogs.ReplaceRest(rest);
        if (answer != RestAnswer.Replace)
        {
            declined();
            if (answer == RestAnswer.Keep)
            {
                if (rest.Decides.Count == 0)
                {
                    _services.Store.Customizations.ForgetChosen(rest.Waiting);
                }

                _services.Store.Customizations.Settle(rest.Decides.Select(d => (d.Entry, (IReadOnlyList<string>)[])));
            }

            return;
        }

        if (!rest.IsSameAs(find()))
        {
            _services.Dialogs.ShowError("The sensors changed while the list was open. Nothing was replaced.");
            return;
        }

        // Tiles first: they know which device each sensor was chosen from. All one step for undo.
        AsStep(LayoutStepNames.ReplaceDevice(rest.OldDevice, rest.NewDevice), () =>
        {
            foreach (var dashboard in Dashboards)
            {
                dashboard.Replace(rest);
            }

            _services.Linker.Relink(rest);
        });
    }

    /// <summary>A dashboard's own window asks for "Edit layout"; the main window goes there.</summary>
    public event Action<DashboardDocumentViewModel>? EditRequested;

    /// <summary>"Show dashboard" leads nowhere: that dashboard, or another with something missing, is the one shown.</summary>
    public bool IsShowing(StatusAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.Kind == StatusActionKind.ShowDashboard && Selected is { } shown
            && (shown.Id == action.DashboardId || (action.Device is null && shown.Tiles.Any(t => t.MissingNames.Any())));
    }

    /// <summary>"Remove its tiles…" in the status line: takes a missing graphics card's tiles off one dashboard, after asking.</summary>
    /// <param name="card"><see cref="TileDevice.Key"/>.</param>
    public void RemoveTilesOf(string card, string? dashboardId)
    {
        if (Dashboards.FirstOrDefault(d => d.Id == dashboardId) is not { } dashboard || dashboard.TilesOf(card) is not { Count: > 0 } before
            || !_services.Dialogs.Confirm(RemoveQuestion(card, dashboard)))
        {
            return;
        }

        // The card may have come back while the question was open.
        var asked = before.Select(t => t.Id).ToList();
        if (dashboard.TilesOf(card).Where(t => asked.Contains(t.Id)).ToList() is { Count: > 0 } tiles)
        {
            dashboard.RemoveTiles(tiles, LayoutStepNames.RemoveDevice(tiles.Count, tiles[0].GoneCard!.ShortName));
        }
    }

    internal string RemoveQuestion(string card, DashboardDocumentViewModel dashboard)
    {
        var tiles = dashboard.TilesOf(card);
        var count = tiles.Count;
        bool Uses(TileViewModel tile) => tile.MissingCards.Any(c => c.Device.Key == card);
        var mixed = dashboard.Tiles.Any(t => !tiles.Contains(t) && Uses(t));
        var elsewhere = Dashboards.Any(d => d != dashboard && d.Tiles.Any(Uses));
        return $"Remove {(count == 1 ? "the tile" : $"the {count} tiles")} of {tiles[0].GoneCard!.ShortName} from the dashboard \"{dashboard.Name}\"?"
            + (mixed ? " Tiles that also show other sensors stay." : "")
            + (elsewhere ? " Tiles on other dashboards stay." : "")
            + $" Undo can bring {(count == 1 ? "it" : "them")} back until you close SpaceDeck.";
    }

    private void OnSaved(string? step, string? repeatKey)
    {
        if (_busy)
        {
            return;
        }

        if (step is null)
        {
            _history.Track(Capture());
        }
        else if (_history.Record(step, Capture(), repeatKey))
        {
            LayoutSavedText = LayoutSaved;
            ShowLayoutSaved = !IsEditing && !Dashboards.Any(d => d.SaveFailed);
        }

        OnHistoryChanged();
    }

    /// <summary>Runs a change to the set of dashboards as one step, however many files it saves.</summary>
    private void AsStep(string step, Action change)
    {
        SaveNudges(); // a step of its own
        _busy = true;
        try
        {
            change();
        }
        finally
        {
            _busy = false;
        }

        OnSaved(step, null);
    }

    /// <summary>
    /// Makes the dashboards what <paramref name="changes"/> says: loads, adds and removes them, and saves. False when a
    /// file couldn't be saved or deleted: then nothing has changed, and the step can be tried again.
    /// </summary>
    /// <param name="reopenWindows">Dashboards that come back get their own window opened again if it was open.</param>
    private bool ApplyChanges(IReadOnlyList<LayoutChange> changes, bool reopenWindows)
    {
        // First what can fail.
        try
        {
            _services.Repository.Apply(changes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Dialogs.ShowError($"The change wasn't made, because it couldn't be saved: {ex.Message}");
            return false;
        }

        var gone = changes.Where(c => c.After is null).Select(c => Dashboards.FirstOrDefault(d => d.Id == c.Id)).OfType<DashboardDocumentViewModel>().ToList();
        _busy = true;
        try
        {
            DashboardDocumentViewModel? show = null;
            var returned = new List<DashboardDocumentViewModel>();
            foreach (var change in changes)
            {
                if (change.After is null)
                {
                    continue;
                }

                var doc = DashboardRepository.FromSnapshot(change.After);
                var dashboard = Dashboards.FirstOrDefault(d => d.Id == change.Id);
                if (dashboard is null)
                {
                    dashboard = NewViewModel(doc);
                    Dashboards.Add(dashboard);
                    show = dashboard;
                    returned.Add(dashboard);
                }
                else
                {
                    dashboard.Load(doc);
                }
            }

            // The tabs' order is stored in the dashboards.
            var order = Dashboards.OrderBy(d => d.Document.Order).ToList();
            for (var i = 0; i < order.Count; i++)
            {
                if (!ReferenceEquals(Dashboards[i], order[i]))
                {
                    Dashboards.Move(Dashboards.IndexOf(order[i]), i);
                }
            }

            // Show where it happened: one that came back, else the current one if it changed, else the first that did.
            if (show is null && changes.All(c => c.Id != Selected?.Id || c.After is null))
            {
                show = Dashboards.FirstOrDefault(d => changes.Any(c => c.Id == d.Id && c.After is not null));
            }

            Selected = show ?? (Selected is not null && gone.Contains(Selected) ? Dashboards.FirstOrDefault(d => !gone.Contains(d)) : Selected);
            foreach (var dashboard in gone)
            {
                _services.Dialogs.CloseDashboardWindow(dashboard);
                Dashboards.Remove(dashboard);
                dashboard.Dispose();
            }

            foreach (var dashboard in returned)
            {
                _services.Dialogs.ReturnDashboardWindow(dashboard, reopenWindows);
            }

            _devicesLookedMs = null; // it may be from before a device came
            OnPropertyChanged(nameof(IsWaiting));
            return true;
        }
        finally
        {
            _busy = false;
        }
    }

    private readonly string? _oldLayout = AppMode.IsReplay ? null : LayoutCopy.Find(AppSettings.Directory);

    /// <summary>There is a copy from before an update that <see cref="RestoreOldLayoutCommand"/> can bring back.</summary>
    public bool HasOldLayout => _oldLayout is not null;

    /// <summary>Raised by "Restore my old layout…" with the settings from the copy; the sidebar takes its own from them.</summary>
    public event Action<AppSettings>? OldSettingsRestored;

    /// <summary>
    /// "Restore my old layout…": the dashboards and the sidebar as they were before the update (<see cref="LayoutCopy"/>).
    /// Dashboards made since stay, after the old ones. Today's are copied first, and it is one step, so undo brings the
    /// replaced dashboards back too.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasOldLayout))]
    private void RestoreOldLayout()
    {
        if (_oldLayout is not { } copy)
        {
            return;
        }

        IReadOnlyList<DashboardDocument> old;
        int unreadable;
        AppSettings? settings = null;
        try
        {
            (old, unreadable) = LayoutCopy.ReadDashboards(copy);
            var settingsFile = Path.Combine(copy, "settings.json");
            if (File.Exists(settingsFile))
            {
                settings = AppSettings.ParseRepaired(File.ReadAllText(settingsFile));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _services.Dialogs.ShowError($"Couldn't read the copy of your old layout ({copy}): {ex.Message}");
            return;
        }

        if (old.Count == 0)
        {
            _services.Dialogs.ShowError($"There are no dashboards in the copy of your old layout ({copy}).");
            return;
        }

        // Without the copy's settings the sidebar stays. Classic has no Undo button; what is kept in files is there in both looks.
        var what = settings is null ? "your dashboards" : "your dashboards and the sidebar";
        var undo = !SkinManager.NewLook ? ""
            : " Undo brings today's dashboards back until you close SpaceDeck"
                + (settings is null ? "." : ", but not today's sidebar settings (edge, width, size).");
        var missing = unreadable == 0 ? "" : $" {unreadable} dashboard file(s) in the copy can't be read and stay as they are now.";
        if (!_services.Dialogs.Confirm(
                $"Put {what} back as they were before SpaceDeck {LayoutCopy.VersionOf(copy)}?{missing}\n\n"
                + $"Dashboards you made since then stay. Today's dashboards and settings are first copied to {Path.Combine(AppSettings.Directory, LayoutCopy.BeforeRestoreFolder)}.{undo}"))
        {
            return;
        }

        try
        {
            LayoutCopy.KeepBeforeRestore(AppSettings.Directory, Capture(), BackupService.WithoutSecrets(_settings.ToJson()), DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Dialogs.ShowError($"Your old layout wasn't restored, because today's couldn't be copied first: {ex.Message} Nothing was changed.");
            return;
        }

        var state = Capture();
        var order = 0;
        foreach (var doc in old)
        {
            doc.Order = order++;
            state[doc.Id] = DashboardRepository.Serialize(doc);
        }

        foreach (var dashboard in Dashboards.Where(d => old.All(o => o.Id != d.Id)))
        {
            var doc = DashboardRepository.FromSnapshot(state[dashboard.Id]);
            doc.Order = order++;
            state[dashboard.Id] = DashboardRepository.Serialize(doc);
        }

        if (!ApplyChanges(LayoutHistory.Changes(Capture(), state), reopenWindows: false))
        {
            return;
        }

        OnSaved("restore my old layout", null);
        if (settings is not null)
        {
            OldSettingsRestored?.Invoke(settings);
        }
    }

    /// <summary>The dashboard made in this run before the first readings, until its fans and pump are chosen or the start is over.</summary>
    private DashboardDocumentViewModel? _madeNow;

    /// <summary>With an embedded controller: how many of the motherboard's sensors had given a reading when its sections were made; null = not looked at any more.</summary>
    private int? _boardReadings;

    /// <summary>When the devices were last compared with the dashboards; null = look with the next readings.</summary>
    private long? _devicesLookedMs;

    /// <summary>For tests.</summary>
    internal Func<long> ClockMs { get; set; } = () => Environment.TickCount64;

    /// <summary>
    /// A tile for each new device on a dashboard made as "All devices", and for each device in place of the first version's one tile
    /// for all. Not in the first half minute, when some are still to come, nor while somebody is about to change something; else
    /// once a minute, as a device counts only when it has given a reading.
    /// </summary>
    /// <param name="isUndo">At once, also while editing: the state from before a device came must not take its tile away.</param>
    private void TakeDevices(bool isUndo = false)
    {
        if (_services.Store.IsSettling || (IsEditing && !isUndo) || _busy || ClockMs() - _devicesLookedMs < 60_000 || System.Windows.Interop.ComponentDispatcher.IsThreadModal
            || !Dashboards.Any(d => d.AwaitsDevices) || Dashboards.Any(d => d.HasUnsavedNudges))
        {
            return;
        }

        _devicesLookedMs = ClockMs();
        var sensors = DeviceReadings.Of(_services.Store);
        var cards = DeviceCards.Build(sensors, new TileSpec { Type = WidgetType.Devices });
        foreach (var dashboard in Dashboards.Where(d => d.AwaitsDevices))
        {
            dashboard.TakeDevices(sensors, cards);
        }
    }

    private void OnValuesApplied()
    {
        TakeDevices();
        if (_boardReadings is { } before && !IsEditing)
        {
            RefreshBoard(before);
        }

        if (_madeNow is { } made && (!_services.Store.IsSettling || CanChooseFans(made)))
        {
            _madeNow = null; // once, and never after the start, whatever is missing then
            ChooseFans(made);
        }
    }

    /// <summary>
    /// A section of the motherboard has a row only for what the embedded controller has read. Made again with the first readings, and
    /// once more when the start is over if some came later.
    /// </summary>
    private void RefreshBoard(int before)
    {
        var now = BoardReadings();
        var isOver = !_services.Store.IsSettling;
        _boardReadings = isOver ? null : before == 0 ? now : before;
        if (now > before && (before == 0 || isOver))
        {
            foreach (var dashboard in Dashboards.Where(d => d.Document.Tiles.Exists(t => t.Type == WidgetType.Section && t.Section == Sections.Motherboard.Key)))
            {
                dashboard.Rebuild();
            }
        }
    }

    private int BoardReadings() =>
        _services.Store.Sensors.Count(s => s.HardwareKind is HardwareKind.EmbeddedController or HardwareKind.SuperIo && s.HasDelivered);

    /// <summary>Everything it shows is there, every fan has been read, and a pump turns if there is one.</summary>
    private bool CanChooseFans(DashboardDocumentViewModel dashboard)
    {
        var store = _services.Store;
        var pumps = DefaultDashboard.Pumps(store.Sensors);
        return store.Sensors.All(s => s.Kind != SensorKind.Fan || s.HardwareKind == HardwareKind.Gpu || s.HasDelivered)
            && (pumps.Count == 0 || DefaultDashboard.PumpToShow(pumps) is { Value: > 0 })
            && IsAllThere(dashboard);
    }

    private bool IsAllThere(DashboardDocumentViewModel dashboard) =>
        dashboard.Document.Tiles.SelectMany(t => t.Sensors).All(_services.Store.SensorsById.ContainsKey);

    /// <summary>
    /// The pump that turns in place of an empty header, no pump where none has ever turned, and with more headers than most boards have,
    /// those that turn first. Not when somebody has changed the dashboard, or a card is gone just now: it would lose its tiles.
    /// </summary>
    private void ChooseFans(DashboardDocumentViewModel dashboard)
    {
        if (!Dashboards.Contains(dashboard) || IsEditing || dashboard.HasUnsavedNudges || !AutomaticLayout.IsUntouched(dashboard.Document) || !IsAllThere(dashboard))
        {
            return;
        }

        var made = DefaultDashboard.Create(_services.Store.Sensors, topRows: DefaultDashboard.TopRowsOf(dashboard.Document));
        if (!made.Tiles.Select(t => string.Join(' ', t.Sensors)).SequenceEqual(dashboard.Document.Tiles.Select(t => string.Join(' ', t.Sensors))))
        {
            SetAutomatic(dashboard, made);
        }
    }

    private static void SetAutomatic(DashboardDocumentViewModel dashboard, DashboardDocument made)
    {
        dashboard.Document.Tiles = made.Tiles;
        AutomaticLayout.Mark(dashboard.Document);
        dashboard.Rebuild();
        dashboard.Save();
    }

    private void OnCatalogApplied()
    {
        _devicesLookedMs = null;
        _boardReadings = _services.Store.Sensors.Any(s => s.HardwareKind == HardwareKind.EmbeddedController) ? BoardReadings() : null;
        if (Dashboards.Count == 0 && _services.Store.Sensors.Count > 0)
        {
            Selected = Add(MakeAutomatically());
            _madeNow = Selected;
            _history.Track(Capture()); // not a step: there was nothing before it
            return;
        }

        foreach (var dashboard in Dashboards)
        {
            if (!Complete(dashboard))
            {
                dashboard.Rebuild();
            }
        }
    }

    /// <summary>The default dashboard for the sensors there are now, marked so that it can be completed later.</summary>
    private DashboardDocument MakeAutomatically()
    {
        var doc = DefaultDashboard.Create(_services.Store.Sensors);
        doc.MoveGroups = MovesNewDashboards;
        AutomaticLayout.Mark(doc);
        return doc;
    }

    /// <summary>
    /// The first start can come before the PawnIO driver is installed: a dashboard made then has no motherboard and no
    /// processor power. It gets the rest when that arrives, unless somebody has changed it or is about to. No step for undo.
    /// </summary>
    private bool Complete(DashboardDocumentViewModel dashboard)
    {
        if (IsEditing || dashboard.HasUnsavedNudges || System.Windows.Interop.ComponentDispatcher.IsThreadModal
            || !AutomaticLayout.IsUntouched(dashboard.Document))
        {
            return false;
        }

        // An older version's first row is higher; what is already on screen keeps its size.
        var made = DefaultDashboard.Create(_services.Store.Sensors, topRows: DefaultDashboard.TopRowsOf(dashboard.Document), keepsPump: true);
        if (!AutomaticLayout.ShouldComplete(dashboard.Document, made))
        {
            return false;
        }

        // Only for something new on the PC: what an update chooses differently must not change a dashboard there already is.
        var shown = dashboard.Document.Tiles.SelectMany(t => t.Sensors).ToHashSet(StringComparer.Ordinal);
        if (!DefaultDashboard.Create(_services.Store.Sensors, as030: true).Tiles.SelectMany(t => t.Sensors).Any(id => !shown.Contains(id)))
        {
            return false;
        }

        SetAutomatic(dashboard, made);
        return true;
    }

    /// <summary>Reopens the dashboard windows that were open when the app last exited (e.g. on a second monitor).</summary>
    public void RestoreWindows()
    {
        foreach (var dashboard in Dashboards.ToList())
        {
            if (_settings.DashboardWindows.TryGetValue(dashboard.Id, out var state) && state.Open)
            {
                _services.Dialogs.OpenDashboardWindow(dashboard);
            }
        }
    }

    [RelayCommand]
    private void ToggleEdit() => IsEditing = !IsEditing;

    [RelayCommand]
    private void AddTile()
    {
        if (Selected is null)
        {
            return;
        }

        IsEditing = true;
        Selected.AddTile();
    }

    [RelayCommand]
    private void NewDashboard()
    {
        if (SkinManager.NewLook)
        {
            NewDashboardFromStarter();
            return;
        }

        var name = _services.Dialogs.Prompt("New dashboard", "Name", UniqueName("Dashboard"));
        if (name is null)
        {
            return;
        }

        AsStep($"add dashboard {name}", () => Selected = Add(new DashboardDocument { Name = name, MoveGroups = MovesNewDashboards }));
        IsEditing = true;
    }

    /// <summary>The new look's dialog: a name and what to start with. Returns the new one, or null if cancelled.</summary>
    private DashboardDocumentViewModel? NewDashboardFromStarter(bool isForSmallScreen = false)
    {
        var monitors = Monitors.Connected();
        var model = new NewDashboardViewModel(_services.Store.Sensors, UniqueName, isForSmallScreen ? NewDashboardViewModel.SmallScreenFor(monitors) : null, monitors);
        if (_services.Dialogs.NewDashboard(model) is not { } doc)
        {
            return null;
        }

        AddStarter(doc);
        if (model.ShowsAtOnce && Selected is { } added)
        {
            _services.Dialogs.OpenDashboardWindow(added); // full screen on the monitor of its size
        }

        return Selected;
    }

    /// <summary>The same from Screens, Other monitors, with a small screen chosen.</summary>
    internal DashboardDocumentViewModel? NewSmallScreenDashboard() => NewDashboardFromStarter(isForSmallScreen: true);

    /// <summary>Adds what the dialog made, as one step. An empty one is opened for editing: there is nothing to see yet.</summary>
    internal void AddStarter(DashboardDocument doc)
    {
        doc.Name = UniqueName(doc.Name);
        doc.MoveGroups = doc.Screen is null ? MovesNewDashboards : null;
        if (doc.Tiles.Find(DeviceTiles.IsForAll) is { } all && DeviceCards.Split(DeviceReadings.Of(_services.Store), all) is { Shown.Count: > 0 } devices)
        {
            DeviceTiles.Replace(doc, all, devices.Shown, devices.Hidden); // at once: a device that comes later gets its tile then
        }

        AsStep($"add dashboard {doc.Name}", () => Selected = Add(doc));
        if (doc.Tiles.Count == 0)
        {
            IsEditing = true;
        }
    }

    [RelayCommand]
    private void RenameDashboard()
    {
        if (Selected is null)
        {
            return;
        }

        var name = _services.Dialogs.Prompt("Rename dashboard", "Name", Selected.Name);
        if (name is not null)
        {
            Selected.Name = name;
        }
    }

    [RelayCommand]
    private void DuplicateDashboard()
    {
        if (Selected is null)
        {
            return;
        }

        Selected.Save();
        AsStep($"duplicate dashboard {Selected.Name}", () => Selected = Add(Selected.Document.Clone(UniqueName(Selected.Name + " copy"))));
    }

    [RelayCommand]
    private void DeleteDashboard()
    {
        if (Selected is not { } doomed
            || !_services.Dialogs.Confirm(SkinManager.NewLook // classic has no undo button
                ? $"Delete the dashboard \"{doomed.Name}\"? Undo can bring it back until you close SpaceDeck."
                : $"Delete the dashboard \"{doomed.Name}\"? This can't be undone."))
        {
            return;
        }

        SaveNudges(); // a step of its own, and not after the file is gone
        var index = Dashboards.IndexOf(doomed);
        try
        {
            _services.Repository.Delete(doomed.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Dialogs.ShowError($"Couldn't delete the dashboard: {ex.Message}");
            return;
        }

        AsStep($"delete dashboard {doomed.Name}", () =>
        {
            _services.Dialogs.CloseDashboardWindow(doomed);
            Dashboards.Remove(doomed);
            doomed.Dispose();

            if (Dashboards.Count == 0)
            {
                // Never leave the page empty: start over from the detected hardware.
                Selected = Add(MakeAutomatically());
            }
            else
            {
                Selected = Dashboards[Math.Min(index, Dashboards.Count - 1)];
            }

            SaveOrder();
        });
    }

    [RelayCommand]
    private void ResetDashboard()
    {
        if (Selected is null)
        {
            return;
        }

        if (_services.Store.Sensors.Count == 0)
        {
            _services.Dialogs.ShowError("The default layout is built from the detected sensors. Wait until the collector is connected, then try again.");
            return;
        }

        if (!_services.Dialogs.Confirm($"Replace every tile on \"{Selected.Name}\" with the default layout for this PC?"))
        {
            return;
        }

        ResetSelected();
    }

    /// <summary>What "Reset to default layout" does once it is confirmed.</summary>
    internal void ResetSelected()
    {
        if (Selected is null)
        {
            return;
        }

        // A small screen's or a cooler's layout stays one: the desktop's tiles wouldn't fit its frame.
        var screen = Selected.EffectiveScreen;
        var tiles = screen is not null
            ? DefaultDashboard.CreateStarter(DashboardStarters.For(screen), _services.Store.Sensors, screen).Document.Tiles
            : DefaultDashboard.Create(_services.Store.Sensors).Tiles;
        if (tiles.Count == 0)
        {
            _services.Dialogs.ShowError("This PC has no readings for this screen's default layout. Nothing was changed.");
            return;
        }

        SaveNudges();
        Selected.Document.Tiles = tiles;
        Selected.ForgetDevices();
        if (screen is null)
        {
            AutomaticLayout.Mark(Selected.Document);
        }

        Selected.Rebuild();
        Selected.Save($"reset {Selected.Name}");
    }

    [RelayCommand]
    private void ExportDashboard()
    {
        if (Selected is null)
        {
            return;
        }

        var path = _services.Dialogs.PickSaveFile(Selected.Name);
        if (path is null)
        {
            return;
        }

        Selected.Save();
        try
        {
            DashboardRepository.Export(Selected.Document, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Dialogs.ShowError($"Couldn't export: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ImportDashboard()
    {
        var path = _services.Dialogs.PickOpenFile();
        if (path is null)
        {
            return;
        }

        try
        {
            var doc = DashboardRepository.Import(path);
            doc.Name = UniqueName(doc.Name);
            AsStep($"import dashboard {doc.Name}", () => Selected = Add(doc));
            _devicesLookedMs = null; // it can be one that still needs its tiles
            if (doc.UnreadTiles is { Count: var missing })
            {
                _services.Dialogs.ShowError($"This version of SpaceDeck can't show {(missing == 1 ? "1 tile" : $"{missing} tiles")} of \"{doc.Name}\". The rest was imported.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _services.Dialogs.ShowError($"Couldn't import: {ex.Message}");
        }
    }

    /// <summary>Restarts min/max for the sensors on this dashboard.</summary>
    [RelayCommand]
    private async Task ResetMinMaxAsync()
    {
        if (Selected is null)
        {
            return;
        }

        await Selected.ResetMinMaxAsync();
    }

    [RelayCommand]
    private void OpenWindow()
    {
        if (Selected is not null)
        {
            _services.Dialogs.OpenDashboardWindow(Selected);
        }
    }

    [RelayCommand(CanExecute = nameof(CanMoveLeft))]
    private void MoveLeft() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveRight))]
    private void MoveRight() => Move(1);

    private bool CanMoveLeft => Selected is not null && Dashboards.IndexOf(Selected) > 0;

    private bool CanMoveRight => Selected is not null && Dashboards.IndexOf(Selected) < Dashboards.Count - 1;

    private void Move(int delta)
    {
        if (Selected is null)
        {
            return;
        }

        var from = Dashboards.IndexOf(Selected);
        var to = Math.Clamp(from + delta, 0, Dashboards.Count - 1);
        if (from != to)
        {
            AsStep($"move tab {Selected.Name}", () =>
            {
                Dashboards.Move(from, to);
                SaveOrder();
            });
        }
    }

    /// <summary>
    /// Adds a ready-made dashboard (from the sidebar builder, or for a cooler screen) under a unique name. No step for
    /// undo: the sidebar or the screen that shows it would be left without it.
    /// </summary>
    public DashboardDocumentViewModel AddDashboard(DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        doc.Name = UniqueName(doc.Name);
        if (doc.Screen is null)
        {
            doc.MoveGroups = MovesNewDashboards;
        }

        var vm = Add(doc);
        if (!_busy)
        {
            _history.Track(Capture());
            OnHistoryChanged();
        }

        return vm;
    }

    /// <summary>New dashboards fill a wide window, except in the classic look, which keeps what it did before 0.3.</summary>
    private static bool? MovesNewDashboards => SkinManager.NewLook ? true : null;

    private DashboardDocumentViewModel Add(DashboardDocument doc)
    {
        doc.Order = Dashboards.Count;
        var vm = NewViewModel(doc);
        vm.Save();
        Dashboards.Add(vm);
        OnPropertyChanged(nameof(IsWaiting));
        return vm;
    }

    private void SaveOrder()
    {
        for (var i = 0; i < Dashboards.Count; i++)
        {
            if (Dashboards[i].Document.Order != i)
            {
                Dashboards[i].Document.Order = i;
                Dashboards[i].Save();
            }
        }
    }

    private string UniqueName(string name)
    {
        var candidate = name;
        for (var n = 2; Dashboards.Any(d => d.Name.Equals(candidate, StringComparison.CurrentCultureIgnoreCase)); n++)
        {
            candidate = $"{name} {n}";
        }

        return candidate;
    }
}
