namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Small helpers for the words of the Astra displays.</summary>
internal static class AstraWords
{
    /// <summary>A notice or alert on two lines of about the same width; a number stays with its unit ("88 °C", "7:30 PM").</summary>
    public static (string First, string Second) TwoLines(string text, ArtText style)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var best = (First: text, Second: "");
        var width = double.MaxValue;
        style = style with { MaxWidth = null }; // breaks that are too wide would all measure the same, and the first one would win
        for (var i = 1; i < words.Length; i++)
        {
            if (char.IsDigit(words[i - 1][0]))
            {
                continue;
            }

            var (first, second) = (string.Join(' ', words[..i]), string.Join(' ', words[i..]));
            var widest = Math.Max(ArtFonts.Measure(first, style), ArtFonts.Measure(second, style));
            if (widest < width)
            {
                (best, width) = ((first, second), widest);
            }
        }

        return best;
    }
}
