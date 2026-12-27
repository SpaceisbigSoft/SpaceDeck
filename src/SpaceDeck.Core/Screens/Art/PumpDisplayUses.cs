namespace SpaceDeck.Core.Screens.Art;

/// <summary>
/// The headings the ready-made displays stand under in the settings: what one sees on them, not who drew them
/// (<see cref="IArtDesign.Group"/>).
/// </summary>
public static class PumpDisplayUses
{
    public const string Cooling = "CPU and GPU with coolant or pump";
    public const string Pair = "CPU and GPU";

    /// <summary>One temperature, the other one's not at all.</summary>
    public const string Single = "CPU or GPU";

    public const string Loop = "Coolant and pump";
    public const string Everything = "Many readings at once";

    /// <summary>For a display not listed here yet.</summary>
    public const string Other = "More displays";

    public const string Growing = "Growing (no text)";

    /// <summary>In the order the settings show them.</summary>
    public static IReadOnlyList<string> Headings { get; } = [Cooling, Pair, Single, Loop, Everything, Other, Growing];

    private static readonly Dictionary<string, string> Uses = new(StringComparer.Ordinal)
    {
        ["colour-ring"] = Cooling, ["grey-ring"] = Cooling, ["opus-redline"] = Cooling, ["opus-ridges"] = Cooling, ["opus-deep-pool"] = Cooling, ["helium-furnace"] = Cooling,
        ["opus-silk"] = Pair, ["opus-embers"] = Pair, ["opus-split"] = Pair, ["opus-corona"] = Pair, ["opus-two-tone"] = Pair, ["opus-slipstream"] = Pair,
        ["opus-cassette"] = Pair, ["opus-halo"] = Pair, ["opus-seventies"] = Pair, ["astra-turbine"] = Single, ["astra-overdrive"] = Pair, ["astra-double-bend"] = Pair,
        ["astra-afterglow"] = Single, ["astra-raceway"] = Pair, ["astra-return-loop"] = Pair,
        ["astra-tide"] = Loop, ["astra-vortex"] = Loop, ["astra-undertow"] = Loop,
        ["helium-mirror"] = Everything, ["helium-orbits"] = Everything, ["helium-rails"] = Everything, ["helium-ceramic"] = Everything,
        ["helium-chronometer"] = Everything, ["helium-diagonal"] = Everything, ["helium-contours"] = Everything, ["helium-lab"] = Everything,
    };

    public static string Of(string designId) => Uses.GetValueOrDefault(designId, Other);

    /// <summary>The heading's place from the top.</summary>
    public static int PlaceOf(string heading)
    {
        for (var i = 0; i < Headings.Count; i++)
        {
            if (Headings[i] == heading)
            {
                return i;
            }
        }

        return Headings.Count;
    }
}
