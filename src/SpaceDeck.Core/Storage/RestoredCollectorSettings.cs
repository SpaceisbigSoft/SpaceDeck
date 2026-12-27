using System.Globalization;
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
    /// restored, and when it is off, "GpuEnabled": true doesn't mean that graphics cards were read, so they aren't switched on. Nor
    /// are they when it is off on this PC: somebody wrote that by hand, mostly because of a driver that crashes.
    /// </remarks>
    /// <param name="json">The backup's file.</param>
    /// <param name="current">This PC's file; null when there is none or it can't be read.</param>
    /// <exception cref="JsonException">Not JSON.</exception>
    /// <exception cref="ArgumentException">A key is in it twice.</exception>
    public static SetConfigRequest? Request(string json, string? current = null)
    {
        var section = Section(json);
        var gpus = Bool(section?["GpuEnabled"]);
        var request = new SetConfigRequest(
            Int(section?["PollIntervalMs"]),
            Bool(section?["StorageEnabled"]),
            Bool(section?["NetworkEnabled"]),
            Bool(section?["ControllersEnabled"]),
            Persist: true,
            Bool(section?["MemoryTemperaturesEnabled"]),
            gpus == true && (IsOff(section?["GpuReader"]) || IsOffIn(current)) ? null : gpus);
        return request == new SetConfigRequest(null, null, null, Persist: true) ? null : request;
    }

    private static JsonObject? Section(string json) =>
        (JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject)?["Collector"] as JsonObject;

    private static bool IsOffIn(string? file)
    {
        try
        {
            return file is not null && IsOff(Section(file)?["GpuReader"]);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false; // the collector doesn't take a damaged file either
        }
    }

    /// <summary>GpuReaderMode.Off of the collector, by name or number, as its configuration loader takes it.</summary>
    private static bool IsOff(JsonNode? reader) =>
        reader is JsonValue value && value.ToString().Trim() is var text && (text.Equals("Off", StringComparison.OrdinalIgnoreCase)
            || (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number == 2));

    private static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static bool? Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
}
