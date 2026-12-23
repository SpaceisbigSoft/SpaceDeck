using System.Text.Json;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Dashboards;

/// <summary>
/// The copy of the dashboards and settings kept before the first start of a new minor version ("layout copy before
/// 0.3.0", next to settings.json), so "Restore my old layout…" can bring them back. One per minor version, never
/// written over.
/// </summary>
public static partial class LayoutCopy
{
    public const string FolderPrefix = "layout copy before ";

    /// <summary>Which minor version has started here before. Not .json, so it is no part of a backup or a restore.</summary>
    public const string MarkerFile = "layout-version.txt";

    /// <summary>The first version that keeps copies.</summary>
    private static readonly Version First = new(0, 3);

    [GeneratedRegex(@"^layout copy before ([0-9]{1,5})\.([0-9]{1,5})\.0$", RegexOptions.CultureInvariant)]
    private static partial Regex FolderShape();

    /// <summary>
    /// Call at startup, before anything is loaded: makes the copy when this minor version hasn't started here before and
    /// there is something to copy. Returns what to tell the user when it couldn't (disk full…): nothing is left behind
    /// then, the start goes on, and the next one tries again.
    /// </summary>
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
        var temp = target + ".tmp";
        try
        {
            var settings = Path.Combine(directory, "settings.json");
            var dashboards = DashboardFiles(Path.Combine(directory, "dashboards"));
            if (!Directory.Exists(target) && (File.Exists(settings) || dashboards.Count > 0)) // else a new install
            {
                // Into a temporary folder, renamed when complete: a cut-off copy is never taken for a real one.
                DeleteFolder(temp);
                Directory.CreateDirectory(Path.Combine(temp, "dashboards"));
                foreach (var file in dashboards)
                {
                    File.Copy(file, Path.Combine(temp, "dashboards", Path.GetFileName(file)));
                }

                if (File.Exists(settings) && ForCopy(File.ReadAllText(settings), settingsForCopy) is { } text)
                {
                    SafeJsonFile.WriteAtomic(Path.Combine(temp, "settings.json"), text);
                }

                Directory.Move(temp, target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeleteFolder(temp);
            return $"SpaceDeck couldn't keep a copy of your layout from before {minor}.0: {ex.Message} It will try again at the next start.";
        }

        try
        {
            SafeJsonFile.WriteAtomic(marker, minor.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The copy itself says it was made. A new install without the marker makes one at a later start: harmless.
        }

        return null;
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
            // The next start deletes it before trying again.
        }
    }
}
