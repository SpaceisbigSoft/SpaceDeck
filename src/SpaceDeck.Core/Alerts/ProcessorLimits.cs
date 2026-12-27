using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Alerts;

/// <summary>What a processor's own name ("AMD Ryzen 7 7800X3D 8-Core Processor") says about its default temperature limits.</summary>
/// <remarks>
/// AMD's "Max. Operating Temperature (Tjmax)", read on the products' pages on amd.com on 2026-12-24:
/// <code>
/// Zen 2   Ryzen 5 3600, Ryzen 9 3950X               95 °C
/// Zen 3   Ryzen 9 5950X                             90 °C
///         Ryzen 7 5700 (graphics switched off)      95 °C
///         Ryzen 7 5700X3D, 5800X3D                  90 °C
///         Ryzen 5 5600G (with graphics)             95 °C
/// Zen 4   Ryzen 7 7800X3D, Ryzen 9 7950X3D          89 °C
/// Zen 5   Ryzen 9 9950X                             95 °C
///         Ryzen 7 9800X3D, Ryzen 9 9900X3D, 9950X3D 95 °C
///         Ryzen 9 9950X3D2 (read 2026-12-26)       95 °C
/// With graphics, read 2026-12-26: Ryzen 7 8705G, Ryzen AI 7 450G: 95 °C
/// </code>
/// The other models of such a row are taken to be alike. A processor holds itself at that temperature by slowing down, so a
/// limit above it is never reached by a chip that does so well.
/// </remarks>
public static partial class ProcessorLimits
{
    /// <summary>For every Ryzen not listed, laptop ones too; and for Zen 4 and Zen 5 without 3D cache, see <see cref="Ryzen"/>.</summary>
    private static readonly (double Warning, double Critical) Usual = (100, 105);

    // Desktop models only: a laptop's "7945HX3D" or "5800H" has other letters after the number.
    [GeneratedRegex(@"\bRyzen\s+[3579]\s+(?:PRO\s+)?(?<number>[0-9]{4})(?<suffix>X3D2|X3D|XT|X|GT|GE|G|F|E|T)?(?![A-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DesktopRyzen();

    /// <summary>The desktop models of Ryzen AI 400, "Ryzen AI 7 450G"; a laptop's "AI 7 450" has no G.</summary>
    [GeneratedRegex(@"\bRyzen\s+AI\s+[3579]\s+(?:PRO\s+)?4[0-9]{2}GE?(?![A-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DesktopRyzenAi();

    [GeneratedRegex(@"\b(?:i[3579]-[0-9]{4,5}|Ultra\s+[3579]\s+[0-9]{3})(?:KF|KS|K|F|T|S)(?![A-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DesktopIntel();

    /// <summary>The name is that of an Intel desktop processor. False says nothing: many have no letter after the number.</summary>
    public static bool IsDesktopIntel(string? processor) => processor is not null && DesktopIntel().IsMatch(processor);

    /// <summary>The highest operating temperature AMD gives for a desktop Ryzen; null for a model that isn't listed above.</summary>
    public static double? RatedMaximum(string? processor) => Find(processor)?.Rated;

    /// <summary>
    /// The default limits for a Ryzen's own temperature (Tctl/Tdie).
    /// <list type="bullet">
    /// <item>Zen 4 and Zen 5 without 3D cache work at 95 °C on purpose, and Tctl overshoots that by a few degrees for seconds at a
    /// time (a 7950X under all-core load: peaks of 101 °C, 2026-12-22): 100 and 105, or every stress test would warn.</item>
    /// <item>Zen 3 (90 °C) does the same but holds its limit more closely: 2 °C above it.</item>
    /// <item>3D cache, Zen 2 and the models with graphics stay below their limit with a cooler that fits. At the limit they slow
    /// down and get no hotter, so the warning is 1 °C below it: the only place where it can be reached.</item>
    /// </list>
    /// </summary>
    public static (double Warning, double Critical) Ryzen(string? processor) => Find(processor) switch
    {
        { IsHeldBelow: true } chip => (chip.Rated - 1, chip.Rated + 5),
        { } chip => (chip.Rated + 2, chip.Rated + 7),
        null => Usual,
    };

    /// <summary>Null = unknown, or one that keeps the usual limits.</summary>
    private static (double Rated, bool IsHeldBelow)? Find(string? processor)
    {
        if (processor is not null && DesktopRyzenAi().IsMatch(processor))
        {
            return (95, true);
        }

        if (processor is null || DesktopRyzen().Match(processor) is not { Success: true } match)
        {
            return null;
        }

        var number = match.Groups["number"].Value;
        var suffix = match.Groups["suffix"].Value.ToUpperInvariant();
        return (number[0], suffix) switch
        {
            ('3', "" or "X" or "XT") => (95, true),
            ('5', "X3D") => (90, true),
            ('5', "G" or "GE" or "GT") => (95, true),
            ('5', "") when number == "5700" => (95, true), // like the 5700G
            ('5', "") when number is "5100" or "5500" => null, // the chip of the models with graphics, sold without: not looked up
            ('5', "" or "X" or "XT" or "T" or "F" or "E") => (90, false),
            ('7', "X3D") => (89, true),
            ('8', "G" or "GE" or "F") => (95, true),
            ('9', "X3D" or "X3D2") => (95, true),
            _ => null,
        };
    }
}
