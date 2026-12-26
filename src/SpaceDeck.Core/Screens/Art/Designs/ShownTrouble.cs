namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Which reading the alert's words are about, for a design that doesn't show every reading.</summary>
internal static class ShownTrouble
{
    /// <summary>Null without an alert.</summary>
    public static PumpDisplayValue? Of(ArtModel m) => AlertWords.Owner(m);

    /// <summary>"88°C", "0 RPM"; "—" without a reading.</summary>
    public static string Text(PumpDisplayValue v) => !v.HasValue ? v.Number : v.Unit == "RPM" ? $"{v.Number} RPM" : v.Number + v.Unit;
}
