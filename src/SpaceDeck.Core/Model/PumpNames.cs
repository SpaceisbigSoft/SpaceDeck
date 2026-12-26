namespace SpaceDeck.Core.Model;

/// <summary>Which fan sensors are a pump, by their names. The one place that decides it.</summary>
public static class PumpNames
{
    /// <summary>
    /// "Pump Fan", "AIO Pump", "Water Pump", a cooler's own. Not "System Fan #5 / Pump" (Gigabyte, ASRock): that header takes either,
    /// and mostly a case fan is on it, which may stand still. It counts once the user has given it a name with "pump".
    /// </summary>
    /// <param name="originalName">The hardware's own name.</param>
    /// <param name="shownName">The name the user gave, or the one shown; null = not known.</param>
    public static bool IsPump(string originalName, string? shownName = null) =>
        SaysPump(originalName) && (!TakesEither(originalName) || (shownName is not null && shownName != originalName && SaysPump(shownName)));

    /// <summary>The word is in the name, also of a header that takes either.</summary>
    public static bool SaysPump(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Contains("Pump", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TakesEither(string name) => name.Contains("/ Pump", StringComparison.OrdinalIgnoreCase);
}
