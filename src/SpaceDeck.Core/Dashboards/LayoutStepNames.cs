namespace SpaceDeck.Core.Dashboards;

/// <summary>How undo names a tile: "Undo: remove GPU power".</summary>
public static class LayoutStepNames
{
    /// <summary>Longest tile name in a step (a text tile can hold a whole paragraph).</summary>
    public const int MaxLength = 40;

    /// <summary>"set GPU to RTX 4070", "set 5 tiles to RTX 4070", "set GPU to automatic".</summary>
    /// <param name="tile">What <see cref="OfTile"/> calls the one tile.</param>
    /// <param name="device">The device's short name; null = whichever is the main one.</param>
    public static string SetDevice(string tile, int count, string? device) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"set {(count > 1 ? $"{count} tiles" : tile)} to {device ?? "automatic"}");

    /// <param name="tile">What <see cref="OfTile"/> calls the tile.</param>
    /// <param name="sensor">The new sensor's name.</param>
    public static string ReplaceSensor(string tile, string sensor) => $"replace sensor in {tile} with {sensor}";

    /// <summary>In every tile that had it.</summary>
    public static string ReplaceSensor(string sensor) => $"replace sensor with {sensor}";

    /// <summary>Everywhere, for all sensors of a device: "replace RTX 3060 Ti with RX 7800 XT".</summary>
    public static string ReplaceDevice(string old, string device) => old == device ? $"replace missing sensors of {device}" : $"replace {old} with {device}";

    /// <summary>All tiles of a device on one dashboard: "remove 5 tiles of RTX 3060 Ti".</summary>
    public static string RemoveDevice(int count, string device) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"remove {count} tile{(count == 1 ? "" : "s")} of {device}");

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
                WidgetType.ClosestToLimit => "closest to limit",
                WidgetType.ActiveWarnings => "warnings",
                WidgetType.Devices => "devices",
                WidgetType.Label or WidgetType.Text => "text",
                WidgetType.Section => "section",
                _ => "tile",
            };
        }

        return name.Length <= MaxLength ? name : name[..(MaxLength - 1)].TrimEnd() + "…";
    }
}
