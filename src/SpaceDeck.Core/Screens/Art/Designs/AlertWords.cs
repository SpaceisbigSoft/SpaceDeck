namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Whose alert it is, and its words on two lines, for designs that write it next to its reading.</summary>
internal static class AlertWords
{
    /// <summary>The reading the alert is about; null without an alert.</summary>
    public static PumpDisplayValue? Owner(ArtModel m)
    {
        if (m.Alert is not { } alert)
        {
            return null;
        }

        // The words name every reading but the main one.
        return m.Readings.Others.FirstOrDefault(o => o.State == alert.State && alert.Text.Contains(o.Name, StringComparison.OrdinalIgnoreCase))
            ?? (m.Main.State == alert.State ? m.Main : m.Readings.Others.FirstOrDefault(o => o.State == alert.State));
    }

    /// <summary>
    /// The words as they fit: where they would get too small to read from a chair, "Critical: " gives way, as the red and the octagon
    /// say that too: "CPU limit 95 °C", as "from" says nothing without that word.
    /// </summary>
    public static string Fitting(string text, ArtText style)
    {
        const string critical = "Critical: ";
        return text.StartsWith(critical, StringComparison.Ordinal) && ArtFonts.SizeOf(text, style) < 17.95
            ? Short(text[critical.Length..].Replace("from ", "limit ", StringComparison.Ordinal))
            : text;

        static string Short(string words) => char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>Broken at the space nearest to the middle, never between a number and its unit. The second line may be empty.</summary>
    public static (string First, string Second) TwoLines(string text)
    {
        var best = -1;
        for (var i = 1; i < text.Length - 1; i++)
        {
            if (text[i] == ' ' && text[i + 1] != '°' && (best < 0 || Math.Abs((2 * i) - text.Length) < Math.Abs((2 * best) - text.Length)))
            {
                best = i;
            }
        }

        return best < 0 ? (text, "") : (text[..best], text[(best + 1)..]);
    }
}
