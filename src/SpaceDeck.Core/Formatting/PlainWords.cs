using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Formatting;

/// <summary>
/// The new look says "background service" where the classic one says "collector". Messages that both show are written once,
/// in the classic words, and turned into the new ones here.
/// </summary>
public static partial class PlainWords
{
    public static string? Of(string? text) => text is null ? null : CollectorPattern().Replace(text, m => char.IsUpper(m.Value[0]) ? "Background service" : "background service");

    // Not in file names and paths: Install-Collector.ps1, C:\...\Collector, collector.json.
    [GeneratedRegex(@"(?<![\w.\\/-])[Cc]ollector(?: service)?(?![\w\\/-]|\.\w)")]
    private static partial Regex CollectorPattern();
}
