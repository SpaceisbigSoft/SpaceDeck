using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.Services;

/// <summary>
/// Backup and restore of everything you set up: dashboards, alert rules, sensor renames/scales, calculated sensors,
/// automation and app settings (one .zip), the pictures, GIFs and videos they show (SpaceDeck's copies in
/// <c>screens\</c>), plus the collector's settings when they can be read.
/// </summary>
/// <remarks>
/// <para>Secrets stay on this PC: paired network-dashboard devices, the pairing PIN, and the ntfy topic and access
/// token are left out of backups and never taken from one, and a restore keeps the current ones. With another ntfy server
/// in the backup, phone alerts come back switched off, under a new topic. Settings that decide what SpaceDeck runs or links
/// to (FanControl's location, the update feed) are this PC's too, so a backup from someone else can't point FanControl's
/// location at another program (<see cref="RestoredSettings"/>).</para>
/// <para>A backup is untrusted input: only known JSON file names (no folders but <c>dashboards/</c>) and media copies
/// named by their content's hash (<c>screens/</c>, the hash checked), at most <see cref="MaxEntries"/> files, and sizes
/// checked while decompressing, not just from the zip's own headers.</para>
/// <para>Media copies are kept by content, so a restore only adds the ones missing here, and points the restored
/// settings and dashboards at this PC's copies (the backup's paths name its own user's folder).</para>
/// <para>Restoring replaces files the running app holds in memory, so it's done at the next start: the backup is
/// staged as <c>restore-pending.zip</c>, the app restarts, and the new instance waits for the old one to exit before
/// applying it. The previous files are kept in <c>before-restore\&lt;time&gt;</c>.</para>
/// </remarks>
public sealed partial class BackupService
{
    public const string FormatName = "spacedeck-backup";

    /// <summary>The format name backups had before the rename to SpaceDeck (2026-11); still restored.</summary>
    public const string LegacyFormatName = "sensordeck-backup";

    /// <summary>
    /// 2 since 0.3.0: without the topic of the phone alerts. 0.2.3 would take such a backup and give the alerts a new topic without a
    /// word, so nothing would reach the phone; with a 2 it says that the backup is from a newer SpaceDeck. 1 is read as before.
    /// </summary>
    public const int FormatVersion = 2;
    private const string ManifestEntry = "manifest.json";
    private const string CollectorEntry = "collector/collector.json";
    private const string PendingFile = "restore-pending.zip";
    private const string CollectorRestoreFile = "collector-restore.json";

    /// <summary>
    /// While a restore is under way: the name of the folder in before-restore that got this PC's settings. After a power cut
    /// they are read there; any other folder may hold older ones, with devices that aren't paired any more.
    /// </summary>
    private const string PutAsideFile = "restore-pending.txt";
    private const long MaxEntryBytes = 20L * 1024 * 1024;
    private const long MaxTotalBytes = 100L * 1024 * 1024;
    private const int MaxEntries = 2000;

    /// <summary>The media library's folder (<c>MediaLibrary.Folder</c>), in the profile and in the backup.</summary>
    private const string MediaFolder = "screens";

    /// <summary>A picture, GIF or video larger than this isn't backed up (a long video: choose it again after a restore).</summary>
    private const long MaxMediaBytes = 64L * 1024 * 1024;

    /// <summary>All pictures, GIFs and videos of a backup together (smaller ones first when there are more).</summary>
    private const long MaxMediaTotalBytes = 256L * 1024 * 1024;

    /// <summary>The files in the settings folder itself that are part of the setup; any other is the user's own (a copy of settings.json would hold secrets).</summary>
    private static readonly string[] SetupNames = ["settings.json", "sensors.json"];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly CollectorClient _client;

    /// <summary>1 from a Hello of a collector with settings (v2+) until the first collector status after it.</summary>
    private int _awaitingStatus;

    /// <summary>When the restored collector settings have arrived, and their file can go.</summary>
    private readonly PendingDelivery _collectorRestore = new();

    public BackupService(CollectorClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;

        // After a restore, hand the backed-up collector settings to the collector once it's reachable. Its first
        // status after Hello says whether it takes changes from this app at all (ChangesRefused).
        client.HelloReceived += hello =>
        {
            _collectorRestore.Connected();
            Volatile.Write(ref _awaitingStatus, hello.ProtocolVersion >= ProtocolInfo.SettingsVersion ? 1 : 0);
        };
        client.CollectorStatusReceived += status =>
        {
            if (Interlocked.Exchange(ref _awaitingStatus, 0) == 1)
            {
                _ = ApplyCollectorRestoreAsync(status.ChangesRefused, _collectorRestore.Connection);
            }
            else if (_collectorRestore.Reported())
            {
                TryDelete(Path.Combine(AppSettings.Directory, CollectorRestoreFile));
            }
        };
    }

    /// <summary>
    /// The backup's collector settings weren't restored because the collector takes no changes from this app (another
    /// Windows session, not elevated): the text for the user. Raised once, on the connection's thread; the pending
    /// settings are dropped.
    /// </summary>
    public event Action<string>? CollectorRestoreRefused;

    /// <summary>A plain JSON file name.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9 ._-]{1,100}\.json$")]
    private static partial Regex SafeJsonNameShape();

    /// <summary>Windows device names (CON, NUL, COM1…): "NUL.json" would open the device, not a file.</summary>
    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedDeviceName();

    /// <summary>A plain JSON file name: allowed characters only, and not a reserved device name (the part before the first dot, trailing spaces ignored).</summary>
    private static bool IsSafeJsonName(string name) =>
        SafeJsonNameShape().IsMatch(name) && !ReservedDeviceName().IsMatch(name.Split('.')[0].TrimEnd(' '));

    /// <summary>
    /// Writes a backup of the current setup to <paramref name="path"/>. A backup already there is replaced only by one that
    /// can be restored and lacks nothing; else the new one gets a name of its own (<see cref="BackupReport"/>).
    /// </summary>
    /// <exception cref="InvalidDataException">The setup can't be backed up as it is; the message says why.</exception>
    public static BackupReport Create(string path, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Create(path, settings.TrySave());
    }

    /// <summary>The same off the UI thread, with the settings saved before (<see cref="AppSettings.TrySave"/>).</summary>
    /// <param name="settingsAreSaved">False: settings.json couldn't be written, so it lacks the latest changes.</param>
    public static BackupReport Create(string path, bool settingsAreSaved)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var dir = AppSettings.Directory;
        var count = 0;
        var leftOut = new List<string>();
        if (!settingsAreSaved)
        {
            leftOut.Add("your latest settings (settings.json couldn't be saved)");
        }

        var temp = $"{path}.{Guid.NewGuid().ToString("N")[..8]}.tmp"; // its own: any other file there isn't SpaceDeck's to replace
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                Write(zip, ManifestEntry, JsonSerializer.Serialize(new
                {
                    format = FormatName,
                    version = FormatVersion,
                    app = ViewModels.DiagnosticsViewModel.AppVersion,
                    created = DateTimeOffset.Now,
                    machine = Environment.MachineName,
                }, Indented));

                var texts = new List<string>();
                foreach (var file in SetupFiles(dir, leftOut))
                {
                    var name = Path.GetRelativePath(dir, file).Replace('\\', '/');
                    if (name.Equals("settings.json", StringComparison.OrdinalIgnoreCase))
                    {
                        var text = WithoutSecrets(File.ReadAllText(file));
                        Write(zip, name, text);
                        texts.Add(text);
                        count++;
                    }
                    else if (ReadForBackup(file, name, leftOut) is { } text)
                    {
                        Write(zip, name, text);
                        texts.Add(text);
                        count++;
                    }
                }

                foreach (var file in MediaToBackUp(dir, texts, leftOut))
                {
                    if (ReadMediaForBackup(file, texts, leftOut) is { } content)
                    {
                        // Already compressed (PNG, JPEG, GIF, video): stored as they are.
                        using var entry = zip.CreateEntry(MediaFolder + "/" + Path.GetFileName(file), CompressionLevel.NoCompression).Open();
                        entry.Write(content);
                        count++;
                    }
                }

                if (ReadCollectorConfig(leftOut) is { } collector)
                {
                    Write(zip, CollectorEntry, collector);
                }
            }

            try
            {
                Inspect(temp);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"It couldn't be restored later, so it wasn't kept, and an earlier backup was not replaced. {ex.Message}", ex);
            }

            var target = BackupReport.PathFor(path, leftOut.Count == 0, File.Exists);
            File.Move(temp, target, overwrite: true);
            return new BackupReport(Path.GetFileName(target), count, leftOut, target == path ? null : Path.GetFileName(path));
        }
        finally
        {
            TryDelete(temp); // only left over when something failed
        }
    }

    /// <summary>
    /// The sensor names or a dashboard; null, and named in <paramref name="leftOut"/>, when it can't be read: with it in the
    /// backup, the whole backup would be refused later.
    /// </summary>
    private static string? ReadForBackup(string file, string name, List<string> leftOut)
    {
        var fileName = Path.GetFileName(file);
        string text;
        try
        {
            text = File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null; // deleted a moment ago
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            leftOut.Add($"{fileName} (another program is using it)");
            return null;
        }

        if (!name.StartsWith("dashboards/", StringComparison.Ordinal))
        {
            if (IsJson(text))
            {
                return text;
            }

            leftOut.Add($"your sensor names ({fileName} is damaged)");
            return null;
        }

        if (LoadDashboard(text) is not { } dashboard)
        {
            leftOut.Add($"the dashboard file {fileName} (it can't be read)");
            return null;
        }

        using var json = JsonDocument.Parse(text);
        if (TilesIn(json.RootElement) > SpaceDeck.Core.Dashboards.DashboardRepository.MaxTiles)
        {
            leftOut.Add($"the dashboard \"{dashboard.Name}\" (more than {SpaceDeck.Core.Dashboards.DashboardRepository.MaxTiles} tiles)");
            return null;
        }

        return text;
    }

    private static byte[]? ReadMediaForBackup(string file, List<string> texts, List<string> leftOut)
    {
        var name = Path.GetFileName(file);
        try
        {
            var content = File.ReadAllBytes(file);
            if (SpaceDeck.Core.Screens.MediaFiles.IsStoredNameOf(name, content))
            {
                return content;
            }

            leftOut.Add($"{BackupReport.NameOfMedia(name, texts)} (its file is damaged)"); // the whole backup would be refused later
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            leftOut.Add($"{BackupReport.NameOfMedia(name, texts)} (its file can't be opened)");
        }

        return null;
    }

    /// <summary>The dashboard as this version shows it; null when it can't.</summary>
    private static SpaceDeck.Core.Dashboards.DashboardDocument? LoadDashboard(string text)
    {
        try
        {
            return SpaceDeck.Core.Dashboards.DashboardRepository.Deserialize(text);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks <paramref name="path"/> is a SpaceDeck backup and stages it for the next start.
    /// Throws <see cref="InvalidDataException"/> with a readable reason if it isn't usable.
    /// </summary>
    public static BackupInfo Stage(string path)
    {
        var info = Inspect(path);
        Directory.CreateDirectory(AppSettings.Directory);
        var pending = Path.Combine(AppSettings.Directory, PendingFile);
        File.Delete(Path.Combine(AppSettings.Directory, PutAsideFile)); // of an earlier restore: not this one's
        File.Copy(path, pending, overwrite: true);
        File.SetAttributes(pending, FileAttributes.Normal); // from a write-protected backup it couldn't be deleted afterwards
        return info;
    }

    /// <summary>Reads a backup's manifest and checks every entry, without changing anything.</summary>
    public static BackupInfo Inspect(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var manifest = zip.GetEntry(ManifestEntry) ?? throw new InvalidDataException("That isn't a SpaceDeck backup (no manifest).");
            using var doc = JsonDocument.Parse(ReadEntry(manifest));
            var root = doc.RootElement;
            if (!root.TryGetProperty("format", out var format) || format.GetString() is not (FormatName or LegacyFormatName))
            {
                throw new InvalidDataException("That isn't a SpaceDeck backup.");
            }

            if (root.TryGetProperty("version", out var version) && version.GetInt32() > FormatVersion)
            {
                throw new InvalidDataException("This backup was made by a newer SpaceDeck. Update SpaceDeck to restore it.");
            }

            if (zip.Entries.Count > MaxEntries)
            {
                throw new InvalidDataException("The backup holds unexpectedly many files; it won't be restored.");
            }

            long total = 0;
            long mediaTotal = 0;
            var files = 0;
            var unreadable = 0;
            string? settings = null;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/'))
                {
                    continue; // folder entry
                }

                if (!IsAllowed(entry.FullName))
                {
                    throw new InvalidDataException($"The backup contains an unexpected file ({entry.FullName}); it won't be restored.");
                }

                if (IsMediaEntry(entry.FullName))
                {
                    // ReadMedia stops at MaxMediaBytes and checks the content against its name.
                    mediaTotal += ReadMedia(entry).Length;
                    if (mediaTotal > MaxMediaTotalBytes)
                    {
                        throw new InvalidDataException("The backup is unexpectedly large; it won't be restored.");
                    }

                    files++;
                    continue;
                }

                // ReadEntry also stops at MaxEntryBytes, whatever the entry's header claims.
                var text = ReadEntry(entry);
                total += text.Length;
                if (total > MaxTotalBytes)
                {
                    throw new InvalidDataException("The backup is unexpectedly large; it won't be restored.");
                }

                // collector.json may carry comments and trailing commas: the collector reads it leniently, and so does
                // the restore (ApplyCollectorRestoreAsync), so the user's own backup must not be refused as damaged.
                var parseOptions = entry.FullName == CollectorEntry
                    ? new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }
                    : default;
                using (var json = JsonDocument.Parse(text, parseOptions))
                {
                    // Every file must be valid JSON, and a dashboard may hold no more tiles than an imported one keeps
                    // (restored dashboards are loaded as they are).
                    if (entry.FullName.StartsWith("dashboards/", StringComparison.Ordinal)
                        && TilesIn(json.RootElement) > SpaceDeck.Core.Dashboards.DashboardRepository.MaxTiles)
                    {
                        throw new InvalidDataException($"A dashboard in the backup ({entry.FullName}) has more than {SpaceDeck.Core.Dashboards.DashboardRepository.MaxTiles} tiles; it won't be restored.");
                    }
                }

                CheckReadable(entry.FullName, text);
                if (entry.FullName.StartsWith("dashboards/", StringComparison.Ordinal) && LoadDashboard(text) is null)
                {
                    unreadable++; // no reason to refuse the rest: its file is restored as it is
                }

                if (entry.FullName != ManifestEntry)
                {
                    files++;
                }

                settings = entry.FullName.Equals("settings.json", StringComparison.OrdinalIgnoreCase) ? text : settings;
            }

            if (settings is null)
            {
                throw new InvalidDataException("The backup has no settings.json.");
            }

            DateTimeOffset? created = root.TryGetProperty("created", out var c) && c.TryGetDateTimeOffset(out var when) ? when : null;
            var app = root.TryGetProperty("app", out var a) ? a.GetString() : null;
            var machine = root.TryGetProperty("machine", out var m) ? m.GetString() : null;
            return new BackupInfo(created, app, machine, files, unreadable, settings);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"The backup is damaged: {ex.Message}", ex);
        }
    }

    private static int TilesIn(JsonElement dashboard) =>
        dashboard.ValueKind == JsonValueKind.Object ? CountOf(dashboard, "tiles") + CountOf(dashboard, "unreadTiles") : 0;

    private static int CountOf(JsonElement dashboard, string list) =>
        dashboard.TryGetProperty(list, out var items) && items.ValueKind == JsonValueKind.Array ? items.GetArrayLength() : 0;

    /// <summary>
    /// Refuses settings or sensor names this version can't load, e.g. with a value only a newer one knows: they would be
    /// "restored" and then start as defaults.
    /// </summary>
    private static void CheckReadable(string entry, string text)
    {
        try
        {
            if (entry.Equals("settings.json", StringComparison.OrdinalIgnoreCase))
            {
                _ = AppSettings.Parse(text) ?? throw new JsonException("Empty.");
            }
            else if (entry.Equals("sensors.json", StringComparison.OrdinalIgnoreCase))
            {
                _ = CustomizationStore.Parse(text) ?? throw new JsonException("Empty.");
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(
                $"This version of SpaceDeck can't read the backup's {entry}. If the backup is from a newer SpaceDeck, update first, then restore it.", ex);
        }
    }

    private static bool IsJson(string text)
    {
        try
        {
            using (JsonDocument.Parse(text))
            {
                return true;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// At startup, before settings load: applies a staged restore, if any. Returns a message for the user, or null
    /// when there was nothing to restore.
    /// </summary>
    public static string? ApplyPendingRestore()
    {
        var dir = AppSettings.Directory;
        var pending = Path.Combine(dir, PendingFile);
        if (!File.Exists(pending))
        {
            return null;
        }

        var note = Path.Combine(dir, PutAsideFile);
        var keep = Path.Combine(dir, SpaceDeck.Core.Dashboards.LayoutCopy.BeforeRestoreFolder, DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));
        string? putAside = null;
        var moved = new List<(string From, string To)>();
        var written = new List<string>();
        try
        {
            // A power cut stopped this restore after it had put this PC's settings aside: a settings.json that is there now
            // is the backup's.
            putAside = SettingsPutAside(dir, note);
            var info = Inspect(pending); // still valid?
            var currentFile = putAside ?? Path.Combine(dir, "settings.json");
            var currentSettings = File.Exists(currentFile) ? File.ReadAllText(currentFile) : null;
            if (putAside is null && currentSettings is not null)
            {
                SafeJsonFile.WriteAtomic(note, Path.GetFileName(keep));
            }

            // Keep the current setup aside (moved, so files the backup doesn't have don't linger).
            foreach (var file in SetupFiles(dir).ToList())
            {
                var target = Path.Combine(keep, Path.GetRelativePath(dir, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(file, target);
                moved.Add((file, target));

                // Its last good copy belongs to it, not to the restored setup.
                if (File.Exists(file + ".bak"))
                {
                    File.Move(file + ".bak", target + ".bak");
                    moved.Add((file + ".bak", target + ".bak"));
                }
            }

            // Collector settings still waiting from an earlier restore aren't part of this one.
            var waiting = Path.Combine(dir, CollectorRestoreFile);
            if (File.Exists(waiting))
            {
                Directory.CreateDirectory(keep);
                File.Move(waiting, Path.Combine(keep, CollectorRestoreFile));
                moved.Add((waiting, Path.Combine(keep, CollectorRestoreFile)));
            }

            var mediaFolder = Path.Combine(dir, MediaFolder);
            var networkPaths = 0;
            var toDo = "";
            using (var zip = ZipFile.OpenRead(pending))
            {
                // Pictures first, so the settings and dashboards can be pointed at them.
                foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith('/') && e.FullName != ManifestEntry)
                             .OrderBy(e => IsMediaEntry(e.FullName) ? 0 : 1))
                {
                    if (IsMediaEntry(entry.FullName))
                    {
                        var media = Path.Combine(mediaFolder, entry.Name);
                        if (!File.Exists(media)) // the same name holds the same content: nothing to do
                        {
                            var content = ReadMedia(entry);
                            Directory.CreateDirectory(mediaFolder);
                            var temp = media + ".tmp";
                            written.Add(temp);
                            written.Add(media);
                            File.WriteAllBytes(temp, content);
                            File.Move(temp, media, overwrite: true);
                        }

                        continue;
                    }

                    var text = ReadEntry(entry);
                    if (entry.FullName == CollectorEntry)
                    {
                        var collectorFile = Path.Combine(dir, CollectorRestoreFile);
                        written.Add(collectorFile);
                        SafeJsonFile.WriteAtomic(collectorFile, text);
                        continue;
                    }

                    if (!entry.FullName.Contains('/') && !SetupNames.Contains(entry.FullName, StringComparer.OrdinalIgnoreCase))
                    {
                        continue; // someone's own file, in a backup from before 0.3.0: it is no part of the setup
                    }

                    if (entry.FullName.Equals("settings.json", StringComparison.OrdinalIgnoreCase))
                    {
                        var settings = RestoredSettings.From(text, currentSettings, info.IsFromOtherPc, NtfySettings.NewTopic);
                        text = settings.Json;
                        toDo = settings.After();
                    }

                    text = WithLocalMediaPaths(text, mediaFolder);
                    text = WithoutNetworkMediaPaths(text, entry.FullName, ref networkPaths);
                    // Inspect only lets known names through; checked again where it counts, so nothing is ever written elsewhere.
                    var target = Path.GetFullPath(Path.Combine(dir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"The backup contains an unexpected file ({entry.FullName}); it won't be restored.");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    written.Add(target);
                    SafeJsonFile.WriteAtomic(target, text);
                }
            }

            File.Delete(pending);
            TryDelete(note);
            var restored = $"Restored your setup from the backup. Your previous files are in {(putAside is null ? keep : Path.GetDirectoryName(putAside))}."
                + (toDo.Length == 0 ? "" : " " + toDo);
            return networkPaths == 0
                ? restored
                : $"{restored} {networkPaths} picture, video or folder location(s) in it were on another computer and were left out: choose them again.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
                                       or ArgumentException or NotSupportedException)
        {
            // ArgumentException: e.g. a duplicate key in the backup's settings.json. This runs at startup with the
            // backup still staged, so anything unexpected escaping here would crash every start.
            // Put the previous setup back so a failed restore never leaves the user with nothing: first remove what
            // the restore wrote (including files only the backup had), then move the originals back.
            foreach (var path in written)
            {
                TryDelete(path);
            }

            // After a power cut this PC's files are in the folder of the first try: those go back, and what the first try had
            // written in their place stays in this one's folder.
            var original = Path.GetDirectoryName(putAside);
            var stuck = new List<string>();
            var stuckIn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (from, to) in moved)
            {
                if (original is not null && File.Exists(Path.Combine(original, Path.GetRelativePath(dir, from))))
                {
                    continue;
                }

                try
                {
                    File.Move(to, from, overwrite: true);
                }
                catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
                {
                    stuck.Add(Path.GetFileName(from)); // still in before-restore
                    stuckIn.Add(keep);
                }
            }

            if (original is not null)
            {
                foreach (var file in Directory.GetFiles(original, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        var target = Path.Combine(dir, Path.GetRelativePath(original, file));
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(file, target, overwrite: true);
                    }
                    catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
                    {
                        stuck.Add(Path.GetFileName(file));
                        stuckIn.Add(original);
                    }
                }
            }

            TryDelete(pending); // else the next start tries and reports again…
            if (!File.Exists(pending) || !stuck.Contains("settings.json", StringComparer.OrdinalIgnoreCase))
            {
                TryDelete(note); // …and has to know then where this PC's settings are
            }

            return $"Couldn't restore the backup: {ex.Message} "
                + (stuck.Count > 0 ? $"These files couldn't be put back: {string.Join(", ", stuck)}. They are in {string.Join(" and ", stuckIn)}. Close SpaceDeck and copy them to {dir}."
                    : original is not null ? $"Your files from before it were put back; a copy is in {original}."
                    : "Nothing was changed.");
        }
    }

    /// <summary>This PC's settings.json where a cut-off restore put it (<see cref="PutAsideFile"/>); null without one.</summary>
    private static string? SettingsPutAside(string dir, string note)
    {
        if (!File.Exists(note))
        {
            return null;
        }

        var folder = File.ReadAllText(note).Trim();
        var file = Path.Combine(dir, SpaceDeck.Core.Dashboards.LayoutCopy.BeforeRestoreFolder, folder, "settings.json");
        return folder.Length > 0 && folder == Path.GetFileName(folder) && File.Exists(file) ? file : null;
    }

    /// <summary>Starts a new SpaceDeck that waits for this one to exit (then applies the staged restore).</summary>
    /// <param name="inTray">Without showing the window.</param>
    public static bool Restart(bool inTray = false)
    {
        if (Environment.ProcessPath is not { } exe)
        {
            return false;
        }

        try
        {
            var start = new ProcessStartInfo { FileName = exe, UseShellExecute = false };
            start.ArgumentList.Add(AppMode.WaitForArgument);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            if (inTray)
            {
                start.ArgumentList.Add(AppLifetime.TrayArgument);
            }

            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Sends restored collector settings (poll interval, sensor groups) and saves them on the collector side; or, when
    /// the collector takes no changes from this app (<paramref name="refused"/>), tells the user and drops them.
    /// </summary>
    private async Task ApplyCollectorRestoreAsync(string? refused, int connection)
    {
        var path = Path.Combine(AppSettings.Directory, CollectorRestoreFile);
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            var root = JsonNode.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(false),
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var section = (root as JsonObject)?["Collector"] as JsonObject;
            var request = new SetConfigRequest(
                Int(section?["PollIntervalMs"]),
                Bool(section?["StorageEnabled"]),
                Bool(section?["NetworkEnabled"]),
                Bool(section?["ControllersEnabled"]),
                Persist: true);
            if (request.PollIntervalMs is not null || request.StorageEnabled is not null || request.NetworkEnabled is not null || request.ControllersEnabled is not null)
            {
                if (!_collectorRestore.Begin(connection))
                {
                    return; // the connection is gone: the next one says for itself whether it takes changes
                }

                if (refused is not null)
                {
                    File.Delete(path);
                    CollectorRestoreRefused?.Invoke(
                        $"Your setup was restored, but not the collector settings in the backup (poll interval, sensor groups): {refused} To apply them, restore the backup again while signed in at this PC, or with SpaceDeck run as administrator.");
                    return;
                }

                await _client.SetConfigAsync(request).ConfigureAwait(false);
                if (_collectorRestore.End(connection, isSent: true))
                {
                    TryDelete(path);
                }

                return; // else the service's next status deletes the file
            }

            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            _collectorRestore.End(connection, isSent: false);

            // Not connected after all: try again on the next connection. A damaged file (also a key that is in it twice) is dropped.
            if (ex is JsonException or ArgumentException)
            {
                TryDelete(path);
            }
        }

        static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

        static bool? Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    /// <summary>settings.json, sensors.json and dashboards\*.json.</summary>
    /// <param name="leftOut">Gets the dashboard files whose name a backup can't hold.</param>
    private static IEnumerable<string> SetupFiles(string dir, List<string>? leftOut = null)
    {
        if (!Directory.Exists(dir))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            if (SetupNames.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }

        var dashboards = Path.Combine(dir, "dashboards");
        if (Directory.Exists(dashboards))
        {
            foreach (var file in Directory.EnumerateFiles(dashboards, "*.json"))
            {
                if (IsSafeJsonName(Path.GetFileName(file)))
                {
                    yield return file;
                }
                else
                {
                    leftOut?.Add($"the dashboard file {Path.GetFileName(file)} (rename it with plain letters and digits)");
                }
            }
        }
    }

    private static bool IsAllowed(string entry)
    {
        if (entry == ManifestEntry || entry == CollectorEntry)
        {
            return true;
        }

        var parts = entry.Split('/');
        return parts switch
        {
            [var name] => IsSafeJsonName(name) && !name.Equals(CollectorRestoreFile, StringComparison.OrdinalIgnoreCase),
            ["dashboards", var name] => IsSafeJsonName(name),
            [MediaFolder, var name] => SpaceDeck.Core.Screens.MediaFiles.IsStoredName(name),
            _ => false,
        };
    }

    /// <summary>A picture, GIF or video (an entry <see cref="IsAllowed"/> let through).</summary>
    private static bool IsMediaEntry(string entry) => entry.StartsWith(MediaFolder + "/", StringComparison.Ordinal);

    /// <summary>
    /// The copies in <c>screens\</c> the setup uses (named in <paramref name="setupTexts"/>: settings or a dashboard),
    /// smallest first while they fit in <see cref="MaxMediaTotalBytes"/>. One over <see cref="MaxMediaBytes"/> stays out;
    /// those that do are named in <paramref name="leftOut"/>.
    /// </summary>
    private static List<string> MediaToBackUp(string dir, List<string> setupTexts, List<string> leftOut)
    {
        var chosen = new List<string>();
        var folder = Path.Combine(dir, MediaFolder);
        if (!Directory.Exists(folder))
        {
            return chosen;
        }

        long total = 0;
        var used = new DirectoryInfo(folder).EnumerateFiles()
            .Where(f => SpaceDeck.Core.Screens.MediaFiles.IsStoredName(f.Name)
                        && setupTexts.Exists(t => t.Contains(f.Name, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f.Length)
            .ThenBy(f => f.Name, StringComparer.Ordinal);
        foreach (var file in used)
        {
            var isTooLarge = file.Length > MaxMediaBytes;
            if (isTooLarge || total + file.Length > MaxMediaTotalBytes)
            {
                leftOut.Add($"{BackupReport.NameOfMedia(file.Name, setupTexts)} ({Math.Ceiling(file.Length / (1024d * 1024)):0} MB, "
                    + (isTooLarge ? $"more than {MaxMediaBytes / (1024 * 1024)} MB)" : $"over {MaxMediaTotalBytes / (1024 * 1024)} MB with the others)"));
                continue;
            }

            total += file.Length;
            chosen.Add(file.FullName);
        }

        return chosen;
    }

    /// <summary>
    /// Restored settings or a dashboard with every path to a media copy (any user's <c>…\screens\&lt;hash&gt;.gif</c>)
    /// pointed at this profile's copy in <paramref name="mediaFolder"/>, when that copy is there. Unchanged otherwise.
    /// </summary>
    internal static string WithLocalMediaPaths(string json, string mediaFolder)
    {
        if (!json.Contains(MediaFolder, StringComparison.OrdinalIgnoreCase))
        {
            return json; // names no media copy: kept exactly as it was
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return json; // valid JSON (checked), just not one JsonNode takes, e.g. a duplicate key: restored as it is
        }

        return root is not null && Relink(root) ? root.ToJsonString(Indented) : json;

        bool Relink(JsonNode node)
        {
            var changed = false;
            if (node is JsonObject obj)
            {
                foreach (var (key, value) in obj.ToList())
                {
                    if (Local(value) is { } local)
                    {
                        obj[key] = local;
                        changed = true;
                    }
                    else if (value is not null)
                    {
                        changed |= Relink(value);
                    }
                }
            }
            else if (node is JsonArray array)
            {
                for (var i = 0; i < array.Count; i++)
                {
                    if (Local(array[i]) is { } local)
                    {
                        array[i] = local;
                        changed = true;
                    }
                    else if (array[i] is { } item)
                    {
                        changed |= Relink(item);
                    }
                }
            }

            return changed;
        }

        string? Local(JsonNode? node) =>
            node is JsonValue value && value.TryGetValue<string>(out var path)
            && SpaceDeck.Core.Screens.MediaFiles.StoredCopyIn(path, mediaFolder) is { } local
            && !string.Equals(local, path, StringComparison.OrdinalIgnoreCase) && File.Exists(local)
                ? local
                : null;
    }

    /// <summary>
    /// Restored settings or a dashboard (<paramref name="entry"/>, its name in the backup) without the media paths that
    /// aren't on a local drive (<see cref="SpaceDeck.Core.Screens.MediaPathGuard"/>), adding how many were taken out to
    /// <paramref name="dropped"/>. Any other file, or one without such paths, is returned unchanged.
    /// </summary>
    internal static string WithoutNetworkMediaPaths(string json, string entry, ref int dropped)
    {
        var settings = entry.Equals("settings.json", StringComparison.OrdinalIgnoreCase);
        if (!settings && !entry.StartsWith("dashboards/", StringComparison.Ordinal))
        {
            return json;
        }

        try
        {
            var root = JsonNode.Parse(json);
            var count = settings ? SpaceDeck.Core.Screens.MediaPathGuard.DropFromSettings(root) : SpaceDeck.Core.Screens.MediaPathGuard.DropFromDashboard(root);
            if (count == 0 || root is null)
            {
                return json;
            }

            dropped += count;
            return root.ToJsonString(Indented);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            // Valid JSON (checked), just not one JsonNode takes, e.g. a duplicate key: restored as it is. Loading a
            // dashboard checks its paths again; settings.json was already read this way (RestoredSettings).
            return json;
        }
    }

    private static string? ReadCollectorConfig(List<string> leftOut)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpaceDeck", "collector.json");
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var text = File.ReadAllText(path);
            using (JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }))
            {
                return text;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            leftOut.Add("the background service's settings (their file can't be read)");
            return null;
        }
    }

    /// <summary>Drops paired devices, the pairing PIN, and the ntfy topic (whoever knows it can read the alerts) and access token.</summary>
    internal static string WithoutSecrets(string settingsJson)
    {
        if (JsonNode.Parse(settingsJson) is not JsonObject root)
        {
            return settingsJson;
        }

        if (root["Remote"] is JsonObject remote)
        {
            remote.Remove("Devices");
            remote.Remove("Programs");
            remote.Remove("Pin");
        }

        if (root["Ntfy"] is JsonObject ntfy)
        {
            ntfy.Remove("Topic");
            ntfy.Remove("AccessToken");
        }

        return root.ToJsonString(Indented);
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(text);
    }

    /// <summary>Reads an entry as text, stopping past <see cref="MaxEntryBytes"/> characters (a zip bomb can lie about its size).</summary>
    private static string ReadEntry(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes)
        {
            throw new InvalidDataException("A file in the backup is unexpectedly large.");
        }

        using var reader = new StreamReader(entry.Open());
        var text = new StringBuilder();
        var buffer = new char[81920];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            text.Append(buffer, 0, read);
            if (text.Length > MaxEntryBytes)
            {
                throw new InvalidDataException("A file in the backup is unexpectedly large.");
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// Reads a picture, GIF or video, stopping past <see cref="MaxMediaBytes"/>, and checks its content matches its name
    /// (the content's hash): a damaged or swapped file is refused.
    /// </summary>
    private static byte[] ReadMedia(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxMediaBytes)
        {
            throw new InvalidDataException("A file in the backup is unexpectedly large.");
        }

        using var source = entry.Open();
        using var bytes = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            bytes.Write(buffer, 0, read);
            if (bytes.Length > MaxMediaBytes)
            {
                throw new InvalidDataException("A file in the backup is unexpectedly large.");
            }
        }

        var content = bytes.ToArray();
        return SpaceDeck.Core.Screens.MediaFiles.IsStoredNameOf(entry.Name, content)
            ? content
            : throw new InvalidDataException($"A picture in the backup ({entry.FullName}) is damaged; it won't be restored.");
    }
}

/// <summary>What a backup holds, for the confirmation message.</summary>
/// <param name="UnreadableDashboards">How many dashboards in it this version can't show; their files are restored as they are.</param>
/// <param name="Settings">Its settings.json.</param>
public sealed record BackupInfo(DateTimeOffset? Created, string? AppVersion, string? Machine, int Files, int UnreadableDashboards, string Settings)
{
    /// <summary>Made on another PC, or it doesn't say on which.</summary>
    public bool IsFromOtherPc => !string.Equals(Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
}
