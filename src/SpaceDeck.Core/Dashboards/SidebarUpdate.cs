namespace SpaceDeck.Core.Dashboards;

/// <summary>A section the sidebar builder lists: one the sidebar has, one this PC can show, or both.</summary>
/// <param name="Tile">The sidebar's section tile; null for a section it doesn't have yet.</param>
/// <param name="Available">Index of the hardware in the list of what this PC reports; null when it isn't there right now.</param>
public sealed record SidebarEntry(TileSpec? Tile, int? Available);

/// <summary>
/// Updating a built sidebar: the user's sections keep their order and settings, sections whose hardware is missing right
/// now stay, and only sections that are new to the sidebar are added (at the end).
/// </summary>
public static class SidebarUpdate
{
    /// <summary>The sidebar's tiles in reading order (top to bottom, left to right).</summary>
    public static IReadOnlyList<TileSpec> InOrder(IEnumerable<TileSpec> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        return [.. tiles.OrderBy(t => t.Row).ThenBy(t => t.Col)];
    }

    /// <summary>The sections to offer: first every one the sidebar has, in its order, then what else this PC can show.</summary>
    /// <param name="available">Section kind ("cpu", "gpu"…) and hardware id (null when the kind has only one section).</param>
    /// <param name="isGone">True for a section whose device isn't there although another one has its id now.</param>
    public static IReadOnlyList<SidebarEntry> Entries(IEnumerable<TileSpec> tiles, IReadOnlyList<(string Kind, string? Hardware)> available, Func<TileSpec, bool>? isGone = null)
    {
        ArgumentNullException.ThrowIfNull(available);
        var result = new List<SidebarEntry>();
        var used = new HashSet<int>();
        foreach (var tile in InOrder(tiles).Where(t => t.Type == WidgetType.Section))
        {
            // A section without a chosen hardware shows the first one of its kind.
            int? found = null;
            for (var i = 0; i < available.Count && found is null && isGone?.Invoke(tile) != true; i++)
            {
                if (available[i].Kind == tile.Section && (tile.Hardware is null || available[i].Hardware is null || available[i].Hardware == tile.Hardware))
                {
                    found = i;
                }
            }

            if (found is { } index)
            {
                used.Add(index);
            }

            result.Add(new SidebarEntry(tile, found));
        }

        result.AddRange(Enumerable.Range(0, available.Count).Where(i => !used.Contains(i)).Select(i => new SidebarEntry(null, i)));
        return result;
    }

    /// <summary>The tiles one under the other at the sidebar's width; each keeps its height.</summary>
    public static List<TileSpec> Stack(IEnumerable<TileSpec> tiles, int columns)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var result = new List<TileSpec>();
        var row = 0;
        foreach (var tile in tiles)
        {
            tile.Col = 0;
            tile.Row = row;
            tile.ColSpan = columns;
            row += tile.RowSpan;
            result.Add(tile);
        }

        return result;
    }
}
