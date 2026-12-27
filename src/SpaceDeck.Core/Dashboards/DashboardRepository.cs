using System.Text.Json;
using System.Text.Json.Nodes;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// Stores dashboards as one JSON file each (<c>&lt;id&gt;.json</c>) in a folder — normally
/// <c>%AppData%\SpaceDeck\dashboards</c>. Unreadable files are skipped, never fatal, and never written over.
/// </summary>
public sealed class DashboardRepository
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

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
            var leftOut = 0;
            var doc = file.Load(json => Deserialize(json, out leftOut), keepDamaged: false);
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

            if (leftOut > 0)
            {
                problems.Add($"This version of SpaceDeck can't show {(leftOut == 1 ? "1 tile" : $"{leftOut} tiles")} of the dashboard \"{doc.Name}\". The rest is shown, and nothing was removed from its file.");
            }

            // The file name is the id (a hand-edited "id" inside the file can't point somewhere else).
            doc.Id = Path.GetFileNameWithoutExtension(path);
            if (IsValidId(doc.Id))
            {
                _files[doc.Id] = file;
            }
            else
            {
                // A hand-copied file like "Main copy.json": it gets a proper id as its name, and stays as it is inside.
                doc.Id = DashboardDocument.NewId();
                _files[doc.Id] = file.State == StoredFileState.Loaded && TryRename(path, PathFor(doc.Id)) ? new SafeJsonFile(PathFor(doc.Id)) : file;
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

    /// <summary>False when it couldn't be renamed: then it is shown, saved and deleted under the name it has.</summary>
    private static bool TryRename(string path, string target)
    {
        try
        {
            File.Move(path, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        try
        {
            if (File.Exists(path + ".bak"))
            {
                File.Move(path + ".bak", target + ".bak");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never read without its dashboard.
        }

        return true;
    }

    /// <summary>
    /// Makes the files what <paramref name="changes"/> says, all of them or none: everything is saved before anything is
    /// deleted, and when one fails, the ones before it are put back.
    /// </summary>
    /// <exception cref="IOException">Disk full, a locked file…: nothing has changed, or the message names what couldn't be put back.</exception>
    /// <exception cref="UnauthorizedAccessException">No permission: nothing has changed.</exception>
    public void Apply(IReadOnlyList<LayoutChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var done = new Stack<LayoutChange>();
        try
        {
            foreach (var change in changes.OrderBy(c => c.After is null))
            {
                Carry(change);
                done.Push(change);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var stuck = new List<string>();
            foreach (var change in done)
            {
                try
                {
                    Carry(change.Reversed());
                }
                catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
                {
                    stuck.Add($"\"{FromSnapshot((change.Before ?? change.After)!).Name}\""); // the others still go back
                }
            }

            if (stuck.Count > 0)
            {
                throw new IOException($"{ex.Message} These dashboards are different on the disk from what you see until they are saved again: {string.Join(", ", stuck)}.", ex);
            }

            throw;
        }

        void Carry(LayoutChange change)
        {
            if (change.After is null)
            {
                Delete(change.Id);
                return;
            }

            var doc = FromSnapshot(change.After);
            doc.Id = change.Id;
            Save(doc);
        }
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

        if (!file.Save(ForFile(doc)))
        {
            throw new IOException($"its file {Path.GetFileName(file.FilePath)} couldn't be read when SpaceDeck started. Restart SpaceDeck and change it then.");
        }
    }

    public void Delete(string id)
    {
        if (!IsValidId(id))
        {
            return;
        }

        var path = _files.TryGetValue(id, out var file) ? file.FilePath : PathFor(id);
        if (File.Exists(path))
        {
            File.Delete(path);
            _files.Remove(id);
            try
            {
                File.Delete(path + ".bak");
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
        File.WriteAllText(path, ForFile(doc));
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

        if (doc.Tiles.Count == 0 && doc.UnreadTiles is not null)
        {
            throw new InvalidDataException("This version of SpaceDeck can't show any tile of this dashboard.");
        }

        doc.Tiles = [.. doc.Tiles.Take(MaxTiles)];
        doc.UnreadTiles = doc.UnreadTiles?.Take(MaxTiles).ToList();
        doc.Id = DashboardDocument.NewId();
        doc.MadeAs = null; // somebody chose this one: it stays as it is
        return doc;
    }

    public static string Serialize(DashboardDocument doc) => JsonSerializer.Serialize(doc, JsonOptions);

    /// <summary>
    /// Kinds of tile that came after 0.2.3. That version can't read a file with a kind it doesn't know: it leaves the
    /// dashboard out, or goes back to the copy from before the tile was added and writes that over the file. Add every new kind.
    /// </summary>
    private static readonly HashSet<WidgetType> LaterKinds = [WidgetType.ClosestToLimit, WidgetType.ActiveWarnings, WidgetType.Devices];

    /// <summary>Kinds of section that came after 0.2.3, which shows one it doesn't know as the processor. Add every new kind.</summary>
    private static readonly HashSet<string> LaterSections = new(["cooling", "voltages"], StringComparer.Ordinal);

    private static bool IsLater(TileSpec tile) =>
        LaterKinds.Contains(tile.Type) || (tile is { Type: WidgetType.Section, Section: { } section } && LaterSections.Contains(section));

    /// <summary>The key of a <see cref="DashboardDocument.Screen"/> as large as a monitor; 0.2.3 drops one it finds under "screen".</summary>
    private const string MonitorKey = "monitor";

    /// <summary>On a tile that <see cref="ForFile"/> set aside: its place in the list, which the Tab key goes by.</summary>
    private const string PlaceKey = "at";

    /// <summary>
    /// As <see cref="Serialize"/>, but what 0.2.3 can't read stands under keys that it leaves alone and writes back, so going
    /// back to it and forward again loses nothing. <see cref="Deserialize(string)"/> puts it in place.
    /// </summary>
    internal static string ForFile(DashboardDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var isMonitor = doc.Screen is { IsMonitor: true };
        if (!isMonitor && !doc.Tiles.Exists(IsLater))
        {
            return Serialize(doc);
        }

        var root = JsonSerializer.SerializeToNode(doc, JsonOptions)!.AsObject();
        if (isMonitor)
        {
            root.Remove("screen", out var screen);
            root[MonitorKey] = screen;
        }

        var tiles = root["tiles"]!.AsArray();
        var aside = root["unreadTiles"] as JsonArray ?? [];
        for (var i = 0; i < doc.Tiles.Count; i++)
        {
            if (IsLater(doc.Tiles[i]))
            {
                var tile = tiles[i]!.DeepClone().AsObject();
                tile[PlaceKey] = i;
                aside.Add(tile);
            }
        }

        for (var i = doc.Tiles.Count - 1; i >= 0; i--)
        {
            if (IsLater(doc.Tiles[i]))
            {
                tiles.RemoveAt(i);
            }
        }

        if (aside.Count > 0)
        {
            root["unreadTiles"] = aside;
        }

        return root.ToJsonString(JsonOptions);
    }

    /// <summary>A document exactly as <see cref="Serialize"/> wrote it, nothing repaired: for undo (<see cref="LayoutHistory"/>).</summary>
    public static DashboardDocument FromSnapshot(string json) =>
        JsonSerializer.Deserialize<DashboardDocument>(json, JsonOptions) ?? throw new JsonException("Not a dashboard.");

    /// <summary>
    /// Parses and repairs a document (missing lists, out-of-range tiles). A tile that can't be read costs that tile, not
    /// the dashboard (<see cref="DashboardDocument.UnreadTiles"/>). Null for "null" JSON.
    /// </summary>
    public static DashboardDocument? Deserialize(string json) => Deserialize(json, out _);

    /// <param name="leftOut">How many tiles were left out now, without those already set aside in the file.</param>
    private static DashboardDocument? Deserialize(string json, out int leftOut)
    {
        var unread = new List<JsonElement>();
        var doc = Read(json, unread);
        if (doc is null)
        {
            leftOut = 0;
            return null;
        }

        doc.Name = string.IsNullOrWhiteSpace(doc.Name) ? "Dashboard" : doc.Name.Trim();
        doc.Tiles = [.. (doc.Tiles ?? []).Where(t => t is not null)];
        unread.AddRange(doc.Tiles.Where(t => !Enum.IsDefined(t.Type)).Select(t => JsonSerializer.SerializeToElement(t, JsonOptions))); // a number no version gave a name
        doc.Tiles.RemoveAll(t => !Enum.IsDefined(t.Type));

        leftOut = unread.Count;
        doc.DeviceKeys?.RemoveAll(k => k is null);
        if (doc.LateDevices is { } late)
        {
            DropNulls(late);
        }

        TakeBackUnread(doc, unread);
        TakeBackMonitor(doc);
        foreach (var tile in doc.Tiles)
        {
            tile.Sensors = [.. (tile.Sensors ?? []).Where(s => !string.IsNullOrEmpty(s))];
            DropNulls(tile);
            tile.Id = string.IsNullOrEmpty(tile.Id) ? DashboardDocument.NewId() : tile.Id;
            tile.WindowSeconds = Math.Clamp(tile.WindowSeconds, 30, 3600);
            tile.Decimals = tile.Decimals is { } d ? Math.Clamp(d, 0, 4) : null;
            tile.Accent = tile.Accent is { } a ? Math.Clamp(a, 0, 5) : null;
            tile.Media = MediaFiles.IsLocalPath(tile.Media) ? tile.Media : null; // a network path would sign in to its server
            tile.Opacity = tile.Opacity is { } o ? ClampOpacity(o) : null;
            tile.ScaleMin = Finite(tile.ScaleMin);
            tile.ScaleMax = Finite(tile.ScaleMax);
            tile.Warning = Finite(tile.Warning);
            tile.Critical = Finite(tile.Critical);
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

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        FiniteNumbers.AddTo(options);
        return options;
    }

    /// <summary>The document as it is in the file. When that fails, tile by tile: those that can't be read go to <paramref name="unread"/>.</summary>
    private static DashboardDocument? Read(string json, List<JsonElement> unread)
    {
        try
        {
            return JsonSerializer.Deserialize<DashboardDocument>(json, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            using var file = JsonDocument.Parse(json); // throws again when it isn't JSON at all
            var root = file.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tiles", out var tiles) || tiles.ValueKind != JsonValueKind.Array)
            {
                throw;
            }

            // Damage anywhere else still counts for the whole file.
            var rest = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject().Where(p => p.Name != "tiles"))
            {
                rest[property.Name] = property.Value;
            }

            var doc = JsonSerializer.SerializeToElement(rest).Deserialize<DashboardDocument>(JsonOptions)!;
            foreach (var element in tiles.EnumerateArray().Where(e => e.ValueKind != JsonValueKind.Null))
            {
                if (ReadTile(element) is { } tile)
                {
                    doc.Tiles.Add(tile);
                }
                else
                {
                    unread.Add(element.Clone());
                }
            }

            return doc;
        }
    }

    /// <summary>
    /// Tiles set aside in the file come back when this version can read them (after an update), at their place or below the
    /// others when it was taken meanwhile. The rest stays set aside, with those in <paramref name="unread"/>.
    /// </summary>
    private static void TakeBackUnread(DashboardDocument doc, List<JsonElement> unread)
    {
        var taken = 0;
        foreach (var element in doc.UnreadTiles ?? [])
        {
            // No more than an import keeps: each is compared with all the others, and a shared file can hold very many.
            if (taken >= MaxTiles || ReadTile(element) is not { } tile)
            {
                unread.Add(element);
                continue;
            }

            GridLayout.Clamp(tile);
            if (doc.Tiles.Exists(t => CellRect.Of(t).Overlaps(CellRect.Of(tile))))
            {
                tile.Row = doc.Tiles.Max(t => t.Row + t.RowSpan);
            }

            var place = doc.Tiles.Count;
            if (tile.OtherKeys?.Remove(PlaceKey, out var at) == true && at.ValueKind == JsonValueKind.Number && at.TryGetInt32(out var index))
            {
                place = Math.Clamp(index, 0, place);
            }

            doc.Tiles.Insert(place, tile);
            taken++;
        }

        doc.UnreadTiles = unread.Count > 0 ? unread : null;
    }

    /// <summary>The screen that <see cref="ForFile"/> stored apart. One chosen in 0.2.3 since then is newer and stays.</summary>
    private static void TakeBackMonitor(DashboardDocument doc)
    {
        if (doc.OtherKeys?.TryGetValue(MonitorKey, out var element) != true)
        {
            return;
        }

        try
        {
            doc.Screen ??= element.Deserialize<DashboardScreen>(JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Damaged: an ordinary dashboard, as with a screen of an impossible size.
        }

        doc.OtherKeys.Remove(MonitorKey);
    }

    /// <summary>The tile, or null when this version can't read it or doesn't know its kind.</summary>
    private static TileSpec? ReadTile(JsonElement element)
    {
        try
        {
            return element.Deserialize<TileSpec>(JsonOptions) is { } tile && Enum.IsDefined(tile.Type) ? tile : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>A null among the row names (a hand-made or damaged file) would throw later, while the section is built.</summary>
    private static void DropNulls(TileSpec tile)
    {
        foreach (var keys in new[] { tile.Rows, tile.HiddenRows, tile.BarRows, tile.BarNumberRows, tile.BigRows, tile.PeakRows, tile.RowOrder, tile.Bars, tile.BarNumbers, tile.Only })
        {
            keys?.RemoveAll(k => k is null);
        }

        foreach (var names in new[] { tile.Labels, tile.SensorDevices, tile.KindColours, tile.ReadingSizes })
        {
            foreach (var key in names?.Where(p => p.Value is null).Select(p => p.Key).ToList() ?? [])
            {
                names!.Remove(key);
            }
        }
    }

    private static double? Finite(double? value) => value is { } v && double.IsFinite(v) ? v : null;

    /// <summary>An opacity in range (0.05–1); NaN and infinities become fully opaque.</summary>
    private static double ClampOpacity(double opacity) =>
        double.IsFinite(opacity) ? Math.Clamp(opacity, DashboardBackground.MinOpacity, 1) : 1;

    /// <summary>Ids are short lowercase hex (see <see cref="DashboardDocument.NewId"/>); anything else is rejected.</summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');

    private string PathFor(string id) => Path.Combine(Directory, id + ".json");
}
