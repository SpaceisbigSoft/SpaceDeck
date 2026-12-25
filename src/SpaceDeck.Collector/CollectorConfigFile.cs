using System.Text.Json;
using System.Text.Json.Nodes;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Collector;

/// <summary>Where the collector keeps its files, and saving settings back to collector.json.</summary>
public static partial class CollectorConfigFile
{
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpaceDeck");

    public static string DefaultPath { get; } = Path.Combine(DataDirectory, "collector.json");

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    // Same leniency as the configuration loader (comments, trailing commas, any key casing).
    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonDocumentOptions DocumentOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// Writes the user-changeable settings into the "Collector" section, keeping everything else in the file
    /// (Logging, PipeName, unknown keys). Written via a temp file so a crash can't leave half a file.
    /// </summary>
    /// <param name="path">collector.json.</param>
    /// <param name="settings">The settings as they are now.</param>
    /// <param name="only">Save just what this request sets, so another setting changed for now only isn't saved along; null saves all of them.</param>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">No permission (collector not elevated).</exception>
    public static void Save(string path, CollectorOptions settings, SetConfigRequest? only = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        JsonObject root;
        try
        {
            root = File.Exists(path) && JsonNode.Parse(File.ReadAllText(path), NodeOptions, DocumentOptions) is JsonObject existing
                ? existing
                : new JsonObject(NodeOptions);
        }
        catch (JsonException)
        {
            // Unreadable: keep a copy for the user, then replace it rather than refuse to save.
            KeepUnreadable(path);
            root = new JsonObject(NodeOptions);
        }

        var section = Child(root, CollectorOptions.SectionName);
        if (only is null || only.PollIntervalMs is not null)
        {
            Set(section, nameof(CollectorOptions.PollIntervalMs), JsonValue.Create(settings.PollIntervalMs));
        }

        if (only is null || only.StorageEnabled is not null)
        {
            Set(section, nameof(CollectorOptions.StorageEnabled), JsonValue.Create(settings.StorageEnabled));
        }

        if (only is null || only.NetworkEnabled is not null)
        {
            Set(section, nameof(CollectorOptions.NetworkEnabled), JsonValue.Create(settings.NetworkEnabled));
        }

        if (only is null || only.ControllersEnabled is not null)
        {
            Set(section, nameof(CollectorOptions.ControllersEnabled), JsonValue.Create(settings.ControllersEnabled));
        }

        if (only is null || only.MemoryTemperaturesEnabled is not null)
        {
            Set(section, nameof(CollectorOptions.MemoryTemperaturesEnabled), JsonValue.Create(settings.MemoryTemperaturesEnabled));
        }

        if (only is null || only.GpuEnabled is not null)
        {
            Set(section, nameof(CollectorOptions.GpuEnabled), JsonValue.Create(settings.GpuEnabled));
            if (settings.ReadsGpus && IsGpuReaderOff(section))
            {
                // Switched on in the app: an "Off" written by hand would switch them off again at the next start.
                Set(section, nameof(CollectorOptions.GpuReader), JsonValue.Create(settings.GpuReader.ToString()));
            }
        }

        // Flushed before it is put in place: a power cut must not leave an empty file (the collector wouldn't start).
        SafeJsonFile.WriteAtomic(path, root.ToJsonString(WriteOptions));
    }

    /// <summary>Copies an unreadable file to .bak, or .bak2 … .bak9 when there are older ones: the first may be the one worth keeping.</summary>
    private static void KeepUnreadable(string path)
    {
        var copy = path + ".bak";
        for (var i = 2; i <= 9 && File.Exists(copy); i++)
        {
            copy = $"{path}.bak{i}";
        }

        File.Copy(path, copy, overwrite: true);
    }

    /// <summary>The existing key, whatever its casing; replacing it in place avoids a duplicate key (which would stop
    /// the collector from starting).</summary>
    private static string KeyOf(JsonObject parent, string name) =>
        parent.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) ?? name;

    private static JsonObject Child(JsonObject parent, string name)
    {
        var key = KeyOf(parent, name);
        if (parent[key] is JsonObject existing)
        {
            return existing;
        }

        var created = new JsonObject(NodeOptions);
        parent.Remove(key);
        parent[key] = created;
        return created;
    }

    /// <summary>By name in any casing, or by number, as the configuration loader takes it.</summary>
    private static bool IsGpuReaderOff(JsonObject section) =>
        section[KeyOf(section, nameof(CollectorOptions.GpuReader))] is JsonValue value
        && Enum.TryParse<GpuReaderMode>(value.ToString(), ignoreCase: true, out var mode) && mode == GpuReaderMode.Off;

    private static void Set(JsonObject section, string name, JsonNode value) => section[KeyOf(section, name)] = value;

    [LoggerMessage(Level = LogLevel.Error, Message = "{Path} couldn't be read, so the collector runs on its default settings. Fix or delete the file, then restart the collector: {Problem}")]
    internal static partial void LogIgnored(ILogger logger, string path, string problem);
}

