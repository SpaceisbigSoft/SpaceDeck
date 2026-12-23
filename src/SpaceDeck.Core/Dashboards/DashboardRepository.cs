using System.Text.Json;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// Stores dashboards as one JSON file each (<c>&lt;id&gt;.json</c>) in a folder — normally
/// <c>%AppData%\SpaceDeck\dashboards</c>. Unreadable files are skipped, never fatal, and never written over.
/// </summary>
public sealed class DashboardRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Largest file <see cref="Import"/> accepts; real dashboards are a few KB.</summary>
    public const long MaxImportBytes = 4L * 1024 * 1024;

    /// <summary>
    /// Most tiles an imported (shared) dashboard keeps; a file with more is cut there (the grid lays out every tile on each
    /// change). The user's own saved dashboards are never cut on load.
    /// </summary>
    public const int MaxTiles = 500;

    public DashboardRepository(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        Directory = directory;
    }

    public string Directory { get; }

    /// <summary>The dashboards' files by id (Windows ignores case): each knows whether it may be written.</summary>
    private readonly Dictionary<string, SafeJsonFile> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What to tell the user after <see cref="LoadAll"/>: dashboards that couldn't be read. Null when all were.</summary>
    public string? LoadProblem { get; private set; }

    /// <summary>Every readable dashboard, in tab order.</summary>
    public IReadOnlyList<DashboardDocument> LoadAll()
    {
        LoadProblem = null;
        _files.Clear();
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        // Locked files are tried again for a moment: for as long as one file would get, however many there are.
        var retryUntil = DateTime.UtcNow + SafeJsonFile.DefaultRetry;
        var problems = new List<string>();
        var result = new List<DashboardDocument>();
        foreach (var path in System.IO.Directory.EnumerateFiles(Directory, "*.json").ToList())
        {
            var left = retryUntil - DateTime.UtcNow;
            var file = new SafeJsonFile(path, left > TimeSpan.Zero ? left : TimeSpan.Zero);
            // A damaged one stays where it is: nothing writes to it, and the version that made it may still read it.
            var doc = file.Load(Deserialize, keepDamaged: false);
            if (file.State == StoredFileState.Recovered || file.State == StoredFileState.Locked && file.UsedCopy)
            {
                problems.Add(file.Problem($"the dashboard \"{doc?.Name}\"")!);
            }
            else if (doc is null)
            {
                problems.Add($"The dashboard file {Path.GetFileName(path)} couldn't be {(file.State == StoredFileState.Locked ? "opened (another program may be using it)" : "read")}, so it isn't shown. It was left as it is in {Directory}.");
            }

            if (doc is null)
            {
                continue;
            }

            // The file name is the id (a hand-edited "id" inside the file can't point somewhere else).
            doc.Id = Path.GetFileNameWithoutExtension(path);
            if (IsValidId(doc.Id))
            {
                _files[doc.Id] = file;
            }
            else
            {
                // A hand-copied file like "Main copy.json": move it to a proper id so saves and deletes find it.
                doc.Id = DashboardDocument.NewId();
                try
                {
                    Save(doc);
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
            }

            result.Add(doc);
        }

        LoadProblem = problems.Count switch
        {
            0 => null,
            1 => problems[0],
            _ => $"{problems[0]} {problems.Count - 1} more dashboard file(s) had a problem too.",
        };
        return [.. result.OrderBy(d => d.Order).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Writes the dashboard, keeping the version before it as a copy (<see cref="SafeJsonFile"/>).</summary>
    /// <exception cref="IOException">It couldn't be written, or its file couldn't be read when SpaceDeck started.</exception>
    public void Save(DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (!IsValidId(doc.Id))
        {
            doc.Id = DashboardDocument.NewId();
        }

        if (!_files.TryGetValue(doc.Id, out var file))
        {
            _files[doc.Id] = file = new SafeJsonFile(PathFor(doc.Id));
        }

        if (!file.Save(Serialize(doc)))
        {
            throw new IOException($"its file {Path.GetFileName(file.FilePath)} couldn't be read when SpaceDeck started. Restart SpaceDeck and change it then.");
        }
    }

    public void Delete(string id)
    {
        if (IsValidId(id) && File.Exists(PathFor(id)))
        {
            File.Delete(PathFor(id));
            _files.Remove(id);
            try
            {
                File.Delete(PathFor(id) + ".bak");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Never read without its dashboard.
            }
        }
    }

    /// <summary>Writes a copy for sharing.</summary>
    public static void Export(DashboardDocument doc, string path)
    {
        ArgumentNullException.ThrowIfNull(doc);
        File.WriteAllText(path, Serialize(doc));
    }

    /// <summary>Reads a shared dashboard. It gets a new id so it never replaces an existing one.</summary>
    /// <exception cref="InvalidDataException">The file isn't a SpaceDeck dashboard.</exception>
    public static DashboardDocument Import(string path)
    {
        if (new FileInfo(path).Length > MaxImportBytes)
        {
            throw new InvalidDataException("This file is too big to be a SpaceDeck dashboard.");
        }

        DashboardDocument? doc;
        try
        {
            doc = Deserialize(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("This file isn't a SpaceDeck dashboard.", ex);
        }

        if (doc is null)
        {
            throw new InvalidDataException("This file isn't a SpaceDeck dashboard.");
        }

        doc.Tiles = [.. doc.Tiles.Take(MaxTiles)];
        doc.Id = DashboardDocument.NewId();
        return doc;
    }

    public static string Serialize(DashboardDocument doc) => JsonSerializer.Serialize(doc, JsonOptions);

    /// <summary>A document exactly as <see cref="Serialize"/> wrote it, nothing repaired: for undo (<see cref="LayoutHistory"/>).</summary>
    public static DashboardDocument FromSnapshot(string json) =>
        JsonSerializer.Deserialize<DashboardDocument>(json, JsonOptions) ?? throw new JsonException("Not a dashboard.");

    /// <summary>Parses and repairs a document (missing lists, out-of-range tiles). Null for "null" JSON.</summary>
    public static DashboardDocument? Deserialize(string json)
    {
        var doc = JsonSerializer.Deserialize<DashboardDocument>(json, JsonOptions);
        if (doc is null)
        {
            return null;
        }

        doc.Name = string.IsNullOrWhiteSpace(doc.Name) ? "Dashboard" : doc.Name.Trim();
        doc.Tiles = [.. (doc.Tiles ?? []).Where(t => t is not null)];
        foreach (var tile in doc.Tiles)
        {
            tile.Sensors = [.. (tile.Sensors ?? []).Where(s => !string.IsNullOrEmpty(s))];
            tile.Id = string.IsNullOrEmpty(tile.Id) ? DashboardDocument.NewId() : tile.Id;
            tile.WindowSeconds = Math.Clamp(tile.WindowSeconds, 30, 3600);
            tile.Decimals = tile.Decimals is { } d ? Math.Clamp(d, 0, 4) : null;
            tile.Accent = tile.Accent is { } a ? Math.Clamp(a, 0, 5) : null;
            tile.Media = MediaFiles.IsLocalPath(tile.Media) ? tile.Media : null; // a network path would sign in to its server
            tile.Opacity = tile.Opacity is { } o ? ClampOpacity(o) : null;
            tile.Fit = tile.Fit is { } fit && !Enum.IsDefined(fit) ? null : tile.Fit;
            SectionBars.Normalize(tile);
            GridLayout.Clamp(tile);
        }

        if (doc.Background is { } background)
        {
            background.Opacity = ClampOpacity(background.Opacity);
            background.Fit = Enum.IsDefined(background.Fit) ? background.Fit : ImageFit.Fill;
            doc.Background = MediaFiles.IsLocalPath(background.Path) ? background : null; // no (local) picture: no background
        }

        if (doc.Screen is { } screen && (screen.Width is < 1 or > DashboardScreen.MaxSide || screen.Height is < 1 or > DashboardScreen.MaxSide))
        {
            doc.Screen = null;
        }

        return doc;
    }

    /// <summary>An opacity in range (0.05–1); NaN and infinities become fully opaque.</summary>
    private static double ClampOpacity(double opacity) =>
        double.IsFinite(opacity) ? Math.Clamp(opacity, DashboardBackground.MinOpacity, 1) : 1;

    /// <summary>Ids are short lowercase hex (see <see cref="DashboardDocument.NewId"/>); anything else is rejected.</summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');

    private string PathFor(string id) => Path.Combine(Directory, id + ".json");
}
