using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Services.Media;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.ViewModels;

/// <summary>What every dashboard needs: live sensors, FanControl, storage and dialogs.</summary>
public sealed record DashboardServices(SensorStore Store, FanProfileService FanProfiles, DashboardRepository Repository, DialogService Dialogs, SensorLinker Linker)
{
    public AppSettings? Settings { get; init; }
}

/// <summary>One dashboard (a tab): its tiles and the edit actions on them. Every change is saved straight away.</summary>
public sealed partial class DashboardDocumentViewModel : ObservableObject, IDisposable
{
    private readonly DashboardServices _services;

    /// <summary>Opacity of a dimmed background (Dashboard menu → Dim the background).</summary>
    private const double DimmedOpacity = 0.45;

    [ObservableProperty]
    private bool _isEditing;

    /// <summary>
    /// The last frame a cooler screen drew from this dashboard, upright: the square editor's live preview. Set by the
    /// cooler screen while it shows this dashboard.
    /// </summary>
    [ObservableProperty]
    private BitmapSource? _screenPreview;

    private DashboardScreen? _screenUse;
    private bool _disposed;

    /// <summary>A held arrow key repeats 30 times a second: the layout is saved once, this long after the last press.</summary>
    private static readonly TimeSpan NudgeSaveDelay = TimeSpan.FromMilliseconds(300);

    private DispatcherTimer? _nudgeTimer;

    /// <summary>The step of arrow keys that isn't saved yet; null = everything is.</summary>
    private (string Step, string RepeatKey)? _nudged;

    public DashboardDocumentViewModel(DashboardDocument document, DashboardServices services)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(services);
        Document = document;
        _services = services;
        services.Store.PropertyChanged += OnStoreChanged;
        Rebuild();
    }

    /// <summary>Another object after an undo (<see cref="Load"/>): don't keep it.</summary>
    public DashboardDocument Document { get; private set; }

    /// <summary>
    /// The layout was saved: the change's name for undo and its repeat key (see <see cref="LayoutHistory.Record"/>); no
    /// name = no step of the user's.
    /// </summary>
    public event Action<string?, string?>? Saved;

    /// <summary>The last save failed (the user was told).</summary>
    public bool SaveFailed { get; private set; }

    public string Id => Document.Id;

    public string Name
    {
        get => Document.Name;
        set
        {
            var name = string.IsNullOrWhiteSpace(value) ? Document.Name : value.Trim();
            if (name != Document.Name)
            {
                SaveNudges();
                Document.Name = name;
                OnPropertyChanged();
                Save($"rename dashboard to {name}", $"name {Id}");
            }
        }
    }

    public ObservableCollection<TileViewModel> Tiles { get; } = [];

    public bool IsEmpty => Tiles.Count == 0;

    /// <summary>
    /// The screen of a cooler that shows this dashboard, set by the cooler screen while it does when the layout fits
    /// that screen's area (a 6-column layout on the GA II LCD): it is then edited in the square frame and drawn as that
    /// area, as if marked (<see cref="IsMarkedScreenLayout"/>), without changing the file. Null otherwise.
    /// </summary>
    public DashboardScreen? ScreenUse
    {
        get => _screenUse;
        set
        {
            if (value?.Width == _screenUse?.Width && value?.Height == _screenUse?.Height)
            {
                return;
            }

            var wasLayout = IsScreenLayout;
            _screenUse = value;
            OnScreenChanged(rebuild: wasLayout != IsScreenLayout);
        }
    }

    /// <summary>The screen this layout is for: its own (<see cref="DashboardDocument.Screen"/>) or the cooler's using it.</summary>
    public DashboardScreen? EffectiveScreen => Document.Screen ?? _screenUse;

    /// <summary>Edited in a frame of the screen's shape and drawn on the cooler as exactly that area.</summary>
    public bool IsScreenLayout => EffectiveScreen is not null;

    /// <summary>The screen layout's area on the grid, or null for an ordinary dashboard.</summary>
    public ScreenLayoutGrid? ScreenGrid => EffectiveScreen is { } screen ? ScreenLayoutGrid.For(screen) : null;

    /// <summary>Under the square editor's frame: "Cooler screen · 480 × 480 · tiles inside the frame are shown".</summary>
    public string ScreenCaption => EffectiveScreen is { } screen
        ? string.Create(CultureInfo.CurrentCulture, $"{(screen.IsMonitor ? "Small screen" : "Cooler screen")} · {screen.Width} × {screen.Height} · only tiles inside the frame are shown")
        : "";

    /// <summary>Dashboard menu → "Square cooler screen layout": marks (or unmarks) this dashboard as a screen layout.</summary>
    public bool IsMarkedScreenLayout
    {
        get => Document.Screen is not null;
        set
        {
            if (value == IsMarkedScreenLayout)
            {
                return;
            }

            SaveNudges();
            var wasLayout = IsScreenLayout;
            _lastScreen = Document.Screen ?? _lastScreen;
            Document.Screen = value ? ScreenToMark?.Clone() ?? new DashboardScreen() : null;
            OnScreenChanged(rebuild: wasLayout != IsScreenLayout);
            Save(value ? "square layout on" : "square layout off");
        }
    }

    /// <summary>The screen it had before the layout was switched off: switched on again it is the same, until the app closes.</summary>
    private DashboardScreen? _lastScreen;

    /// <summary>
    /// The screen the check box is about: this layout's own, else the one it gets when ticked. Not ticked, that can be the
    /// cooler's that shows it (<see cref="ScreenUse"/>), whose frame is drawn already.
    /// </summary>
    private DashboardScreen? ScreenToMark => Document.Screen ?? _lastScreen ?? _screenUse;

    /// <summary>The check box for it: "Square layout", or "Screen layout" for a screen of another shape.</summary>
    public string ScreenLayoutLabel => ScreenToMark is { } screen && screen.Width != screen.Height ? "Screen layout" : "Square layout";

    /// <summary>The small note beside it: "480 × 480"; empty for a dashboard that has no screen.</summary>
    public string ScreenLayoutSize => ScreenToMark is { } screen
        ? string.Create(CultureInfo.CurrentCulture, $"{screen.Width} × {screen.Height}")
        : "";

    /// <summary>"Move groups to fill a wide window", for this dashboard; off = every tile stays in its place.</summary>
    public bool MoveGroups
    {
        get => Document.MoveGroups == true;
        set
        {
            if (value != MoveGroups)
            {
                SaveNudges();
                Document.MoveGroups = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MovesGroups));
                Save(value ? "move groups on" : "move groups off");
            }
        }
    }

    /// <summary>The longest <see cref="MoveGroupsNote"/>: the page keeps its room, so that nothing moves from one dashboard to another.</summary>
    public const string MoveGroupsHelp = "Only when you resize it. Off keeps every tile in place.";

    /// <summary>The small note beside that switch: what it does, or why it can't be used here.</summary>
    public string MoveGroupsNote => EffectiveScreen is not { } screen ? MoveGroupsHelp
        : $"Not for a {(screen.Width == screen.Height ? "square" : "screen")} layout: its tiles stay inside.";

    /// <summary><see cref="MoveGroups"/>, except on a screen layout: its tiles belong to the frame.</summary>
    public bool MovesGroups => MoveGroups && !IsScreenLayout;

    /// <summary>False with a background service too old to start lows and peaks again; one not heard of yet may well.</summary>
    public bool CanEverResetPeaks => _services.Store.CollectorProtocolVersion is 0 or >= ProtocolInfo.LongHistoryVersion;

    /// <summary>"Lows and peaks since 11:26 PM yesterday"; empty while that isn't known.</summary>
    public string PeaksSinceText
    {
        get
        {
            var status = _services.Store.CollectorStatus;
            long? own = _services.Settings?.PeaksReset.TryGetValue(Id, out var at) == true ? at : null;
            return PeaksSince.Start(status?.StartedUnixMs, status?.MinMaxResetUnixMs, own) is { } since
                ? PeaksSince.Text(DateTimeOffset.FromUnixTimeMilliseconds(since).LocalDateTime, DateTime.Now, t => Appearance.Time(t))
                : "";
        }
    }

    /// <summary>Every sensor on this dashboard, also those a section or core map finds itself.</summary>
    internal IReadOnlyList<string> SensorIds() =>
        [.. Document.Tiles.SelectMany(t => t.Sensors).Concat(Tiles.SelectMany(t => t.ShownReadings()).Select(r => r.Sensor.Id)).Distinct(StringComparer.Ordinal)];

    private bool CanResetPeaks => _services.Store.SupportsMinMaxReset;

    [RelayCommand(CanExecute = nameof(CanResetPeaks))]
    private Task ResetPeaksAsync() => ResetMinMaxAsync();

    /// <summary>Restarts min/max for the sensors on this dashboard.</summary>
    public async Task ResetMinMaxAsync()
    {
        if (!_services.Store.SupportsMinMaxReset)
        {
            _services.Dialogs.ShowError("Resetting min/max needs the updated collector: rebuild and restart it.");
            return;
        }

        var ids = SensorIds();
        if (ids.Count == 0)
        {
            return;
        }

        if (await _services.Store.ResetMinMaxAsync(ids) is { } problem)
        {
            _services.Dialogs.ShowError(problem);
            return;
        }

        if (_services.Settings is { } settings)
        {
            settings.PeaksReset[Id] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            settings.Save();
            OnPropertyChanged(nameof(PeaksSinceText));
        }
    }

    /// <summary>"Edit layout" in this dashboard's own window: the main window opens it for editing.</summary>
    public event Action<DashboardDocumentViewModel>? EditRequested;

    [RelayCommand]
    private void EditLayout() => EditRequested?.Invoke(this);

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SensorStore.MinMaxSinceText):
                OnPropertyChanged(nameof(PeaksSinceText));
                break;
            case nameof(SensorStore.SupportsMinMaxReset):
                OnPropertyChanged(nameof(CanEverResetPeaks));
                ResetPeaksCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    public bool HasBackground => Document.Background is not null;

    public string? BackgroundPath => Document.Background?.Path;

    public ImageFit BackgroundFit => Document.Background?.Fit ?? ImageFit.Fill;

    public double BackgroundOpacity => Document.Background?.Opacity ?? 1;

    /// <summary>Dashboard menu → "Fit the background inside": all of the picture instead of filling (cropping).</summary>
    public bool BackgroundFits
    {
        get => BackgroundFit == ImageFit.Fit;
        set
        {
            if (Document.Background is { } background && value != BackgroundFits)
            {
                SaveNudges();
                background.Fit = value ? ImageFit.Fit : ImageFit.Fill;
                OnBackgroundChanged();
                Save(value ? "fit background" : "fill background");
            }
        }
    }

    /// <summary>Dashboard menu → "Dim the background", so readings stand out.</summary>
    public bool BackgroundDimmed
    {
        get => BackgroundOpacity < 1;
        set
        {
            if (Document.Background is { } background && value != BackgroundDimmed)
            {
                SaveNudges();
                background.Opacity = value ? DimmedOpacity : 1;
                OnBackgroundChanged();
                Save(value ? "dim background" : "undim background");
            }
        }
    }

    /// <summary>
    /// A GIF that animates: the background or a picture tile. A cooler screen showing this dashboard draws it at its max
    /// frames a second instead of every few seconds.
    /// </summary>
    public bool HasAnimation =>
        IsAnimatedFile(Document.Background?.Path) || Document.Tiles.Any(t => t.Type == WidgetType.Image && IsAnimatedFile(t.Media));

    /// <summary>Replaces the tiles and the screen with a ready-made screen layout (the cooler screen's "Reset to default layout").</summary>
    public void ApplyScreenLayout(DashboardDocument layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        SaveNudges();
        Document.Tiles = [.. layout.Tiles];
        Document.Screen = layout.Screen?.Clone();
        ForgetDevices();
        OnScreenChanged(rebuild: false);
        Rebuild();
        Save($"reset {Name}");
    }

    /// <summary>Shows another version of this dashboard (undo, redo, an old layout), which is saved already.</summary>
    public void Load(DashboardDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Id = Id;
        Document = document;
        SaveFailed = false;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(MoveGroups));
        OnBackgroundChanged();
        OnScreenChanged(rebuild: false);
        Rebuild();
    }

    /// <summary>Dashboard menu → "Background picture or GIF…". The copy is made off the UI thread (the menu item is off meanwhile).</summary>
    [RelayCommand]
    private async Task ChooseBackgroundAsync()
    {
        var path = _services.Dialogs.PickOpenFile("Background picture or GIF", MediaFiles.PictureFilter);
        if (path is null)
        {
            return;
        }

        if (!MediaFiles.IsImage(path))
        {
            _services.Dialogs.ShowError("Choose a picture (PNG, JPEG, BMP, TIFF) or a GIF.");
            return;
        }

        string stored;
        try
        {
            stored = await Task.Run(() => MediaLibrary.Import(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _services.Dialogs.ShowError($"Couldn't use that picture: {ex.Message}");
            return;
        }

        if (_disposed)
        {
            return; // the dashboard was deleted while the file was being copied
        }

        SaveNudges();
        var old = Document.Background;
        Document.Background = new DashboardBackground { Path = stored, Fit = old?.Fit ?? ImageFit.Fill, Opacity = old?.Opacity ?? 1 };
        OnBackgroundChanged();
        Save(old is null ? "add background" : "change background");
    }

    [RelayCommand]
    private void RemoveBackground()
    {
        if (Document.Background is null)
        {
            return;
        }

        SaveNudges();
        Document.Background = null;
        OnBackgroundChanged();
        Save("remove background");
    }

    /// <summary>
    /// A GIF that animates, as its last decode found: a missing, broken or one-frame GIF doesn't. One not decoded yet
    /// counts as animated meanwhile (the cooler screen looks again every second).
    /// </summary>
    private static bool IsAnimatedFile(string? path) =>
        !string.IsNullOrEmpty(path) && MediaFiles.KindOf(path) == MediaKind.Gif && (MediaCache.IsAnimated(path) ?? true);

    private void OnBackgroundChanged()
    {
        OnPropertyChanged(nameof(HasBackground));
        OnPropertyChanged(nameof(BackgroundPath));
        OnPropertyChanged(nameof(BackgroundFit));
        OnPropertyChanged(nameof(BackgroundOpacity));
        OnPropertyChanged(nameof(BackgroundFits));
        OnPropertyChanged(nameof(BackgroundDimmed));
    }

    /// <summary>Numbers on a screen layout fill their tiles, so the tiles are rebuilt when that changes.</summary>
    private void OnScreenChanged(bool rebuild)
    {
        OnPropertyChanged(nameof(EffectiveScreen));
        OnPropertyChanged(nameof(IsScreenLayout));
        OnPropertyChanged(nameof(ScreenGrid));
        OnPropertyChanged(nameof(ScreenCaption));
        OnPropertyChanged(nameof(IsMarkedScreenLayout));
        OnPropertyChanged(nameof(ScreenLayoutLabel));
        OnPropertyChanged(nameof(ScreenLayoutSize));
        OnPropertyChanged(nameof(MoveGroupsNote));
        OnPropertyChanged(nameof(MovesGroups));
        if (rebuild)
        {
            Rebuild();
        }
    }

    /// <summary>Asks first: there is no undo, and learning a fan's full speed again can take days.</summary>
    internal void ResetLearnedMaximums(SectionTile section, IReadOnlyList<string> sensorIds)
    {
        if (_services.Dialogs.Confirm("Forget the full speeds, highest levels and lowest voltages learned for this section? Its bars learn them again, which can take days. This can't be undone."))
        {
            section.ResetLearnedMaximums(sensorIds);
        }
    }

    /// <summary>Asks for a new heading for a tile (blank = back to the automatic one, e.g. the hardware's name).</summary>
    public void RenameTitle(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var name = _services.Dialogs.Prompt("Rename heading", "Heading (leave blank for the automatic name)", tile.Spec.Title ?? tile.Title);
        if (name is null)
        {
            return; // cancelled
        }

        SaveNudges();
        var step = $"rename {NameOf(tile)}";
        tile.SyncSpec();
        tile.Spec.Title = string.IsNullOrWhiteSpace(name) || name.Trim() == tile.Title && tile.Spec.Title is null ? null : name.Trim();
        Rebuild();
        Save(step);
    }

    /// <summary>Hides or shows one row of a section tile (right-click → Hide), then saves.</summary>
    public void SetRowHidden(TileViewModel tile, string key, bool hidden)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var label = tile.Section?.NameOf(key) ?? key;
        var rows = tile.Spec.HiddenRows?.ToList() ?? new List<string>();
        rows.RemoveAll(k => k == key);
        if (hidden)
        {
            rows.Add(key);
        }

        SetHiddenRows(tile, rows, $"{(hidden ? "hide" : "show")} {label}");
    }

    /// <summary>Shows every hidden row of a section tile again, as one step.</summary>
    public void ShowAllRows(TileViewModel tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        SetHiddenRows(tile, [], $"show all rows of {NameOf(tile)}");
    }

    private void SetHiddenRows(TileViewModel tile, List<string> rows, string step)
    {
        SaveNudges();
        tile.Spec.HiddenRows = rows.Count > 0 ? rows : null;
        if (tile.Spec.Type == WidgetType.Section)
        {
            tile.SyncSpec();
            tile.Spec.RowSpan = FitSection(tile.Spec); // on a grid dashboard the tile shrinks/grows with its rows
            GridLayout.ResolveCollisions(Document.Tiles, tile.Spec);
        }

        Rebuild();
        Save(step);
    }

    /// <summary>
    /// "Choose rows…" of a section tile: the tile shows the choices while its window is open. Done saves them as one step,
    /// Cancel puts the tile back; without a change nothing is saved.
    /// </summary>
    [RelayCommand]
    private void ChooseRows(TileViewModel? tile)
    {
        if (tile?.Section is not { } section)
        {
            return;
        }

        SaveNudges();
        tile.SyncSpec();
        var spec = tile.Spec;
        var step = $"choose rows of {NameOf(tile)}";
        var model = new ChooseRowsViewModel(_services.Store, spec, SectionLayouts.IsPart(spec.Layout) ? section.Part.PartName : section.Look.PartName);
        model.Changed += () => PreviewRows(spec, model.Result());
        var isDone = _services.Dialogs.ChooseRows(model);
        PreviewRows(spec, null);
        if (isDone && model.IsChanged)
        {
            SaveRows(spec, model.Result(), step);
        }
    }

    /// <summary>The section "Choose rows…" is open for, and how it looks meanwhile; the document itself keeps the saved one.</summary>
    private (TileSpec Saved, TileSpec Shown)? _preview;

    /// <summary>Shows a section with other rows without saving anything; null = as it is saved again.</summary>
    internal void PreviewRows(TileSpec saved, TileSpec? shown)
    {
        if (shown is null && _preview is null)
        {
            return;
        }

        _preview = shown is null ? null : (saved, shown);
        ShowPreview(Document.Tiles.IndexOf(saved));
    }

    private void ShowPreview(int index)
    {
        if (index < 0 || index >= Tiles.Count)
        {
            return;
        }

        // The other tiles only move on screen: their specs are copies here.
        var layout = Document.Tiles.ToList();
        if (_preview is { } preview)
        {
            layout = [.. Document.Tiles.Select(t => t.Clone())];
            layout[index] = preview.Shown;
            FitRows(preview.Saved, preview.Shown, layout);
        }

        var old = Tiles[index];
        Tiles[index] = NewTile(layout[index]);
        old.Dispose();
        for (var i = 0; i < Tiles.Count; i++)
        {
            (Tiles[i].Col, Tiles[i].Row, Tiles[i].ColSpan, Tiles[i].RowSpan) = (layout[i].Col, layout[i].Row, layout[i].ColSpan, layout[i].RowSpan);
        }
    }

    /// <summary>The height follows the rows only when there are others than before: a size the user gave the tile stays.</summary>
    private void FitRows(TileSpec before, TileSpec now, List<TileSpec> tiles)
    {
        static bool Same(List<string>? a, List<string>? b) => (a ?? []).ToHashSet(StringComparer.Ordinal).SetEquals(b ?? []);
        if (!Same(before.HiddenRows, now.HiddenRows) || (before.BigRows is null) != (now.BigRows is null) // none instead of the automatic ones
            || !Same(before.BigRows, now.BigRows))
        {
            now.RowSpan = FitSection(now);
            GridLayout.ResolveCollisions(tiles, now);
        }
    }

    /// <summary>Saves a section's new rows as one step.</summary>
    internal void SaveRows(TileSpec before, TileSpec now, string step)
    {
        var index = Document.Tiles.IndexOf(before);
        if (index < 0)
        {
            return; // the tile went away while the window was open
        }

        Document.Tiles[index] = now;
        FitRows(before, now, Document.Tiles);
        Rebuild();
        Save(step);
    }

    /// <summary>Swaps in a whole new layout (the sidebar builder updating this dashboard) and saves it.</summary>
    public void ReplaceLayout(IEnumerable<TileSpec> tiles, string name)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        SaveNudges();
        var step = $"update {Name}";
        Document.Tiles = [.. tiles];
        ForgetDevices();
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != Document.Name)
        {
            Document.Name = name.Trim();
            OnPropertyChanged(nameof(Name));
        }

        Rebuild();
        Save(step);
    }

    /// <summary>With another layout it is no dashboard with a tile per device any more: a new device doesn't get one by itself.</summary>
    internal void ForgetDevices() => (Document.DeviceKeys, Document.LateDevices) = (null, null);

    /// <summary>The dashboard the sidebar shows.</summary>
    public bool IsSidebar => _services.Settings?.Sidebar.DashboardId is { } id && id == Id;

    /// <summary>Re-resolves every tile against the current sensors (new catalog, or after settings changed).</summary>
    public void Rebuild()
    {
        foreach (var tile in Tiles)
        {
            tile.Dispose();
        }

        Tiles.Clear();
        foreach (var spec in Document.Tiles)
        {
            Tiles.Add(NewTile(spec));
        }

        if (_preview is { } preview)
        {
            ShowPreview(Document.Tiles.IndexOf(preview.Saved)); // new sensors came while "Choose rows…" is open
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// Puts a tile where the user dropped it (or at its new size) and pushes anything it now overlaps further down.
    /// </summary>
    public void CommitLayout(TileViewModel tile, CellRect target)
    {
        SaveNudges();
        if (Place(tile, target) is { } done)
        {
            Save(done.Step, done.RepeatKey);
        }
    }

    /// <summary>The same for an arrow key: the tile moves at once and is saved shortly after the last press (<see cref="SaveNudges"/>).</summary>
    public void Nudge(TileViewModel tile, CellRect target)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (_nudged is { } earlier && earlier.RepeatKey != RepeatKeyOf(tile, target))
        {
            SaveNudges(); // another tile, or a new size after a move: a step of its own
        }

        if (Place(tile, target, isKey: true) is { } done)
        {
            SaveSoon(done);
        }
    }

    private void SaveSoon((string Step, string RepeatKey) done)
    {
        _nudged = done;
        if (_nudgeTimer is null)
        {
            _nudgeTimer = new DispatcherTimer { Interval = NudgeSaveDelay };
            _nudgeTimer.Tick += (_, _) => SaveNudges();
        }

        _nudgeTimer.Stop(); // starts over
        _nudgeTimer.Start();
    }

    /// <summary>Tiles were moved with the arrow keys and that isn't saved yet.</summary>
    public bool HasUnsavedNudges => _nudged is not null;

    /// <summary>Saves what the arrow keys moved, if anything: also before every other change, when editing ends and when the app closes.</summary>
    public void SaveNudges()
    {
        _nudgeTimer?.Stop();
        if (_nudged is { } done)
        {
            _nudged = null;
            Save(done.Step, done.RepeatKey);
        }
    }

    /// <summary>The saved size: the tile itself already shows the new one while it is being resized.</summary>
    private static string StepOf(TileViewModel tile, CellRect target) =>
        target.ColSpan != tile.Spec.ColSpan || target.RowSpan != tile.Spec.RowSpan ? "resize" : "move";

    private static string RepeatKeyOf(TileViewModel tile, CellRect target) => $"{StepOf(tile, target)} {tile.Id}";

    /// <summary>Moves the tile and what it pushes away; the step's name and repeat key, or null when the tile is gone.</summary>
    /// <param name="isKey">By an arrow key, one cell further.</param>
    private (string Step, string RepeatKey)? Place(TileViewModel tile, CellRect target, bool isKey = false)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (!Document.Tiles.Contains(tile.Spec))
        {
            return null; // undone while it was being dragged
        }

        var (step, repeatKey) = (StepOf(tile, target), RepeatKeyOf(tile, target));
        SyncSpecs();
        var before = CellRect.Of(tile.Spec);
        tile.Spec.Col = target.Col;
        tile.Spec.Row = target.Row;
        tile.Spec.ColSpan = target.ColSpan;
        tile.Spec.RowSpan = target.RowSpan;
        Settle(Document.Tiles, tile.Spec);
        if (isKey && target.Row > before.Row && CellRect.Of(tile.Spec) == before
            && Document.Tiles.Where(t => t.Row >= before.Bottom && t.Col < before.Right && t.Col + t.ColSpan > before.Col).MinBy(t => t.Row) is { } next)
        {
            // It closed up to where it was: it changes places with the one below.
            tile.Spec.Row = next.Row + next.RowSpan;
            Settle(Document.Tiles, tile.Spec);
        }

        foreach (var t in Tiles)
        {
            t.LoadPosition();
        }

        return ($"{step} {NameOf(tile)}", repeatKey);
    }

    /// <summary>The devices that have a tile of their own here.</summary>
    private IReadOnlyCollection<string> ShownDevices => [.. Document.Tiles.Where(t => t.Type == WidgetType.Devices).Select(t => t.Hardware).OfType<string>()];

    [RelayCommand]
    public void AddTile()
    {
        SaveNudges();
        var spec = _services.Dialogs.EditTile(null, ShownDevices);
        if (spec is null)
        {
            return;
        }

        PlaceNew(spec);
        Document.Tiles.Add(spec);
        Tiles.Add(NewTile(spec));
        OnPropertyChanged(nameof(IsEmpty));
        Save($"add {NameOf(Tiles[^1])}");
    }

    /// <summary>The size a new tile starts with, in the first free place.</summary>
    internal void PlaceNew(TileSpec spec)
    {
        var (colSpan, rowSpan) = TileSpec.DefaultSize(spec.Type, spec.Sensors.Count);
        if (spec.Type == WidgetType.Devices && DeviceCards.CardFor(Sensors, spec) is { } card)
        {
            var usual = Core.Dashboards.DeviceTiles.TileFor(card, Document); // as high as its card, in the other devices' colors
            (colSpan, rowSpan, spec.KindColours, spec.OneColour) = (usual.ColSpan, usual.RowSpan, usual.KindColours, usual.OneColour);
        }

        var columns = ScreenGrid?.Columns ?? GridLayout.Columns; // a screen layout's new tiles go inside its frame
        spec.ColSpan = Math.Min(colSpan, columns);
        spec.RowSpan = spec.Type == WidgetType.Section ? FitSection(spec) : rowSpan;
        (spec.Col, spec.Row) = GridLayout.FindFreeSpot(Document.Tiles, spec.ColSpan, spec.RowSpan, columns);
        GridLayout.Clamp(spec);
    }

    [RelayCommand]
    private void EditTile(TileViewModel? tile)
    {
        if (tile is null)
        {
            return;
        }

        tile.SyncSpec();
        SaveNudges();
        var edited = _services.Dialogs.EditTile(tile.Spec, ShownDevices);
        if (edited is null)
        {
            return;
        }

        // Keep id and position; a different widget may need a bigger minimum size.
        edited.Id = tile.Spec.Id;
        edited.Col = tile.Spec.Col;
        edited.Row = tile.Spec.Row;
        edited.ColSpan = tile.Spec.ColSpan;
        edited.RowSpan = tile.Spec.RowSpan;
        if (edited.Type == WidgetType.Section)
        {
            edited.RowSpan = FitSection(edited);
        }
        else if (edited.Hardware != tile.Spec.Hardware && RowsFor(edited) is { } rows)
        {
            edited.RowSpan = rows;
        }

        GridLayout.Clamp(edited);

        var index = Document.Tiles.IndexOf(tile.Spec);
        if (index < 0)
        {
            return; // the tile went away while the dialog was open (the sidebar builder replaced the layout)
        }

        var step = $"edit {NameOf(tile)}";
        Document.Tiles[index] = edited;
        if (edited.Type != tile.Spec.Type || edited.Hardware != tile.Spec.Hardware)
        {
            GiveBack(tile.Spec);
        }

        Settle(Document.Tiles, edited);
        Rebuild();
        Save(step);
    }

    private TileViewModel NewTile(TileSpec spec) => new(spec, _services.Store, _services.FanProfiles, fillNumbers: IsScreenLayout);

    /// <summary>A section's height follows its rows (24 cores need more room than 3 RAM lines).</summary>
    private int FitSection(TileSpec spec)
    {
        var store = _services.Store;
        var plan = Sections.Plan(spec, store.Sensors, boardName: store.MotherboardName, firstNames: store.Customizations.FirstHardware);
        return store.Sensors.Count == 0 || plan.IsMissing
            ? Math.Max(spec.RowSpan, TileSpec.DefaultSize(WidgetType.Section, 0).RowSpan) // no sensors yet, or its device is gone: don't shrink it to nothing
            : Sections.FitRowSpan(plan, spec);
    }

    /// <summary>
    /// Sets a section or single-sensor tile to another device (null = the main one, for sections), then saves. A tile whose
    /// sensor the device doesn't have stays as it is.
    /// </summary>
    /// <param name="all">Also every other one of this dashboard that was set to the same missing device.</param>
    /// <param name="missing">Which of the tile's missing devices; null = the one its own button is for.</param>
    public void SetDevice(TileViewModel tile, string? hardwareId, bool all = false, TileDevice? missing = null)
    {
        ArgumentNullException.ThrowIfNull(tile);
        SaveNudges();
        foreach (var t in Tiles)
        {
            t.SyncSpec();
        }

        var name = NameOf(tile);
        var store = _services.Store;
        var from = missing ?? DeviceOf(tile);
        var wantsAll = hardwareId is not null && (all || CountFor(tile, hardwareId, from) <= 1); // else the user chose this tile alone
        List<TileSpec> specs = all && hardwareId is not null ? SetToSameDevice(tile, hardwareId, from) : [tile.Spec];
        foreach (var spec in specs)
        {
            if (spec.Type == WidgetType.Section)
            {
                SetSection(spec, hardwareId);
            }
            else if (hardwareId is not null && from is not null)
            {
                TileDevices.Replace(spec, TileDevices.Replacements(spec, from, hardwareId, store));
            }
        }

        // Rebuilt first: saving copies the tiles' places into their specs, and the old tiles still have the old ones.
        Rebuild();
        var device = Sections.DeviceName(hardwareId, store.Sensors) is { } full ? Core.Formatting.DisplayNames.Short(full) : null;
        Save(LayoutStepNames.SetDevice(name, specs.Count, device));
        if (wantsAll && from is not null)
        {
            DeviceReplaced?.Invoke(from, hardwareId!);
        }
    }

    private void SetSection(TileSpec spec, string? hardwareId)
    {
        spec.Hardware = hardwareId;
        spec.HardwareName = Sections.DeviceName(hardwareId, _services.Store.Sensors);
        spec.RowSpan = FitSection(spec);
        GridLayout.ResolveCollisions(Document.Tiles, spec);
    }

    /// <summary>
    /// A tile of a device that is gone was set to another one (its hardware id), and so was every other one here the user
    /// wanted: what else used the old device can follow (<see cref="RestOfDevice"/>).
    /// </summary>
    public event Action<TileDevice, string>? DeviceReplaced;

    /// <summary>Sets everything here that still misses the old device to the new one.</summary>
    public void Replace(RestOfDevice rest)
    {
        ArgumentNullException.ThrowIfNull(rest);
        var store = _services.Store;
        foreach (var tile in Tiles)
        {
            tile.SyncSpec();
        }

        var changed = false;
        foreach (var spec in Document.Tiles.ToList())
        {
            if (RestOfDevice.IsSectionOf(spec, rest.From, rest.HardwareId, store))
            {
                SetSection(spec, rest.HardwareId);
                changed = true;
            }
            else if (rest.Sensors.Where(s => RestOfDevice.IsMissingIn(spec, s.Key, rest.From, store)).ToDictionary(StringComparer.Ordinal) is { Count: > 0 } sensors)
            {
                TileDevices.Replace(spec, sensors);
                changed = true;
            }
        }

        if (changed)
        {
            Rebuild(); // before saving, as in SetDevice
            Save();
        }
    }

    /// <summary>How many of this dashboard's tiles and sections "for all" would set to this device.</summary>
    public int CountFor(TileViewModel tile, string hardwareId, TileDevice? missing = null) => SetToSameDevice(tile, hardwareId, missing).Count;

    /// <summary>"Choose card…" in the status line: the view shows the choices for this tile, and for this one of its missing devices.</summary>
    public event Action<TileViewModel, TileDevice?>? ChooseDeviceRequested;

    /// <summary>Asks for another card or processor for the first tile whose own is gone.</summary>
    /// <param name="card">Only for this graphics card (<see cref="TileDevice.Key"/>), first for a tile that shows nothing else.</param>
    public void AskForDevice(string? card = null)
    {
        if (card is null)
        {
            if (Tiles.FirstOrDefault(t => t.ReplaceableDevice is not null) is { } first)
            {
                ChooseDeviceRequested?.Invoke(first, null);
            }
        }
        else if (Tiles.Where(t => t.MissingCards.Any(c => c.HasOther && c.Device.Key == card)).OrderBy(t => t.GoneCard?.Key != card).FirstOrDefault() is { } tile)
        {
            ChooseDeviceRequested?.Invoke(tile, tile.MissingCards.First(c => c.Device.Key == card).Device);
        }
    }

    /// <summary>What <see cref="SetDevice"/> can set this tile to.</summary>
    public IReadOnlyList<Option<string?>> DevicesFor(TileViewModel tile, TileDevice? missing = null)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var store = _services.Store;
        if (tile.Section is not null)
        {
            return Sections.Devices(tile.Spec.Section, store.Sensors);
        }

        return (missing ?? DeviceOf(tile)) is { } device
            ? [.. Sections.Devices(device.Kind == Core.Model.HardwareKind.Cpu ? "cpu" : "gpu", store.Sensors)
                .Where(d => d.Value is { } id && TileDevices.Replacements(tile.Spec, device, id, store).Count > 0)]
            : [];
    }

    /// <summary>What a tile was set to; for one with several sensors the device that is gone.</summary>
    private TileDevice? DeviceOf(TileViewModel tile) => TileDevices.Of(tile.Spec, _services.Store) ?? tile.MissingDevice;

    /// <summary>"Another sensor…" for a tile whose device is gone: asks for any sensor.</summary>
    public void ChooseSensor(TileViewModel tile, TileDevice? missing = null)
    {
        ArgumentNullException.ThrowIfNull(tile);
        FixSensors(tile, missing);
    }

    /// <summary>This dashboard's tiles and sections set to the same missing device that can be set to this one instead.</summary>
    private List<TileSpec> SetToSameDevice(TileViewModel tile, string hardwareId, TileDevice? from)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var store = _services.Store;
        return (from ?? DeviceOf(tile)) is not { } missing ? []
            : [.. Document.Tiles.Where(t => t.Type == WidgetType.Section
                ? TileDevices.Of(t, store) is { } device && TileDevices.IsSame(missing, device)
                : TileDevices.Replacements(t, missing, hardwareId, store).Count > 0)];
    }

    [RelayCommand]
    private void DuplicateTile(TileViewModel? tile)
    {
        if (tile is null)
        {
            return;
        }

        SaveNudges();
        tile.SyncSpec();
        var copy = tile.Spec.Clone();
        (copy.Col, copy.Row) = GridLayout.FindFreeSpot(Document.Tiles, copy.ColSpan, copy.RowSpan, ScreenGrid?.Columns ?? GridLayout.Columns);
        Document.Tiles.Add(copy);
        Tiles.Add(NewTile(copy));
        OnPropertyChanged(nameof(IsEmpty));
        Save($"duplicate {NameOf(tile)}");
    }

    [RelayCommand]
    private void DeleteTile(TileViewModel? tile)
    {
        if (tile is null)
        {
            return;
        }

        SaveNudges();
        RemoveTiles([tile], $"remove {NameOf(tile)}");
    }

    /// <summary>The tiles that show nothing but this graphics card, which is gone (<see cref="TileViewModel.GoneCard"/>).</summary>
    /// <param name="card"><see cref="TileDevice.Key"/>.</param>
    internal IReadOnlyList<TileViewModel> TilesOf(string card) => [.. Tiles.Where(t => t.GoneCard?.Key == card)];

    /// <summary>Removes tiles together, as one step.</summary>
    internal void RemoveTiles(IReadOnlyList<TileViewModel> tiles, string step)
    {
        SaveNudges();
        SyncSpecs();
        foreach (var tile in tiles)
        {
            Remove(tile);
        }

        Settle(Document.Tiles, null);
        Show(step, DeviceTiles);
    }

    /// <summary>What a step calls a tile: its heading, or what kind of tile it is ("clock").</summary>
    private static string NameOf(TileViewModel tile) => LayoutStepNames.OfTile(tile.Spec, tile.Title);

    /// <summary>
    /// For each of the tile's sensors that is gone, asks which sensor replaces it. One whose id is gone too is re-linked
    /// everywhere (every tile on every dashboard, alerts, History: <see cref="SensorLinker"/>). Where another device has the id now, that device's alerts
    /// and names go with the id, so only this tile changes.
    /// </summary>
    [RelayCommand]
    private void FixSensors(TileViewModel? tile)
    {
        if (tile is not null)
        {
            FixSensors(tile, null);
        }
    }

    private void FixSensors(TileViewModel tile, TileDevice? device)
    {
        SaveNudges();
        var store = _services.Store;
        var spec = tile.Spec;
        var name = NameOf(tile);
        foreach (var id in tile.SensorsToReplace(device))
        {
            if (!spec.Sensors.Contains(id) || TileDevices.SensorFor(spec, id, store) is not null)
            {
                continue; // replaced along with the one before
            }

            if (_services.Dialogs.PickReplacement(id) is not { } replacement)
            {
                continue;
            }

            if (!store.SensorsById.TryGetValue(replacement, out var sensor))
            {
                continue; // gone again while the window was open
            }

            if (!store.SensorsById.ContainsKey(id))
            {
                _services.Linker.Relink(id, sensor);
            }
            else
            {
                foreach (var t in Tiles)
                {
                    t.SyncSpec();
                }

                var from = TileDevices.Of(spec, id, store);
                var kind = RestOfDevice.OldKindOf(id, store.Customizations);
                TileDevices.Replace(spec, id, sensor);
                Rebuild();
                Save(LayoutStepNames.ReplaceSensor(name, sensor.Name));
                if (from is not null && kind == sensor.Kind)
                {
                    DeviceReplaced?.Invoke(from, sensor.HardwareId);
                }
            }
        }
    }

    /// <summary>Replaces a sensor id in every tile of this dashboard. Returns true if anything changed.</summary>
    public bool ReplaceSensor(string oldId, string newId)
    {
        var changedTiles = Document.Tiles.Where(t => t.Sensors.Contains(oldId)).ToList();
        var changed = Document.ReplaceSensor(oldId, newId);
        if (_services.Store.SensorsById.TryGetValue(newId, out var sensor))
        {
            foreach (var spec in changedTiles)
            {
                TileDevices.Remember(spec, [sensor]);
            }

            if (changed)
            {
                CardMoves.Rehome(Sensors, Document, newId);
            }
        }

        if (changed)
        {
            foreach (var tile in Tiles)
            {
                tile.SyncSpec();
            }

            Rebuild();
            Save();
        }

        return changed;
    }

    /// <param name="step">The change's name for undo, e.g. "remove GPU power"; null when it isn't the user's.</param>
    /// <param name="repeatKey">See <see cref="LayoutHistory.Record"/>.</param>
    public void Save(string? step = null, string? repeatKey = null)
    {
        if (_nudged is { } nudged)
        {
            // This save takes the arrow keys' moves along.
            _nudgeTimer?.Stop();
            _nudged = null;
            (step, repeatKey) = step is null ? (nudged.Step, nudged.RepeatKey) : (step, repeatKey);
        }

        if (_preview is { } preview)
        {
            PreviewRows(preview.Saved, null); // what "Choose rows…" shows is not saved before Done
        }

        SyncSpecs();
        Core.Dashboards.DeviceTiles.NoteTiles(Document);
        try
        {
            _services.Repository.Save(Document);
            SaveFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveFailed = true;
            _services.Dialogs.ShowError($"Couldn't save the dashboard: {ex.Message}");
        }

        Saved?.Invoke(step, repeatKey);
    }

    public void Dispose()
    {
        _disposed = true;
        _services.Store.PropertyChanged -= OnStoreChanged;
        _nudgeTimer?.Stop();
        _nudged = null; // deleted: saving would bring the file back
        foreach (var tile in Tiles)
        {
            tile.Dispose();
        }

        Tiles.Clear();
    }
}
