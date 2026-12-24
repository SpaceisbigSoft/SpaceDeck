using System.Windows.Media;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.App.Controls;

/// <summary>
/// How a ready-made cooler display looks. Everything it says is in the <see cref="PumpDisplayModel"/>: value, scale, limits,
/// peak and state of each reading, and the words for trouble.
/// </summary>
internal interface IPumpDisplayDrawing
{
    /// <summary>Fills the whole screen, also around the drawing when the screen isn't square.</summary>
    Brush Background { get; }

    /// <summary>Draws on 480 × 480 units.</summary>
    void Draw(PumpDisplayPen pen, PumpDisplayModel model);
}

/// <summary>A ready-made display for a cooler's screen (<see cref="ScreenContentMode.Display"/>).</summary>
public sealed class PumpDisplayDesign
{
    internal PumpDisplayDesign(string id, string name, IPumpDisplayDrawing drawing) => (Id, Name, Drawing) = (id, name, drawing);

    /// <summary>Stored in settings.json: never renamed.</summary>
    public string Id { get; }

    /// <summary>As the settings show it.</summary>
    public string Name { get; }

    internal IPumpDisplayDrawing Drawing { get; }
}

/// <summary>The ready-made displays there are. Another one is a line here and its drawing class, nothing else.</summary>
public static class PumpDisplays
{
    public static IReadOnlyList<PumpDisplayDesign> All { get; } =
    [
        new("colour-ring", "Colour ring", new ColourRingDrawing()),
        new("grey-ring", "Grey ring", new GreyRingDrawing()),
    ];

    /// <summary>The design with this id; the first one for none, or for one only a newer SpaceDeck knows.</summary>
    public static PumpDisplayDesign Find(string? id) => All.FirstOrDefault(d => d.Id == id) ?? All[0];
}
