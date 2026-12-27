using System.ComponentModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using CoreTiles = SpaceDeck.Core.Dashboards.DeviceTiles;

namespace SpaceDeck.App.ViewModels;

/// <summary>The windows of the "Devices" tile; a test puts its own answers here.</summary>
internal sealed record DeviceDialogs(
    Func<DeviceCard, IReadOnlyList<SensorItem>, TileSpec, bool> ChooseReadings,
    Func<TileSpec, Action, bool> ChooseColours,
    Action<SensorItem, Brush> ShowReading,
    Func<string, string, string, string?> Prompt);

/// <summary>What the user changes on the devices' tiles. Every change is one step for undo, and nothing else is saved.</summary>
public sealed partial class DashboardDocumentViewModel
{
    private DeviceDialogs? _deviceDialogs;

    internal DeviceDialogs DeviceDialogs
    {
        get => _deviceDialogs ??= new(_services.Dialogs.ChooseReadings, _services.Dialogs.ChooseReadingColours, _services.Dialogs.ShowReading, _services.Dialogs.Prompt);
        set => _deviceDialogs = value;
    }

    /// <summary>There are devices' tiles, so "Colors…" stands beside the dashboard's other buttons.</summary>
    public bool HasDevices => SkinManager.NewLook && DeviceTiles.Any();

    private IReadOnlyList<LegendEntry> _legend = [];

    /// <summary>The kinds of reading on the devices' tiles with their colours, above the tiles; empty while all have the same, and on a screen's layout.</summary>
    public IReadOnlyList<LegendEntry> Legend
    {
        get => _legend;
        private set
        {
            if (!value.SequenceEqual(_legend))
            {
                _legend = value;
                OnPropertyChanged();
            }
        }
    }

    private IEnumerable<TileViewModel> DeviceTiles => Tiles.Where(t => t.Devices is not null);

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(IsEmpty) or nameof(IsScreenLayout)) // after every change of the tiles
        {
            OnPropertyChanged(nameof(HasDevices));
            foreach (var tile in DeviceTiles)
            {
                tile.Devices!.Changed -= RefreshLegend;
                tile.Devices.Changed += RefreshLegend;
            }

            RefreshLegend();
        }
    }

    private void RefreshLegend() => Legend = IsScreenLayout ? []
        : [.. DeviceTiles.Select(t => t.Devices!).Where(d => !d.Inks.IsOneColour).SelectMany(d => d.Kinds.Select(k => (Kind: k, d.Inks))).DistinctBy(k => ReadingColours.Of(k.Kind)).OrderBy(k => ReadingColours.Of(k.Kind))
            .Select(k => new LegendEntry(ReadingColours.NameOf(ReadingColours.Of(k.Kind)), k.Inks.Of(k.Kind)))];

    /// <summary>A reading as a large graph.</summary>
    internal void ShowReading(TileViewModel tile, DeviceCardEntry reading)
    {
        if (reading.Sensor is { } sensor && tile.Devices is { } devices)
        {
            DeviceDialogs.ShowReading(devices.SourceOf(reading), devices.Inks.Of(sensor.Kind));
        }
    }

    /// <summary>"Choose rows…".</summary>
    internal void ChooseReadings(TileViewModel tile)
    {
        if (tile.Devices is not { Card: { } card } devices)
        {
            return;
        }

        var chosen = tile.Spec.Clone();
        var all = card.AllSensorIds.Select(id => _services.Store.SensorsById.GetValueOrDefault(id)).OfType<SensorItem>().ToList();
        if (DeviceDialogs.ChooseReadings(card, all, chosen) && Now(tile) is { } now
            && !(Same(chosen.HiddenRows, now.Spec.HiddenRows) && Same(chosen.Rows, now.Spec.Rows)))
        {
            ChangeRows(now, $"choose rows of {devices.Title}", spec => (spec.HiddenRows, spec.Rows) = (OrNull(chosen.HiddenRows), OrNull(chosen.Rows)));
        }
    }

    /// <summary>"Colors…": one choice for all of the dashboard's devices. The cards show it while the window is open.</summary>
    [RelayCommand]
    private void ChooseReadingColours()
    {
        if (DeviceTiles.FirstOrDefault() is not { } first)
        {
            return;
        }

        void Show(TileSpec? colours)
        {
            foreach (var tile in DeviceTiles)
            {
                tile.Devices!.RefreshInks(colours);
            }

            RefreshLegend();
        }

        var chosen = first.Spec.Clone();
        var isDone = DeviceDialogs.ChooseColours(chosen, () => Show(chosen));
        if (isDone && DeviceTiles.Any(t => !SameColours(chosen.KindColours, t.Spec.KindColours) || chosen.OneColour != t.Spec.OneColour))
        {
            SaveNudges();
            foreach (var tile in DeviceTiles)
            {
                TakeColours(tile.Spec, chosen);
            }

            Save("change colors");
        }

        Show(null);
    }

    private static void TakeColours(TileSpec spec, TileSpec from)
    {
        spec.KindColours = from.KindColours is { Count: > 0 } colours ? new(colours, StringComparer.Ordinal) : null;
        spec.OneColour = from.OneColour;
    }

    /// <summary>Asks for the card's heading.</summary>
    internal void RenameCard(TileViewModel tile)
    {
        if (tile.Devices is { } devices && DeviceDialogs.Prompt("Rename heading", "Heading", devices.Title) is { } name && name.Trim() is { Length: > 0 } heading && heading != devices.Title)
        {
            SetHeading(tile, heading);
        }
    }

    /// <summary>The device's own name again.</summary>
    internal void ResetCardName(TileViewModel tile) => SetHeading(tile, null);

    private void SetHeading(TileViewModel tile, string? heading) => ChangeRows(tile, $"rename {tile.Title}", spec =>
        spec.Labels = heading is null || spec.Hardware is not { } key ? null : new(StringComparer.Ordinal) { [key] = heading });

    /// <summary>Switches off one reading of a card, as "Choose rows…" does.</summary>
    internal void HideReading(TileViewModel tile, DeviceCardEntry reading) => ChangeRows(tile, $"hide {reading.Label}", spec =>
    {
        if (DeviceCards.CardFor(Sensors, spec) is { } card)
        {
            DeviceCards.Choose(spec, card, card.Groups.SelectMany(g => g.SensorIds).Where(id => id != reading.Id));
        }
    });

    // ── The readings and headings of a card (CardMoves). Each change is one step for undo; false = nothing changed. ──

    /// <summary>Puts a reading or heading in front of another one of the same card.</summary>
    /// <param name="beforeId">Null = at the end.</param>
    internal bool MoveItem(TileViewModel tile, string id, string? beforeId) =>
        Change(tile, $"move {NameOf(tile, id)}", spec => CardMoves.Reorder(Sensors, spec, id, beforeId));

    /// <summary>"Standard order".</summary>
    internal bool ResetOrder(TileViewModel tile) => Change(tile, $"standard order of {tile.Title}", spec => CardMoves.UseStandardOrder(Sensors, spec));

    /// <param name="size">Null = "Automatic size".</param>
    internal bool SetReadingSize(TileViewModel tile, string id, CardSize? size) => Change(tile, $"resize {NameOf(tile, id)}", spec => CardMoves.Resize(Sensors, spec, id, size));

    /// <summary>Moves a reading, or a heading with its section, to another device's card. A card that has nothing left goes.</summary>
    internal bool MoveReadingTo(TileViewModel from, string id, TileViewModel to, string? beforeId)
    {
        if (Now(from) is not { } source || Now(to) is not { } target)
        {
            return false;
        }

        var step = $"move {NameOf(source, id)}";
        SaveNudges();
        SyncSpecs();
        if (!CardMoves.MoveTo(Sensors, source.Spec, target.Spec, id, beforeId))
        {
            return false;
        }

        RemoveIfEmpty(source);
        Settle(Document.Tiles, target.Spec);
        Show(step, DeviceTiles);
        return true;
    }

    /// <summary>A tile of its own for one reading, or for a heading's section, dropped at this cell. A tile that is only this already just moves.</summary>
    /// <returns>The new tile; null when none was made.</returns>
    internal TileViewModel? SeparateReading(TileViewModel from, string id, int col, int row)
    {
        if (Now(from) is not { } source)
        {
            return null;
        }

        var columns = ScreenGrid?.Columns ?? GridLayout.Columns;
        if (source.Spec.Only is not null && source.Devices!.Entries is [{ } only] && only.Id == id)
        {
            CommitLayout(source, source.Cells with { Col = Math.Clamp(col, 0, Math.Max(0, columns - source.ColSpan)), Row = Math.Clamp(row, 0, GridLayout.MaxRow) });
            return null;
        }

        var step = $"make {NameOf(source, id)} a tile";
        SaveNudges();
        SyncSpecs();
        if (CardMoves.TakeOut(Sensors, source.Spec, id) is not { } spec)
        {
            return null;
        }

        RemoveIfEmpty(source);
        var place = CardMoves.PlaceFor([.. Document.Tiles.Select(CellRect.Of)], col, row, spec.ColSpan, spec.RowSpan, columns);
        (spec.Col, spec.Row, spec.ColSpan) = (place.Col, place.Row, place.ColSpan);
        GridLayout.Clamp(spec);
        Document.Tiles.Add(spec);
        Settle(Document.Tiles, spec);
        var made = NewTile(spec);
        Tiles.Add(made);
        Show(step, DeviceTiles);
        return made;
    }

    private IReadOnlyList<CardSensor> Sensors => DeviceReadings.Of(_services.Store);

    /// <summary>What a reading or heading is called on its card.</summary>
    private static string NameOf(TileViewModel tile, string id) => tile.Devices?.Entries.FirstOrDefault(e => e.Id == id)?.Label ?? "a reading";

    private void RemoveIfEmpty(TileViewModel tile)
    {
        if (CardMoves.IsEmpty(Sensors, tile.Spec))
        {
            Remove(tile);
        }
    }

    /// <summary>Takes a tile off the dashboard; what it had from devices' cards is on them again. Then the others can close up, and <see cref="Show"/> saves it.</summary>
    private void Remove(TileViewModel tile)
    {
        Document.Tiles.Remove(tile.Spec);
        Tiles.Remove(tile);
        tile.Dispose();
        GiveBack(tile.Spec);
    }

    private void GiveBack(TileSpec gone)
    {
        foreach (var changed in CardMoves.GiveBack(Sensors, Document, gone))
        {
            GridLayout.ResolveCollisions(Document.Tiles, changed);
        }
    }

    /// <summary>
    /// Makes room for a tile that was moved or changed (null = one is gone). With a tile per device the others then close up: no
    /// column has a hole.
    /// </summary>
    private void Settle(List<TileSpec> tiles, TileSpec? tile)
    {
        if (tile is not null)
        {
            GridLayout.ResolveCollisions(tiles, tile);
        }

        if (Document.DeviceKeys is not null)
        {
            GridLayout.CloseUp(tiles);
        }
    }

    private void SyncSpecs()
    {
        if (_sized is { } sized)
        {
            EndPreview(sized);
        }

        foreach (var tile in Tiles)
        {
            tile.SyncSpec();
        }
    }

    /// <summary>
    /// After a change of the settings: the tiles stay and only their cards follow, so what has the focus or was scrolled to stays
    /// too. Then it is saved.
    /// </summary>
    private void Show(string step, params IEnumerable<TileViewModel> changed)
    {
        foreach (var tile in Tiles)
        {
            tile.LoadPosition();
        }

        foreach (var tile in changed.Where(Tiles.Contains).ToList())
        {
            tile.Devices!.Preview(null);
            tile.Devices.Refresh();
        }

        OnPropertyChanged(nameof(IsEmpty));
        Save(step);
    }

    /// <summary>The rows of the grid a device's card needs; null while the device isn't there.</summary>
    private int? RowsFor(TileSpec spec) => spec.Type == WidgetType.Devices && DeviceCards.CardFor(Sensors, spec) is { } card
        ? CoreTiles.RowsFor(card, spec, (spec.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx) : null;

    private bool Change(TileViewModel tile, string step, Func<TileSpec, bool> change)
    {
        SaveNudges();
        if (Now(tile) is not { } now)
        {
            return false;
        }

        SyncSpecs();
        var before = CellRect.Of(now.Spec);
        if (!change(now.Spec))
        {
            return false;
        }

        if (CellRect.Of(now.Spec) != before)
        {
            Settle(Document.Tiles, now.Spec); // another name or order moves no tiles
        }

        Show(step, now);
        return true;
    }

    /// <summary>The same where other rows are shown: the tile's height follows when the card needs another one than before.</summary>
    private void ChangeRows(TileViewModel tile, string step, Action<TileSpec> change) => Change(tile, step, spec =>
    {
        var before = RowsFor(spec);
        change(spec);
        spec.RowSpan = RowsFor(spec) is { } rows && rows != before ? rows : spec.RowSpan;
        return true;
    });

    /// <summary>"Remove tile". It doesn't come back by itself: its device is noted (<see cref="DashboardDocument.DeviceKeys"/>).</summary>
    internal void RemoveDevice(TileViewModel tile)
    {
        if (Now(tile) is { } now)
        {
            DeleteTile(now);
        }
    }

    /// <summary>The tile as it is after a window was open: a new sensor list makes all tiles again. Null = removed meanwhile.</summary>
    private TileViewModel? Now(TileViewModel tile) => DeviceTiles.FirstOrDefault(t => t.Id == tile.Id);

    // ── A tile for each device, by itself. ──

    /// <summary>Something can come by itself: a tile for a new device, those in place of the first version's one tile, or a device that has another number now.</summary>
    internal bool AwaitsDevices => Document.DeviceKeys is not null || Document.Tiles.Exists(t => t.Type == WidgetType.Devices);

    /// <summary>
    /// A tile for each device in place of the one for all, and one for each new device. The other tiles stay as they are. Saved,
    /// but no step of the user's.
    /// </summary>
    /// <param name="sensors">The sensors there are.</param>
    /// <param name="cards">All devices with their standard selection.</param>
    internal void TakeDevices(IReadOnlyList<CardSensor> sensors, IReadOnlyList<DeviceCard> cards)
    {
        SyncSpecs();
        var before = DashboardRepository.Serialize(Document);
        foreach (var all in Document.Tiles.Where(CoreTiles.IsForAll).ToList())
        {
            var (shown, hidden) = DeviceCards.Split(sensors, all);
            if (shown.Count + hidden.Count > 0)
            {
                CoreTiles.Replace(Document, all, shown, hidden);
            }
        }

        var moved = CoreTiles.FollowDevices(Document, cards);
        foreach (var tile in CoreTiles.Missing(Document, cards, spec => DeviceCards.CardFor(sensors, spec)))
        {
            Document.Tiles.Add(tile);
            GridLayout.ResolveCollisions(Document.Tiles, tile);
        }

        if (DashboardRepository.Serialize(Document) == before)
        {
            return;
        }

        foreach (var gone in Tiles.Where(t => !Document.Tiles.Contains(t.Spec) || moved.Contains(t.Spec)).ToList())
        {
            Tiles.Remove(gone);
            gone.Dispose();
        }

        for (var i = 0; i < Document.Tiles.Count; i++)
        {
            if (i >= Tiles.Count || Tiles[i].Spec != Document.Tiles[i])
            {
                Tiles.Insert(i, NewTile(Document.Tiles[i]));
            }

            Tiles[i].LoadPosition();
            Tiles[i].Devices?.Refresh();
        }

        OnPropertyChanged(nameof(IsEmpty));
        Save();
    }

    private static List<string>? OrNull(List<string>? list) => list is { Count: > 0 } ? list : null;

    private static bool Same(List<string>? a, List<string>? b) => (a ?? []).ToHashSet(StringComparer.Ordinal).SetEquals(b ?? []);

    private static bool SameColours(Dictionary<string, string>? a, Dictionary<string, string>? b) =>
        (a ?? []).OrderBy(c => c.Key, StringComparer.Ordinal).SequenceEqual((b ?? []).OrderBy(c => c.Key, StringComparer.Ordinal));
}
