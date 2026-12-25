using System.Text.Json;

namespace SpaceDeck.Core.Storage;

/// <summary>What a saved backup holds and, by name, what it doesn't.</summary>
/// <param name="FileName">The file it was saved as.</param>
/// <param name="Files">How many files are in it.</param>
/// <param name="LeftOut">What isn't in it, as it reads in a list.</param>
/// <param name="KeptEarlier">The name of an earlier backup that wasn't replaced, because this one isn't complete.</param>
public sealed record BackupReport(string FileName, int Files, IReadOnlyList<string> LeftOut, string? KeptEarlier = null)
{
    private const int MaxNames = 6;

    public string Text
    {
        get
        {
            var text = $"Saved {FileName} ({(Files == 1 ? "1 file" : $"{Files} files")}).";
            if (LeftOut.Count > 0)
            {
                var more = LeftOut.Count > MaxNames ? $"; and {LeftOut.Count - MaxNames} more" : "";
                text += $" Not in it: {string.Join("; ", LeftOut.Take(MaxNames))}{more}.";
            }

            return KeptEarlier is null ? text : $"{text} Your earlier {KeptEarlier} was not replaced, because the new one is not complete.";
        }
    }

    /// <summary>
    /// Where to save: <paramref name="path"/>, or, when something was left out and a backup is there already, the first free
    /// "name (2).zip": the earlier one may hold what this one doesn't.
    /// </summary>
    public static string PathFor(string path, bool isComplete, Func<string, bool> exists)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(exists);
        var result = path;
        for (var n = 2; !isComplete && exists(result); n++)
        {
            result = Path.Combine(Path.GetDirectoryName(path) ?? "", $"{Path.GetFileNameWithoutExtension(path)} ({n}){Path.GetExtension(path)}");
        }

        return result;
    }

    /// <summary>
    /// What the user knows one of SpaceDeck's picture copies as (the copy is named by its content): the file's own name where
    /// the settings remember it, else where it is shown.
    /// </summary>
    /// <param name="storedName">The copy's file name.</param>
    /// <param name="setup">settings.json and the dashboards, as text.</param>
    public static string NameOfMedia(string storedName, IEnumerable<string> setup)
    {
        ArgumentException.ThrowIfNullOrEmpty(storedName);
        ArgumentNullException.ThrowIfNull(setup);
        foreach (var text in setup.Where(t => t.Contains(storedName, StringComparison.OrdinalIgnoreCase)))
        {
            using var json = JsonDocument.Parse(text);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("tiles", out _))
            {
                return $"a picture on the dashboard \"{TextOf(root, "name") ?? "Dashboard"}\"";
            }

            return OriginalName(root, storedName) is { } name ? $"\"{name}\"" : "a picture or video for the cooler screen";
        }

        return storedName;
    }

    /// <summary>The "MediaName" beside the path to the copy.</summary>
    private static string? OriginalName(JsonElement node, string storedName) => node.ValueKind switch
    {
        JsonValueKind.Object => TextOf(node, "MediaPath")?.Contains(storedName, StringComparison.OrdinalIgnoreCase) == true
            ? TextOf(node, "MediaName")
            : node.EnumerateObject().Select(p => OriginalName(p.Value, storedName)).FirstOrDefault(n => n is not null),
        JsonValueKind.Array => node.EnumerateArray().Select(e => OriginalName(e, storedName)).FirstOrDefault(n => n is not null),
        _ => null,
    };

    private static string? TextOf(JsonElement node, string key) =>
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
}
