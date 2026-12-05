using System.Text.Json.Nodes;

namespace SpaceDeck.Core.Screens;

/// <summary>
/// Takes the media paths that aren't on a local drive (<see cref="MediaFiles.IsLocalPath"/>) out of a restored
/// settings.json or dashboard, as JSON, before it is written: a backup is untrusted input, and opening a file on a
/// network path makes Windows sign in to that server. Loading a dashboard checks its paths again
/// (<see cref="Dashboards.DashboardRepository.Deserialize"/>).
/// </summary>
public static class MediaPathGuard
{
    /// <summary>
    /// In settings.json (<paramref name="settings"/> is its root): each cooler screen's picture or animation (with the
    /// name shown for it) and slideshow folder. Returns how many paths were taken out.
    /// </summary>
    public static int DropFromSettings(JsonNode? settings)
    {
        var dropped = 0;
        if (settings is JsonObject root && root["CoolerScreens"] is JsonArray screens)
        {
            foreach (var screen in screens.OfType<JsonObject>())
            {
                if (DropIfNotLocal(screen, "MediaPath"))
                {
                    screen.Remove("MediaName");
                    dropped++;
                }

                if (DropIfNotLocal(screen, "SlideshowFolder"))
                {
                    dropped++;
                }
            }
        }

        return dropped;
    }

    /// <summary>
    /// In a dashboard file (<paramref name="dashboard"/> is its root): the background picture (the background goes with
    /// it, as loading does) and every picture tile's picture. Returns how many paths were taken out.
    /// </summary>
    public static int DropFromDashboard(JsonNode? dashboard)
    {
        if (dashboard is not JsonObject root)
        {
            return 0;
        }

        var dropped = 0;
        if (root["background"] is JsonObject background && DropIfNotLocal(background, "path"))
        {
            root.Remove("background");
            dropped++;
        }

        if (root["tiles"] is JsonArray tiles)
        {
            foreach (var tile in tiles.OfType<JsonObject>())
            {
                if (DropIfNotLocal(tile, "media"))
                {
                    dropped++;
                }
            }
        }

        return dropped;
    }

    /// <summary>Removes <paramref name="key"/> when it holds a path (a non-blank string) that isn't on a local drive.</summary>
    private static bool DropIfNotLocal(JsonObject node, string key)
    {
        if (node[key] is JsonValue value && value.TryGetValue<string>(out var path)
            && !string.IsNullOrWhiteSpace(path) && !MediaFiles.IsLocalPath(path.Trim()))
        {
            node.Remove(key);
            return true;
        }

        return false;
    }
}
