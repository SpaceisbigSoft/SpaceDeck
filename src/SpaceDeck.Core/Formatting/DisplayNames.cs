using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SpaceDeck.Core.Formatting;

/// <summary>Cleans up names reported by hardware, which are sometimes garbage (e.g. undecodable SPD vendor strings).</summary>
public static partial class DisplayNames
{
    /// <summary>
    /// A processor's or graphics card's name as people say it: "Intel Core i9-14900K" → "Core i9-14900K", "NVIDIA GeForce
    /// RTX 3060 Ti" → "RTX 3060 Ti". Names it doesn't know stay as they are.
    /// </summary>
    public static string Short(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = Spaces().Replace(Marks().Replace(name, ""), " ").Trim();
        text = Maker().Replace(text, "");
        text = Tail().Replace(text, "");
        text = Series().Replace(text, "");
        return text.Length == 0 ? name.Trim() : text;
    }

    [GeneratedRegex(@"\((R|TM|C)\)|[®™]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>The maker before a model ("13th Gen Intel Core…", "NVIDIA NVIDIA GeForce…"), never before anything else ("Intel Ethernet…" stays).</summary>
    [GeneratedRegex(@"^(\d+th Gen )?((Intel|AMD|NVIDIA|ATI) )+(?=(Core|Xeon|Pentium|Celeron|Arc|UHD|HD|Iris|Ryzen|Threadripper|EPYC|Athlon|Radeon|GeForce|Quadro|RTX|GTX|TITAN|Tesla)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Maker();

    [GeneratedRegex(@"( CPU)?( @ [\d.]+ ?GHz)$|( w/| with) Radeon.*$|( \d+-Core)? Processor$| \d+-Cores$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Tail();

    /// <summary>"GeForce" and "Radeon" say nothing before RTX, GTX, GT and RX.</summary>
    [GeneratedRegex(@"^(GeForce (?=(RTX|GTX|GT) )|Radeon (?=RX ))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Series();

    /// <summary>
    /// Returns <paramref name="name"/> with control characters removed and whitespace collapsed,
    /// or <paramref name="fallback"/> if the name looks garbled.
    /// </summary>
    /// <remarks>
    /// A trailing instance suffix like <c>" (#1)"</c> is preserved and appended to the fallback, so
    /// "e?z??>} (#1)" becomes "Memory module (#1)".
    /// </remarks>
    public static string Sanitize(string? name, string fallback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fallback);
        if (string.IsNullOrWhiteSpace(name))
        {
            return fallback;
        }

        var (body, suffix) = SplitInstanceSuffix(name.Trim());
        var cleaned = Clean(body);

        return LooksGarbled(body, cleaned) ? fallback + suffix : cleaned + suffix;
    }

    private static (string Body, string Suffix) SplitInstanceSuffix(string name)
    {
        // " (#12)" at the end.
        var open = name.LastIndexOf(" (#", StringComparison.Ordinal);
        if (open > 0 && name.EndsWith(')') && name[(open + 3)..^1].All(char.IsAsciiDigit) && name.Length - open > 4)
        {
            return (name[..open], name[open..]);
        }

        return (name, "");
    }

    private static string Clean(string s)
    {
        var sb = new StringBuilder(s.Length);
        var lastWasSpace = false;
        foreach (var c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                }

                lastWasSpace = true;
                continue;
            }

            if (char.IsControl(c) || c == '\uFFFD')
            {
                continue;
            }

            sb.Append(c);
            lastWasSpace = false;
        }

        return sb.ToString().TrimEnd();
    }

    private static bool LooksGarbled(string original, string cleaned)
    {
        if (cleaned.Length < 2)
        {
            return true;
        }

        var bad = 0;
        var letters = 0;
        foreach (var c in original)
        {
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            var category = char.GetUnicodeCategory(c);
            if (char.IsControl(c) || c == '\uFFFD'
                || category is UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate)
            {
                bad++;
            }
            else if (c > '\u007E' && !char.IsLetter(c))
            {
                // Non-ASCII symbols (box drawing, math, etc.) are a strong sign of a mis-decoded byte string.
                bad++;
            }

            if (char.IsLetterOrDigit(c))
            {
                letters++;
            }
        }

        // Any undecodable characters, or mostly punctuation, means it's not a real name.
        return bad > 0 || letters < cleaned.Length / 2;
    }
}
