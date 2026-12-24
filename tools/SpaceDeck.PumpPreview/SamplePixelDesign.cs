using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;
using static SpaceDeck.Core.Screens.Pixels.Glsl;

namespace SpaceDeck.PumpPreview;

/// <summary>The shortest shader there can be, to compare the noise with the GLSL's.</summary>
public sealed class SamplePixelDesign : IPixelDesign
{
    public string Id => "pixel-sample";

    public string Name => "Test";

    public string Group => "Opus";

    public int Order => 0;

    public IReadOnlyList<ArtColour> Colours { get; } = [new("light", "Light", "#FFFFFF"), new("ground", "Ground", "#000000")];

    public IPixelFrame Begin(PixelInputs u) => new Frame(u);

    private sealed class Frame(PixelInputs u) : IPixelFrame
    {
        public V3 Shade(V2 at)
        {
            var p = (at / PixelInputs.Res) - .5f;
            var d = length(p);
            return u.Tint("light", 1, 1, 1) * fbm3(vec3(p * 8f, u.Flow), 4) * smoothstep(.1f + (.35f * u.Load), 0f, d);
        }
    }
}
