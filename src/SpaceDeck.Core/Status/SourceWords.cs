using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Status;

/// <summary>
/// What the status line says about a sensor source's problem, without exit codes and error texts: those are in the
/// service's log and under Settings, Troubleshooting, where the line's button leads.
/// </summary>
public static class SourceWords
{
    /// <summary>What a source reads, as the title of its check: "lhm" says nothing to anyone.</summary>
    public static string Title(string source) => source switch
    {
        "lhm" => "Processor, motherboard, memory and drives",
        "gpu" => "Graphics card",
        "lianli" => "Lian Li cooler",
        "history" => "History on disk",
        _ => $"Sensor source “{source}”",
    };

    public static string Of(SourceStatusEntry source)
    {
        ArgumentNullException.ThrowIfNull(source);
        bool Says(string words) => source.Message?.Contains(words, StringComparison.OrdinalIgnoreCase) == true;
        return (source.Source, source.Status) switch
        {
            ("gpu", _) when Says("stopped changing") => "The graphics card’s readings stopped changing, so none are shown. Restarting the sensors can help.",
            ("gpu", _) when Says("isn't found any more") => "The graphics card isn’t found any more. SpaceDeck keeps looking for it.",
            ("gpu", _) when Says("No GPU found") => "No graphics card found.",
            ("gpu", _) => "The graphics card can’t be read right now. SpaceDeck keeps trying.",
            ("lhm", SourceStatus.NotElevated) => "The background service doesn’t run as administrator, so motherboard, CPU and memory readings are missing.",
            ("lhm", SourceStatus.Error) => "The PC’s sensors can’t be read right now.",
            ("history", _) => "History isn’t being saved to disk.",
            ("collector", _) => "SpaceDeck’s background service keeps stopping. Restarting the PC may help.",

            // The plugin's messages are sentences for the user already ("The cooler stopped answering 5 minutes ago. …").
            ("lianli", _) when source.Message is { Length: > 0 } message => PlainWords.Of(message)!,
            _ => $"Sensor source “{source.Source}” has a problem.",
        };
    }
}
