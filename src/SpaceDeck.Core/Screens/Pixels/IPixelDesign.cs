using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// A cooler display without any text, computed pixel by pixel: something that grows with the load. A new one is a class with a
/// parameterless constructor in Screens/Pixels/Designs and nothing else: <see cref="PixelDesigns"/> finds it.
/// </summary>
public interface IPixelDesign
{
    /// <summary>Stored in settings.json: never renamed, and never the same as an <see cref="IArtDesign"/>'s.</summary>
    string Id { get; }

    /// <summary>As the settings show it.</summary>
    string Name { get; }

    /// <summary>Who drew it: "Opus", "Astra" or "Helium".</summary>
    string Group { get; }

    /// <summary>Its place in the group.</summary>
    int Order { get; }

    /// <summary>The 2 to 4 colours the user can change, the most telling first.</summary>
    IReadOnlyList<ArtColour> Colours { get; }

    /// <summary>One frame: works out what is the same for every pixel (colours, places, strengths) once.</summary>
    IPixelFrame Begin(PixelInputs u);
}

/// <summary>One frame of a design. Called from several threads at once: it changes nothing of its own.</summary>
public interface IPixelFrame
{
    /// <summary>A shader's main() for eight pixels side by side.</summary>
    /// <param name="at">gl_FragCoord.xy on a screen of 480 × 480, y up, whatever size is computed.</param>
    /// <returns>The colour as the screen takes it (sRGB, 0–1); it is clamped and dithered afterwards.</returns>
    V3 Shade(V2 at);
}

/// <summary>What a shader gets as uniforms.</summary>
public sealed record PixelInputs(PixelPalette Palette)
{
    /// <summary>uRes: both sides of the screen in the units of <see cref="IPixelFrame.Shade"/>.</summary>
    public const float Res = 480;

    /// <summary>Seconds, evenly.</summary>
    public float Time { get; init; }

    /// <summary>A phase that runs faster with load.</summary>
    public float Flow { get; init; }

    /// <summary>0–1, smoothed: how far it has grown.</summary>
    public float Load { get; init; }

    /// <summary>0–1 = 30–95 °C, slower than the load.</summary>
    public float Heat { get; init; }

    /// <summary>0 normal, 0.5 past the warning limit, 1 critical.</summary>
    public float Alarm { get; init; }

    /// <summary>The pump's speed, 0–1.</summary>
    public float Pump { get; init; }

    /// <summary>How many units one computed pixel is wide (1 at 480, 2 at 240): nothing should be thinner than this.</summary>
    public float PixelSize { get; init; } = 1;

    /// <summary>A colour of the shader (any brightness, also over 1), moved the way the user moved its slot; itself while unchanged.</summary>
    public V3 Tint(string slot, float r, float g, float b) => Palette.Tint(slot, r, g, b);
}

/// <summary>The user's colours for one design, with what was worked out from them kept from frame to frame.</summary>
public sealed class PixelPalette(ArtPalette colours)
{
    private readonly Dictionary<(string, float, float, float), (float R, float G, float B)> _tints = [];

    public PixelPalette(IPixelDesign design, IReadOnlyDictionary<string, string>? changed = null)
        : this(new ArtPalette(design.Colours, changed))
    {
    }

    public ArtPalette Colours { get; } = colours;

    /// <summary>
    /// <see cref="ArtPalette.Follow(Rgba, string)"/> for a shader's vec3, which is light (linear) and may be brighter than 1.
    /// </summary>
    public V3 Tint(string slot, float r, float g, float b)
    {
        if (Colours.IsOriginal)
        {
            return new(r, g, b);
        }

        lock (_tints)
        {
            if (!_tints.TryGetValue((slot, r, g, b), out var tint))
            {
                var peak = Math.Max(Math.Max(r, g), Math.Max(b, 1e-6f));
                double Shown(float part) => Math.Pow(Math.Max(part, 0) / peak, 1 / 2.2);
                float Light(double part) => (float)(Math.Pow(part, 2.2) * peak);
                var moved = Colours.Follow(new Rgba(Shown(r), Shown(g), Shown(b)), slot);
                _tints[(slot, r, g, b)] = tint = (Light(moved.R), Light(moved.G), Light(moved.B));
            }

            return new(tint.R, tint.G, tint.B);
        }
    }
}

/// <summary>Every design of this kind there is in this program, by group and place.</summary>
public static class PixelDesigns
{
    public static IReadOnlyList<IPixelDesign> All { get; } =
    [
        .. typeof(IPixelDesign).Assembly.GetTypes()
            .Where(t => typeof(IPixelDesign).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
            .Select(t => (IPixelDesign)Activator.CreateInstance(t, nonPublic: true)!)
            .OrderBy(d => ArtDesigns.Groups.TakeWhile(g => g != d.Group).Count()).ThenBy(d => d.Order).ThenBy(d => d.Id, StringComparer.Ordinal),
    ];

    /// <summary>The design with this id; null for one this version doesn't know.</summary>
    public static IPixelDesign? Find(string? id) => All.FirstOrDefault(d => d.Id == id);
}
