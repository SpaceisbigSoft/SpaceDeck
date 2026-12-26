namespace SpaceDeck.Core.Screens.Art;

/// <summary>
/// A ready-made cooler display drawn on an <see cref="IArtCanvas"/>. A new one is a class with a parameterless constructor in
/// Screens/Art/Designs and nothing else: <see cref="ArtDesigns"/> finds it.
/// </summary>
public interface IArtDesign
{
    /// <summary>Stored in settings.json: never renamed.</summary>
    string Id { get; }

    /// <summary>As the settings show it.</summary>
    string Name { get; }

    /// <summary>The heading it stands under: "SpaceDeck" (the first two), "Opus", "Astra" or "Helium".</summary>
    string Group { get; }

    /// <summary>Its place in the group.</summary>
    int Order { get; }

    /// <summary>The 2 to 5 colours the user can change, the most telling first.</summary>
    IReadOnlyList<ArtColour> Colours { get; }

    /// <summary>A picture without a word or number, which shows load and temperature by growing: nobody looks for an alert's text on it.</summary>
    bool IsWordless => false;

    /// <summary>Fills the whole screen, also around the drawing when the screen isn't square.</summary>
    ArtPaint Background(ArtPalette palette);

    /// <summary>Draws on 480 × 480 units; every colour comes from the palette.</summary>
    void Draw(IArtCanvas canvas, ArtModel model, ArtPalette palette);
}

/// <summary>Every design there is in this program, by group and place.</summary>
public static class ArtDesigns
{
    public static IReadOnlyList<string> Groups { get; } = ["SpaceDeck", "Opus", "Astra", "Helium"];

    public static IReadOnlyList<IArtDesign> All { get; } =
    [
        .. typeof(IArtDesign).Assembly.GetTypes()
            .Where(t => typeof(IArtDesign).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            .Select(t => (IArtDesign)Activator.CreateInstance(t, nonPublic: true)!)
            .OrderBy(d => Groups.IndexOf(d.Group) is var i and >= 0 ? i : int.MaxValue).ThenBy(d => d.Order).ThenBy(d => d.Id, StringComparer.Ordinal),
    ];

    private static int IndexOf(this IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }

        return -1;
    }
}
