namespace SpaceDeck.Core.Dashboards;

/// <summary>How undo names a tile: "Undo: remove GPU power".</summary>
public static class LayoutStepNames
{
    /// <summary>Longest tile name in a step (a text tile can hold a whole paragraph).</summary>
    public const int MaxLength = 40;

    /// <param name="heading">The heading the tile shows; may be empty.</param>
    public static string OfTile(TileSpec tile, string? heading)
    {
        ArgumentNullException.ThrowIfNull(tile);
        var name = string.IsNullOrWhiteSpace(heading) && tile.Type == WidgetType.Label ? tile.Text : heading;
        name = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0)
        {
            return tile.Type switch
            {
                WidgetType.Clock => "clock",
                WidgetType.Image => "picture",
                WidgetType.Label or WidgetType.Text => "text",
                WidgetType.Section => "section",
                _ => "tile",
            };
        }

        return name.Length <= MaxLength ? name : name[..(MaxLength - 1)].TrimEnd() + "…";
    }
}
