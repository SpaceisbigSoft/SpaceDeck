namespace SpaceDeck.Core.Screens.Art.Designs;

/// <summary>Which reading the alert's words are about, for a design that doesn't show every reading.</summary>
internal static class ShownTrouble
{
    /// <summary>Null when no limit is passed.</summary>
    public static PumpDisplayValue? Of(ArtModel m) =>
        m.Alert is not { } alert ? null
        : m.Main.State == alert.State ? m.Main
        : m.Readings.Others.FirstOrDefault(o => o.State == alert.State);

    /// <summary>"88°C", "0 RPM"; "—" without a reading.</summary>
    public static string Text(PumpDisplayValue v) => !v.HasValue ? v.Number : v.Unit == "RPM" ? $"{v.Number} RPM" : v.Number + v.Unit;
}
