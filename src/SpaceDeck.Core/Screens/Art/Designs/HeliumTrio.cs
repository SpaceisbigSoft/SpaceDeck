namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>What Mirror, Furnace and Orbits have in common.</summary>
internal static class HeliumTrio
{
    /// <summary>
    /// The alert with the name of what it is about. The model leaves the main reading's name out ("Above 85 °C limit"), but
    /// these designs show several readings of the same rank.
    /// </summary>
    public static string AlertText(ArtModel m)
    {
        if (m.Alert is not { } alert || m.Main.State != alert.State || m.Readings.Others.Count == 0)
        {
            return m.Alert?.Text ?? "";
        }

        const string critical = "Critical: ";
        var isCritical = alert.Text.StartsWith(critical, StringComparison.Ordinal);
        var words = isCritical ? alert.Text[critical.Length..] : alert.Text;
        return words.Length == 0 ? alert.Text : $"{(isCritical ? critical : "")}{m.Main.Name} {char.ToLowerInvariant(words[0])}{words[1..]}";
    }
}
