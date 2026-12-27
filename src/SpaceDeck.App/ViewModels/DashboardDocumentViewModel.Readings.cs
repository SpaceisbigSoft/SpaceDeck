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

        foreach (var each in Tiles)
        {
            each.SyncSpec();
        }

        if (!change(DeviceReadings.Of(_services.Store), now.Spec))
        {
            return false;
        }

        GridLayout.ResolveCollisions(Document.Tiles, now.Spec);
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

    /// <summary>Shows a reading with another size, and its tile as high as the card then is; <see cref="EndPreview"/> takes it back. Nothing is saved.</summary>
    internal void PreviewReadingSize(TileViewModel tile, string id, CardSize? size)
    {
        var spec = tile.Spec.Clone();
        CardMoves.Resize(DeviceReadings.Of(_services.Store), spec, id, size);
        tile.Devices!.Preview(spec);
        tile.RowSpan = spec.RowSpan;
    }

    internal static void EndPreview(TileViewModel tile)
    {
        tile.Devices?.Preview(null);
        tile.LoadPosition();
    }
}
