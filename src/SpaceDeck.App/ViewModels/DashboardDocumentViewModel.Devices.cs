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
            Change(now, $"choose rows of {devices.Title}", spec => (spec.HiddenRows, spec.Rows) = (OrNull(chosen.HiddenRows), OrNull(chosen.Rows)));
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

    private void SetHeading(TileViewModel tile, string? heading) => Change(tile, $"rename {tile.Title}", spec =>
        spec.Labels = heading is null || spec.Hardware is not { } key ? null : new(StringComparer.Ordinal) { [key] = heading });

    /// <summary>Switches off one reading of a card, as "Choose rows…" does.</summary>
    internal void HideReading(TileViewModel tile, DeviceCardEntry reading) => Change(tile, $"hide {reading.Label}", spec =>
    {
        if (CardOf(spec) is { } card)
        {
            DeviceCards.Choose(spec, card, card.Groups.SelectMany(g => g.SensorIds).Where(id => id != reading.Id));
        }
    });

    // ── The readings and headings of a card: order, size, another card, a tile of their own. Each one step for undo. ──

    /// <summary>Puts a reading or heading in front of another one of the same card.</summary>
    /// <param name="beforeId">Null = at the end.</param>
    internal void MoveItem(TileViewModel tile, string id, string? beforeId) => Change(tile, $"move {NameOf(tile, id)}", spec => Move(spec, id, beforeId));

    /// <summary>"Standard order".</summary>
    internal void ResetOrder(TileViewModel tile) => Change(tile, $"standard order of {tile.Title}", spec => spec.RowOrder = null);

    /// <param name="size">Null = "Automatic size".</param>
    internal void SetReadingSize(TileViewModel tile, string id, CardSize? size) => Change(tile, $"resize {NameOf(tile, id)}", spec => CardFlow.Resize(spec, id, size));

    /// <summary>Moves a reading to another device's card. A card that has nothing left goes.</summary>
    internal void MoveReadingTo(TileViewModel from, string id, TileViewModel to, string? beforeId)
    {
        if (Now(from) is not { } source || Now(to) is not { } target || source == target || HomeOf(id) is not { } home)
        {
            return;
        }

        SaveNudges();
        var step = $"move {NameOf(source, id)}";
        var size = CardFlow.SizeOf(source.Spec, id);
        Fitting(target, spec =>
        {
            Add(spec, id, home);
            CardFlow.Resize(spec, id, size);
            Move(spec, id, beforeId);
        });
        TakeAway(source, id);
        OnPropertyChanged(nameof(IsEmpty));
        Save(step);
    }

    /// <summary>A tile of its own for one reading, with its top left corner in this cell. The one tile it is already just moves.</summary>
    /// <returns>The new tile; null when nothing was made.</returns>
    internal TileViewModel? SeparateReading(TileViewModel from, string id, int col, int row)
    {
        if (Now(from) is not { } source || HomeOf(id) is not { } home)
        {
            return null;
        }

        if (source.Devices!.Entries is [{ } only] && only.Id == id)
        {
            CommitLayout(source, source.Cells with { Col = Math.Clamp(col, 0, GridLayout.Columns - source.ColSpan), Row = Math.Max(0, row) });
            return null;
        }

        SaveNudges();
        var step = $"make {NameOf(source, id)} a tile";
        var spec = new TileSpec { Type = WidgetType.Devices, Hardware = home.Key, HardwareName = home.Name, Only = [id], ColSpan = CoreTiles.ColSpan, Col = col, Row = row };
        TakeColours(spec, source.Spec);
        spec.RowSpan = RowsFor(spec) ?? spec.RowSpan;
        GridLayout.Clamp(spec);
        TakeAway(source, id);
        foreach (var tile in Tiles)
        {
            tile.SyncSpec();
        }

        Document.Tiles.Add(spec);
        GridLayout.ResolveCollisions(Document.Tiles, spec);
        Tiles.Add(NewTile(spec));
        LoadPositions();
        OnPropertyChanged(nameof(IsEmpty));
        Save(step);
        return Tiles[^1];
    }

    /// <summary>What a reading or heading is called on its card.</summary>
    private static string NameOf(TileViewModel tile, string id) => tile.Devices?.Entries.FirstOrDefault(e => e.Id == id)?.Label ?? "a reading";

    private void Move(TileSpec spec, string id, string? beforeId)
    {
        if (CardOf(spec) is { } card)
        {
            CardFlow.SaveOrder(spec, card, CardFlow.Move(CardFlow.Order(card, spec), id, beforeId));
        }
    }

    /// <summary>The device a sensor belongs to.</summary>
    private DeviceCard? HomeOf(string id) =>
        DeviceCards.Build(DeviceReadings.Of(_services.Store), new TileSpec { Type = WidgetType.Devices }).FirstOrDefault(c => c.AllSensorIds.Contains(id));

    private DeviceCard? CardOf(TileSpec spec) => DeviceCards.CardFor(DeviceReadings.Of(_services.Store), spec);

    /// <summary>Switches a reading on, on a card of its own device or of another one.</summary>
    private static void Add(TileSpec spec, string id, DeviceCard home)
    {
        spec.HiddenRows = OrNull(spec.HiddenRows?.Where(r => r != id).ToList());
        if (spec.Hardware == home.Key && spec.Only is { } only)
        {
            spec.Only = [.. only.Union([id])];
        }
        else if (spec.Hardware != home.Key || !home.StandardSensorIds.Contains(id))
        {
            spec.Rows = [.. (spec.Rows ?? []).Union([id])];
        }
    }

    /// <summary>Takes a reading off a card, and the card's tile when that was the last one.</summary>
    private void TakeAway(TileViewModel tile, string id)
    {
        Fitting(tile, spec =>
        {
            spec.Only?.Remove(id);
            spec.Rows = OrNull(spec.Rows?.Where(r => r != id).ToList());
            CardFlow.Resize(spec, id, null);
            if (CardOf(spec) is { } card && card.StandardSensorIds.Contains(id) && spec.HiddenRows?.Contains(id) != true)
            {
                spec.HiddenRows = [.. spec.HiddenRows ?? [], id];
            }
        });
        if (tile.Devices!.HasDevice && !tile.Devices.Shown.Any())
        {
            Document.Tiles.Remove(tile.Spec);
            Tiles.Remove(tile);
            tile.Dispose();
        }
    }

    // ── The size of a device's tile. ──

    /// <summary>The rows of the grid its card needs; null while the device isn't there.</summary>
    private int? RowsFor(TileSpec spec) => CardOf(spec) is { } card
        ? CoreTiles.RowsFor(card, spec, (spec.ColSpan * GridLayout.ColumnPitchPx) - GridLayout.GapPx) : null;

    /// <summary>
    /// Changes a tile's settings. The tile stays and only its card follows, so what has the focus or was scrolled to stays too.
    /// Its height follows only when the card needs another one than before: a size the user gave the tile stays.
    /// </summary>
    private void Fitting(TileViewModel tile, Action<TileSpec> change)
    {
        foreach (var t in Tiles)
        {
            t.SyncSpec();
        }

        var before = RowsFor(tile.Spec);
        change(tile.Spec);
        if (RowsFor(tile.Spec) is { } rows && rows != before)
        {
            tile.Spec.RowSpan = rows;
            GridLayout.ResolveCollisions(Document.Tiles, tile.Spec);
            LoadPositions();
        }

        tile.Devices!.Preview(null);
        tile.Devices.Refresh();
    }

    private void LoadPositions()
    {
        foreach (var tile in Tiles)
        {
            tile.LoadPosition();
        }
    }

    private void Change(TileViewModel tile, string step, Action<TileSpec> change)
    {
        SaveNudges();
        if (Now(tile) is { } now)
        {
            Fitting(now, change);
            Save(step);
        }
    }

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

    /// <summary>It may still get tiles by itself: made as "All devices", or with the first version's tile for all of them.</summary>
    internal bool AwaitsDevices => Document.DeviceKeys is not null || Document.Tiles.Exists(CoreTiles.IsForAll);

    /// <summary>
    /// A tile for each device in place of the one for all, and one for each new device. The other tiles stay as they are. Saved,
    /// but no step of the user's.
    /// </summary>
    /// <param name="sensors">The sensors there are.</param>
    /// <param name="cards">All devices with their standard selection.</param>
    internal void TakeDevices(IReadOnlyList<CardSensor> sensors, IReadOnlyList<DeviceCard> cards)
    {
        var known = Document.DeviceKeys?.Count;
        foreach (var tile in Tiles)
        {
            tile.SyncSpec();
        }

        foreach (var all in Document.Tiles.Where(CoreTiles.IsForAll).ToList())
        {
            var (shown, hidden) = DeviceCards.Split(sensors, all);
            if (shown.Count + hidden.Count > 0)
            {
                CoreTiles.Replace(Document, all, shown, hidden);
            }
        }

        Document.Tiles.AddRange(CoreTiles.Missing(Document, cards));
        if (Document.DeviceKeys?.Count == known && Document.Tiles.Count == Tiles.Count)
        {
            return;
        }

        foreach (var gone in Tiles.Where(t => !Document.Tiles.Contains(t.Spec)).ToList())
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
        }

        OnPropertyChanged(nameof(IsEmpty));
        Save();
    }

    private static List<string>? OrNull(List<string>? list) => list is { Count: > 0 } ? list : null;

    private static bool Same(List<string>? a, List<string>? b) => (a ?? []).ToHashSet(StringComparer.Ordinal).SetEquals(b ?? []);

    private static bool SameColours(Dictionary<string, string>? a, Dictionary<string, string>? b) =>
        (a ?? []).OrderBy(c => c.Key, StringComparer.Ordinal).SequenceEqual((b ?? []).OrderBy(c => c.Key, StringComparer.Ordinal));
}
