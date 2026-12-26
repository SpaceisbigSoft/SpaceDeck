using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The copy of the dashboards and settings kept before the first start of a new minor version ("layout copy before
/// 0.3.0", next to settings.json), so "Restore my old layout…" can bring them back. One per minor version, never
/// written over. Also the copy of today's layout made before that restore.
/// </summary>
public static partial class LayoutCopy
{
    public const string FolderPrefix = "layout copy before ";

    /// <summary>Which minor version has started here before. Not .json, so it is no part of a backup or a restore.</summary>
    public const string MarkerFile = "layout-version.txt";

    /// <summary>When a copy that isn't finished was first tried: "0.3 2026-12-25T…Z". Goes with the copy.</summary>
    public const string FirstTryFile = "layout-copy-first-try.txt";

    /// <summary>The first version that keeps copies.</summary>
    private static readonly Version First = new(0, 3);

    /// <summary>Added to the name of a copy that isn't complete yet.</summary>
    private const string PartialSuffix = ".partial";

    /// <summary>One copy waits <see cref="SafeJsonFile.DefaultRetry"/> in all for files another program holds.</summary>
    private static readonly TimeSpan RetryStep = TimeSpan.FromMilliseconds(100);

    [GeneratedRegex(@"^layout copy before ([0-9]{1,5})\.([0-9]{1,5})\.0$", RegexOptions.CultureInvariant)]
    private static partial Regex FolderShape();

    /// <summary>
    /// Call at startup, before anything is loaded: makes the copy when this minor version hasn't started here before and
    /// there is something to copy. Returns what to tell the user when it couldn't (disk full, a locked file…): the start goes
    /// on, and the next one copies what is missing.
    /// </summary>
    /// <remarks>
    /// Until it is complete the copy waits in a folder of its own, and <see cref="FirstTryFile"/> says when the first try was. What was changed
    /// after that was changed by the new version, so it is left out (and named) instead of being passed off as the old layout.
    /// </remarks>
    /// <param name="directory">SpaceDeck's settings folder.</param>
    /// <param name="settingsForCopy">What of settings.json goes into the copy (without secrets).</param>
    public static string? BeforeFirstStart(string directory, Version version, Func<string, string> settingsForCopy)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(settingsForCopy);
        var minor = new Version(version.Major, version.Minor);
        var marker = Path.Combine(directory, MarkerFile);
        if (minor < First || HasStarted(marker, minor))
        {
            return null;
        }

        var target = Path.Combine(directory, $"{FolderPrefix}{minor}.0");
        var temp = target + PartialSuffix;
        var tried = Path.Combine(directory, FirstTryFile);
        var leftOut = new List<string>();
        var isNone = false;
        try
        {
            var settings = Path.Combine(directory, "settings.json");
            var dashboards = DashboardFiles(Path.Combine(directory, "dashboards"));
            var firstTry = FirstTry(tried, minor, temp);
            if (Directory.Exists(target) || (!File.Exists(settings) && dashboards.Count == 0))
            {
                // Made before, or a new install.
            }
            else if (firstTry is null && minor == First && WasSavedByFirst(settings))
            {
                isNone = true; // it ran before and could neither copy nor note when: nothing here is known to be the old layout
            }
            else
            {
                if (firstTry is null)
                {
                    NoteFirstTry(tried, minor); // first of all: not even the folder may be possible
                }

                Directory.CreateDirectory(Path.Combine(temp, "dashboards"));
                var until = DateTime.UtcNow + SafeJsonFile.DefaultRetry;
                Exception? failed = null;
                foreach (var file in dashboards.Prepend(settings))
                {
                    var isSettings = file == settings;
                    var copy = isSettings ? Path.Combine(temp, "settings.json") : Path.Combine(temp, "dashboards", Path.GetFileName(file));
                    if (File.Exists(copy) || !File.Exists(file))
                    {
                        continue; // from an earlier try: that one is the old layout
                    }

                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) > firstTry)
                        {
                            leftOut.Add(Path.GetFileName(file));
                            continue;
                        }

                        var bytes = Read(file, until);
                        if (!isSettings)
                        {
                            Write(copy, bytes);
                        }
                        else if (ForCopy(ReadText(bytes), settingsForCopy) is { } text)
                        {
                            SafeJsonFile.WriteAtomic(copy, text);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        failed ??= ex; // the others first: the start that follows may change them
                    }
                }

                if (failed is not null)
                {
                    return $"SpaceDeck couldn't keep a complete copy of your layout from before {minor}.0: {failed.Message} It will try again at the next start.";
                }

                if (leftOut.Count > 0 && DashboardFiles(Path.Combine(temp, "dashboards")).Count == 0)
                {
                    isNone = true; // nothing of the old layout is left to offer
                }
                else
                {
                    // Renamed when complete: a cut-off copy is never taken for a real one.
                    Directory.Move(temp, target);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"SpaceDeck couldn't keep a copy of your layout from before {minor}.0: {ex.Message} It will try again at the next start.";
        }

        try
        {
            SafeJsonFile.WriteAtomic(marker, minor.ToString());

            // Not before: they say when the first try was, should the next start have to ask again.
            DeleteFile(tried);
            if (isNone)
            {
                DeleteFolder(temp);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The copy, if there is one, says it was made. A new install without the marker makes one at a later start: harmless.
        }

        return isNone ? $"There is no copy of your layout from before {minor}.0: it was changed before SpaceDeck could copy it."
            : leftOut.Count == 0 ? null
            : $"The copy of your layout from before {minor}.0 is without {string.Join(", ", leftOut)}: changed or made before SpaceDeck could copy it.";
    }

    /// <summary>When the first try was, as far as that is known.</summary>
    private static DateTime? FirstTry(string tried, Version minor, string temp)
    {
        DateTime? made = Directory.Exists(temp) ? Directory.GetCreationTimeUtc(temp) : null;
        try
        {
            return File.Exists(tried) && File.ReadAllText(tried).Split(' ') is [var version, var time] && version == minor.ToString()
                && DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var noted)
                && !(made < noted) ? noted : made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return made;
        }
    }

    private static void NoteFirstTry(string tried, Version minor)
    {
        try
        {
            SafeJsonFile.WriteAtomic(tried, $"{minor} {DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // WasSavedByFirst is the last resort.
        }
    }

    /// <summary>settings.json has a key that 0.3 always writes and nothing before it knew.</summary>
    private static bool WasSavedByFirst(string settings)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(settings));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("NewLook", out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private static void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Of no use any more, and no harm.
        }
    }

    /// <summary>The folder, next to settings.json, that keeps what a restore replaces (a restored backup's too).</summary>
    public const string BeforeRestoreFolder = "before-restore";

    /// <summary>
    /// Copies today's layout to a new folder in <see cref="BeforeRestoreFolder"/>, whole or not at all, and returns that
    /// folder. Also dashboard files that couldn't be loaded are in it: a restore may replace those too.
    /// </summary>
    /// <param name="directory">SpaceDeck's settings folder.</param>
    /// <param name="dashboards">Today's dashboards by id, as they would be saved now.</param>
    /// <param name="settings">Today's settings.json, without secrets.</param>
    /// <exception cref="IOException">Disk full, a locked file…: nothing was copied, so nothing may be replaced.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    public static string KeepBeforeRestore(string directory, IReadOnlyDictionary<string, string> dashboards, string settings, DateTime now)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(dashboards);
        ArgumentNullException.ThrowIfNull(settings);
        var name = Path.Combine(directory, BeforeRestoreFolder, now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));
        var target = name;
        for (var n = 2; Directory.Exists(target); n++)
        {
            target = $"{name}-{n.ToString(CultureInfo.InvariantCulture)}";
        }

        var temp = target + PartialSuffix;
        try
        {
            DeleteFolder(temp);
            Directory.CreateDirectory(Path.Combine(temp, "dashboards"));
            var until = DateTime.UtcNow + SafeJsonFile.DefaultRetry;
            foreach (var file in DashboardFiles(Path.Combine(directory, "dashboards")))
            {
                Write(Path.Combine(temp, "dashboards", Path.GetFileName(file)), Read(file, until));
            }

            // Over the files: a dashboard whose last save failed is only right in memory.
            foreach (var (id, text) in dashboards)
            {
                SafeJsonFile.WriteAtomic(Path.Combine(temp, "dashboards", id + ".json"), text);
            }

            SafeJsonFile.WriteAtomic(Path.Combine(temp, "settings.json"), settings);
            Directory.Move(temp, target);
            return target;
        }
        catch
        {
            DeleteFolder(temp);
            throw;
        }
    }

    /// <summary>The file's bytes; one that another program holds is tried again until <paramref name="until"/>.</summary>
    private static byte[] Read(string file, DateTime until)
    {
        while (true)
        {
            try
            {
                return File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not FileNotFoundException && DateTime.UtcNow < until)
            {
                Thread.Sleep(RetryStep);
            }
        }
    }

    /// <summary>As File.ReadAllText: a byte order mark is no part of the text.</summary>
    private static string ReadText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes));
        return reader.ReadToEnd();
    }

    /// <summary>Whole or not at all: a half-written file would count as copied at the next try.</summary>
    private static void Write(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The newest copy's folder, or null when there is none.</summary>
    public static string? Find(string directory)
    {
        try
        {
            return !Directory.Exists(directory) ? null : Directory.EnumerateDirectories(directory, FolderPrefix + "*")
                .Where(d => FolderShape().IsMatch(Path.GetFileName(d)))
                .MaxBy(d => Version.Parse(VersionOf(d)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The version a copy was made before, e.g. "0.3.0".</summary>
    public static string VersionOf(string copy) => Path.GetFileName(copy)[FolderPrefix.Length..];

    /// <summary>
    /// The copy's dashboards in tab order. Only reads: the copy stays as it is. Files that can't be read are left out and
    /// counted.
    /// </summary>
    /// <exception cref="IOException">The copy is gone or can't be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The copy can't be opened.</exception>
    public static (IReadOnlyList<DashboardDocument> Dashboards, int Unreadable) ReadDashboards(string copy)
    {
        var result = new List<DashboardDocument>();
        var unreadable = 0;
        foreach (var file in DashboardFiles(Path.Combine(copy, "dashboards")))
        {
            DashboardDocument? doc;
            try
            {
                doc = DashboardRepository.Deserialize(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                doc = null;
            }

            if (doc is null)
            {
                unreadable++;
                continue;
            }

            // As when loading: the file name is the id.
            var id = Path.GetFileNameWithoutExtension(file);
            doc.Id = DashboardRepository.IsValidId(id) ? id : DashboardDocument.NewId();
            result.Add(doc);
        }

        return ([.. result.OrderBy(d => d.Order).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)], unreadable);
    }

    private static List<string> DashboardFiles(string folder) =>
        Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*.json")] : [];

    private static bool HasStarted(string marker, Version minor)
    {
        try
        {
            return File.Exists(marker) && Version.TryParse(File.ReadAllText(marker).Trim(), out var started) && started >= minor;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // an existing copy isn't replaced anyway
        }
    }

    private static string? ForCopy(string settings, Func<string, string> settingsForCopy)
    {
        try
        {
            return settingsForCopy(settings);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return null; // damaged: secrets can't be taken out safely, and SafeJsonFile keeps the file itself
        }
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Harmless: a folder with this name is never offered.
        }
    }
}
