using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Model;

/// <summary>What a graphics chip's name says about it.</summary>
public static partial class GpuNames
{
    /// <summary>Graphics in the processor, by its name ("Intel UHD Graphics 770", "AMD Radeon(TM) Graphics", "AMD Radeon 780M").</summary>
    public static bool IsIntegrated(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var plain = MarksPattern().Replace(name, "");
        return IntegratedPattern().IsMatch(plain);
    }

    [GeneratedRegex(@"\((?:R|TM)\)", RegexOptions.IgnoreCase)]
    private static partial Regex MarksPattern();

    // Intel: all but the Arc cards (A770, B580), whose names have a letter and a number; Arc 140V and "Arc Graphics" are in the
    // processor. AMD: "Radeon Graphics", "Radeon R7 Graphics", "Radeon Vega 8 Graphics", three digits with an M (780M) and four with an
    // S (8060S); RX 7900M, RX 6800S and "RX 480 Graphics" are cards.
    [GeneratedRegex(@"\bIntel\b(?!.*\bArc\s+(?:Pro\s+)?[A-Z]\d)|\bRadeon\s+(?:Graphics|R\d\s+Graphics|(?:RX\s+)?Vega\s+\d{1,2}\b(?=.*\bGraphics\b)|\d{3}M\b|\d{4}S\b)", RegexOptions.IgnoreCase)]
    private static partial Regex IntegratedPattern();
}
