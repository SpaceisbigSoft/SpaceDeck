using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Formatting;

/// <summary>
/// The new look says "background service" where the classic one says "collector", names the places of its own menu, and gives
/// no developer's instructions. Messages that both show (some come from the service itself, also from an older one) are
/// written once, in the classic words, and turned into the new ones here.
/// </summary>
public static partial class PlainWords
{
    private const string Update = "Update SpaceDeck’s background service first.";

    /// <summary>Whole phrases, longest first; what is left of "collector" is replaced word by word afterwards.</summary>
    private static readonly (string Classic, string New)[] Phrases =
    [
        ("Ranges over an hour need the collector's disk history: update and restart the collector.", "Ranges over an hour need the history that a newer background service saves. " + Update),
        ("Exporting needs the updated collector: rebuild and restart it.", "Exporting needs a newer background service. " + Update),
        ("Resetting min/max needs the updated collector: rebuild and restart it.", "This needs a newer background service. " + Update),
        ("If this stays, the collector is older than this app: update it (run scripts\\Install-Collector.ps1 again, or reinstall SpaceDeck).", "If this stays, it is older than this app: install SpaceDeck again."),
        ("This collector is an older version: rebuild and restart it to change sensor groups here.", Update),
        ("Update (rebuild/reinstall) the collector and restart it.", "Install SpaceDeck again to update it."),
        ("Update this app to match the collector.", "Update SpaceDeck."),
        ("The collector is older than this app: update it to use cooler screens.", "Cooler screens need a newer background service. " + Update),
        ("Install it as a service, or start it from an elevated terminal.", "Install SpaceDeck again, so that it runs as a Windows service."),
        ("Run scripts\\Install-Collector.ps1 as administrator.", "Install SpaceDeck again."),
        ("Build the collector first.", "Install SpaceDeck again."),
        ("the collector's log says what failed", "its log says what failed"),
        ("not the SpaceDeck collector service", "not SpaceDeck’s background service"),
        ("Not running as administrator:", "The background service doesn’t run as administrator:"),
        ("(sensor settings, min/max resets, cooler screen pictures)", "(sensor settings, resetting lowest and highest, cooler screen pictures)"),
        ("(poll interval, sensor groups)", "(how often sensors are read, sensor groups)"),
        ("\"Restart sensors\" in Diagnostics", "“Restart sensors” under Settings, Troubleshooting"),
        ("et its location in Settings", "et its location under Settings, Troubleshooting"), // "Set" and "set"
        ("saved FanControl configs", "fan profiles saved in FanControl"),
        ("FanControl configs", "fan profiles"),
        ("saved configs", "fan profiles"),
        ("Min/max", "Lowest and highest"),
    ];

    public static string? Of(string? text)
    {
        if (text is null)
        {
            return null;
        }

        foreach (var (classic, now) in Phrases)
        {
            text = text.Replace(classic, now, StringComparison.Ordinal);
        }

        text = VersionsPattern().Replace(text, "Connected, but the app and the background service have different versions.");
        text = ConfigsPattern().Replace(text, "$1 fan profiles");
        text = CollectorPattern().Replace(text, m => char.IsUpper(m.Value[0]) ? "Background service" : "background service");
        return ApostrophePattern().Replace(text, "’");
    }

    // Not in file names and paths: Install-Collector.ps1, C:\...\Collector, collector.json.
    [GeneratedRegex(@"(?<![\w.\\/-])[Cc]ollector(?: service)?(?![\w\\/-]|\.\w)")]
    private static partial Regex CollectorPattern();

    // "couldn't", "SpaceDeck's", as the new look writes them; a folder like C:\Users\Bob's PC stays as it is.
    [GeneratedRegex(@"(?<=[a-z])(?<![\\/][^\\/""]*)'(?=(?:t|s|re|ll|ve)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex ApostrophePattern();

    [GeneratedRegex(@"Connected, but the collector speaks protocol \d+ and this app \d+\.")]
    private static partial Regex VersionsPattern();

    [GeneratedRegex(@"\b(\d+) configs\b")]
    private static partial Regex ConfigsPattern();
}
