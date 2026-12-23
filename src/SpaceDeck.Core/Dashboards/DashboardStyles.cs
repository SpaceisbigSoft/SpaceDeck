namespace SpaceDeck.Core.Dashboards;

/// <summary>The styles a dashboard can have of its own (<see cref="DashboardDocument.Style"/>). Stored by these keys: rename = breaking.</summary>
public static class DashboardStyles
{
    /// <summary>Every reading on a track from zero to its full scale, with hatched zones past its limits.</summary>
    public const string Headroom = "headroom";

    /// <summary>Boxed readings in greys, each on a ruler with its low, peak and limit.</summary>
    public const string QuietRuler = "quiet";

    /// <summary>A known style; anything else (a newer version's, a typo) is null, the chosen look.</summary>
    public static string? Normalize(string? style) => style is Headroom or QuietRuler ? style : null;
}

/// <summary>How a section is laid out (<see cref="TileSpec.Layout"/>). Stored by these keys: rename = breaking.</summary>
public static class SectionLayouts
{
    /// <summary>A dashboard group for one part of the PC: up to three big numbers, then rows.</summary>
    public const string Part = "part";

    public const int MaxBigRows = 3;

    public static bool IsPart(string? layout) => layout == Part;
}
