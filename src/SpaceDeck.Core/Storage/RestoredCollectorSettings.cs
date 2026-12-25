using System.Text.Json;
using System.Text.Json.Nodes;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Storage;

/// <summary>What the collector.json of a restored backup asks the collector for.</summary>
public static class RestoredCollectorSettings
{
    /// <summary>The settings the app may change, to be saved by the collector; null when the file has none of them.</summary>
    /// <remarks>
    /// The file may have been edited by hand: comments, trailing commas and any casing of the keys are fine. <c>GpuReader</c> isn't
    /// restored, and when it is off, "GpuEnabled": true doesn't mean that graphics cards were read, so they aren't switched on.
    /// </remarks>
    /// <exception cref="JsonException">Not JSON.</exception>
    /// <exception cref="ArgumentException">A key is in it twice.</exception>
    public static SetConfigRequest? Request(string json)
    {
        var root = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var section = (root as JsonObject)?["Collector"] as JsonObject;
        var gpus = Bool(section?["GpuEnabled"]);
        var request = new SetConfigRequest(
            Int(section?["PollIntervalMs"]),
            Bool(section?["StorageEnabled"]),
            Bool(section?["NetworkEnabled"]),
            Bool(section?["ControllersEnabled"]),
            Persist: true,
            Bool(section?["MemoryTemperaturesEnabled"]),
            gpus == true && IsOff(section?["GpuReader"]) ? null : gpus);
        return request == new SetConfigRequest(null, null, null, Persist: true) ? null : request;
    }

    /// <summary>GpuReaderMode.Off of the collector, by name or number, as its configuration loader takes it.</summary>
    private static bool IsOff(JsonNode? reader) =>
        reader is JsonValue value && value.ToString().Trim() is var text && (text.Equals("Off", StringComparison.OrdinalIgnoreCase) || text == "2");

    private static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static bool? Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
}
