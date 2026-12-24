namespace SpaceDeck.Core.Dashboards;

/// <summary>How a section is laid out (<see cref="TileSpec.Layout"/>). Stored by these keys: rename = breaking.</summary>
public static class SectionLayouts
{
    /// <summary>A dashboard group for one part of the PC: up to three big numbers, then rows.</summary>
    public const string Part = "part";

    public const int MaxBigRows = 3;

    public static bool IsPart(string? layout) => layout == Part;
}
