using SpaceDeck.App.Services;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.ViewModels;

/// <summary>The readings on a device's card while the layout is edited: by the arrow keys, and a size that is still being dragged.</summary>
public sealed partial class DashboardDocumentViewModel
{
    /// <summary>An arrow key: at once on the card, saved shortly after the last press (<see cref="SaveNudges"/>), presses close together as one step.</summary>
    /// <param name="beforeId">Null = at the end.</param>
    /// <returns>False = nothing changed.</returns>
    internal bool NudgeItem(TileViewModel tile, string id, string? beforeId) =>
        NudgeCard(tile, id, "move", (sensors, spec) => CardMoves.Reorder(sensors, spec, id, beforeId));

    /// <summary>The same for Shift and an arrow key.</summary>
    internal bool NudgeSize(TileViewModel tile, string id, CardSize? size) =>
        NudgeCard(tile, id, "resize", (sensors, spec) => CardMoves.Resize(sensors, spec, id, size));

    private bool NudgeCard(TileViewModel tile, string id, string verb, Func<IReadOnlyList<CardSensor>, TileSpec, bool> change)
    {
        var (step, repeatKey) = ($"{verb} {NameOf(tile, id)}", $"{verb} {tile.Id} {id}");
        if (_nudged is { } earlier && earlier.RepeatKey != repeatKey)
        {
            SaveNudges();
        }

        if (Now(tile) is not { } now)
        {
            return false;
        }

        SyncSpecs();
        var before = CellRect.Of(now.Spec);
        if (!change(Sensors, now.Spec))
        {
            return false;
        }

        if (CellRect.Of(now.Spec) != before)
        {
            Settle(Document.Tiles, now.Spec);
        }

        foreach (var each in Tiles)
        {
            each.LoadPosition();
        }

        now.Devices!.Refresh();
        SaveSoon((step, repeatKey));
        return true;
    }

    /// <summary>"Make a separate tile": in the first free place.</summary>
    internal TileViewModel? SeparateReading(TileViewModel tile, string id)
    {
        var (col, row) = GridLayout.FindFreeSpot(Document.Tiles, SpaceDeck.Core.Dashboards.DeviceTiles.ColSpan, TileSpec.MinimumSize(WidgetType.Devices).RowSpan, ScreenGrid?.Columns ?? GridLayout.Columns);
        return SeparateReading(tile, id, col, row);
    }

    /// <summary>Where a tile dropped at these cells really ends up: with a tile per device the tiles close up.</summary>
    internal CellRect LandingOf(TileViewModel tile, CellRect target)
    {
        var specs = Document.Tiles.ToDictionary(t => t, t => t.Clone());
        if (Document.DeviceKeys is null || !specs.TryGetValue(tile.Spec, out var moved))
        {
            return target;
        }

        (moved.Col, moved.Row, moved.ColSpan, moved.RowSpan) = (target.Col, target.Row, target.ColSpan, target.RowSpan);
        Settle([.. specs.Values], moved);
        return CellRect.Of(moved);
    }

    /// <summary>The same for the tile that <see cref="SeparateReading(TileViewModel, string, int, int)"/> would make; null = none.</summary>
    internal CellRect? LandingOf(TileViewModel from, string id, int col, int row)
    {
        var specs = Document.Tiles.ToDictionary(t => t, t => t.Clone());
        if (!specs.TryGetValue(from.Spec, out var source) || CardMoves.TakeOut(Sensors, source, id) is not { } made)
        {
            return null;
        }

        List<TileSpec> tiles = [.. specs.Values.Where(t => t != source || !CardMoves.IsEmpty(Sensors, source))];
        var place = CardMoves.PlaceFor([.. tiles.Select(CellRect.Of)], col, row, made.ColSpan, made.RowSpan, ScreenGrid?.Columns ?? GridLayout.Columns);
        (made.Col, made.Row, made.ColSpan) = (place.Col, place.Row, place.ColSpan);
        tiles.Add(made);
        Settle(tiles, made);
        return CellRect.Of(made);
    }

    /// <summary>The tile whose reading is shown with another size: where the tiles then lie must not get into the document.</summary>
    private TileViewModel? _sized;

    /// <summary>Shows a reading with another size and the tiles as they would then lie; <see cref="EndPreview"/> takes it back. Nothing is saved.</summary>
    internal void PreviewReadingSize(TileViewModel tile, string id, CardSize? size)
    {
        SaveNudges();
        var specs = Document.Tiles.ToDictionary(t => t, t => t.Clone());
        if (!specs.TryGetValue(tile.Spec, out var shown))
        {
            return;
        }

        CardMoves.Resize(Sensors, shown, id, size);
        Settle([.. specs.Values], shown);
        _sized = tile;
        tile.Devices!.Preview(shown);
        foreach (var each in Tiles.Where(t => specs.ContainsKey(t.Spec)))
        {
            (each.Row, each.RowSpan) = (specs[each.Spec].Row, specs[each.Spec].RowSpan);
        }
    }

    internal void EndPreview(TileViewModel tile)
    {
        _sized = null;
        tile.Devices?.Preview(null);
        foreach (var each in Tiles)
        {
            each.LoadPosition();
        }
    }
}
